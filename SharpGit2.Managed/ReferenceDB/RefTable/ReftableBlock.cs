using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;

namespace SharpGit2.Managed.ReferenceDB.RefTable;

/// <summary>
/// One block of a reftable: records plus restart points.
/// </summary>
internal sealed class ReftableBlock
{
    private ReftableBlock(ReadOnlyMemory<byte> data, int headerOffset, GitObjectIDType idType, ushort restartCount, int restartOffset,
        int fullBlockSize, ReftableBlockType blockType)
    {
        this.Data = data;
        this.HeaderOffset = headerOffset;
        this.IdType = idType;
        this.RestartCount = restartCount;
        this.RestartOffset = restartOffset;
        this.FullBlockSize = fullBlockSize;
        this.BlockType = blockType;
    }

    /// <summary>The block's bytes, starting at the block's file offset. Log blocks hold their uncompressed data.</summary>
    public ReadOnlyMemory<byte> Data { get; }

    /// <summary>The offset of the block header; non-zero (the file header's size) for the first block of a table.</summary>
    public int HeaderOffset { get; }

    public GitObjectIDType IdType { get; }

    public ushort RestartCount { get; }

    /// <summary>Restart points are stored after the records.</summary>
    public int RestartOffset { get; }

    /// <summary>Length of the block as stored in the file; for log blocks that is the compressed length.</summary>
    public int FullBlockSize { get; }

    public ReftableBlockType BlockType { get; }

    /// <summary>
    /// Reads the block at <paramref name="offset"/>. Returns false when the block isn't of <paramref name="wantType"/>;
    /// throws on malformed data.
    /// </summary>
    public static bool TryRead(ReftableBlockSource source, long offset, int headerSize, int tableBlockSize, GitObjectIDType idType,
        ReftableBlockType wantType, [NotNullWhen(true)] out ReftableBlock? block)
    {
        block = null;

        int guessBlockSize = tableBlockSize != 0 ? tableBlockSize : ReftableBasics.DefaultBlockSize;
        int fullBlockSize = tableBlockSize;
        var data = ReadBlock(source, offset, guessBlockSize);

        // Callers only ask for offsets within the table, so the type byte is read unchecked
        if (data.Length < headerSize + 4)
        {
            throw ReftableException.Format("truncated block");
        }

        var span = data.Span;
        byte blockType = span[headerSize];

        if (!ReftableBasics.IsBlockType(blockType))
        {
            throw ReftableException.Format($"invalid block type 0x{blockType:x2}");
        }

        if (wantType != ReftableBlockType.Any && (ReftableBlockType)blockType != wantType)
        {
            return false;
        }

        int blockSize = (int)ReftableBasics.ReadUInt24BigEndian(span[(headerSize + 1)..]);

        if (blockSize > guessBlockSize)
        {
            data = ReadBlock(source, offset, blockSize);
            span = data.Span;
        }

        // The block size must cover at least the table header, the block header and the 2-byte restart count
        if (blockSize < headerSize + 4 + 2)
        {
            throw ReftableException.Format("block too small");
        }

        if ((ReftableBlockType)blockType == ReftableBlockType.Log)
        {
            int blockHeaderSkip = 4 + headerSize;

            // Log blocks state their uncompressed size in the header
            var compressed = span[blockHeaderSkip..];

            // One spare byte: ZLibDecoder reads nothing, not even the trailing checksum, once it has nowhere to write,
            // and the spare byte also catches data that inflates beyond the block size
            byte[] uncompressed = new byte[blockSize + 1];

            // The block header isn't compressed
            span[..blockHeaderSkip].CopyTo(uncompressed);

            using var decoder = new ZLibDecoder();
            var status = decoder.Decompress(compressed, uncompressed.AsSpan(blockHeaderSkip), out int consumed, out int written);

            switch (status)
            {
                case OperationStatus.Done:
                    break;
                case OperationStatus.DestinationTooSmall:
                    throw ReftableException.Format("log block inflates beyond its size");
                default:
                    throw new ReftableException(ReftableError.Zlib, "invalid compressed log block");
            }

            if (written + blockHeaderSkip != blockSize)
            {
                throw ReftableException.Format("log block size mismatch");
            }

            data = uncompressed.AsMemory(0, blockSize);
            fullBlockSize = consumed + blockHeaderSkip;
        }
        else if (fullBlockSize == 0)
        {
            fullBlockSize = blockSize;
        }
        else if (blockSize < fullBlockSize && blockSize < data.Length && data.Span[blockSize] != 0)
        {
            // A block shorter than the table's block size is either padded with zero bytes, or the next block starts
            // unaligned
            fullBlockSize = blockSize;
        }

        // There has to be enough data to satisfy the claimed block size
        if (blockSize > data.Length)
        {
            throw ReftableException.Format("truncated block");
        }

        span = data.Span;

        ushort restartCount = ReftableBasics.ReadUInt16BigEndian(span[(blockSize - 2)..]);
        int restartOffset = blockSize - 2 - 3 * restartCount;

        if (restartOffset < headerSize + 4 || restartOffset > blockSize - 2)
        {
            throw ReftableException.Format("invalid restart points");
        }

        block = new ReftableBlock(data[..blockSize], headerSize, idType, restartCount, restartOffset, fullBlockSize,
            (ReftableBlockType)blockType);
        return true;
    }

