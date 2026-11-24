using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.IO.Hashing;

namespace SharpGit2.Managed.ReferenceDB.RefTable;

/// <summary>Where a block type's section and its index start.</summary>
internal readonly record struct ReftableSectionOffsets(bool IsPresent, long Offset, long IndexOffset);

/// <summary>
/// A handle to one reftable file.
/// </summary>
/// <remarks>
/// Reference counted: a new table holds one reference, every iterator takes another, and the block source (the
/// file's mapping) is released with the last one. Tables thus outlive a stack reload while iterators still read
/// them.
/// </remarks>
internal sealed class ReftableTable
{
    private readonly ReftableBlockSource source;
    private int refCount;

    /// <summary>
    /// Opens a table for reading. The table owns <paramref name="source"/> and releases it with its last reference;
    /// on error the source is released as well. <paramref name="name"/> is the file's name in a stack.
    /// </summary>
    public ReftableTable(ReftableBlockSource source, string name)
    {
        try
        {
            long fileSize = source.Size;

            // One extra byte for the type of the first block, and always as much as the larger v2 header
            int readSize = ReftableBasics.HeaderSize(2) + 1;

            if (readSize > fileSize)
            {
                throw ReftableException.Format($"reftable '{name}' is too small");
            }

            var header = source.Read(0, readSize).Span;

            if (!header.StartsWith(ReftableBasics.Magic))
            {
                throw ReftableException.Format($"'{name}' is not a reftable");
            }

            this.Version = header[4];

            if (this.Version is not (1 or 2))
            {
                throw ReftableException.Format($"unsupported reftable version {this.Version} in '{name}'");
            }

            int headerSize = ReftableBasics.HeaderSize(this.Version);
            int footerSize = ReftableBasics.FooterSize(this.Version);

            if (fileSize < headerSize + footerSize)
            {
                throw ReftableException.Format($"reftable '{name}' is too small");
            }

            this.source = source;
            this.Name = name;
            this.Size = fileSize - footerSize;
            this.refCount = 1;

            this.ParseFooter(source.Read(this.Size, footerSize).Span, header);
        }
        catch
        {
            source.Dispose();
            throw;
        }
    }

    /// <summary>Opens a table from bytes in memory.</summary>
    public ReftableTable(ReadOnlyMemory<byte> data, string name) : this(ReftableBlockSource.FromMemory(data), name)
    {
    }

    /// <summary>Maps a table file and opens it.</summary>
    /// <exception cref="ReftableException"><see cref="ReftableError.NotExist"/> when the file doesn't exist.</exception>
    public static ReftableTable Open(string path, string name) => new(ReftableBlockSource.FromFile(path), name);

    /// <summary>Takes a reference.</summary>
    public void IncRef()
    {
        if (Interlocked.Increment(ref this.refCount) <= 1)
        {
            throw ReftableException.Api($"reftable '{this.Name}' is already released");
        }
    }

    /// <summary>Drops a reference; the last one releases the block source.</summary>
    public void DecRef()
    {
        int remaining = Interlocked.Decrement(ref this.refCount);

        if (remaining == 0)
        {
            this.source.Dispose();
        }
        else if (remaining < 0)
        {
            throw ReftableException.Api($"reftable '{this.Name}' is already released");
        }
    }

    /// <summary>The table's name; the basename of its file in a stack.</summary>
    public string Name { get; }

    /// <summary>The size of the file without the footer.</summary>
    public long Size { get; }

    /// <summary>The hash of the object IDs in the table.</summary>
    public GitObjectIDType IdType { get; private set; }

    public int BlockSize { get; private set; }

    public ulong MinUpdateIndex { get; private set; }

    public ulong MaxUpdateIndex { get; private set; }

    /// <summary>The length of the object ID prefixes in the 'o' section.</summary>
    public int ObjectIdLength { get; private set; }

    public int Version { get; }

    public ReftableSectionOffsets RefOffsets { get; private set; }

    public ReftableSectionOffsets ObjOffsets { get; private set; }

    public ReftableSectionOffsets LogOffsets { get; private set; }

