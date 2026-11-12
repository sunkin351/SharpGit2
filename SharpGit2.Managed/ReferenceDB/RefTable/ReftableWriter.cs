using System.Buffers.Binary;
using System.IO.Hashing;

namespace SharpGit2.Managed.ReferenceDB.RefTable;

/// <summary>Options for writing tables and adding them to a stack.</summary>
internal sealed record ReftableWriteOptions
{
    /// <summary>Don't pad blocks out to the block size.</summary>
    public bool Unpadded { get; init; }

    /// <summary>The block size; must be less than 2^24. 0 means 4096.</summary>
    public int BlockSize { get; init; }

    /// <summary>Don't write the object ID to ref index.</summary>
    public bool SkipIndexObjects { get; init; }

    /// <summary>How often keys are written in full. 0 means 16.</summary>
    public ushort RestartInterval { get; init; }

    /// <summary>The mode for new files on Unix; null leaves it to the process (0666 minus the umask).</summary>
    public UnixFileMode? DefaultPermissions { get; init; }

    /// <summary>Copy log messages exactly. When unset, a message must be a single line and gets a '\n' appended.</summary>
    public bool ExactLogMessage { get; init; }

    /// <summary>Don't compact the stack automatically after an addition.</summary>
    public bool DisableAutoCompact { get; init; }

    /// <summary>The geometric factor auto-compaction keeps the table sizes at. 0 means 2.</summary>
    public byte AutoCompactionFactor { get; init; }

    /// <summary>
    /// How long to wait for the lock of "tables.list": 0 fails at once, negative waits forever. Individual tables
    /// are only ever locked while holding that lock, so this doesn't apply to them.
    /// </summary>
    public int LockTimeoutMilliseconds { get; init; }

    internal static ReftableWriteOptions Default { get; } = new();
}

/// <summary>Statistics for one block type of a table.</summary>
internal sealed class ReftableBlockStats
{
    /// <summary>Records written.</summary>
    public int Entries { get; internal set; }

    /// <summary>Key restarts.</summary>
    public int Restarts { get; internal set; }

    public int Blocks { get; internal set; }

    public int IndexBlocks { get; internal set; }

    /// <summary>The depth of the index.</summary>
    public int MaxIndexLevel { get; internal set; }

    /// <summary>The offset of the first block of this type.</summary>
    public long Offset { get; internal set; }

    /// <summary>The offset of the top level index block, or 0 without an index.</summary>
    public long IndexOffset { get; internal set; }
}

/// <summary>Statistics of a written table.</summary>
internal sealed class ReftableStats
{
    public int Blocks { get; internal set; }

    public ReftableBlockStats RefStats { get; } = new();

    /// <summary>The object ID to ref map.</summary>
    public ReftableBlockStats ObjStats { get; } = new();

    public ReftableBlockStats IndexStats { get; } = new();

    public ReftableBlockStats LogStats { get; } = new();

    /// <summary>The length of the shortened object IDs that disambiguates them.</summary>
    public int ObjectIdLength { get; internal set; }
}

/// <summary>
/// Writes a single table. Set the update index range first, then add all refs in name order, then all logs in key
/// order, then <see cref="Close"/>.
/// </summary>
internal sealed class ReftableWriter
{
    private readonly Stream output;
    private readonly Action flush;
    private readonly ReftableWriteOptions options;
    private readonly int blockSize;
    private readonly ushort restartInterval;
    private readonly byte[] block;
    private readonly ReftableBlockWriter blockWriterData = new();
    private readonly ReftableBuffer lastKey = new();
    private readonly ReftableBuffer scratch = new();

    // The writer of the current section; null between sections
    private ReftableBlockWriter? blockWriter;
    private int pendingPadding;

    // The offset of the next block to write
    private long next;
    private List<ReftableIndexRecord> index = [];

    // Object ID to the ref blocks referring to it, for the 'o' section
    private SortedDictionary<byte[], List<ulong>>? objectIndex;
    private bool closed;