    // Reads up to size bytes at offset, cut off at the end of the source
    private static ReadOnlyMemory<byte> ReadBlock(ReftableBlockSource source, long offset, int size)
    {
        long sourceSize = source.Size;

        if (offset >= sourceSize)
        {
            return ReadOnlyMemory<byte>.Empty;
        }

        if (offset + size > sourceSize)
        {
            size = (int)(sourceSize - offset);
        }

        return source.Read(offset, size);
    }

    /// <summary>Decodes the first key of the block.</summary>
    public void GetFirstKey(ReftableBuffer key)
    {
        int offset = this.HeaderOffset + 4;

        key.Reset();

        if (ReftableBasics.DecodeKey(key, out _, this.Data.Span[offset..this.RestartOffset]) < 0 || key.Length == 0)
        {
            throw ReftableException.Format("invalid first key of block");
        }
    }

    internal int GetRestartOffset(int index) => (int)ReftableBasics.ReadUInt24BigEndian(this.Data.Span[(this.RestartOffset + 3 * index)..]);
}

/// <summary>Iterates the records of a single block.</summary>
internal sealed class ReftableBlockIterator
{
    private ReftableBlock? block;
    private int nextOffset;
    private readonly ReftableBuffer lastKey = new();

    /// <summary>Positions the iterator at the first record of <paramref name="block"/>; re-initialising is fine.</summary>
    public void Init(ReftableBlock block)
    {
        this.block = block;
        this.SeekStart();
    }

    public void Reset()
    {
        this.lastKey.Reset();
        this.nextOffset = 0;
        this.block = null;
    }

    public void SeekStart()
    {
        this.lastKey.Reset();
        this.nextOffset = this.block!.HeaderOffset + 4;
    }

    /// <summary>Reads the next record; false at the end of the block.</summary>
    public bool Next([NotNullWhen(true)] out ReftableRecord? record)
    {
        var block = this.block!;

        record = null;

        if (this.nextOffset >= block.RestartOffset)
        {
            return false;
        }

        var input = block.Data.Span[this.nextOffset..block.RestartOffset];
        int start = input.Length;
        int n = ReftableBasics.DecodeKey(this.lastKey, out byte extra, input);

        if (n < 0 || this.lastKey.Length == 0)
        {
            throw ReftableException.Format("invalid record key");
        }

        input = input[n..];
        record = ReftableRecord.Decode(block.BlockType, this.lastKey.Span, extra, input, block.IdType, out int consumed);
        input = input[consumed..];

        this.nextOffset += start - input.Length;
        return true;
    }

    /// <summary>
    /// Positions the iterator so that <see cref="Next"/> yields the first record whose key is at least
    /// <paramref name="want"/>. Not finding it isn't an error: the iterator is then exhausted.
    /// </summary>
    public void SeekKey(ReadOnlySpan<byte> want)
    {
        var block = this.block!;

        // Binary search over the restart points for the first one _greater_ than the wanted key. A record directly at a
        // restart point would otherwise make the linear search start at the preceding restart point.
        int i = this.FirstRestartGreaterThan(want);

        // i == 0: the wanted key is smaller than the block's first record, so the scan below ends at once.
        // i == restartCount: the key may be in the last section. Otherwise it is in the section before restart i.
        this.nextOffset = i > 0 ? block.GetRestartOffset(i - 1) : block.HeaderOffset + 4;

        // Step one entry past the wanted key and back up to the last entry below it. lastKey keeps the key of the entry
        // stepped past, which is safe because that entry's full key serves as its own prefix.
        while (true)
        {
            int previousOffset = this.nextOffset;

            if (!this.Next(out _))
            {
                this.nextOffset = previousOffset;
                return;
            }

            if (this.lastKey.Span.SequenceCompareTo(want) >= 0)
            {
                this.nextOffset = previousOffset;
                return;
            }
        }
    }

    private int FirstRestartGreaterThan(ReadOnlySpan<byte> needle)
    {
        var block = this.block!;
        int size = block.RestartCount;

        if (size == 0)
        {
            return 0;
        }

        // binsearch(): smallest index whose restart key is greater than the needle
        int lo = 0, hi = size;

        while (hi - lo > 1)
        {
            int mid = lo + (hi - lo) / 2;

            if (this.RestartKeyGreater(mid, needle))
            {
                hi = mid;
            }
            else
            {
                lo = mid;
            }
        }

        if (lo != 0)
        {
            return hi;
        }

        return this.RestartKeyGreater(0, needle) ? 0 : 1;
    }

