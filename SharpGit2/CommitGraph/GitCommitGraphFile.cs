using System.Buffers.Binary;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO.MemoryMappedFiles;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;

using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.ObjectDB.Backends.Pack;

namespace SharpGit2.Managed.CommitGraph;

/// <summary>
/// A commit-graph file.
/// </summary>
/// <remarks>
/// The file holds metadata about commits, most importantly the generation number of each one. Graph operations can
/// use it instead of a full traversal.
/// <br/><br/>
/// The format was added in git 2.19.
/// </remarks>
[SuppressMessage("ReSharper", "CommentTypo")]
internal sealed class GitCommitGraphFile : IDisposable
{
    /// <summary>
    /// Commit Graph signature, "CGPH"
    /// </summary>
    internal const uint CGSignature = 0x43475048;
    internal const int Version = 1;

    /// <summary>
    /// "OIDF"
    /// </summary>
    internal const uint OidFanoutId = 0x4f494446;
    /// <summary>
    /// "OIDL"
    /// </summary>
    internal const uint OidLookupId = 0x4f49444c;
    /// <summary>
    /// "CDAT"
    /// </summary>
    internal const uint CommitDataId = 0x43444154;
    /// <summary>
    /// "EDGE"
    /// </summary>
    internal const uint ExtraEdgeListId = 0x45444745;
    /// <summary>
    /// "BIDX"
    /// </summary>
    internal const uint BloomFilterIndexId = 0x42494458;
    /// <summary>
    /// "BDAT"
    /// </summary>
    internal const uint BloomFilterDataId = 0x42444154;
    /// <summary>
    /// "GDA2"
    /// </summary>
    internal const uint GenerationDataId = 0x47444132;
    /// <summary>
    /// "GDO2"
    /// </summary>
    internal const uint GenerationDataOverflowId = 0x47444F32;
    /// <summary>
    /// "BASE"
    /// </summary>
    internal const uint BaseGraphsListId = 0x42415345;

    private MemoryMappedViewAccessor? graphMap;
    private long mapLength;

    private readonly GitObjectIDType oidType;
    private readonly uint oidSize;

    private uint commitCount;
    private long oidFanoutOffset;
    private long oidLookupOffset;
    private long commitDataOffset;
    private long extraEdgeListOffset;
    private nuint extraEdgeListCount;

    private SHA256Hash Checksum;

    /// <summary>
    /// The next layer down in a commit-graph chain, owned by this layer.
    /// </summary>
    private GitCommitGraphFile? baseGraph;

    /// <summary>
    /// The number of commits in all the base layers. This layer's commits have the global positions from here on, which
    /// parent positions refer to.
    /// </summary>
    private uint commitsInBase;

    private readonly bool chainLayer;
    private int baseGraphFiles;
    private long baseGraphsOffset;
    private uint baseGraphsLength;

    /// <summary>
    /// The owner holds one reference; walks take another while they read (see <see cref="TryAddRef"/>), so a refresh
    /// can't unmap a file a walk is still reading.
    /// </summary>
    private int refCount = 1;
    private bool closed;
    private bool disposed;

    internal GitCommitGraphFile(GitObjectIDType type)
    {
        this.oidType = type;
        this.oidSize = (uint)type.HashSize;
    }

    internal unsafe GitCommitGraphFile(string fileName, GitObjectIDType type, bool chainLayer = false) : this(type)
    {
        this.chainLayer = chainLayer;

        using var handle = File.OpenHandle(fileName, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.None);

        long length = RandomAccess.GetLength(handle);

        // Checked before mapping: an empty file can't be mapped
        if (length < sizeof(CommitGraphHeader) + type.HashSize)
        {
            ThrowCommitGraphException("Commit Graph is too short!");
        }

        using var mmf = MemoryMappedFile.CreateFromFile(handle, null, length, MemoryMappedFileAccess.Read, default, false);

        var map = this.graphMap = mmf.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);

        // The view's capacity can be rounded up to the page size (Windows): the file's length is what counts
        this.mapLength = length;