    /// <summary>
    /// Creates a writer. <paramref name="flush"/> is called as the table closes; it defaults to flushing
    /// <paramref name="output"/>.
    /// </summary>
    public ReftableWriter(Stream output, GitObjectIDType idType, ReftableWriteOptions? options = null, Action? flush = null)
    {
        options ??= ReftableWriteOptions.Default;

        this.blockSize = options.BlockSize == 0 ? ReftableBasics.DefaultBlockSize : options.BlockSize;
        this.restartInterval = options.RestartInterval == 0 ? (ushort)16 : options.RestartInterval;

        if (this.blockSize is <= 0 or >= 1 << 24)
        {
            throw ReftableException.Api($"invalid block size {this.blockSize}");
        }

        this.output = output;
        this.flush = flush ?? output.Flush;
        this.options = options;
        this.IdType = idType;
        this.block = new byte[this.blockSize];
        this.ReinitBlockWriter(ReftableBlockType.Ref);
    }

    public GitObjectIDType IdType { get; }

    public ulong MinUpdateIndex { get; private set; }

    public ulong MaxUpdateIndex { get; private set; }

    /// <summary>The statistics of the table being written.</summary>
    public ReftableStats Stats { get; } = new();

    private int Version => ReftableBasics.FormatVersion(this.IdType);

    /// <summary>
    /// Sets the range of update indices of the records to add. Has to come first: a stack requires the minimum to be at
    /// least its next update index; a transaction typically uses min == max.
    /// </summary>
    public void SetLimits(ulong min, ulong max)
    {
        // 'next' moves after the first block and the last key after each record (it is reset between sections)
        if (this.next != 0 || this.lastKey.Length != 0)
        {
            throw ReftableException.Api("the limits must be set before adding records");
        }

        this.MinUpdateIndex = min;
        this.MaxUpdateIndex = max;
    }

    /// <summary>
    /// Adds a ref; names must come after the ones already added and the update index has to be within the limits.
    /// Refs cannot follow logs.
    /// </summary>
    public void AddRef(ReftableRefRecord reference)
    {
        if (reference.RefName is null || reference.UpdateIndex < this.MinUpdateIndex || reference.UpdateIndex > this.MaxUpdateIndex)
        {
            throw ReftableException.Api($"ref '{reference.RefName}' is outside of the writer's update index limits");
        }

        // Update indices are stored relative to the table's minimum
        var record = reference.Clone();
        record.UpdateIndex -= this.MinUpdateIndex;

        this.AddRecord(record);

        if (this.options.SkipIndexObjects)
        {
            return;
        }

        if (reference.Kind is ReftableRefValueType.Val1 or ReftableRefValueType.Val2)
        {
            this.IndexHash(reference.Value);
        }

        if (reference.Kind == ReftableRefValueType.Val2)
        {
            this.IndexHash(reference.TargetValue);
        }
    }

    /// <summary>Adds refs after sorting them by name.</summary>
    public void AddRefs(IEnumerable<ReftableRefRecord> references)
    {
        var sorted = references.ToList();
        sorted.Sort((a, b) => ReftableBasics.CompareUtf8(a.RefName, b.RefName));

        foreach (var reference in sorted)
        {
            this.AddRef(reference);
        }
    }

    /// <summary>
    /// Adds a log record; keys (ref name, then decreasing update index) must come after the ones already added.
    /// </summary>
    public void AddLog(ReftableLogRecord log)
    {
        if (log.IsDeletion)
        {
            this.AddLogVerbatim(log);
            return;
        }

        // Only the upper limit is checked: an entry can be replaced by adding one with the same, older update index
        if (log.UpdateIndex > this.MaxUpdateIndex)
        {
            throw ReftableException.Api($"log of '{log.RefName}' is beyond the writer's update index limit");
        }

        if (log.RefName is null)
        {
            throw ReftableException.Api("log record without a ref name");
        }

        if (!this.options.ExactLogMessage && log.Message is not null)
        {
            string cleaned = log.Message.TrimEnd('\n');

            if (cleaned.Contains('\n'))
            {
                throw ReftableException.Api("reflog messages must be a single line");
            }

            log = log.Clone();
            log.Message = cleaned + "\n";
        }

        this.AddLogVerbatim(log);
    }