    // Is the needle less than the key at restart point index?
    private bool RestartKeyGreater(int index, ReadOnlySpan<byte> needle)
    {
        var block = this.block!;
        int offset = block.GetRestartOffset(index);

        // A restart offset must point to a record before the restart table
        if (offset >= block.RestartOffset)
        {
            throw ReftableException.Format("restart point beyond the records");
        }

        var input = block.Data.Span[offset..block.RestartOffset];

        // Records at restart points aren't prefix compressed, so the key needn't be decoded fully
        int n = ReftableBasics.DecodeKeyLength(input, out ulong prefixLength, out ulong suffixLength, out _);

        if (n < 0 || prefixLength != 0)
        {
            throw ReftableException.Format("invalid restart point record");
        }

        input = input[n..];

        if (suffixLength > (ulong)input.Length)
        {
            throw ReftableException.Format("invalid restart point record");
        }

        return needle.SequenceCompareTo(input[..(int)suffixLength]) < 0;
    }
}

/// <summary>Writes one block at a time; reused across blocks.</summary>
internal sealed class ReftableBlockWriter
{
    private byte[] block = [];
    private int blockSize;
    private int headerOffset;
    private GitObjectIDType idType;
    private int next;
    private readonly List<int> restarts = [];
    private readonly ReftableBuffer scratch = new();

    /// <summary>How often keys are written in full.</summary>
    public ushort RestartInterval { get; set; } = 16;

    public ReftableBuffer LastKey { get; } = new();

    public int Entries { get; private set; }

    public int RestartCount => this.restarts.Count;

    /// <summary>
    /// Starts a block of <paramref name="type"/> records in <paramref name="block"/>, which the writer doesn't own.
    /// </summary>
    public void Init(ReftableBlockType type, byte[] block, int blockSize, int headerOffset, GitObjectIDType idType)
    {
        this.block = block;
        this.idType = idType;
        this.blockSize = blockSize;
        this.headerOffset = headerOffset;
        this.block[headerOffset] = (byte)type;
        this.next = headerOffset + 4;
        this.RestartInterval = 16;
        this.Entries = 0;
        this.restarts.Clear();
        this.LastKey.Reset();
    }

    public ReftableBlockType Type => (ReftableBlockType)this.block[this.headerOffset];

    /// <summary>
    /// Appends the record. Returns false when it doesn't fit; the block is unchanged then.
    /// </summary>
    public bool TryAdd(ReftableRecord record)
    {
        ReadOnlySpan<byte> last = this.Entries % this.RestartInterval == 0 ? [] : this.LastKey.Span;
        var output = this.block.AsSpan(this.next, this.blockSize - this.next);
        int start = output.Length;

        record.GetKey(this.scratch);

        if (this.scratch.Length == 0)
        {
            throw ReftableException.Api("record without a key");
        }

        int n = ReftableBasics.EncodeKey(output, last, this.scratch.Span, record.ValueType, out bool isRestart);

        if (n < 0)
        {
            return false;
        }

        output = output[n..];
        n = record.Encode(output, this.idType);

        if (n < 0)
        {
            return false;
        }

        output = output[n..];
        return this.RegisterRestart(start - output.Length, isRestart);
    }

    private bool RegisterRestart(int n, bool isRestart)
    {
        int restartCount = this.restarts.Count;

        if (restartCount >= ReftableBasics.MaxRestarts)
        {
            isRestart = false;
        }

        if (isRestart)
        {
            restartCount++;
        }

        if (2 + 3 * restartCount + n > this.blockSize - this.next)
        {
            return false;
        }

        if (isRestart)
        {
            this.restarts.Add(this.next);
        }

        this.next += n;
        this.LastKey.Set(this.scratch.Span);
        this.Entries++;
        return true;
    }

    /// <summary>
    /// Appends the restart points and, for log blocks, compresses the block. Returns the finished block,
    /// including the file header bytes of a first block.
    /// </summary>
    public ReadOnlyMemory<byte> Finish()
    {
        foreach (int restart in this.restarts)
        {
            ReftableBasics.WriteUInt24BigEndian(this.block.AsSpan(this.next), (uint)restart);
            this.next += 3;
        }

        BinaryPrimitives.WriteUInt16BigEndian(this.block.AsSpan(this.next), (ushort)this.restarts.Count);
        this.next += 2;
        ReftableBasics.WriteUInt24BigEndian(this.block.AsSpan(1 + this.headerOffset), (uint)this.next);

        if (this.Type != ReftableBlockType.Log)
        {
            return this.block.AsMemory(0, this.next);
        }

        // Log records are stored zlib-compressed, the restart points included
        int blockHeaderSkip = 4 + this.headerOffset;
        using var compressed = new MemoryStream();

        compressed.Write(this.block, 0, blockHeaderSkip);

        using (var zlib = new ZLibStream(compressed, new ZLibCompressionOptions { CompressionLevel = 9 }, leaveOpen: true))
        {
            zlib.Write(this.block, blockHeaderSkip, this.next - blockHeaderSkip);
        }

        return compressed.GetBuffer().AsMemory(0, (int)compressed.Length);
    }
}