    private void ParseFooter(ReadOnlySpan<byte> footer, ReadOnlySpan<byte> header)
    {
        int headerSize = ReftableBasics.HeaderSize(this.Version);

        if (!footer.StartsWith(ReftableBasics.Magic) || !footer[..headerSize].SequenceEqual(header[..headerSize]))
        {
            throw ReftableException.Format($"reftable '{this.Name}' has a corrupt footer");
        }

        var f = footer[5..];

        this.BlockSize = (int)ReftableBasics.ReadUInt24BigEndian(f);
        f = f[3..];
        this.MinUpdateIndex = BinaryPrimitives.ReadUInt64BigEndian(f);
        f = f[8..];
        this.MaxUpdateIndex = BinaryPrimitives.ReadUInt64BigEndian(f);
        f = f[8..];

        if (this.Version == 1)
        {
            this.IdType = GitObjectIDType.SHA1;
        }
        else
        {
            this.IdType = BinaryPrimitives.ReadUInt32BigEndian(f) switch
            {
                ReftableBasics.FormatIdSha1 => GitObjectIDType.SHA1,
                ReftableBasics.FormatIdSha256 => GitObjectIDType.SHA256,
                _ => throw ReftableException.Format($"reftable '{this.Name}' has an unknown hash"),
            };

            f = f[4..];
        }

        long refIndexOffset = (long)BinaryPrimitives.ReadUInt64BigEndian(f);
        f = f[8..];
        ulong objOffsetAndLength = BinaryPrimitives.ReadUInt64BigEndian(f);
        f = f[8..];
        long objIndexOffset = (long)BinaryPrimitives.ReadUInt64BigEndian(f);
        f = f[8..];
        long logOffset = (long)BinaryPrimitives.ReadUInt64BigEndian(f);
        f = f[8..];
        long logIndexOffset = (long)BinaryPrimitives.ReadUInt64BigEndian(f);
        f = f[8..];

        this.ObjectIdLength = (int)(objOffsetAndLength & ((1 << 5) - 1));
        long objOffset = (long)(objOffsetAndLength >> 5);

        uint computedCrc = Crc32.HashToUInt32(footer[..(footer.Length - f.Length)]);

        if (computedCrc != BinaryPrimitives.ReadUInt32BigEndian(f))
        {
            throw ReftableException.Format($"reftable '{this.Name}' has a footer checksum mismatch");
        }

        var firstBlockType = (ReftableBlockType)header[headerSize];

        this.RefOffsets = new ReftableSectionOffsets(firstBlockType == ReftableBlockType.Ref, 0, refIndexOffset);
        this.LogOffsets = new ReftableSectionOffsets(firstBlockType == ReftableBlockType.Log || logOffset > 0, logOffset, logIndexOffset);
        this.ObjOffsets = new ReftableSectionOffsets(objOffset > 0, objOffset, objIndexOffset);

        if (this.ObjOffsets.IsPresent && this.ObjectIdLength == 0)
        {
            throw ReftableException.Format($"reftable '{this.Name}' has object records without a prefix length");
        }
    }

    internal ReftableSectionOffsets OffsetsFor(ReftableBlockType type) => type switch
    {
        ReftableBlockType.Ref => this.RefOffsets,
        ReftableBlockType.Log => this.LogOffsets,
        ReftableBlockType.Obj => this.ObjOffsets,
        _ => throw ReftableException.Api($"no section for block type '{(char)type}'"),
    };

    /// <summary>
    /// Reads the block at <paramref name="offset"/>. False when the offset is past the blocks or the block is of
    /// another type.
    /// </summary>
    internal bool TryReadBlock(long offset, ReftableBlockType wantType, [NotNullWhen(true)] out ReftableBlock? block)
    {
        if (offset >= this.Size)
        {
            block = null;
            return false;
        }

        int headerOffset = offset != 0 ? 0 : ReftableBasics.HeaderSize(this.Version);

        return ReftableBlock.TryRead(this.source, offset, headerOffset, this.BlockSize, this.IdType, wantType, out block);
    }

    /// <summary>An iterator over the records of <paramref name="type"/>.</summary>
    public ReftableIterator CreateIterator(ReftableBlockType type) =>
        this.OffsetsFor(type).IsPresent ? new ReftableTableIterator(this) : ReftableEmptyIterator.Instance;

    public ReftableIterator CreateRefIterator() => this.CreateIterator(ReftableBlockType.Ref);

    public ReftableIterator CreateLogIterator() => this.CreateIterator(ReftableBlockType.Log);