    /// <summary>Adds log records after sorting them by key.</summary>
    public void AddLogs(IEnumerable<ReftableLogRecord> logs)
    {
        var sorted = logs.ToList();
        sorted.Sort((a, b) => a.CompareKeyTo(b));

        foreach (var log in sorted)
        {
            this.AddLog(log);
        }
    }

    private void AddLogVerbatim(ReftableLogRecord log)
    {
        if (this.blockWriter is not null && this.blockWriter.Type == ReftableBlockType.Ref)
        {
            this.FinishPublicSection();
        }

        // The log section directly follows the ref data; the last ref block's padding is never written
        this.next -= this.pendingPadding;
        this.pendingPadding = 0;
        this.AddRecord(log);
    }

    /// <summary>
    /// Finishes the table. Returns false when no records were added; the header and footer are written anyway, but such
    /// a table mustn't be added to a stack.
    /// </summary>
    public bool Close()
    {
        if (this.closed)
        {
            throw ReftableException.Api("the writer is closed");
        }

        // Finishing the section still adds index records
        this.FinishPublicSection();
        this.closed = true;

        bool emptyTable = this.next == 0;
        Span<byte> footer = stackalloc byte[72];

        this.pendingPadding = 0;

        if (emptyTable)
        {
            // Empty tables need a header anyway
            Span<byte> header = stackalloc byte[28];
            int n = this.WriteHeader(header);
            this.PaddedWrite(header[..n], 0);
        }

        int p = this.WriteHeader(footer);

        BinaryPrimitives.WriteUInt64BigEndian(footer[p..], (ulong)this.Stats.RefStats.IndexOffset);
        p += 8;
        BinaryPrimitives.WriteUInt64BigEndian(footer[p..], ((ulong)this.Stats.ObjStats.Offset << 5) | (uint)this.Stats.ObjectIdLength);
        p += 8;
        BinaryPrimitives.WriteUInt64BigEndian(footer[p..], (ulong)this.Stats.ObjStats.IndexOffset);
        p += 8;
        BinaryPrimitives.WriteUInt64BigEndian(footer[p..], (ulong)this.Stats.LogStats.Offset);
        p += 8;
        BinaryPrimitives.WriteUInt64BigEndian(footer[p..], (ulong)this.Stats.LogStats.IndexOffset);
        p += 8;
        BinaryPrimitives.WriteUInt32BigEndian(footer[p..], Crc32.HashToUInt32(footer[..p]));
        p += 4;

        // Flush before writing the footer
        this.output.Flush();
        this.flush();

        this.PaddedWrite(footer[..ReftableBasics.FooterSize(this.Version)], 0);

        // Push the footer out of the stream's buffer
        this.output.Flush();

        return !emptyTable;
    }

    // The padding for this data is queued and written with the next write
    private void PaddedWrite(ReadOnlySpan<byte> data, int padding)
    {
        if (this.pendingPadding > 0)
        {
            Span<byte> zeroes = stackalloc byte[256];
            zeroes.Clear();

            for (int remaining = this.pendingPadding; remaining > 0; remaining -= zeroes.Length)
            {
                this.output.Write(zeroes[..Math.Min(remaining, zeroes.Length)]);
            }

            this.pendingPadding = 0;
        }

        this.pendingPadding = padding;
        this.output.Write(data);
    }

