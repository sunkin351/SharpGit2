using System.Buffers.Binary;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO.MemoryMappedFiles;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.Internal;

using ValueCollections;

namespace SharpGit2.Managed.ObjectDB.Backends.Pack;

internal sealed unsafe class GitMultiPackIndexFile : IDisposable, IReadGated
{
    private const uint MidxSignature = 0x4d494458; // "MIDX"
    private const int MidxVersion = 1;
    private const int MidxObjectIdVersion = 1;

    private const uint MidxPackFileNamesId = 0x504e414d; // "PNAM"
    private const uint MidxOidFanoutId = 0x4f494446; // "OIDF"
    private const uint MidxOidLookupId = 0x4f49444c; // "OIDL"
    private const uint MidxObjectOffsetsId = 0x4f4f4646; // "OOFF"
    private const uint MidxObjectLargeOffsetsId = 0x4c4f4646; // "LOFF"

    internal MemoryMappedViewAccessor IndexMap { get; }
    internal readonly List<string> PackFileNames = [];

    /// <summary>
    /// The position of the OID fanout table.
    /// </summary>
    /// <remarks>The table holds 256 four-byte entries, indexed by the first byte of the object ID.</remarks>
    internal long OidFanout;

    /// <summary>
    /// How many objects the index holds.
    /// </summary>
    internal uint ObjectCount;

    /// <summary>
    /// The OID Lookup Table Position
    /// </summary>
    internal long OidLookup;

    /// <summary>
    /// The position of the object offset table. Its records are 8 bytes: a 4-byte pack index followed by a 4-byte offset.
    /// </summary>
    internal long ObjectOffsets;

    /// <summary>
    /// The Object Large Offsets table position. Each entry has an 8-byte offset.
    /// </summary>
    internal long LargeObjectOffsets;

    /// <summary>
    /// How many entries the object large offsets table has.
    /// </summary>
    internal int LargeObjectCount;

    internal ChecksumStruct Checksum;
    internal GitObjectIDType OidType { get; }

    internal string FileName;

    private int _disposed;

    // Readers are inside of this gate, and the file is unmapped once the last of them leaves after Dispose().
    private ReadGate readGate;

    public GitMultiPackIndexFile(string path, GitObjectIDType oidType)
    {
        this.OidType = oidType;
        try
        {
            using (var file = MemoryMappedFile.CreateFromFile(
                   path,
                   FileMode.Open,
                   null,
                   0 /*Map Everything*/,
                   MemoryMappedFileAccess.Read))
            {
                this.IndexMap = file.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read); // View everything
            }

            this.ParseData();
        }
        catch
        {
            this.IndexMap?.Dispose();
            throw;
        }