        try
        {
            byte* pointer = null;
            map.SafeMemoryMappedViewHandle.AcquirePointer(ref pointer);

            try
            {
                this.ParseFile(pointer + map.PointerOffset, length);
            }
            finally
            {
                map.SafeMemoryMappedViewHandle.ReleasePointer();
            }
        }
        catch
        {
            this.graphMap?.Dispose();
            this.graphMap = null;
            this.closed = true;
            throw;
        }
    }

    internal static GitCommitGraphFile Open(string fileName, GitObjectIDType type)
    {
        return new GitCommitGraphFile(fileName, type);
    }

    /// <summary>
    /// The base layer of a commit-graph chain, or <see langword="null"/> for a single file or the bottom layer.
    /// </summary>
    internal GitCommitGraphFile? BaseGraph => this.baseGraph;

    /// <summary>
    /// The number of commits in this layer, without its base layers.
    /// </summary>
    internal uint CommitCount => this.commitCount;

    /// <summary>
    /// The file's trailing checksum, which names a chain layer (<c>graph-&lt;checksum&gt;.graph</c>).
    /// </summary>
    internal GitObjectID TrailerId => new(this.oidType, ((ReadOnlySpan<byte>)this.Checksum)[..(int)this.oidSize]);

    /// <summary>
    /// Releases the owner's reference: the file (and its base layers) closes once no walk is reading it any more.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this.disposed, true))
            return;

        this.Release();
    }

    /// <summary>
    /// Takes a reference for a reader; fails once the file has closed.
    /// </summary>
    internal bool TryAddRef()
    {
        int count = Volatile.Read(ref this.refCount);

        while (count > 0)
        {
            int previous = Interlocked.CompareExchange(ref this.refCount, count + 1, count);

            if (previous == count)
                return true;

            count = previous;
        }

        return false;
    }

    internal void Release()
    {
        if (Interlocked.Decrement(ref this.refCount) != 0)
            return;

        this.closed = true;
        this.graphMap?.Dispose();
        this.graphMap = null;

        this.baseGraph?.Release();
        this.baseGraph = null;
    }

    /// <summary>
    /// Makes <paramref name="chain"/> (the layers <c>0..n-1</c> of <paramref name="chainIds"/>) the base of this layer
    /// <paramref name="n"/>, after checking that this layer's BASE chunk and the base layers' checksums match the chain
    /// file. On success this layer owns <paramref name="chain"/>.
    /// </summary>
    internal unsafe bool TryAttachBase(GitCommitGraphFile? chain, ReadOnlySpan<GitObjectID> chainIds, int n)
    {
        ObjectDisposedException.ThrowIf(this.closed, this);
        Debug.Assert(this.chainLayer && this.baseGraph == null);

        // Not in git, which dies on the first parent position of a layer listed below its bases (a reordered chain)
        if (this.baseGraphFiles != n)
        {
            return false;
        }

        if (n > 0 && this.baseGraphsOffset == 0)
        {
            return false; // no BASE chunk
        }

        if (this.baseGraphsLength / this.oidSize < (uint)n)
        {
            return false; // BASE chunk too small
        }

        var handle = this.graphMap!.SafeMemoryMappedViewHandle;

        byte* pointer = null;
        handle.AcquirePointer(ref pointer);

        try
        {
            byte* baseGraphs = pointer + this.graphMap.PointerOffset + this.baseGraphsOffset;
            var current = chain;

            while (n > 0)
            {
                n--;

                if (current == null
                    || !GitObjectID.Equals(in chainIds[n], current.TrailerId)
                    || !chainIds[n].GetReadOnlyHashSpan().SequenceEqual(new ReadOnlySpan<byte>(baseGraphs + (nuint)n * this.oidSize, (int)this.oidSize)))
                {
                    return false; // the chain does not match
                }

                current = current.baseGraph;
            }
        }
        finally
        {
            handle.ReleasePointer();
        }

        if (chain != null)
        {
            ulong inBase = (ulong)chain.commitCount + chain.commitsInBase;

            // Positions are 31 bits: the high bit of a parent position marks the extra edge list
            if (inBase + this.commitCount > int.MaxValue)
            {
                return false;
            }

            this.commitsInBase = (uint)inBase;
        }

        this.baseGraph = chain;
        return true;
    }

    internal void Validate()
    {
        ObjectDisposedException.ThrowIf(this.closed, this);

        if (this.graphMap == null)
            return;
        
        int checksumSize = this.oidType.HashSize;

        if (this.mapLength < checksumSize)
        {
            ThrowCommitGraphException("Map length too small!");
        }

        SHA256Hash actualChecksum = default; // Use the largest buffer
        using var stream = new UnmanagedMemoryStream(this.graphMap.SafeMemoryMappedViewHandle, this.graphMap.PointerOffset, this.mapLength - checksumSize);

        int hashSize;
        switch (this.oidType)
        {
            case GitObjectIDType.SHA1:
                hashSize = SHA1.HashData(stream, actualChecksum);
                break;

            case GitObjectIDType.SHA256:
                hashSize = SHA256.HashData(stream, actualChecksum);
                break;

            default:
                throw new UnreachableException();
        }

        Debug.Assert(hashSize == checksumSize);

        var actual = ((ReadOnlySpan<byte>)actualChecksum)[..checksumSize];
        var expected = ((ReadOnlySpan<byte>)this.Checksum)[..checksumSize];

        if (!expected.SequenceEqual(actual))
        {
            ThrowCommitGraphException("Index signature mismatch!");
        }
    }

    /// <summary>
    /// Finds the entry for an object over every layer of a chain, tip first.
    /// </summary>
    internal GitOdbPrefixResult TryFindPrefixEntry(in GitObjectID prefixId, ushort prefixLength, out GitCommitGraph.Entry? entry)
    {
        ObjectDisposedException.ThrowIf(this.closed, this);

        int hexSize = this.oidType.HexSize;

        ArgumentOutOfRangeException.ThrowIfGreaterThan(prefixLength, hexSize);

        entry = null;

        for (var layer = this; layer != null; layer = layer.baseGraph)
        {
            var result = layer.TryFindPrefixEntryInLayer(in prefixId, prefixLength, out var found);

            if (result == GitOdbPrefixResult.Ambiguous)
            {
                entry = null;
                return result;
            }

            if (result != GitOdbPrefixResult.Found)
            {
                continue;
            }

            // A full ID is in one layer only; a prefix may match commits of several
            if (prefixLength == hexSize)
            {
                entry = found;
                return result;
            }

            if (entry != null && !GitObjectID.Equals(in entry.CommitOid, in found!.CommitOid))
            {
                entry = null;
                return GitOdbPrefixResult.Ambiguous;
            }

            entry = found;
        }

        return entry != null ? GitOdbPrefixResult.Found : GitOdbPrefixResult.NotFound;
    }

    private unsafe GitOdbPrefixResult TryFindPrefixEntryInLayer(in GitObjectID prefixId, ushort prefixLength, out GitCommitGraph.Entry? entry)
    {
        int oidSize = this.oidType.HashSize;
        int hexSize = this.oidType.HexSize;

        if (this.graphMap == null)
        {
            throw new InvalidOperationException("Uninitialized object!");
        }

        var handle = this.graphMap.SafeMemoryMappedViewHandle;

        byte* pointer = null;
        handle.AcquirePointer(ref pointer);

        try
        {
            pointer += this.graphMap.PointerOffset;

            uint* oidFanout = (uint*)(pointer + this.oidFanoutOffset);

            uint hi = Utilities.ReadUInt32BigEndianFromPointer(oidFanout + prefixId.Id[0]);
            uint lo = prefixId.Id[0] == 0 ? 0 : Utilities.ReadUInt32BigEndianFromPointer(oidFanout + (prefixId.Id[0] - 1));

            (bool found, uint index) = GitPack.LookupIdInternal(pointer + this.oidLookupOffset, oidSize, lo, hi, prefixId.GetReadOnlyHashSpan());

            byte* current = pointer + this.oidLookupOffset + index * oidSize;
            if (!found && prefixLength != hexSize && index < this.commitCount)
            {
                found = GitObjectID.RawEqualsCompare(in prefixId, new ReadOnlySpan<byte>(current, oidSize), prefixLength);
            }

            if (found)
            {
                if (prefixLength != hexSize && index + 1 < this.commitCount)
                {
                    byte* next = current + oidSize;

                    if (GitObjectID.RawEqualsCompare(in prefixId, new ReadOnlySpan<byte>(next, oidSize), prefixLength))
                    {
                        entry = null;
                        return GitOdbPrefixResult.Ambiguous;
                    }
                }

                entry = this.GetByIndex(pointer, index);
                Debug.Assert(GitObjectID.RawEqualsCompare(in prefixId, entry.CommitOid.Id, prefixLength));

                return GitOdbPrefixResult.Found;
            }
            else
            {
                entry = null;
                return GitOdbPrefixResult.NotFound;
            }
        }
        finally
        {
            handle.ReleasePointer();
        }
    }

    /// <summary>
    /// Gets a parent of an entry. Called on the tip of a chain, a parent can be in any layer: parent positions are global.
    /// </summary>
    /// <exception cref="GitObjectDatabaseException">The parent position is out of range.</exception>
    internal unsafe GitCommitGraph.Entry EntryParent(GitCommitGraph.Entry entry, uint n)
    {
        ObjectDisposedException.ThrowIf(this.closed, this);

        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(n, (uint)entry.ParentCount);

        uint position;

        if (n == 0 || (n == 1 && entry.ParentCount == 2))
        {
            position = (uint)entry.ParentIndices[(int)n];
        }
        else
        {
            // The extra edge list is the one of the layer holding the entry
            var layer = entry.Layer;
            var handle = layer.graphMap!.SafeMemoryMappedViewHandle;

            byte* pointer = null;
            handle.AcquirePointer(ref pointer);

            try
            {
                pointer += layer.graphMap.PointerOffset;

                position = Utilities.ReadUInt32BigEndianFromPointer(
                    (uint*)(pointer + layer.extraEdgeListOffset) + entry.ExtraParentsIndex + n - 1) & 0x7fffffff;
            }
            finally
            {
                handle.ReleasePointer();
            }
        }

        return this.GetByPosition(position);
    }

    /// <summary>
    /// Finds the entry at a global position of the chain whose tip this is.
    /// </summary>
    private unsafe GitCommitGraph.Entry GetByPosition(uint position)
    {
        if ((ulong)position >= (ulong)this.commitsInBase + this.commitCount)
        {
            ThrowCommitGraphException($"Invalid parent position {position}!");
        }

        var layer = this;
        while (position < layer.commitsInBase)
        {
            layer = layer.baseGraph!;
        }

        var handle = layer.graphMap!.SafeMemoryMappedViewHandle;

        byte* pointer = null;
        handle.AcquirePointer(ref pointer);

        try
        {
            return layer.GetByIndex(pointer + layer.graphMap.PointerOffset, position - layer.commitsInBase);
        }
        finally
        {
            handle.ReleasePointer();
        }
    }

    private unsafe GitCommitGraph.Entry GetByIndex(byte* pointer, uint index)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, this.commitCount);

        byte* commitDataPointer = pointer + this.commitDataOffset;
        uint oidSize = this.oidSize;

        commitDataPointer += (nuint)index * (oidSize + 4 * sizeof(uint));

        var entry = new GitCommitGraph.Entry { Layer = this };

        entry.TreeOid = new GitObjectID(this.oidType, new ReadOnlySpan<byte>(commitDataPointer, (int)oidSize));
        entry.ParentIndices[0] = (int)Utilities.ReadUInt32BigEndianFromPointer(commitDataPointer + oidSize);
        entry.ParentIndices[1] = (int)Utilities.ReadUInt32BigEndianFromPointer(commitDataPointer + oidSize + sizeof(int));

        ulong nextData = Utilities.ReadUInt64BigEndianFromPointer(commitDataPointer + oidSize + sizeof(int) * 2);

        entry.Generation = (int)(nextData >> 34);
        entry.CommitTime = (long)(nextData & 0x03ffffffff);

        entry.ParentCount = (entry.ParentIndices[0] != GitCommitGraph.MissingParentValue ? 1 : 0)
                            + (entry.ParentIndices[1] != GitCommitGraph.MissingParentValue ? 1 : 0);

        if (entry.ParentIndices[1] < 0)
        {
            uint extraEdgeListPosition = (uint)entry.ParentIndices[1] & 0x7fffffff;

            if (extraEdgeListPosition >= this.extraEdgeListCount)
            {
                throw new InvalidDataException("Edge list position exceeded number of edges!");
            }

            entry.ExtraParentsIndex = extraEdgeListPosition;

            int* extraEdgeListPointer = (int*)(pointer + this.extraEdgeListOffset);
            while (extraEdgeListPosition < this.extraEdgeListCount)
            {
                int value = Utilities.ReadInt32BigEndianFromPointer(extraEdgeListPointer + extraEdgeListPosition);
                if (value < 0)
                    break;

                entry.ParentCount += 1;
                extraEdgeListPosition += 1;
            }
        }

        entry.CommitOid = new GitObjectID(this.oidType, new ReadOnlySpan<byte>(pointer + this.oidLookupOffset + (nuint)index * oidSize, (int)oidSize));

        return entry;
    }

    /// <summary>
    /// Warning, do not use outside of initialization logic of the class. This is exposed for unit testing and fuzzing purposes.
    /// </summary>
    /// <param name="data"></param>
    /// <param name="size"></param>
    /// <exception cref="GitObjectDatabaseException"></exception>
    internal unsafe void ParseFile(byte* data, long size)
    {
        Debug.Assert(size > 0);
        Debug.Assert(data != null);

        int checksumSize = this.oidType.HashSize;

        if (size < sizeof(CommitGraphHeader) + checksumSize)
        {
            ThrowCommitGraphException("Commit Graph is too short!");
        }

        var header = (CommitGraphHeader*)data;

        uint signature = BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness(header->Signature) : header->Signature;

        if (signature != CGSignature || header->Version != Version)
        {
            ThrowCommitGraphException("Unsupported Commit Graph version!");
        }

        // The hash version must match the repository's: 1 = SHA-1, 2 = SHA-256
        byte expectedHashVersion = this.oidType.HashVersion;
        if (header->ObjectIdVersion != expectedHashVersion)
        {
            ThrowCommitGraphException($"Hash version {header->ObjectIdVersion} does not match version {expectedHashVersion}!");
        }

        // Base graphs only exist in a commit-graph chain, whose parent positions span the base layers, so a file on its own
        // with base graphs is rejected. In a chain, the BASE chunk is checked against the chain file instead (TryAttachBase).
        this.baseGraphFiles = header->BaseGraphFiles;

        if (header->BaseGraphFiles != 0 && !this.chainLayer)
        {
            ThrowCommitGraphException("Base graphs are only supported in a commit-graph chain!");
        }

        int chunkCount = header->Chunks;
        if (chunkCount == 0)
        {
            ThrowCommitGraphException("No chunks in Commit Graph!");
        }

        long lastChunkOffset = sizeof(CommitGraphHeader) + (1 + chunkCount) * 12;
        long trailerOffset = size - checksumSize;

        if (trailerOffset < lastChunkOffset)
        {
            ThrowCommitGraphException("Commit Graph is too short!");
        }

        new ReadOnlySpan<byte>(data + trailerOffset, checksumSize).CopyTo(this.Checksum);

        byte* chunkHeader = data + sizeof(CommitGraphHeader);

        InlineArray6<CommitGraphChunk> chunks = default;
        const int oidFanoutIndex = 0;
        const int oidLookupIndex = 1;
        const int commitDataIndex = 2;
        const int extraEdgeListIndex = 3;
        const int unsupportedIndex = 4;
        const int baseGraphsIndex = 5;

        int lastChunkIndex = -1;

        // Each chunk table entry is a 4-byte ID followed by an 8-byte offset
        for (int i = 0; i < chunkCount; ++i, chunkHeader += 12)
        {
            long chunkOffset = checked((long)Utilities.ReadUInt64BigEndianFromPointer(chunkHeader + 4));

            if (chunkOffset < lastChunkOffset)
            {
                ThrowCommitGraphException("Chunks are non-monotonic!");
            }

            // Like git, an empty chunk may end at the trailer (a graph without commits)
            if (chunkOffset > trailerOffset)
            {
                ThrowCommitGraphException("Chunks extend beyond the checksum trailer!");
            }

            if (lastChunkIndex >= 0)
            {
                chunks[lastChunkIndex].Length = checked((uint)(chunkOffset - chunks[lastChunkIndex].Offset));
            }

            lastChunkOffset = chunkOffset;

            int chunkIndex = Utilities.ReadUInt32BigEndianFromPointer(chunkHeader) switch
            {
                OidFanoutId => oidFanoutIndex,
                OidLookupId => oidLookupIndex,
                CommitDataId => commitDataIndex,
                ExtraEdgeListId => extraEdgeListIndex,
                BaseGraphsListId => baseGraphsIndex,
                // Chunks that aren't used, including unknown ones and Bloom filters, are ignored, as git ignores them
                _ => unsupportedIndex
            };

            chunks[chunkIndex].Offset = chunkOffset;
            lastChunkIndex = chunkIndex;
        }

        chunks[lastChunkIndex].Length = checked((uint)(trailerOffset - chunks[lastChunkIndex].Offset));

        this.ParseOidFanout(data, ref chunks[oidFanoutIndex]);
        this.ParseOidLookup(data, ref chunks[oidLookupIndex]);
        this.ParseCommitData(data, ref chunks[commitDataIndex]);
        this.ParseExtraEdgeList(data, ref chunks[extraEdgeListIndex]);

        if (chunks[baseGraphsIndex].Offset != 0)
        {
            if (!this.chainLayer)
            {
                ThrowCommitGraphException("Base graphs are only supported in a commit-graph chain!");
            }

            this.baseGraphsOffset = chunks[baseGraphsIndex].Offset;
            this.baseGraphsLength = chunks[baseGraphsIndex].Length;
        }
    }

    private unsafe void ParseOidFanout(byte* data, ref CommitGraphChunk chunkOidFanout)
    {
        ValidateChunk(ref chunkOidFanout, 256 * sizeof(uint), "OID Fanout");

        this.oidFanoutOffset = chunkOidFanout.Offset;
        uint* oidFanout = (uint*)(data + chunkOidFanout.Offset);

        uint count = 0;

        for (int i = 0; i < 256; ++i)
        {
            uint value = oidFanout[i];

            if (BitConverter.IsLittleEndian)
                value = BinaryPrimitives.ReverseEndianness(value);

            if (value < count)
                ThrowCommitGraphException("Index is non-monotonic!");

            count = value;
        }

        this.commitCount = count;
    }

    private unsafe void ParseOidLookup(byte* data, ref CommitGraphChunk chunkOidLookup)
    {
        int oidSize = this.oidType.HashSize;

        ValidateChunk(ref chunkOidLookup, this.commitCount * (uint)oidSize, "OID Lookup");

        this.oidLookupOffset = chunkOidLookup.Offset;
        byte* oidLookup = data + chunkOidLookup.Offset;

        for (int i = 1; i < this.commitCount; ++i)
        {
            int cmp = new ReadOnlySpan<byte>(oidLookup + (i - 1) * oidSize, oidSize)
                .SequenceCompareTo(new ReadOnlySpan<byte>(oidLookup + i * oidSize, oidSize));

            if (cmp >= 0)
            {
                ThrowCommitGraphException("OID Lookup index is non-monotonic!");
            }
        }
    }

    private unsafe void ParseCommitData(byte* data, ref CommitGraphChunk chunkCommitData)
    {
        int oidSize = this.oidType.HashSize;
        ValidateChunk(ref chunkCommitData, this.commitCount * (uint)(oidSize + 16), "Commit Data");

        this.commitDataOffset = chunkCommitData.Offset;
    }

    private unsafe void ParseExtraEdgeList(byte* data, ref CommitGraphChunk chunkCommitData)
    {
        if (chunkCommitData.Length == 0 || chunkCommitData.Offset == 0)
        {
            return;
        }

        if (chunkCommitData.Length % 4 != 0)
        {
            ThrowCommitGraphException("Malformed Extra Edge List chunk!");
        }

        this.extraEdgeListOffset = chunkCommitData.Offset;
        this.extraEdgeListCount = chunkCommitData.Length / 4;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ValidateChunk(ref CommitGraphChunk chunk, uint expectedLength, string chunkName)
    {
        if (chunk.Offset == 0)
        {
            ThrowCommitGraphException($"Missing {chunkName} chunk!");
        }

        if (chunk.Length != expectedLength)
        {
            ThrowCommitGraphException($"{chunkName} chunk has wrong length! ({chunk.Length})");
        }
    }

    private static void ThrowCommitGraphException(string message)
    {
        throw new GitObjectDatabaseException($"Invalid commit graph file: {message}");
    }

    public bool NeedsRefresh(string fileName)
    {
        ObjectDisposedException.ThrowIf(this.closed, this);

        try
        {
            using var handle = File.OpenHandle(fileName, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.None);

            long length = RandomAccess.GetLength(handle);

            if (this.graphMap == null || length != this.mapLength)
                return true;

            SHA256Hash checksum = default;
            var checksumBuffer = ((Span<byte>)checksum)[..this.oidType.HashSize];

            RandomAccess.ReadExactly(handle, checksumBuffer, length - checksumBuffer.Length);

            var storedChecksum = ((ReadOnlySpan<byte>)this.Checksum)[..checksumBuffer.Length];

            return !checksumBuffer.SequenceEqual(storedChecksum);
        }
        catch
        {
            return true;
        }
    }

    private struct CommitDataSHA1
    {
        public SHA1Hash Oid;
        private ulong indices;
        private ulong generationAndTimestamp;
    }

    private struct CommitDataSHA256
    {
        public SHA256Hash Oid;
        private ulong indices;
        private ulong generationAndTimestamp;
    }

    [InlineArray(SHA1.HashSizeInBytes)]
    private struct SHA1Hash
    {
        public byte element;
    }

    [InlineArray(SHA256.HashSizeInBytes)]
    private struct SHA256Hash
    {
        public byte element;
    }

    private struct CommitGraphHeader
    {
        public uint Signature;
        public byte Version;
        public byte ObjectIdVersion;
        public byte Chunks;
        public byte BaseGraphFiles;
    }

    private struct CommitGraphChunk
    {
        public long Offset;
        public uint Length;
    }
}