    /// <summary>
    /// An iterator over the refs pointing to <paramref name="id"/>, directly or peeled. Uses the object index when the
    /// table has one.
    /// </summary>
    public ReftableIterator RefsFor(in GitObjectID id)
    {
        if (!this.ObjOffsets.IsPresent)
        {
            return this.RefsForUnindexed(id);
        }

        var want = new ReftableObjRecord { HashPrefix = ((ReadOnlySpan<byte>)id.Id)[..this.ObjectIdLength].ToArray() };
        using var objects = this.CreateIterator(ReftableBlockType.Obj);

        objects.Seek(want);

        if (!objects.Next(out var got) || !((ReftableObjRecord)got).HashPrefix.AsSpan().SequenceEqual(want.HashPrefix))
        {
            return ReftableEmptyIterator.Instance;
        }

        var offsets = ((ReftableObjRecord)got).Offsets;

        // The writer leaves the offsets out when they don't fit a block; readers then have to scan
        return offsets.Length == 0 ? this.RefsForUnindexed(id) : new ReftableIndexedRefIterator(this, id, offsets);
    }

    private ReftableIterator RefsForUnindexed(in GitObjectID id)
    {
        var iterator = new ReftableTableIterator(this);

        try
        {
            iterator.SeekStart(ReftableBlockType.Ref);
        }
        catch
        {
            iterator.Dispose();
            throw;
        }

        return new ReftableFilteringRefIterator(iterator, id, this.IdType);
    }

    public override string ToString() => this.Name;
}

/// <summary>
/// Iterates the records of one section of a table, seeking through its index when it has one.
/// </summary>
internal sealed class ReftableTableIterator : ReftableIterator
{
    private readonly ReftableTable table;
    private readonly ReftableBlockIterator blockIterator = new();
    private readonly ReftableBuffer key = new();
    private ReftableBlockType type;
    private long blockOffset;
    private ReftableBlock? block;

    // Nothing to yield until the iterator is positioned
    private bool isFinished = true;
    private bool disposed;

    public ReftableTableIterator(ReftableTable table)
    {
        table.IncRef();
        this.table = table;
    }

    public override void Dispose()
    {
        if (this.disposed)
        {
            return;
        }

        this.disposed = true;
        this.block = null;
        this.blockIterator.Reset();
        this.isFinished = true;
        this.table.DecRef();
    }

    public override bool Next([NotNullWhen(true)] out ReftableRecord? record)
    {
        while (true)
        {
            if (this.isFinished)
            {
                record = null;
                return false;
            }

            // Return the current block's next record. Ref update indices are stored relative to the table's minimum.
            if (this.blockIterator.Next(out record))
            {
                if (record is ReftableRefRecord reference)
                {
                    reference.UpdateIndex += this.table.MinUpdateIndex;
                }

                return true;
            }

            // Otherwise continue with the next block of the section; none left drains the iterator
            if (!this.NextBlock())
            {
                this.isFinished = true;
            }
        }
    }

    private bool NextBlock()
    {
        long nextOffset = this.blockOffset + this.block!.FullBlockSize;

        if (!this.table.TryReadBlock(nextOffset, this.type, out var next))
        {
            this.isFinished = true;
            return false;
        }

        this.blockOffset = nextOffset;
        this.block = next;
        this.isFinished = false;
        this.blockIterator.Init(next);
        return true;
    }

    private void SeekTo(long offset, ReftableBlockType type)
    {
        if (!this.table.TryReadBlock(offset, type, out var block))
        {
            throw ReftableException.Format($"no {type} block at offset {offset} of reftable '{this.table.Name}'");
        }

        this.type = block.BlockType;
        this.blockOffset = offset;
        this.block = block;
        this.blockIterator.Init(block);
        this.isFinished = false;
    }

    /// <summary>Positions the iterator at the start of a section, or of its index.</summary>
    internal void SeekStart(ReftableBlockType type, bool index = false)
    {
        var offsets = this.table.OffsetsFor(type);
        long offset = offsets.Offset;

        if (index)
        {
            offset = offsets.IndexOffset;
            type = ReftableBlockType.Index;
        }

        this.SeekTo(offset, type);
    }

    public override void Seek(ReftableRecord want)
    {
        var offsets = this.table.OffsetsFor(want.Type);
        bool indexed = offsets.IndexOffset != 0;

        this.SeekStart(want.Type, indexed);

        if (indexed)
        {
            this.SeekIndexed(want);
        }
        else
        {
            this.SeekLinear(want);
        }
    }