        this.FileName = path;
        GitMetrics.AddMappedAllocation(this.IndexMap.Capacity);
    }

    /// <summary>
    /// Lets the file be read until the lease is disposed, and keeps it from being unmapped until then.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The file was disposed, and no read of it is under way.</exception>
    internal ReadLease Enter()
    {
        if (!this.readGate.TryEnter())
        {
            throw new ObjectDisposedException(nameof(GitMultiPackIndexFile));
        }

        return new ReadLease(this);
    }

    /// <summary>Like <see cref="Enter"/>, but reports a disposed file instead of throwing.</summary>
    internal bool TryEnter(out ReadLease lease)
    {
        if (!this.readGate.TryEnter())
        {
            lease = default;
            return false;
        }

        lease = new ReadLease(this);
        return true;
    }

    void IReadGated.ExitRead()
    {
        if (this.readGate.Exit())
        {
            this.Unmap();
        }
    }

    /// <summary>
    /// Disposes the file. Reads which are under way still finish, and it is unmapped once the last of them is done.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        if (this.readGate.Close())
        {
            this.Unmap();
        }
    }

    private void Unmap()
    {
        GitMetrics.RemoveMappedAllocation(this.IndexMap.Capacity);
        this.IndexMap.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    [SuppressMessage("ReSharper", "ReplaceWithFieldKeyword")]
    private struct MultiPackIndexHeader
    {
        private uint _signature;
        public byte Version;
        public byte ObjectIDVersion;
        public byte Chunks;
        public byte BaseMidxFiles;
        private uint _packFiles;

        public uint Signature
        {
            readonly get => BitConverter.IsLittleEndian
                ? BinaryPrimitives.ReverseEndianness(this._signature)
                : this._signature;
            set => this._signature = BitConverter.IsLittleEndian
                ? BinaryPrimitives.ReverseEndianness(value)
                : value;
        }

        public uint PackFiles
        {
            readonly get => BitConverter.IsLittleEndian
                ? BinaryPrimitives.ReverseEndianness(this._packFiles)
                : this._packFiles;
            set =>
                this._packFiles = BitConverter.IsLittleEndian
                    ? BinaryPrimitives.ReverseEndianness(value)
                    : value;
        }
    }

    private struct MultiPackIndexChunk
    {
        public long Offset;
        public uint Length;
    }

    private void ParseData()
    {
        uint oidSize = (uint)this.OidType.HashSize;

        var viewHandle = this.IndexMap.SafeMemoryMappedViewHandle;

        long size = this.IndexMap.Capacity;

        if (size < (uint)sizeof(MultiPackIndexHeader) + oidSize)
        {
            throw new GitObjectDatabaseException("Multi-pack index is too short!");
        }

        byte* rawPointer = null;
        viewHandle.AcquirePointer(ref rawPointer);
        try
        {
            ref readonly var header = ref *(MultiPackIndexHeader*)rawPointer; // We must not write to any of this memory

            if (header.Signature != MidxSignature
                || header.Version != MidxVersion
                || header.ObjectIDVersion != MidxObjectIdVersion)
            {
                throw new GitObjectDatabaseException("Unsupported multi-pack index version!");
            }

            if (header.Chunks == 0)
            {
                throw new GitObjectDatabaseException("No chunks in multi-pack index!");
            }

            long lastChunkOffset = (uint)sizeof(MultiPackIndexHeader) + (1u + header.Chunks) * 12u;

            uint checksumSize = oidSize;
            long trailerOffset = size - checksumSize;

            if (trailerOffset < lastChunkOffset)
            {
                throw new GitObjectDatabaseException("Wrong Index Size");
            }

            new ReadOnlySpan<byte>(rawPointer + trailerOffset, (int)checksumSize).CopyTo(this.Checksum);

            byte* chunkHeader = rawPointer + sizeof(MultiPackIndexHeader);

            MultiPackIndexChunk chunkPackfileNames = default,
                chunkOidFanout = default,
                chunkOidLookup = default,
                chunkObjectOffsets = default,
                chunkObjectLargeOffsets = default,
                chunkUnknown = default;

            MultiPackIndexChunk* lastChunk = null;

            for (int i = 0; i < header.Chunks; ++i, chunkHeader += 12)
            {
                uint chunkId = Utilities.ReadUInt32BigEndianFromPointer(chunkHeader);
                long chunkOffset = checked((long)Utilities.ReadUInt64BigEndianFromPointer(unchecked(chunkHeader + 4)));

                Debug.Assert(lastChunkOffset > 0);
                if (chunkOffset < (uint)lastChunkOffset)
                {
                    throw new GitObjectDatabaseException("Chunks are non-monotonic!");
                }

                Debug.Assert(trailerOffset > 0);
                if (chunkOffset >= trailerOffset)
                {
                    throw new GitObjectDatabaseException("Chunks extend beyond the trailer!");
                }

                if (lastChunk != null)
                {
                    lastChunk->Length = checked((uint)(chunkOffset - lastChunkOffset));
                }

                lastChunkOffset = chunkOffset;

                switch (chunkId)
                {
                    case MidxPackFileNamesId:
                        chunkPackfileNames.Offset = chunkOffset;
                        lastChunk = &chunkPackfileNames;
                        break;
                    case MidxOidFanoutId:
                        chunkOidFanout.Offset = chunkOffset;
                        lastChunk = &chunkOidFanout;
                        break;
                    case MidxOidLookupId:
                        chunkOidLookup.Offset = chunkOffset;
                        lastChunk = &chunkOidLookup;
                        break;
                    case MidxObjectOffsetsId:
                        chunkObjectOffsets.Offset = chunkOffset;
                        lastChunk = &chunkObjectOffsets;
                        break;
                    case MidxObjectLargeOffsetsId:
                        chunkObjectLargeOffsets.Offset = chunkOffset;
                        lastChunk = &chunkObjectLargeOffsets;
                        break;
                    default:
                        chunkUnknown.Offset = chunkOffset;
                        lastChunk = &chunkUnknown;
                        break;
                }
            }

            lastChunk->Length = checked((uint)(trailerOffset - lastChunkOffset));

            this.ParsePackFileNames(rawPointer, header.PackFiles, in chunkPackfileNames);

            this.ParseOidFanout(rawPointer, in chunkOidFanout);

            this.ParseOidLookup(rawPointer, in chunkOidLookup);

            this.ParseObjectOffsets(rawPointer, in chunkObjectOffsets);

            this.ParseLargeObjectOffsets(rawPointer, in chunkObjectLargeOffsets);
        }
        finally
        {
            viewHandle.ReleasePointer();
        }

        this.PackFileNames.TrimExcess();
    }

    private void ParsePackFileNames(byte* rawPointer, uint packFileCount, in MultiPackIndexChunk chunk)
    {
        byte* packFileName = rawPointer + chunk.Offset;
        uint chunkSize = chunk.Length;

        if (chunk.Offset == 0)
        {
            throw new GitObjectDatabaseException("Missing Packfile Names chunk!");
        }

        if (chunkSize == 0)
        {
            throw new GitObjectDatabaseException("Empty Packfile Names chunk!");
        }

        if (chunkSize > int.MaxValue)
        {
            throw new GitObjectDatabaseException($"Pack file names chunk is larger than the supported {int.MaxValue} bytes!");
        }

        var chunkSpan = new ReadOnlySpan<byte>(packFileName, (int)chunkSize);
        for (uint i = 0; i < packFileCount; ++i)
        {
            int length = chunkSpan.IndexOf((byte)0);

            if (length < 0)
            {
                throw new GitObjectDatabaseException("Unterminated packfile name!");
            }

            if (length == 0)
            {
                throw new GitObjectDatabaseException("Empty packfile name!");
            }

            string name = Encoding.UTF8.GetString(chunkSpan[..length]);

            if (i > 0 && this.PackFileNames[^1].CompareTo(name, StringComparison.Ordinal) >= 0)
            {
                throw new GitObjectDatabaseException("Packfile names are not sorted!");
            }

            const string dotIdx = ".idx";

            if (name.Length <= dotIdx.Length || !name.EndsWith(dotIdx, StringComparison.Ordinal))
            {
                throw new GitObjectDatabaseException("Non-.idx packfile name!");
            }

            if (name.AsSpan().IndexOfAny('/', '\\') >= 0)
            {
                throw new GitObjectDatabaseException("Nonlocal Packfile!");
            }

            this.PackFileNames.Add(name);
            chunkSpan = chunkSpan.Slice(length + 1);
        }
    }

    private void ParseOidFanout(byte* rawPointer, in MultiPackIndexChunk chunk)
    {
        if (chunk.Offset == 0)
        {
            throw new GitObjectDatabaseException("Missing OID Fanout chunk!");
        }

        if (chunk.Length == 0)
        {
            throw new GitObjectDatabaseException("Empty OID Fanout chunk!");
        }

        if (chunk.Length != 256 * 4)
        {
            throw new GitObjectDatabaseException("OID Fanout chunk has wrong length!");
        }

        this.OidFanout = chunk.Offset;
        uint* oidFanout = (uint*)(rawPointer + chunk.Offset);

        uint count = 0;
        for (int i = 0; i < 256; ++i)
        {
            uint n = Utilities.ReadUInt32BigEndianFromPointer(oidFanout + i);

            if (n < count)
            {
                throw new GitObjectDatabaseException("Index is non-monotonic!");
            }

            count = n;
        }

        this.ObjectCount = count;
    }

    private void ParseOidLookup(byte* rawPointer, in MultiPackIndexChunk chunk)
    {
        if (chunk.Offset == 0)
        {
            throw new GitObjectDatabaseException("Missing OID Lookup chunk!");
        }

        if (chunk.Length == 0)
        {
            throw new GitObjectDatabaseException("Empty OID Lookup chunk!");
        }

        if (chunk.Length != this.ObjectCount * this.OidType.HashSize)
        {
            throw new GitObjectDatabaseException("OID Lookup chunk has wrong length!");
        }

        this.OidLookup = chunk.Offset;
    }

    private void ParseObjectOffsets(byte* rawPointer, in MultiPackIndexChunk chunk)
    {
        if (chunk.Offset == 0)
        {
            throw new GitObjectDatabaseException("Missing Object Offsets chunk!");
        }

        if (chunk.Length == 0)
        {
            throw new GitObjectDatabaseException("Empty Object Offsets chunk!");
        }

        if (chunk.Length != this.ObjectCount * 8)
        {
            throw new GitObjectDatabaseException("Object Offsets chunk has wrong length!");
        }

        this.ObjectOffsets = chunk.Offset;
    }

    private void ParseLargeObjectOffsets(byte* rawPointer, in MultiPackIndexChunk chunk)
    {
        if (chunk.Offset == 0)
        {
            return;
        }

        if (chunk.Length % 8 != 0)
        {
            throw new GitObjectDatabaseException("Malformed Large Object Offsets chunk!");
        }

        this.LargeObjectOffsets = chunk.Offset;
        this.LargeObjectCount = (int)(chunk.Length / 8);
    }

    public GitOdbPrefixResult FindEntry(in GitObjectID id, ushort prefixLength, out GitMultiPackIndexEntry? entry)
    {
        int hexSize = this.OidType.HexSize,
            hashSize = this.OidType.HashSize;
        ArgumentOutOfRangeException.ThrowIfGreaterThan(prefixLength, hexSize);

        using var lease = this.Enter();

        var viewHandle = this.IndexMap.SafeMemoryMappedViewHandle;

        byte* rawPointer = null;
        viewHandle.AcquirePointer(ref rawPointer);
        try
        {
            uint fanoutPosition = id.Id[0];
            uint hi = Utilities.ReadUInt32BigEndianFromPointer(checked(rawPointer + (nuint)this.OidFanout + fanoutPosition * 4));
            uint lo = fanoutPosition == 0
                ? 0
                : Utilities.ReadUInt32BigEndianFromPointer(checked(rawPointer + (nuint)this.OidFanout + (fanoutPosition - 1) * 4));

            byte* oidLookupTable = rawPointer + this.OidLookup;
            (bool found, uint position) = LookupIdInternal(
                oidLookupTable,
                hashSize,
                lo,
                hi,
                ((ReadOnlySpan<byte>)id.Id).Slice(0, hashSize));

            ReadOnlySpan<byte> current = default;
            if (found)
            {
                current = new ReadOnlySpan<byte>(checked(oidLookupTable + (nuint)position * (uint)hashSize), hashSize);
            }
            else if (position < this.ObjectCount)
            {
                current = new ReadOnlySpan<byte>(checked(oidLookupTable + (nuint)position * (uint)hashSize), hashSize);

                if (GitObjectID.RawEqualsCompare(in id, current, prefixLength))
                {
                    found = true;
                }
            }

            if (found && prefixLength != hexSize && position + 1 < this.ObjectCount)
            {
                var next = new ReadOnlySpan<byte>(
                    checked(oidLookupTable + ((nuint)position + 1) * (uint)hashSize),
                    hashSize);

                if (GitObjectID.RawEqualsCompare(in id, next, prefixLength))
                {
                    entry = null;
                    return GitOdbPrefixResult.Ambiguous;
                }
            }

            if (!found)
            {
                entry = null;
                return GitOdbPrefixResult.NotFound;
            }

            byte* objectOffsets = checked(rawPointer + (nuint)this.ObjectOffsets + (nuint)position * 8);

            int packIndex = checked((int)Utilities.ReadUInt32BigEndianFromPointer(objectOffsets));

            if (packIndex >= this.PackFileNames.Count)
            {
                throw new InvalidDataException("Invalid index into the pack file names table!");
            }

            long offset = Utilities.ReadUInt32BigEndianFromPointer(objectOffsets + 4);

            if (this.LargeObjectOffsets != 0 && (offset & 0x80000000) != 0)
            {
                uint largeObjectOffsetsPosition = (uint)(offset & 0x7fffffff);

                if (largeObjectOffsetsPosition >= this.LargeObjectCount)
                {
                    throw new InvalidDataException("Invalid index into the large object offsets table!");
                }

                byte* largeObjectOffsetsIndex =
                    checked(rawPointer + this.LargeObjectOffsets + largeObjectOffsetsPosition * 8);

                offset = checked((long)Utilities.ReadUInt64BigEndianFromPointer(largeObjectOffsetsIndex));
            }

            entry = new GitMultiPackIndexEntry
            {
                Id = new GitObjectID(this.OidType, current),
                Offset = offset,
                PackIndex = packIndex
            };
            return GitOdbPrefixResult.Found;
        }
        catch (OverflowException e)
        {
            throw new InvalidDataException("Integer overflow occured while accessing lookup tables trying to lookup an ID!", e);
        }
        finally
        {
            viewHandle.ReleasePointer();
        }
    }

    public bool NeedsRefresh(string path)
    {
        using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read);

        if (!FileSystemHelpers.p_fstat(handle, out var stat))
        {
            return true;
        }

        if (!stat.st_mode.IsRegularFile || stat.st_size != this.IndexMap.Capacity)
        {
            return true;
        }

        Span<byte> checksum = stackalloc byte[this.OidType.HashSize];
        int read = RandomAccess.Read(handle, checksum, checked((long)stat.st_size) - checksum.Length);

        if (read != checksum.Length)
        {
            return true;
        }

        Debug.Assert(checksum.Length <= Unsafe.SizeOf<ChecksumStruct>());
        var currentChecksum = MemoryMarshal.CreateReadOnlySpan(
            ref Unsafe.As<ChecksumStruct, byte>(ref this.Checksum),
            checksum.Length);

        return !checksum.SequenceEqual(currentChecksum);
    }

    private static (bool exactMatch, uint index) LookupIdInternal(
        byte* oidLookup,
        int stride,
        uint lo,
        uint hi,
        ReadOnlySpan<byte> idPrefix)
    {
        while (lo < hi)
        {
            uint mi = (lo + hi) / 2;

            var current = new ReadOnlySpan<byte>(checked(oidLookup + (nuint)mi * (uint)stride), idPrefix.Length);
            int cmp = current.SequenceCompareTo(idPrefix);

            if (cmp == 0)
            {
                return (true, mi);
            }

            if (cmp > 0)
            {
                hi = mi;
            }
            else
            {
                lo = mi + 1;
            }
        }

        return (false, lo);
    }

    public IEnumerable<GitObjectID> EnumerateEntries()
    {
        using var lease = this.Enter();

        int oidSize = this.OidType.HashSize;
        uint count = this.ObjectCount;

        var view = this.IndexMap;
        var viewHandle = view.SafeMemoryMappedViewHandle;
        long pointerOffset = view.PointerOffset + this.OidLookup;

        for (uint i = 0; i < count; ++i)
        {
            GitObjectID id;
            unsafe
            {
                byte* oidLookup = null;
                viewHandle.AcquirePointer(ref oidLookup);
                try
                {
                    oidLookup += pointerOffset; // Needed when the file offset isn't a multiple of the system page size

                    id = new GitObjectID(this.OidType, new ReadOnlySpan<byte>(oidLookup + i * oidSize, oidSize));
                }
                finally
                {
                    viewHandle.ReleasePointer();
                }
            }

            yield return id;
        }
    }

    [InlineArray(GitObjectID.MaxByteSizeConst)]
    public struct ChecksumStruct
    {
        public byte Element;
    }

    internal sealed class Writer : IDisposable
    {
        internal string PackDirectory;
        internal List<GitPackFile> Packs = [];
        internal GitObjectIDType OidType;
        private bool _disposed = false;

        public Writer(string packDirectory, GitObjectIDType oidType)
        {
            if (!Enum.IsDefined(oidType))
            {
                throw new ArgumentOutOfRangeException(nameof(oidType));
            }

            this.PackDirectory = Path.GetFullPath(packDirectory);
            this.OidType = oidType;
        }

        public void Add(string indexPath)
        {
            indexPath = GitRepository.PrettifyPath(indexPath, this.PackDirectory);
            var pack = GitPackFile.GetPack(indexPath, this.OidType);
            this.Packs.Add(pack);
        }

        public void Write(Stream destination)
        {
            var header = new MultiPackIndexHeader
            {
                Signature = MidxSignature,
                Version = MidxVersion,
                ObjectIDVersion = MidxObjectIdVersion,
                BaseMidxFiles = 0,
                Chunks = 4,
                PackFiles = (uint)this.Packs.Count
            };

            int oidSize = this.OidType.HashSize;
            Debug.Assert(oidSize % 4 == 0);

            using var hashContext = IncrementalHash.CreateHash(this.OidType.GetHashAlgorithmName());

            void Write(ReadOnlySpan<byte> data)
            {
                hashContext.AppendData(data);

                destination.Write(data);
            }

            using var buffer = new ArrayPoolBufferWriter<byte>(Math.Max(this.Packs.Count * 64, 256));

            var objectEntries = new SortedDictionary<GitObjectID, (long offset, int packIndex)>();
            var objectIds = new HashSet<GitObjectID>();

            var utf8Encoding = Encoding.UTF8;
            int packIndex = 0;
            int largeObjectCount = 0;

            foreach (var pack in this.Packs.OrderBy(x => x.PackName, StringComparer.Ordinal))
            {
                string relativeIndex = Path.GetRelativePath(this.PackDirectory, pack.PackName);

                if (OperatingSystem.IsWindows())
                {
                    relativeIndex = relativeIndex.Replace('\\', '/');
                }

                const string dotPack = ".pack";
                const string dotIdx = ".idx";

                if (relativeIndex.Length <= dotPack.Length || !relativeIndex.EndsWith(dotPack))
                {
                    throw new GitObjectDatabaseException($"Invalid Packfile name: '{pack.PackName}'");
                }

                var destinationSpan = buffer.GetSpan(utf8Encoding.GetMaxByteCount(relativeIndex.Length));

                // copy everything except the ".pack" at the end
                int written = utf8Encoding.GetBytes(
                    relativeIndex.AsSpan(0, relativeIndex.Length - dotPack.Length),
                    destinationSpan);

                // Copy ".idx" to replace the extension
                written += utf8Encoding.GetBytes(dotIdx, destinationSpan[written..]);

                // Null terminate
                destinationSpan[written++] = 0;

                buffer.Advance(written);

                foreach (var entry in pack.EnumerateEntryOffsets())
                {
                    // Only unique ID's; I expect using this to be cheaper than calling objectEntries.ContainsKey()
                    // because a SortedDictionary is not a hash map like Dictionary is.
                    if (objectIds.Add(entry.id))
                    {
                        largeObjectCount += (ulong)entry.offset > int.MaxValue ? 1 : 0;
                        objectEntries.Add(entry.id, (entry.offset, packIndex));
                    }
                }

                packIndex += 1;
            }

            if (largeObjectCount != 0)
            {
                header.Chunks += 1;
            }

            // Pad names chunk to a multiple of 4
            if ((buffer.WrittenCount & 3) != 0)
            {
                int zerosToAdd = 4 - (buffer.WrittenCount & 3);

                // Clear because we cannot be sure the memory has been reinitialized to 0
                buffer.GetSpan(zerosToAdd).Slice(0, zerosToAdd).Clear();
                buffer.Advance(zerosToAdd);
            }

            Write(MemoryMarshal.AsBytes(new ReadOnlySpan<MultiPackIndexHeader>(in header)));

            Unsafe.SkipInit(out InlineArray12<byte> chunkHeader);
            Span<byte> chunkHeaderSpan = chunkHeader;

            long offset = sizeof(MultiPackIndexHeader) + (header.Chunks + 1) * 12;
            BinaryPrimitives.WriteUInt32BigEndian(chunkHeaderSpan, MidxPackFileNamesId);
            BinaryPrimitives.WriteInt64BigEndian(chunkHeaderSpan[4..], offset);
            Write(chunkHeaderSpan);

            offset += buffer.WrittenCount;
            BinaryPrimitives.WriteUInt32BigEndian(chunkHeaderSpan, MidxOidFanoutId);
            BinaryPrimitives.WriteInt64BigEndian(chunkHeaderSpan[4..], offset);
            Write(chunkHeaderSpan);

            offset += sizeof(uint) * 256;
            BinaryPrimitives.WriteUInt32BigEndian(chunkHeaderSpan, MidxOidLookupId);
            BinaryPrimitives.WriteInt64BigEndian(chunkHeaderSpan[4..], offset);
            Write(chunkHeaderSpan);

            offset += (long)objectEntries.Count * oidSize;
            BinaryPrimitives.WriteUInt32BigEndian(chunkHeaderSpan, MidxObjectOffsetsId);
            BinaryPrimitives.WriteInt64BigEndian(chunkHeaderSpan[4..], offset);
            Write(chunkHeaderSpan);

            // OOFF: a pack index and an offset, two 32-bit values per object
            offset += (long)objectEntries.Count * (sizeof(uint) * 2);

            if (largeObjectCount != 0)
            {
                BinaryPrimitives.WriteUInt32BigEndian(chunkHeaderSpan, MidxObjectLargeOffsetsId);
                BinaryPrimitives.WriteInt64BigEndian(chunkHeaderSpan[4..], offset);
                Write(chunkHeaderSpan);

                offset += (long)largeObjectCount * sizeof(long);
            }

            BinaryPrimitives.WriteUInt32BigEndian(chunkHeaderSpan, 0);
            BinaryPrimitives.WriteInt64BigEndian(chunkHeaderSpan[4..], offset);
            Write(chunkHeaderSpan);

            Write(buffer.WrittenSpan);
            buffer.FastClear();

            uint[] fanout = objectEntries.Keys.Select(id => id.Id[0])
                .Aggregate(new uint[256], (fanout, value) =>
                {
                    fanout[value] += 1;
                    return fanout;
                });

            for (int i = 1; i < fanout.Length; ++i)
            {
                uint last = fanout[i - 1];
                fanout[i] = last + fanout[i];
                if (BitConverter.IsLittleEndian)
                {
                    fanout[i - 1] = BinaryPrimitives.ReverseEndianness(last);
                }
            }

            if (BitConverter.IsLittleEndian)
            {
                fanout[^1] = BinaryPrimitives.ReverseEndianness(fanout[^1]);
            }

            Write(MemoryMarshal.AsBytes(fanout));

            using var buffer2 = new ArrayPoolBufferWriter<byte>();
            using ValueList<ulong> largeOffsets = [];

            foreach (var (id, other) in objectEntries)
            {
                Debug.Assert(id.IdType == this.OidType && other is { packIndex: >= 0, offset: >= 0 });

                ((ReadOnlySpan<byte>)id.Id).Slice(0, oidSize).CopyTo(buffer.GetSpan(oidSize));
                buffer.Advance(oidSize);

                var span = buffer2.GetSpan(sizeof(uint) * 2);

                BinaryPrimitives.WriteInt32BigEndian(span, other.packIndex);

                uint offsetValue;
                if (unchecked((ulong)other.offset) <= int.MaxValue)
                {
                    offsetValue = unchecked((uint)other.offset);
                }
                else
                {
                    offsetValue = 0x80000000 + (uint)largeOffsets.Count;
                    largeOffsets.Add(
                        BitConverter.IsLittleEndian
                            ? (ulong)BinaryPrimitives.ReverseEndianness(other.offset)
                            : (ulong)other.offset);
                }

                BinaryPrimitives.WriteUInt32BigEndian(span[sizeof(uint)..], offsetValue);
                buffer2.Advance(sizeof(uint) * 2);
            }

            Write(buffer.WrittenSpan);
            Write(buffer2.WrittenSpan);

            if (largeOffsets.Count > 0)
            {
                Debug.Assert(largeObjectCount == largeOffsets.Count);

                Write(MemoryMarshal.AsBytes(largeOffsets.AsSpan()));
            }

            Unsafe.SkipInit(out ChecksumStruct checksumVar);
            Span<byte> checksum = checksumVar;

            int written2 = hashContext.GetHashAndReset(checksum);

            Debug.Assert(written2 == oidSize);

            destination.Write(checksum.Slice(0, written2));
        }

        public void Commit()
        {
            string midxPath = Path.Combine(this.PackDirectory, Constants.MultiPackIndexFileName);

            var flags = GitFileBuffer.Flags.DoNotBuffer
                        | (GitRepository.FSyncGitDir ? GitFileBuffer.Flags.FSync : 0);

            const UnixFileMode mode = UnixFileMode.OtherRead | UnixFileMode.GroupRead | UnixFileMode.UserWrite
                                      | UnixFileMode.UserRead;

            using var file = new GitFileBuffer(midxPath, flags, mode);
            using (var stream = file.GetWriteStream())
            {
                this.Write(stream);
            }

            file.Commit();
        }

        public void Dump(Stream destination)
        {
            this.Write(destination);
        }

        public void Dispose()
        {
            if (this._disposed)
            {
                return;
            }

            foreach (var pack in this.Packs)
            {
                pack.Dispose();
            }

            this.Packs.Clear();

            this._disposed = true;
        }
    }
}