    private int WriteHeader(Span<byte> destination)
    {
        ReftableBasics.Magic.CopyTo(destination);
        destination[4] = (byte)this.Version;
        ReftableBasics.WriteUInt24BigEndian(destination[5..], (uint)this.blockSize);
        BinaryPrimitives.WriteUInt64BigEndian(destination[8..], this.MinUpdateIndex);
        BinaryPrimitives.WriteUInt64BigEndian(destination[16..], this.MaxUpdateIndex);

        if (this.Version == 2)
        {
            BinaryPrimitives.WriteUInt32BigEndian(destination[24..], this.IdType switch
            {
                GitObjectIDType.SHA1 => ReftableBasics.FormatIdSha1,
                GitObjectIDType.SHA256 => ReftableBasics.FormatIdSha256,
                _ => throw ReftableException.Api($"unsupported hash {this.IdType}"),
            });
        }

        return ReftableBasics.HeaderSize(this.Version);
    }

    private void ReinitBlockWriter(ReftableBlockType type)
    {
        int blockStart = this.next == 0 ? ReftableBasics.HeaderSize(this.Version) : 0;

        this.lastKey.Reset();
        this.blockWriterData.Init(type, this.block, this.blockSize, blockStart, this.IdType);
        this.blockWriterData.RestartInterval = this.restartInterval;
        this.blockWriter = this.blockWriterData;
    }

    private void IndexHash(in GitObjectID id)
    {
        this.objectIndex ??= new SortedDictionary<byte[], List<ulong>>(ByteArrayComparer.Instance);

        byte[] hash = ((ReadOnlySpan<byte>)id.Id)[..this.IdType.HashSize].ToArray();
        ulong offset = (ulong)this.next;

        if (!this.objectIndex.TryGetValue(hash, out var offsets))
        {
            this.objectIndex.Add(hash, offsets = []);
        }

        if (offsets.Count > 0 && offsets[^1] == offset)
        {
            return;
        }

        offsets.Add(offset);
    }

    private void AddRecord(ReftableRecord record)
    {
        if (this.closed)
        {
            throw ReftableException.Api("the writer is closed");
        }

        record.GetKey(this.scratch);

        if (this.lastKey.Span.SequenceCompareTo(this.scratch.Span) >= 0)
        {
            throw ReftableException.Api("records must be added in increasing key order");
        }

        this.lastKey.Set(this.scratch.Span);

        if (this.blockWriter is null)
        {
            this.ReinitBlockWriter(record.Type);
        }

        if (this.blockWriter!.Type != record.Type)
        {
            throw ReftableException.Api($"cannot add a {record.Type} record to the {this.blockWriter.Type} section");
        }

        if (this.blockWriter.TryAdd(record))
        {
            return;
        }

        // The block is full: flush it and start the next one
        this.FlushBlock();
        this.ReinitBlockWriter(record.Type);

        // Still failing means the record doesn't fit into a block at all
        if (!this.blockWriter.TryAdd(record))
        {
            throw new ReftableException(ReftableError.EntryTooBig, $"record of type {record.Type} does not fit into a block");
        }
    }

    private void FinishSection()
    {
        var type = this.blockWriter!.Type;
        long indexStart = 0;
        int maxLevel = 0;
        int threshold = this.options.Unpadded ? 1 : 3;
        int beforeBlocks = this.Stats.IndexStats.Blocks;

        this.FlushBlock();

        // A section with many blocks may get an index spanning several blocks, which would need a linear scan. Instead
        // write a multi-level index: level N+1 records point to the index blocks of level N. The lowest level comes
        // first, so the highest level is at the end of the index section, where readers start.
        while (this.index.Count > threshold)
        {
            maxLevel++;
            indexStart = this.next;
            this.ReinitBlockWriter(ReftableBlockType.Index);

            var records = this.index;
            this.index = [];

            foreach (var record in records)
            {
                this.AddRecord(record);
            }

            this.FlushBlock();
        }

        // Fewer index records than the threshold remain; drop them so they don't leak into the next section
        this.index.Clear();

        var stats = this.StatsFor(type);
        stats.IndexBlocks = this.Stats.IndexStats.Blocks - beforeBlocks;
        stats.IndexOffset = indexStart;
        stats.MaxIndexLevel = maxLevel;

        // A new section may start with any key
        this.lastKey.Reset();
    }