    private void SeekLinear(ReftableRecord want)
    {
        var wantKey = new ReftableBuffer();
        want.GetKey(wantKey);

        // Scan blocks until one starts past the wanted key; the record must then be in the block before it. Only a
        // block's first key can be decoded, so this reads one block too far. Tables with more than three blocks have an
        // index, so at most three blocks are read.
        while (true)
        {
            long nextOffset = this.blockOffset + this.block!.FullBlockSize;

            if (!this.table.TryReadBlock(nextOffset, this.type, out var next))
            {
                break;
            }

            next.GetFirstKey(this.key);

            if (this.key.Span.SequenceCompareTo(wantKey.Span) > 0)
            {
                break;
            }

            this.blockOffset = nextOffset;
            this.block = next;
        }

        // A record missing from that block doesn't exist
        this.blockIterator.Init(this.block);
        this.blockIterator.SeekKey(wantKey.Span);
        this.isFinished = false;
    }

    private void SeekIndexed(ReftableRecord want)
    {
        var wantIndex = new ReftableIndexRecord { LastKey = [] };
        var wantKey = new ReftableBuffer();

        want.GetKey(wantKey);
        wantIndex.LastKey = wantKey.ToArray();

        // The index may have several levels, each of several blocks. Linear search the highest level, which is at the
        // end of the index section and points backwards, for the relevant block and record.
        this.SeekLinear(wantIndex);

        // Walk down the levels until reaching a non-index block
        while (true)
        {
            // A sought key bigger than the last indexed key ends the index iterator: the record doesn't exist
            if (!this.Next(out var indexResult))
            {
                this.isFinished = true;
                return;
            }

            this.SeekTo((long)((ReftableIndexRecord)indexResult).Offset, ReftableBlockType.Any);
            this.blockIterator.SeekKey(wantKey.Span);

            if (this.type == want.Type)
            {
                return;
            }

            if (this.type != ReftableBlockType.Index)
            {
                throw ReftableException.Format($"index of reftable '{this.table.Name}' points to a {this.type} block");
            }
        }
    }
}

/// <summary>
/// Yields the refs pointing to an object from the ref blocks listed by its object record.
/// </summary>
internal sealed class ReftableIndexedRefIterator : ReftableIterator
{
    private readonly ReftableTable table;
    private readonly GitObjectID id;
    private readonly ulong[] offsets;
    private readonly ReftableBlockIterator current = new();
    private int offsetIndex;
    private bool isFinished;
    private bool disposed;

    public ReftableIndexedRefIterator(ReftableTable table, GitObjectID id, ulong[] offsets)
    {
        // The blocks point into the table's mapping, so this takes a reference
        table.IncRef();
        this.table = table;
        this.id = id;
        this.offsets = offsets;

        try
        {
            this.NextBlock();
        }
        catch
        {
            this.Dispose();
            throw;
        }
    }

    public override void Dispose()
    {
        if (this.disposed)
        {
            return;
        }

        this.disposed = true;
        this.isFinished = true;
        this.current.Reset();
        this.table.DecRef();
    }

    private void NextBlock()
    {
        if (this.offsetIndex == this.offsets.Length)
        {
            this.isFinished = true;
            return;
        }

        long offset = (long)this.offsets[this.offsetIndex++];

        if (!this.table.TryReadBlock(offset, ReftableBlockType.Ref, out var block))
        {
            throw ReftableException.Format($"indexed block at offset {offset} of reftable '{this.table.Name}' does not exist");
        }

        this.current.Init(block);
    }

    public override void Seek(ReftableRecord want) => throw ReftableException.Api("an indexed ref iterator cannot seek");

    public override bool Next([NotNullWhen(true)] out ReftableRecord? record)
    {
        while (!this.isFinished)
        {
            if (!this.current.Next(out record))
            {
                this.NextBlock();
                continue;
            }

            var reference = (ReftableRefRecord)record;

            // The stored update index is made absolute, as the table iterator does
            if (ReftableFilteringRefIterator.PointsTo(reference, this.id, this.table.IdType))
            {
                reference.UpdateIndex += this.table.MinUpdateIndex;
                return true;
            }
        }

        record = null;
        return false;
    }
}
