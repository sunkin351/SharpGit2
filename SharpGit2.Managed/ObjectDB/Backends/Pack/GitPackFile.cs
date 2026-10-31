using System.Buffers;
using System.Buffers.Binary;
using System.Collections;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.IO.MemoryMappedFiles;
using System.Runtime.CompilerServices;

using SharpGit2.Managed.Internal;

using ValueCollections;

namespace SharpGit2.Managed.ObjectDB.Backends.Pack;

internal sealed class GitPackFile : IDisposable, IEnumerable<GitObjectID>
{
    private static readonly Lock CacheLock = new();
    private static readonly Dictionary<string, WeakReference<GitPackFile>> PackCache = new();

    public static GitPackFile GetPack(string path, GitObjectIDType oidType)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (!Enum.IsDefined(oidType))
            throw new ArgumentOutOfRangeException(nameof(oidType));

        path = Path.GetFullPath(path);

        string name = Name(path);

        lock (CacheLock)
        {
            GitPackFile? pack;
            if (PackCache.TryGetValue(name, out var packReference))
            {
                if (packReference.TryGetTarget(out pack))
                {
                    Interlocked.Increment(ref pack.RefCount);
                }
                else
                {
                    pack = new GitPackFile(path, oidType)
                    {
                        RefCount = 1
                    };
                    packReference.SetTarget(pack);
                }
            }
            else
            {
                pack = new GitPackFile(path, oidType)
                {
                    RefCount = 1
                };

                PackCache.Add(pack.PackName, new WeakReference<GitPackFile>(pack));
            }

            return pack;
        }
    }

    internal static string Name(string path)
    {
        if (!path.EndsWith(".idx"))
        {
            throw new ArgumentException("Invalid pack file path!");
        }

        return Path.ChangeExtension(path, ".pack");
    }

    internal const UnixFileMode FileMode = UnixFileMode.OtherRead | UnixFileMode.GroupRead | UnixFileMode.UserRead;
    internal const uint PackSignature = 0x5041434b; // "PACK"
    internal const int PackVersion = 2;
    internal const uint PackIdxSignature = 0xff744f63;

    /// <summary>
    /// A delta, base is given by an offset
    /// </summary>
    internal const GitObjectType Offset_Delta_Object = (GitObjectType)6;

    /// <summary>
    /// A delta, base is given by object id
    /// </summary>
    internal const GitObjectType REF_Delta_Object = (GitObjectType)7;

    internal static bool DisablePackKeepFileChecks { get; set; } = false;

    public string PackName { get; }

    private long packSize, indexSize;

    private MemoryMappedViewAccessor? packAccessor;
    private GitDelta.Merger? spareMerger;
    private bool packOnly;
    private MemoryMappedViewAccessor? indexAccessor;

    internal Lock Lock { get; } = new();
    internal volatile int RefCount;

    internal uint ObjectCount;
    internal uint BadObjectCount;
    internal ImmutableArray<GitObjectID> BadObjectIDs = ImmutableArray<GitObjectID>.Empty;

    internal readonly GitObjectIDType OidType;
    internal readonly ushort OidHexSize;
    internal readonly ushort OidSize;
    internal bool PackLocal, PackKeep, HasCache;

    internal int IndexVersion;
    internal DateTime ModifiedTime;
    internal Dictionary<GitObjectID, GitPackEntry> IndexCache = new();

    internal readonly GitPackCache Bases;

    internal DateTime LastFreshen;

    private volatile bool disposed;

    internal GitPackFile(string path, GitObjectIDType oidType)
    {
        ArgumentNullException.ThrowIfNull(path);

        const string dotIdx = ".idx";

        if (path.Length < dotIdx.Length)
        {
            throw new FileNotFoundException("Invalid Pack File path!");
        }

        this.PackName = path;

        if (path.EndsWith(dotIdx))
        {
            if (!DisablePackKeepFileChecks)
            {
                this.PackKeep = Path.Exists(Path.ChangeExtension(path, ".keep"));
            }

            this.PackName = Path.ChangeExtension(path, ".pack");
        }

        if (!FileSystemHelpers.p_stat(this.PackName, out var stat) || !stat.st_mode.IsRegularFile)
        {
            throw new GitObjectDatabaseException("Pack file not found!");
        }

        this.packSize = stat.st_size;
        this.PackLocal = true;
        this.IndexVersion = -1;
        this.ModifiedTime = DateTimeOffset.FromUnixTimeSeconds(stat.st_mtime)
            .AddTicks(stat.st_mtime_nsec / 100)
            .UtcDateTime;

        this.OidType = oidType == default ? GitObjectIDType.Default : oidType;
        this.OidSize = (ushort)this.OidType.HashSize;
        this.OidHexSize = (ushort)this.OidType.HexSize;

        this.Bases = new GitPackCache();
    }

    public void Dispose()
    {
        lock (CacheLock)
        {
            if (Interlocked.Decrement(ref this.RefCount) == 0)
            {
                bool success = PackCache.Remove(this.PackName, out var foundReference);

                Debug.Assert(success && foundReference!.TryGetTarget(out var found) && found == this);

                this.Free(false);
            }
        }
    }

    public void Free(bool deletePackFile)
    {
        if (Interlocked.Exchange(ref this.disposed, true))
        {
            return;
        }

        lock (this.Lock)
        {
            if (this.packAccessor != null)
            {
                long capacity = this.packAccessor.Capacity;
                this.packAccessor.Dispose();
                this.packAccessor = null;
                GitMetrics.RemoveMappedAllocation(capacity);
            }

            if (this.indexAccessor != null)
            {
                long capacity = this.indexAccessor.Capacity;
                this.indexAccessor.Dispose();
                this.indexAccessor = null;
                GitMetrics.RemoveMappedAllocation(capacity);
            }

            if (deletePackFile)
            {
                try
                {
                    File.Delete(this.PackName);
                }
                catch (FileNotFoundException)
                {
                }

                try
                {
                    File.Delete(Path.ChangeExtension(this.PackName, ".idx"));
                }
                catch (FileNotFoundException)
                {
                }
            }
        }
    }

    public IEnumerator<GitObjectID> GetEnumerator()
    {
        this.Open();

        var view = this.indexAccessor;
        nint initialOffset = (nint)(this.IndexVersion > 1 ? Unsafe.SizeOf<PackIndexHeader>() : 0) + 256 * 4;
        initialOffset += checked((nint)view.PointerOffset);

        switch (this.IndexVersion)
        {
            case 1:
                for (uint i = 0; i < this.ObjectCount; ++i)
                {
                    GitObjectID id;
                    unsafe
                    {
                        byte* rawPointer = null;
                        view.SafeMemoryMappedViewHandle.AcquirePointer(ref rawPointer);
                        try
                        {
                            rawPointer += initialOffset + (nint)i * (this.OidSize + 4) + 4;
                            id = new GitObjectID(this.OidType, new ReadOnlySpan<byte>(rawPointer, this.OidSize));
                        }
                        finally
                        {
                            view.SafeMemoryMappedViewHandle.ReleasePointer();
                        }
                    }

                    yield return id;
                }

                break;
            case 2:
                for (uint i = 0; i < this.ObjectCount; ++i)
                {
                    GitObjectID id;
                    unsafe
                    {
                        byte* rawPointer = null;
                        view.SafeMemoryMappedViewHandle.AcquirePointer(ref rawPointer);
                        try
                        {
                            rawPointer += initialOffset + (nint)i * this.OidSize;
                            id = new GitObjectID(this.OidType, new ReadOnlySpan<byte>(rawPointer, this.OidSize));
                        }
                        finally
                        {
                            view.SafeMemoryMappedViewHandle.ReleasePointer();
                        }
                    }

                    yield return id;
                }

                break;
            default:
                throw new GitInternalException("Invalid index version was allowed to be opened!");
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();

    public IEnumerable<(long offset, GitObjectID id)> EnumerateEntryOffsets()
    {
        this.Open();

        var view = this.indexAccessor;
        nuint initialOffset = (nuint)(this.IndexVersion > 1 ? Unsafe.SizeOf<PackIndexHeader>() : 0) + 256 * 4;
        initialOffset += (nuint)checked((nint)view.PointerOffset);

        uint objectCount = this.ObjectCount;

        switch (this.IndexVersion)
        {
            case 1:
                for (uint i = 0; i < objectCount; ++i)
                {
                    GitObjectID id;
                    long offset;
                    unsafe
                    {
                        byte* rawPointer = null;
                        view.SafeMemoryMappedViewHandle.AcquirePointer(ref rawPointer);
                        try
                        {
                            rawPointer += initialOffset + i * (nuint)(this.OidSize + 4);

                            offset = Utilities.ReadUInt32BigEndianFromPointer(rawPointer);
                            id = new GitObjectID(this.OidType, new ReadOnlySpan<byte>(rawPointer + 4, this.OidSize));
                        }
                        finally
                        {
                            view.SafeMemoryMappedViewHandle.ReleasePointer();
                        }
                    }

                    yield return (offset, id);
                }

                break;
            case 2:
            {
                nuint idTable = initialOffset,
                    offsetTable = initialOffset + (nuint)this.OidSize * objectCount + (nuint)4 * objectCount,
                    largeOffsetTable = offsetTable + 4 * objectCount,
                    upperBound = (nuint)view.Capacity - (nuint)this.OidSize * 2 - (sizeof(long) - 1);

                for (uint i = 0; i < this.ObjectCount; ++i)
                {
                    GitObjectID id;
                    long offset;
                    unsafe
                    {
                        byte* rawPointer = null;
                        view.SafeMemoryMappedViewHandle.AcquirePointer(ref rawPointer);
                        try
                        {
                            id = new GitObjectID(this.OidType, new ReadOnlySpan<byte>(rawPointer + idTable + (nuint)i * this.OidSize, this.OidSize));

                            int offset32 = Utilities.ReadInt32BigEndianFromPointer(rawPointer + offsetTable + (nuint)i * 4);

                            if (offset32 >= 0)
                            {
                                offset = offset32;
                            }
                            else
                            {
                                int index = offset32 & 0x7fffffff;

                                if (largeOffsetTable + (nuint)index * sizeof(long) >= upperBound)
                                    throw new InvalidDataException("Pack Index data was corrupted! (Has an out of bounds read)");

                                offset = (long)Utilities.ReadUInt64BigEndianFromPointer(rawPointer + largeOffsetTable + (nuint)index * sizeof(long));

                                if (offset < 0)
                                    throw new InvalidDataException("Pack Index data was corrupted! (Has a negative offset)");
                            }
                        }
                        finally
                        {
                            view.SafeMemoryMappedViewHandle.ReleasePointer();
                        }
                    }

                    yield return (offset, id);
                }

                break;
            }
            default:
                throw new GitInternalException("Invalid index version was allowed to be opened!");
        }
    }

    public GitObjectType Unpack(long objectOffset, IBufferWriter<byte> writer)
    {
        this.UnpackCore(objectOffset, writer, true, out var type);

        return type;
    }

    /// <summary>
    /// Unpacks an object, returning <see langword="false"/> instead of throwing if it is a delta whose base object isn't known to this pack yet.
    /// </summary>
    public bool TryUnpack(long objectOffset, IBufferWriter<byte> writer, out GitObjectType type)
    {
        return this.UnpackCore(objectOffset, writer, false, out type);
    }

    private bool UnpackCore(long objectOffset, IBufferWriter<byte> writer, bool throwIfBaseMissing, out GitObjectType type)
    {
        type = default;

        this.Open();

        ValueStack<PackChainElement> chain = new(64);
        GitPackCacheEntry? cached = null;
        ZLibStream? baseStream = null;
        GitDelta.Merger? mergerInUse = null;

        try
        {
            long currentPosition = objectOffset;

            if (!this.GetPackDependencyChain(ref chain, currentPosition, out cached, out objectOffset))
            {
                if (!throwIfBaseMissing)
                {
                    return false;
                }

                throw new GitObjectDatabaseException("Unable to unpack object!");
            }

            var element = chain.Pop();
            var baseType = element.Type;
            long size = element.Size;

            switch (baseType)
            {
                case GitObjectType.Commit:
                case GitObjectType.Tree:
                case GitObjectType.Blob:
                case GitObjectType.Tag:
                    baseStream = this.UnpackCompressed(element.Offset);
                    break;
                case Offset_Delta_Object or REF_Delta_Object:
                    throw new GitObjectDatabaseException("Pack Dependency Chain ends in a delta!");
                default:
                    throw new GitObjectDatabaseException("Invalid Pack File type in header!");
            }

            if (chain.Count > 0)
            {
                // A merger is expensive to make for the small deltas which are common, so one is kept for the next call.
                // Others may be unpacking at the same time, in which case they just make their own.
                var deltaMerger = Interlocked.Exchange(ref this.spareMerger, null) ?? new GitDelta.Merger();
                mergerInUse = deltaMerger;

                if (chain.TryPop(out element))
                {
                    this.AddCompressedDelta(deltaMerger, element.Offset, element.Size);

                    if (deltaMerger.ExpectedInputSize != size)
                    {
                        throw new InvalidDataException("Delta input size does not match expected base size!");
                    }

                    while (chain.TryPop(out element))
                    {
                        this.AddCompressedDelta(deltaMerger, element.Offset, element.Size);
                    }
                }

                deltaMerger.Apply(baseStream, writer);
            }
            else
            {
                long totalRead = 0;
                int read;
                while ((read = baseStream.Read(writer.GetSpan(256))) > 0)
                {
                    totalRead += read;
                    if (totalRead > size)
                    {
                        throw new GitObjectDatabaseException(
                            "Pack object uncompressed size does not match recorded size! (Potential file corruption)");
                    }

                    writer.Advance(read);
                }

                if (totalRead != size)
                {
                    throw new GitObjectDatabaseException(
                        "Pack object uncompressed size does not match recorded size! (Potential file corruption)");
                }
            }

            type = baseType;
            return true;
        }
        finally
        {
            baseStream?.Dispose();
            chain.Dispose();

            if (mergerInUse != null)
            {
                mergerInUse.Reset();
                this.spareMerger = mergerInUse;
            }

            if (cached != null)
            {
                Interlocked.Decrement(ref cached.RefCount);
                cached = null;
            }
        }
    }

    private void AddCompressedDelta(GitDelta.Merger merger, long currentPosition, long elementSize)
    {
        using var zstream = this.UnpackCompressed(currentPosition);

        merger.AddDelta(zstream);

        if (merger.LastDeltaByteSize != elementSize)
        {
            throw new GitObjectDatabaseException(
                "Pack object uncompressed size does not match recorded size! (Potential file corruption)");
        }
    }

    private ZLibStream UnpackCompressed(long currentPosition)
    {
        return OpenCompressedStream(this.packAccessor!, currentPosition);
    }

    public Stream OpenStream(long position)
    {
        this.Open();

        return OpenCompressedStream(this.packAccessor, position);
    }

    private static ZLibStream OpenCompressedStream(MemoryMappedViewAccessor view, long position)
    {
        // The position comes from the pack data, so it can't be trusted to be inside of the mapping.
        if ((ulong)position >= (ulong)view.Capacity)
        {
            throw GetExceptionForPackError("Object offset is out of bounds");
        }

        var mappedStream = new UnmanagedMemoryStream(
            view.SafeMemoryMappedViewHandle,
            position,
            view.Capacity - position,
            FileAccess.Read);

        return new ZLibStream(mappedStream, CompressionMode.Decompress);
    }

    public unsafe (long size, GitObjectType type) UnpackHeader(ref long currentPosition)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        this.Open();

        var view = this.packAccessor;

        long cp = currentPosition;

        // The position comes from the pack or its index, so it can't be trusted to be inside the mapping.
        if ((ulong)cp >= (ulong)view.Capacity)
        {
            throw GetExceptionForPackError("Object offset is out of bounds");
        }

        byte* rawPointer = null;
        view.SafeMemoryMappedViewHandle.AcquirePointer(ref rawPointer);
        try
        {
            var input = new ReadOnlySpan<byte>(
                rawPointer + view.PointerOffset + cp,
                (int)Math.Clamp(view.Capacity - cp - this.OidSize, 0, int.MaxValue));

            if (!TryParseObjectHeader(input, out int consumed, out var type, out long size))
            {
                throw new GitObjectDatabaseException("Pack file was truncated!");
            }

            currentPosition = cp + consumed;

            return (size, type);
        }
        finally
        {
            view.SafeMemoryMappedViewHandle.ReleasePointer();
        }
    }

    public (long size, GitObjectType type) ResolveHeader(long offset)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        long currentPosition = offset;

        (long size, var type) = this.UnpackHeader(ref currentPosition);

        long resultSize;
        if (type is Offset_Delta_Object or REF_Delta_Object)
        {
            long baseOffset = this.GetDeltaBase(ref currentPosition, type, offset);

            using (var stream = this.OpenStream(currentPosition))
            {
                (_, resultSize) = GitDelta.ReadHeaderFromStream(stream);
            }

            while (true)
            {
                currentPosition = baseOffset;
                (_, type) = this.UnpackHeader(ref currentPosition);

                if (type is Offset_Delta_Object or REF_Delta_Object)
                {
                    baseOffset = this.GetDeltaBase(ref currentPosition, type, baseOffset);
                    continue;
                }

                break;
            }
        }
        else
        {
            resultSize = size;
        }

        return (resultSize, type);
    }

    public unsafe long GetDeltaBase(ref long currentPosition, GitObjectType type, long deltaObjectOffset)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        ArgumentOutOfRangeException.ThrowIfNegative(deltaObjectOffset);
        Debug.Assert(this.packAccessor != null, "Pack file object was not initialized/opened!");

        var map = this.packAccessor;

        byte* rawPointer = null;
        map.SafeMemoryMappedViewHandle.AcquirePointer(ref rawPointer);
        try
        {
            rawPointer += map.PointerOffset;
            long cp = currentPosition;
            long baseOffset;

            if (type == Offset_Delta_Object)
            {
                byte c = rawPointer[cp++];
                ulong unsignedBaseOffset = (uint)c & 127;

                while ((c & 128) != 0)
                {
                    if (cp >= map.Capacity)
                    {
                        throw new GitObjectDatabaseException("Buffer is too small!");
                    }

                    c = rawPointer[cp++];

                    unsignedBaseOffset = checked(unsignedBaseOffset + 1); // check for overflow

                    // Are any of the 7 most significant bits set?
                    if ((unsignedBaseOffset & (ulong.MaxValue << (sizeof(ulong) * 8 - 7))) != 0)
                    {
                        throw new OverflowException();
                    }

                    unsignedBaseOffset = (unsignedBaseOffset << 7) | (uint)(c & 127);
                }

                if (unsignedBaseOffset == 0 || (ulong)deltaObjectOffset <= unsignedBaseOffset)
                {
                    throw new GitObjectDatabaseException("Out of bounds!");
                }

                baseOffset = (long)((ulong)deltaObjectOffset - unsignedBaseOffset);
                currentPosition = cp;
            }
            else if (type == REF_Delta_Object)
            {
                if (cp + this.OidSize > map.Capacity)
                {
                    throw new GitObjectDatabaseException("Buffer is too small!");
                }

                var baseOid = new GitObjectID(this.OidType, new ReadOnlySpan<byte>(rawPointer + cp, this.OidSize));

                if (this.HasCache)
                {
                    if (this.IndexCache.TryGetValue(baseOid, out var entry))
                    {
                        if (entry.Offset == 0)
                        {
                            throw GetExceptionForPackError("Delta offset is zero");
                        }

                        currentPosition += this.OidSize;
                        return entry.Offset;
                    }
                    else
                    {
                        return -1;
                    }
                }

                var result = this.FindOffset(in baseOid, this.OidHexSize, out _, out baseOffset);
                if (result != GitOdbPrefixResult.Found)
                {
                    throw GetExceptionForPackError("Base entry delta is not in the same pack!");
                }

                currentPosition += this.OidSize;
            }
            else
            {
                throw GetExceptionForPackError("Unknown object type");
            }

            if (baseOffset == 0)
            {
                throw GetExceptionForPackError("Delta offset is zero");
            }

            return baseOffset;
        }
        catch (OverflowException e)
        {
            throw new GitObjectDatabaseException("Integer overflow occured while reading Pack file information!", e);
        }
        finally
        {
            map.SafeMemoryMappedViewHandle.ReleasePointer();
        }
    }

    [SuppressMessage("ReSharper", "ForCanBeConvertedToForeach")]
    public GitOdbPrefixResult FindEntry(in GitObjectID shortId, ushort length, out GitPackEntry entry)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        if (length == this.OidHexSize && this.BadObjectCount != 0)
        {
            var badObjectIds = this.BadObjectIDs.AsSpan();
            for (int i = 0; i < badObjectIds.Length; ++i)
            {
                if (GitObjectID.Equals(in badObjectIds[i], in shortId))
                {
                    throw new GitObjectDatabaseException("Bad object found in pack file!");
                }
            }
        }

        var result = this.FindOffset(in shortId, length, out entry.Id, out entry.Offset);

        if (result != GitOdbPrefixResult.Found)
        {
            entry = default;
            return result;
        }

        entry.PackFile = this;
        return GitOdbPrefixResult.Found;
    }

    [MemberNotNull(nameof(packAccessor))]
    internal void Open()
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        if ((this.indexAccessor != null || this.packOnly) && this.packAccessor != null)
            return;

        lock (this.Lock)
        {
            // Free() sets this before taking the lock, so a pack which is freed meanwhile isn't mapped again.
            ObjectDisposedException.ThrowIf(this.disposed, this);

            if (this.packOnly)
            {
                if (this.packAccessor == null)
                {
                    this.PackOpen(false);
                }

                return;
            }

            this.OpenLocked();
        }
    }

    /// <summary>
    /// Makes this pack file usable without an index, for a pack which is still being indexed.
    /// Objects can only be found by their offset, and by their ID for those in <see cref="IndexCache"/>.
    /// </summary>
    internal void OpenPackOnly()
    {
        lock (this.Lock)
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);

            this.packOnly = true;
            this.HasCache = true;

            if (this.packAccessor == null)
            {
                this.PackOpen(false);
            }
        }
    }

    [MemberNotNull(nameof(indexAccessor), nameof(packAccessor))]
    private void OpenLocked()
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        if (this.indexAccessor == null)
        {
            this.IndexOpen();
        }

        if (this.packAccessor == null)
        {
            this.PackOpen();
        }
    }

    [MemberNotNull(nameof(indexAccessor))]
    private unsafe void IndexOpen()
    {
        Debug.Assert(this.indexAccessor == null);
        Debug.Assert(this.Lock.IsHeldByCurrentThread);

        const string dotPack = ".pack", dotIdx = ".idx";

        string packName = this.PackName;
        Debug.Assert(packName.Length > dotPack.Length && Path.GetExtension(packName.AsSpan()).SequenceEqual(dotPack));

        string idxName = Path.ChangeExtension(packName, dotIdx);

        MemoryMappedViewAccessor map;
        ulong indexSize;

        {
            var handle = File.OpenHandle(idxName, System.IO.FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            MemoryMappedFile file;

            indexSize = checked((ulong)RandomAccess.GetLength(handle));

            try
            {
                file = MemoryMappedFile.CreateFromFile(
                    handle,
                    null,
                    0,
                    MemoryMappedFileAccess.Read,
                    HandleInheritability.None,
                    false);
            }
            catch
            {
                handle.Dispose();
                throw;
            }

            using (file)
            {
                map = file.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
                GitMetrics.AddMappedAllocation(map.Capacity);
            }
        }

        try
        {
            byte* rawPointer = null;
            map.SafeMemoryMappedViewHandle.AcquirePointer(ref rawPointer);
            try
            {
                rawPointer += map.PointerOffset; // just in case, but PointerOffset is expected to be 0
                ref readonly var header = ref *(PackIndexHeader*)rawPointer;

                uint version;
                if (header.Signature == PackIdxSignature)
                {
                    version = header.Version;

                    if (version is < 2 or > 2)
                    {
                        throw GetExceptionForPackError("Unsupported index version");
                    }
                }
                else
                {
                    version = 1;
                }

                uint* index = (uint*)(rawPointer + (version > 1 ? sizeof(PackIndexHeader) : 0));

                uint nr = 0;
                for (int i = 0; i < 256; ++i)
                {
                    uint n = Utilities.ReadUInt32BigEndianFromPointer(index + i);

                    if (n < nr)
                    {
                        throw GetExceptionForPackError("Index is non-monotonic");
                    }

                    nr = n;
                }

                switch (version)
                {
                    case 1:
                    {
                        // Total size:
                        // - 1024-byte fan-out table (256 entries of 4 bytes each)
                        // - nr records of 24 or 36 bytes: a 20- or 32-byte SHA and a 4-byte offset
                        // - the pack file's own 20/32-byte SHA
                        // - the 20/32-byte SHA checksum of the file
                        if (indexSize != 4 * 256 + (ulong)(this.OidSize + 4) * nr + (uint)this.OidSize * 2)
                        {
                            throw GetExceptionForPackError("Index is corrupted");
                        }

                        break;
                    }
                    case 2:
                    {
                        // Minimum size:
                        // - 8 bytes of header
                        // - 1024-byte fan-out table (256 entries of 4 bytes each)
                        // - nr SHAs of 20 or 32 bytes
                        // - nr 4-byte CRC values
                        // - nr 4-byte offsets
                        // - the packfile's 20/32-byte SHA
                        // - the 20/32-byte SHA checksum
                        // A table of 8-byte entries may follow the 4-byte offsets; it holds the offsets that exceed 2^31.
                        ulong minSize = 8u + 4u * 256u + (ulong)(this.OidSize + 4 + 4) * nr + (ulong)this.OidSize * 2;
                        ulong maxSize = minSize;

                        if (nr != 0)
                        {
                            maxSize += (ulong)(nr - 1) * 8;
                        }

                        if (indexSize < minSize || indexSize > maxSize)
                        {
                            throw GetExceptionForPackError("Wrong index size");
                        }

                        break;
                    }
                }

                this.ObjectCount = nr;
                this.IndexVersion = (int)version;
            }
            finally
            {
                map.SafeMemoryMappedViewHandle.ReleasePointer();
            }
        }
        catch
        {
            GitMetrics.RemoveMappedAllocation(map.Capacity);
            map.Dispose();
            throw;
        }

        this.indexAccessor = map;
    }

    [MemberNotNull(nameof(packAccessor))]
    private void PackOpen(bool requireIndex = true)
    {
        Debug.Assert(!requireIndex || this.indexAccessor != null);
        Debug.Assert(this.packAccessor == null);
        Debug.Assert(this.Lock.IsHeldByCurrentThread);

        var handle = File.OpenHandle(
            this.PackName,
            System.IO.FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);

        try
        {
            long size = RandomAccess.GetLength(handle);
            if (this.packSize == 0)
            {
                this.packSize = size;
            }
            else if (this.packSize != size)
            {
                throw new GitObjectDatabaseException("Invalid Pack File");
            }

            // Verify we recognize this pack file format
            uint signature, version, entryCount;

            InlineArray12<byte> inlineStack = default;
            Span<byte> buffer = inlineStack;
            RandomAccess.ReadExactly(handle, buffer, 0);

            signature = BinaryPrimitives.ReadUInt32BigEndian(buffer);
            version = BinaryPrimitives.ReadUInt32BigEndian(buffer.Slice(4));
            entryCount = BinaryPrimitives.ReadUInt32BigEndian(buffer.Slice(8));

            if (signature != PackSignature
                || version != 2
                || (requireIndex && this.ObjectCount != entryCount))
            {
                throw new GitObjectDatabaseException("Invalid Pack File");
            }

            if (requireIndex)
            {
                GitObjectID.IdByteArray indexChecksum = default, packChecksum = default;
                Span<byte> indexChecksumSpan = indexChecksum, packChecksumSpan = packChecksum;

                indexChecksumSpan = indexChecksumSpan.Slice(0, this.OidSize);
                packChecksumSpan = packChecksumSpan.Slice(0, this.OidSize);

                this.indexAccessor!.SafeMemoryMappedViewHandle.ReadSpan(
                    checked((ulong)this.indexAccessor.Capacity - (uint)this.OidSize * 2),
                    indexChecksumSpan);
                RandomAccess.ReadExactly(handle, packChecksumSpan, size - this.OidSize);

                if (!indexChecksumSpan.SequenceEqual(packChecksumSpan))
                {
                    throw new GitObjectDatabaseException("Invalid Pack File");
                }
            }

            using var mmf = MemoryMappedFile.CreateFromFile(
                handle,
                null,
                0,
                MemoryMappedFileAccess.Read,
                HandleInheritability.None,
                false);

            this.packAccessor = mmf.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
            GitMetrics.AddMappedAllocation(this.packAccessor.Capacity);

            Debug.Assert(this.packAccessor.Capacity == size);
        }
        catch
        {
            if (this.packAccessor != null)
            {
                // None of this may ever run, needs to be measured and tested.
                GitMetrics.RemoveMappedAllocation(this.packAccessor.Capacity);
                this.packAccessor.Dispose();
                this.packAccessor = null;
            }

            handle.Dispose();
            throw;
        }
    }

    private unsafe GitOdbPrefixResult FindOffset(
        in GitObjectID shortOid,
        ushort length,
        out GitObjectID foundId,
        out long offset)
    {
        ulong ofs_delta = 0;

        lock (this.Lock)
        {
            this.OpenLocked();

            if (this.indexAccessor == null)
            {
                throw new GitInternalException("this.indexAccessor was null!");
            }

            var view = this.indexAccessor;
            var viewHandle = view.SafeMemoryMappedViewHandle;

            byte* rawPointer = null;
            viewHandle.AcquirePointer(ref rawPointer);
            try
            {
                rawPointer += view.PointerOffset;

                byte* index = rawPointer;
                uint* level1_ofs = (uint*)index;

                if (this.IndexVersion > 1)
                {
                    level1_ofs += 2;
                    ofs_delta = 2;
                    index += 8;
                }

                if (shortOid.Id[0] + ofs_delta >= viewHandle.ByteLength)
                {
                    throw new GitInternalException("First byte of Oid out of bounds!");
                }

                index += 4 * 256;

                uint hi = Utilities.ReadUInt32BigEndianFromPointer(level1_ofs + shortOid.Id[0]);
                uint lo = shortOid.Id[0] == 0 ? 0 : Utilities.ReadUInt32BigEndianFromPointer(level1_ofs + (shortOid.Id[0] - 1));

                int oidSize = this.OidSize;

                int stride;
                if (this.IndexVersion > 1)
                {
                    stride = oidSize;
                }
                else
                {
                    stride = oidSize + 4;
                    index += 4;
                }

                (bool found, uint position) = GitPack.LookupIdInternal(
                    index,
                    stride,
                    lo,
                    hi,
                    shortOid.GetReadOnlyHashSpan());

                ReadOnlySpan<byte> current = default;
                if (found)
                {
                    current = new ReadOnlySpan<byte>(index + position * stride, oidSize);
                }
                else if (position < this.ObjectCount)
                {
                    current = new ReadOnlySpan<byte>(index + position * stride, oidSize);

                    found = GitObjectID.RawEqualsCompare(in shortOid, current, length);
                }

                if (found && length != this.OidHexSize && position + 1 < this.ObjectCount)
                {
                    // Check for ambiguity
                    var next = new ReadOnlySpan<byte>(index + (position + 1) * stride, oidSize);

                    if (GitObjectID.RawEqualsCompare(in shortOid, next, length))
                    {
                        foundId = default;
                        offset = 0;
                        return GitOdbPrefixResult.Ambiguous;
                    }
                }
                else if (!found)
                {
                    foundId = default;
                    offset = 0;
                    return GitOdbPrefixResult.NotFound;
                }

                offset = this.NthPackedObjectOffsetLocked(rawPointer, position);
                foundId = new GitObjectID(this.OidType, current);
                return GitOdbPrefixResult.Found;
            }
            finally
            {
                viewHandle.ReleasePointer();
            }
        }
    }

    private unsafe long NthPackedObjectOffsetLocked(byte* rawPointer, uint n)
    {
        byte* end = rawPointer + this.indexAccessor!.Capacity;

        byte* index = rawPointer + 256 * 4;

        int oidSize = this.OidSize;

        if (this.IndexVersion == 1)
        {
            uint value = *(uint*)(index + (oidSize + 4) * n);

            return BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness(value) : value;
        }

        checked
        {
            index += 8 + (nuint)this.ObjectCount * unchecked((uint)oidSize + 4);
        }

        int off32 = *(int*)checked(index + (nuint)4 * n);
        if (BitConverter.IsLittleEndian)
        {
            off32 = BinaryPrimitives.ReverseEndianness(off32);
        }

        if (off32 >= 0) // Is the most significant bit not set?
        {
            return off32;
        }

        checked
        {
            index += (nuint)this.ObjectCount * 4 + unchecked((nuint)(off32 & 0x7fffffff)) * 8;
        }

        // The entry has to end before the pack and index checksums at the end of the file.
        if (index + 8 > end - 2 * oidSize)
        {
            throw new GitInternalException("Index out of bounds!");
        }

        long value64 = unchecked((long)Utilities.ReadUInt64BigEndianFromPointer(index));

        if (value64 < 0)
        {
            throw GetExceptionForPackError("Index has a negative offset");
        }

        return value64;
    }

    private bool GetPackDependencyChain(
        ref ValueStack<PackChainElement> chain,
        long objectOffset,
        out GitPackCacheEntry? cachedOut,
        out long cachedOffset)
    {
        try
        {
            while (true)
            {
                var cached = this.Bases.Get(objectOffset);

                if (cached != null)
                {
                    cachedOut = cached;
                    cachedOffset = objectOffset;
                    return true;
                }

                PackChainElement element = default;
                element.BaseKey = objectOffset;
                element.Offset = objectOffset;

                (element.Size, element.Type) = this.UnpackHeader(ref element.Offset);

                if (element.Type is not Offset_Delta_Object and not REF_Delta_Object)
                {
                    chain.Push(element);
                    break;
                }

                long baseOffset = this.GetDeltaBase(ref element.Offset, element.Type, objectOffset);

                if (baseOffset < 0) // Lookup failed without throwing. Report failure.
                {
                    chain.Clear();
                    cachedOut = default;
                    cachedOffset = default;
                    return false;
                }

                chain.Push(element);

                objectOffset = baseOffset;
            }

            cachedOut = null;
            cachedOffset = default;
            return true;
        }
        catch
        {
            chain.Clear();
            throw;
        }
    }

    private static Exception GetExceptionForPackError(string message)
    {
        return new GitObjectDatabaseException($"Invalid pack file - {message}!");
    }

    private struct PackIndexHeader
    {
#pragma warning disable CS0649 // Field is never assigned to, and will always have its default value
        private uint _signature;
        private uint _version;
#pragma warning restore CS0649 // Field is never assigned to, and will always have its default value

        public uint Signature => BitConverter.IsLittleEndian
            ? BinaryPrimitives.ReverseEndianness(this._signature)
            : this._signature;

        public uint Version => BitConverter.IsLittleEndian
            ? BinaryPrimitives.ReverseEndianness(this._version)
            : this._version;
    }

    internal static bool TryParseObjectHeader(ReadOnlySpan<byte> data, out int consumed, out GitObjectType type, out long objectSize)
    {
        if (data.IsEmpty)
        {
            consumed = 0;
            type = default;
            objectSize = 0;
            return false;
        }

        byte c = data[0];
        type = (GitObjectType)((c >> 4) & 0b0111);

        long size = c & 0b1111;
        int shift = 4;

        int used = 1;

        while ((c & 0x80) != 0)
        {
            if (data.Length <= used)
            {
                consumed = 0;
                objectSize = 0;
                type = default;
                return false;
            }

            if (shift >= sizeof(long) * 8)
            {
                throw new GitObjectDatabaseException("Corrupted Packfile!");
            }

            c = data[used++];
            size |= (long)(c & 0x7f) << shift;
            shift += 7;
        }

        consumed = used;
        objectSize = size;
        return true;
    }
}