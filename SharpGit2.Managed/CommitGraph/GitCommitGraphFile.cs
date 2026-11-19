using System.Buffers.Binary;
using System.Collections.Immutable;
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
    internal const int ObjectIdVersion = 1;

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

    private readonly GitObjectIDType oidType;
    private readonly uint oidSize;

    private uint commitCount;
    private long oidFanoutOffset;
    private long oidLookupOffset;
    private long commitDataOffset;
    private long extraEdgeListOffset;
    private nuint extraEdgeListCount;

    private SHA256Hash Checksum;
    private bool disposed;

    internal GitCommitGraphFile(GitObjectIDType type)
    {
        this.oidType = type;
        this.oidSize = (uint)type.HashSize;
    }

    internal unsafe GitCommitGraphFile(string fileName, GitObjectIDType type) : this(type)
    {
        using var handle = File.OpenHandle(fileName, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.None);

        long length = RandomAccess.GetLength(handle);

        using var mmf = MemoryMappedFile.CreateFromFile(handle, null, length, MemoryMappedFileAccess.Read, default, false);

        var map = this.graphMap = mmf.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);

        byte* pointer = null;
        map.SafeMemoryMappedViewHandle.AcquirePointer(ref pointer);

        try
        {
            pointer += map.PointerOffset;

            this.ParseFile(pointer, map.Capacity);
        }
        finally
        {
            map.SafeMemoryMappedViewHandle.ReleasePointer();
        }
    }

    internal static GitCommitGraphFile Open(string fileName, GitObjectIDType type)
    {
        return new GitCommitGraphFile(fileName, type);
    }

    public void Dispose()
    {
        if (this.disposed)
            return;

        this.disposed = true;
        
        this.Close();
    }

    public void Close()
    {
        this.graphMap?.Dispose();
        this.graphMap = null;
    }

    internal void Validate()
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        if (this.graphMap == null)
            return;
        
        int checksumSize = this.oidType.HashSize;

        if (this.graphMap.Capacity < checksumSize)
        {
            ThrowCommitGraphException("Map length too small!");
        }

        SHA256Hash actualChecksum = default; // Use the largest buffer
        var stream = new UnmanagedMemoryStream(this.graphMap.SafeMemoryMappedViewHandle, 0, this.graphMap.Capacity - checksumSize);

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

    internal unsafe GitOdbPrefixResult TryFindPrefixEntry(in GitObjectID prefixId, ushort prefixLength, out GitCommitGraph.Entry? entry)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        int oidSize = this.oidType.HashSize;
        int hexSize = this.oidType.HexSize;

        ArgumentOutOfRangeException.ThrowIfGreaterThan(prefixLength, hexSize);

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

    internal unsafe GitCommitGraph.Entry EntryParent(GitCommitGraph.Entry entry, uint n)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(n, (uint)entry.ParentCount);

        var handle = this.graphMap.SafeMemoryMappedViewHandle;

        byte* pointer = null;
        handle.AcquirePointer(ref pointer);

        try
        {
            pointer += this.graphMap.PointerOffset;

            uint parentIndex = n == 0 || (n == 1 && entry.ParentCount == 2)
                ? (uint)entry.ParentIndices[(int)n]
                : Utilities.ReadUInt32BigEndianFromPointer(
                    (uint*)(pointer + this.extraEdgeListOffset) + entry.ExtraParentsIndex + n - 1) & 0x7fffffff;
            
            return this.GetByIndex(pointer, parentIndex);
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

        var entry = new GitCommitGraph.Entry();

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

        if (signature != CGSignature
            || header->Version != Version
            || header->ObjectIdVersion != ObjectIdVersion)
        {
            ThrowCommitGraphException("Unsupported Commit Graph version!");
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

        InlineArray5<CommitGraphChunk> chunks = default;
        const int oidFanoutIndex = 0;
        const int oidLookupIndex = 1;
        const int commitDataIndex = 2;
        const int extraEdgeListIndex = 3;
        const int unsupportedIndex = 4;

        int lastChunkIndex = -1;

        // Each chunk table entry is a 4-byte ID followed by an 8-byte offset
        for (int i = 0; i < chunkCount; ++i, chunkHeader += 12)
        {
            long chunkOffset = checked((long)Utilities.ReadUInt64BigEndianFromPointer(chunkHeader + 4));

            if (chunkOffset < lastChunkOffset)
            {
                ThrowCommitGraphException("Chunks are non-monotonic!");
            }

            if (chunkOffset >= trailerOffset)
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
                BloomFilterDataId or BloomFilterIndexId or GenerationDataId or GenerationDataOverflowId or BaseGraphsListId => unsupportedIndex,
                _ => throw new GitObjectDatabaseException("Invalid commit graph file: Unrecognized chunk ID!")
            };

            chunks[chunkIndex].Offset = chunkOffset;
            lastChunkIndex = chunkIndex;
        }

        chunks[lastChunkIndex].Length = checked((uint)(trailerOffset - chunks[lastChunkIndex].Offset));

        this.ParseOidFanout(data, ref chunks[oidFanoutIndex]);
        this.ParseOidLookup(data, ref chunks[oidLookupIndex]);
        this.ParseCommitData(data, ref chunks[commitDataIndex]);
        this.ParseExtraEdgeList(data, ref chunks[extraEdgeListIndex]);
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
        ObjectDisposedException.ThrowIf(this.disposed, this);

        try
        {
            using var handle = File.OpenHandle(fileName, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.None);

            long length = RandomAccess.GetLength(handle);

            if (length != this.graphMap?.Capacity)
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

    internal sealed class PackedCommit
    {
        public uint Index;
        public GitObjectID CommitId;
        public GitObjectID TreeId;
        public uint Generation;
        public long CommitTime;
        public ImmutableArray<GitObjectID> Parents;
        public ImmutableArray<uint> ParentIndices;

        public static PackedCommit FromCommit(GitCommit commit)
        {
            return new PackedCommit()
            {
                Parents = commit.Parents, // ImmutableArray, content won't change. GC will handle freeing.
                CommitId = commit.ObjectID,
                TreeId = commit.TreeId,
                CommitTime = commit.CommitTime.ToUnixTimeSeconds()
            };
        }
    }
}