    private void DumpObjectIndex()
    {
        // Object ID prefixes long enough to tell all indexed IDs apart, and at least 2 bytes
        int max = 1;
        byte[]? last = null;

        if (this.objectIndex is not null)
        {
            foreach (byte[] hash in this.objectIndex.Keys)
            {
                if (last is not null)
                {
                    max = Math.Max(max, hash.AsSpan().CommonPrefixLength(last));
                }

                last = hash;
            }
        }

        this.Stats.ObjectIdLength = max + 1;
        this.ReinitBlockWriter(ReftableBlockType.Obj);

        if (this.objectIndex is not null)
        {
            foreach (var (hash, offsets) in this.objectIndex)
            {
                var record = new ReftableObjRecord
                {
                    HashPrefix = hash[..this.Stats.ObjectIdLength],
                    Offsets = [.. offsets],
                };

                if (this.blockWriter!.TryAdd(record))
                {
                    continue;
                }

                this.FlushBlock();
                this.ReinitBlockWriter(ReftableBlockType.Obj);

                if (this.blockWriter!.TryAdd(record))
                {
                    continue;
                }

                // Too many offsets for a block: leave them out, which tells readers to scan
                record.Offsets = [];

                if (!this.blockWriter.TryAdd(record))
                {
                    throw new ReftableException(ReftableError.EntryTooBig, "object record does not fit into a block");
                }
            }
        }

        this.FinishSection();
    }

    // Finishes a ref or log section
    private void FinishPublicSection()
    {
        if (this.blockWriter is null)
        {
            return;
        }

        var type = this.blockWriter.Type;

        this.FinishSection();

        if (type == ReftableBlockType.Ref && !this.options.SkipIndexObjects && this.Stats.RefStats.IndexBlocks > 0)
        {
            this.DumpObjectIndex();
        }

        this.objectIndex = null;
        this.blockWriter = null;
    }

    private void FlushBlock()
    {
        if (this.blockWriter is null || this.blockWriter.Entries == 0)
        {
            return;
        }

        var type = this.blockWriter.Type;

        // The first block carries the file header. Written before finishing, as log blocks get compressed into a
        // separate buffer that copies the header region.
        if (this.next == 0)
        {
            this.WriteHeader(this.block);
        }

        // Emits the restart points and compresses log blocks, still in memory
        var raw = this.blockWriter.Finish();

        // All blocks but log blocks are padded to the block size by default
        int padding = !this.options.Unpadded && type != ReftableBlockType.Log ? this.blockSize - raw.Length : 0;

        var stats = this.StatsFor(type);

        if (stats.Blocks == 0 && this.next > 0)
        {
            stats.Offset = this.next;
        }

        stats.Entries += this.blockWriter.Entries;
        stats.Restarts += this.blockWriter.RestartCount;
        stats.Blocks++;
        this.Stats.Blocks++;

        this.PaddedWrite(raw.Span, padding);

        // Every block gets an index record with its last key; past a threshold, FinishSection writes them as an index,
        // which for index blocks themselves makes a multi-level index
        this.index.Add(new ReftableIndexRecord { LastKey = this.blockWriter.LastKey.ToArray(), Offset = (ulong)this.next });

        this.next += padding + raw.Length;
        this.blockWriter = null;
    }

    private ReftableBlockStats StatsFor(ReftableBlockType type) => type switch
    {
        ReftableBlockType.Ref => this.Stats.RefStats,
        ReftableBlockType.Obj => this.Stats.ObjStats,
        ReftableBlockType.Index => this.Stats.IndexStats,
        ReftableBlockType.Log => this.Stats.LogStats,
        _ => throw ReftableException.Api($"no statistics for block type {type}"),
    };

    private sealed class ByteArrayComparer : IComparer<byte[]>
    {
        public static ByteArrayComparer Instance { get; } = new();

        public int Compare(byte[]? x, byte[]? y) => x.AsSpan().SequenceCompareTo(y);
    }
}
