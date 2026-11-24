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

internal sealed class GitPackFile : IDisposable, IEnumerable<GitObjectID>, IReadGated
{
    private static readonly Lock CacheLock = new();
    private static readonly Dictionary<string, WeakReference<GitPackFile>> PackCache = new();

    /// <summary>
    /// The packs open in the process and their reference counts, for tests.
    /// </summary>
    internal static List<(string Name, int RefCount)> GetCachedPacks()
    {
        lock (CacheLock)
        {
            List<(string Name, int RefCount)> packs = [];

            foreach (var (name, reference) in PackCache)
            {
                if (reference.TryGetTarget(out var pack))
                {
                    packs.Add((name, pack.RefCount));
                }
            }

            return packs;
        }
    }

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
        if (!path.EndsWith(".idx", StringComparison.Ordinal))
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

    /// <summary>
    /// The longest chain of deltas which is followed. Git creates chains of at most 4095 deltas.
    /// </summary>
    internal const int MaxDeltaChainDepth = 4096;

    // Read from GitOptions.DisablePackKeepFileChecks
    internal static bool DisablePackKeepFileChecks => GitOptions.DisablePackKeepFileChecks;

    public string PackName { get; }

    private long packSize, indexSize;

    // Written under Lock, but read without it by Open(). Being volatile makes what was set up before an accessor was assigned
    // (ObjectCount, IndexVersion, ...) visible to whoever sees the accessor, which plain fields don't guarantee on weaker memory models.
    private volatile MemoryMappedViewAccessor? packAccessor;
    private GitDelta.Merger? spareMerger;
    private volatile bool packOnly;
    private volatile MemoryMappedViewAccessor? indexAccessor;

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
    internal readonly DateTime ModifiedTime;
    internal Dictionary<GitObjectID, GitPackEntry> IndexCache = new();

    internal DateTime LastFreshen;

    private volatile bool disposed;
    private volatile bool deleteOnRelease;

    // Everything that reads from the mapped files is inside of this gate. Free() closes it, and what is mapped is only
    // unmapped once the last reader has left, so a read which is under way is never cut off.
    private ReadGate readGate;

    internal GitPackFile(string path, GitObjectIDType oidType)
    {
        ArgumentNullException.ThrowIfNull(path);

        const string dotIdx = ".idx";

        if (path.Length < dotIdx.Length)
        {
            throw new FileNotFoundException("Invalid Pack File path!");
        }

        this.PackName = path;

        if (path.EndsWith(dotIdx, StringComparison.Ordinal))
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

    /// <summary>
    /// Frees the pack, which can't be used afterwards. Reads which are under way still finish, and the files are
    /// released once the last of them is done.
    /// </summary>
    public void Free(bool deletePackFile)
    {
        if (Interlocked.Exchange(ref this.disposed, true))
        {
            return;
        }

        this.deleteOnRelease = deletePackFile;

        if (this.readGate.Close())
        {
            this.ReleaseResources();
        }
    }

    /// <summary>Lets the pack be used until the lease is disposed, and keeps it from being released until then.</summary>
    /// <exception cref="ObjectDisposedException">The pack was freed, and no read of it is under way.</exception>
    internal ReadLease Enter()
    {
        if (!this.readGate.TryEnter())
        {
            throw new ObjectDisposedException(nameof(GitPackFile));
        }

        return new ReadLease(this);
    }

    /// <summary>Like <see cref="Enter"/>, but reports a freed pack instead of throwing.</summary>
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
            this.ReleaseResources();
        }
    }

    private void ReleaseResources()
    {
        bool deletePackFile = this.deleteOnRelease;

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

    // Iterators can't keep a pointer across a yield, so the mapping is pinned once for the whole enumeration and the
    // address is carried as an nint, which the helpers below turn back into a pointer for each entry.
    private static nint AcquireBase(MemoryMappedViewAccessor view)
    {
        unsafe
        {
            byte* rawPointer = null;
            view.SafeMemoryMappedViewHandle.AcquirePointer(ref rawPointer);
            return (nint)rawPointer;
        }
    }

    private unsafe GitObjectID ReadId(nint basePointer, nuint position)
    {
        return new GitObjectID(this.OidType, new ReadOnlySpan<byte>((byte*)basePointer + position, this.OidSize));
    }

    public IEnumerator<GitObjectID> GetEnumerator()
    {
        using var lease = this.Enter();
        var view = this.OpenIndex();
        uint objectCount = this.ObjectCount;
        nuint initialOffset = (nuint)(this.IndexVersion > 1 ? Unsafe.SizeOf<PackIndexHeader>() : 0) + 256 * 4;
        initialOffset += (nuint)checked((nint)view.PointerOffset);

        if (this.IndexVersion is not (1 or 2))
        {
            throw new GitInternalException("Invalid index version was allowed to be opened!");
        }

        nuint stride = this.IndexVersion == 1 ? (nuint)this.OidSize + 4 : this.OidSize;
        nuint idStart = initialOffset + (this.IndexVersion == 1 ? 4u : 0u);

        nint basePointer = AcquireBase(view);
        try
        {
            for (uint i = 0; i < objectCount; ++i)
            {
                yield return this.ReadId(basePointer, idStart + i * stride);
            }
        }
        finally
        {
            view.SafeMemoryMappedViewHandle.ReleasePointer();
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();

    private unsafe long ReadEntryOffsetV1(nint basePointer, nuint position)
    {
        return Utilities.ReadUInt32BigEndianFromPointer((byte*)basePointer + position);
    }

    private unsafe long ReadEntryOffsetV2(nint basePointer, nuint offsetTable, nuint largeOffsetTable, nuint upperBound, uint i)
    {
        byte* rawPointer = (byte*)basePointer;
        int offset32 = Utilities.ReadInt32BigEndianFromPointer(rawPointer + offsetTable + (nuint)i * 4);

        if (offset32 >= 0)
        {
            return offset32;
        }

        int index = offset32 & 0x7fffffff;

        if (largeOffsetTable + (nuint)index * sizeof(long) >= upperBound)
            throw new InvalidDataException("Pack Index data was corrupted! (Has an out of bounds read)");

        long offset = (long)Utilities.ReadUInt64BigEndianFromPointer(rawPointer + largeOffsetTable + (nuint)index * sizeof(long));

        if (offset < 0)
            throw new InvalidDataException("Pack Index data was corrupted! (Has a negative offset)");

        return offset;
    }

    public IEnumerable<(long offset, GitObjectID id)> EnumerateEntryOffsets()
    {
        using var lease = this.Enter();
        var view = this.OpenIndex();
        nuint initialOffset = (nuint)(this.IndexVersion > 1 ? Unsafe.SizeOf<PackIndexHeader>() : 0) + 256 * 4;
        initialOffset += (nuint)checked((nint)view.PointerOffset);

        uint objectCount = this.ObjectCount;

        if (this.IndexVersion is not (1 or 2))
        {
            throw new GitInternalException("Invalid index version was allowed to be opened!");
        }

        bool v1 = this.IndexVersion == 1;
        nuint oidSize = this.OidSize;
        nuint idTable = initialOffset,
            offsetTable = initialOffset + oidSize * objectCount + (nuint)4 * objectCount,
            largeOffsetTable = offsetTable + 4 * objectCount,
            upperBound = (nuint)view.Capacity - oidSize * 2 - (sizeof(long) - 1);

        nint basePointer = AcquireBase(view);
        try
        {
            for (uint i = 0; i < objectCount; ++i)
            {
                long offset;
                GitObjectID id;

                if (v1)
                {
                    nuint entry = initialOffset + i * (oidSize + 4);
                    offset = this.ReadEntryOffsetV1(basePointer, entry);
                    id = this.ReadId(basePointer, entry + 4);
                }
                else
                {
                    id = this.ReadId(basePointer, idTable + i * oidSize);
                    offset = this.ReadEntryOffsetV2(basePointer, offsetTable, largeOffsetTable, upperBound, i);
                }

                yield return (offset, id);
            }
        }
        finally
        {
            view.SafeMemoryMappedViewHandle.ReleasePointer();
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
        using var lease = this.Enter();
        var view = this.OpenCore();

        ValueStack<PackChainElement> chain = new(64);
        GitDelta.Merger? merger = null;

        try
        {
            if (!this.TryPrepareUnpack(view, ref chain, objectOffset, throwIfBaseMissing, out type, out long size, out long baseOffset, out merger))
            {
                return false;
            }

            if (merger != null)
            {
                using var baseStream = OpenCompressedStream(view, baseOffset, size);

                merger.Apply(baseStream, writer);
            }
            else
            {
                InflateEntry(view, baseOffset, size, writer);
            }

            return true;
        }
        finally
        {
            chain.Dispose();

            if (merger != null)
            {
                this.ReturnMerger(merger);
            }
        }
    }

    /// <summary>
    /// Opens a stream over the contents of an object, without reading all of it into memory when that can be avoided.
    /// </summary>
    /// <remarks>
    /// The stream keeps the pack's mapping alive until it is disposed, even if the pack is freed meanwhile.
    /// Objects which are deltas of a large base are streamed only if the deltas read the base in order, as the base
    /// can't be read from a compressed stream any other way. Otherwise the base is copied to memory or a temporary file first.
    /// </remarks>
    public bool TryOpenObjectStream(
        long objectOffset,
        out GitObjectType type,
        out long size,
        [NotNullWhen(true)] out Stream? stream)
    {
        using var lease = this.Enter();
        var view = this.OpenCore();

        ValueStack<PackChainElement> chain = new(64);
        Stream? baseStream = null;
        GitDelta.Merger? merger = null;

        try
        {
            if (!this.TryPrepareUnpack(view, ref chain, objectOffset, true, out type, out size, out long baseOffset, out merger))
            {
                stream = null;
                return false;
            }

            baseStream = OpenCompressedStream(view, baseOffset, size, pinMapping: true);

            if (merger == null)
            {
                stream = baseStream;
                baseStream = null;
                return true;
            }

            size = merger.ExpectedOutputSize;

            var owned = merger;
            stream = merger.OpenReadStream(baseStream, leaveOpen: false, onDisposed: () => this.ReturnMerger(owned));

            // The stream owns both now.
            baseStream = null;
            merger = null;
            return true;
        }
        finally
        {
            baseStream?.Dispose();
            chain.Dispose();

            if (merger != null)
            {
                this.ReturnMerger(merger);
            }
        }
    }

    /// <summary>
    /// Resolves the chain of an object, finds its base object and, if it is a delta, merges the chain into a merger.
    /// </summary>
    /// <param name="size">The size of the base object. For a delta this is the size the merged deltas expect as input.</param>
    /// <param name="baseOffset">Where the base object's compressed data starts.</param>
    /// <param name="merger">The merged deltas, or null if the object isn't a delta. Owned by the caller, even if this method throws.</param>
    /// <param name="view">The mapping of the pack.</param>
    /// <param name="chain">Receives the chain of deltas; disposed by this method.</param>
    /// <param name="objectOffset">Where the object starts in the pack.</param>
    /// <param name="throwIfBaseMissing">Whether a missing base object of a thin pack throws, rather than returning <see langword="false"/>.</param>
    /// <param name="type">The type of the object.</param>
    private bool TryPrepareUnpack(
        MemoryMappedViewAccessor view,
        ref ValueStack<PackChainElement> chain,
        long objectOffset,
        bool throwIfBaseMissing,
        out GitObjectType type,
        out long size,
        out long baseOffset,
        out GitDelta.Merger? merger)
    {
        type = default;
        size = 0;
        baseOffset = 0;
        merger = null;

        if (!this.GetPackDependencyChain(view, ref chain, objectOffset))
        {
            if (!throwIfBaseMissing)
            {
                return false;
            }

            throw new GitObjectDatabaseException("Unable to unpack object!");
        }

        var element = chain.Pop();
        type = element.Type;
        size = element.Size;

        switch (type)
        {
            case GitObjectType.Commit:
            case GitObjectType.Tree:
            case GitObjectType.Blob:
            case GitObjectType.Tag:
                baseOffset = element.Offset;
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
            merger = Interlocked.Exchange(ref this.spareMerger, null) ?? new GitDelta.Merger();

            if (chain.TryPop(out element))
            {
                this.AddCompressedDelta(view, merger, element.Offset, element.Size);

                if (merger.ExpectedInputSize != size)
                {
                    throw new InvalidDataException("Delta input size does not match expected base size!");
                }

                while (chain.TryPop(out element))
                {
                    this.AddCompressedDelta(view, merger, element.Offset, element.Size);
                }
            }
        }

        return true;
    }

    private void ReturnMerger(GitDelta.Merger merger)
    {
        merger.Reset();
        Interlocked.CompareExchange(ref this.spareMerger, merger, null);
    }

    private void AddCompressedDelta(MemoryMappedViewAccessor view, GitDelta.Merger merger, long currentPosition, long elementSize)
    {
        using var stream = OpenCompressedStream(view, currentPosition, elementSize);

        merger.AddDelta(stream);

        // The stream enforces the size as well, but only for what is read from it
        if (merger.LastDeltaByteSize != elementSize)
        {
            throw GetSizeMismatchException();
        }
    }

    /// <summary>The most output asked for in one step of <see cref="InflateEntry"/>.</summary>
    private const int InflateChunkSize = 81920;

    /// <summary>
    /// Inflates the zlib data starting at <paramref name="position"/> straight from the mapping into <paramref name="writer"/>.
    /// The data must inflate to exactly <paramref name="size"/> bytes, and the zlib stream must end properly, checksum included.
    /// </summary>
    /// <remarks>The caller must be inside of the read gate.</remarks>
    private static unsafe void InflateEntry(MemoryMappedViewAccessor view, long position, long size, IBufferWriter<byte> writer)
    {
        // The position comes from the pack data, so it can't be trusted to be inside of the mapping.
        if ((ulong)position >= (ulong)view.Capacity)
        {
            throw GetExceptionForPackError("Object offset is out of bounds");
        }

        var handle = view.SafeMemoryMappedViewHandle;
        byte* pointer = null;
        handle.AcquirePointer(ref pointer);

        try
        {
            using var decoder = new ZLibDecoder();

            byte* next = pointer + view.PointerOffset + position;
            long available = view.Capacity - position;
            long remaining = size;

            while (true)
            {
                // One byte more than is still expected is always asked for. ZLibDecoder doesn't read anything when it has
                // nowhere to write, not even the checksum at the end, and the spare byte catches data that is too long.
                int wanted = remaining < InflateChunkSize ? (int)remaining + 1 : InflateChunkSize;
                Span<byte> destination = writer.GetSpan(wanted);
                if (destination.Length > wanted)
                {
                    destination = destination[..wanted];
                }

                // Spans can't cover more than int.MaxValue bytes, so a larger rest of the pack is read through a sliding window.
                var source = new ReadOnlySpan<byte>(next, (int)Math.Min(available, int.MaxValue));

                var status = decoder.Decompress(source, destination, out int consumed, out int written);

                next += consumed;
                available -= consumed;

                if (written > remaining)
                {
                    throw GetSizeMismatchException();
                }

                writer.Advance(written);
                remaining -= written;

                switch (status)
                {
                    case OperationStatus.Done:
                        if (remaining != 0)
                        {
                            throw GetSizeMismatchException();
                        }

                        return;
                    case OperationStatus.DestinationTooSmall:
                        break;
                    case OperationStatus.NeedMoreData:
                        if (available == 0)
                        {
                            throw GetExceptionForPackError("Compressed object data ends prematurely");
                        }

                        break;
                    default:
                        throw GetExceptionForPackError("Compressed object data is corrupt");
                }
            }
        }
        finally
        {
            handle.ReleasePointer();
        }
    }

    public Stream OpenStream(long position)
    {
        using var lease = this.Enter();

        // The stream outlives the lease, so it holds the mapping itself.
        return OpenCompressedStream(this.OpenCore(), position, -1, pinMapping: true);
    }

    /// <summary>Opens a stream over the contents of the zlib stream at <paramref name="position"/>. See <see cref="GitMappedInflateStream"/>.</summary>
    /// <param name="size">The size the contents must have, or -1 if it isn't known.</param>
    /// <param name="pinMapping">
    /// Keeps the mapping alive until the stream is disposed, even if the pack is freed meanwhile.
    /// Otherwise the mapping is only held for the duration of each read, which is enough for a read that finishes before the pack is freed.
    /// </param>
    /// <param name="view">The mapping of the pack.</param>
    /// <param name="position">Where the zlib stream starts.</param>
    private static GitMappedInflateStream OpenCompressedStream(MemoryMappedViewAccessor view, long position, long size, bool pinMapping = false)
    {
        // The position comes from the pack data, so it can't be trusted to be inside of the mapping.
        if ((ulong)position >= (ulong)view.Capacity)
        {
            throw GetExceptionForPackError("Object offset is out of bounds");
        }

        return new GitMappedInflateStream(view, position, view.Capacity, size, pinMapping, GitInflateSource.PackEntry);
    }

    public (long size, GitObjectType type) UnpackHeader(ref long currentPosition)
    {
        using var lease = this.Enter();

        return this.UnpackHeader(this.OpenCore(), ref currentPosition);
    }

    private unsafe (long size, GitObjectType type) UnpackHeader(MemoryMappedViewAccessor view, ref long currentPosition)
    {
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
        using var lease = this.Enter();
        var view = this.OpenCore();

        long currentPosition = offset;

        (long size, var type) = this.UnpackHeader(view, ref currentPosition);

        long resultSize;
        if (type is Offset_Delta_Object or REF_Delta_Object)
        {
            long baseOffset = this.GetDeltaBase(view, ref currentPosition, type, offset);

            using (var stream = OpenCompressedStream(view, currentPosition, size))
            {
                (_, resultSize) = GitDelta.ReadHeaderFromStream(stream);
            }

            for (int depth = 1; ; ++depth)
            {
                if (depth > MaxDeltaChainDepth)
                {
                    throw GetExceptionForPackError("Delta chain is too deep, or loops back onto itself");
                }

                currentPosition = baseOffset;
                (_, type) = this.UnpackHeader(view, ref currentPosition);

                if (type is Offset_Delta_Object or REF_Delta_Object)
                {
                    baseOffset = this.GetDeltaBase(view, ref currentPosition, type, baseOffset);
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

    public long GetDeltaBase(ref long currentPosition, GitObjectType type, long deltaObjectOffset)
    {
        using var lease = this.Enter();

        return this.GetDeltaBase(this.OpenCore(), ref currentPosition, type, deltaObjectOffset);
    }

    private unsafe long GetDeltaBase(MemoryMappedViewAccessor map, ref long currentPosition, GitObjectType type, long deltaObjectOffset)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(deltaObjectOffset);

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

    /// <summary>
    /// Maps the pack if that wasn't done yet.
    /// </summary>
    /// <returns>
    /// The view of the pack. Use this, and not the field, for what follows: <see cref="Free"/> clears the field, but a view
    /// which was already obtained keeps its memory valid for as long as it is being read from.
    /// </returns>
    internal MemoryMappedViewAccessor Open()
    {
        using var lease = this.Enter();

        return this.OpenCore();
    }

    /// <summary>Maps the pack, and its index, if that wasn't done yet. The caller must be inside of the read gate.</summary>
    private MemoryMappedViewAccessor OpenCore()
    {
        // The pack is opened last, so seeing it means everything else has been published as well.
        var pack = this.packAccessor;
        if (pack != null && (this.indexAccessor != null || this.packOnly))
            return pack;

        lock (this.Lock)
        {
            if (this.packOnly)
            {
                if (this.packAccessor == null)
                {
                    this.PackOpen(false);
                }

                return this.packAccessor;
            }

            this.OpenLocked();

            return this.packAccessor;
        }
    }

    /// <summary>
    /// Maps the index and the pack if that wasn't done yet. The caller must be inside of the read gate.
    /// </summary>
    /// <returns>The view of the index. See <see cref="Open"/> for how to use it.</returns>
    private MemoryMappedViewAccessor OpenIndex()
    {
        // Same order as in OpenCore()
        var pack = this.packAccessor;
        var index = this.indexAccessor;
        if (pack != null && index != null)
            return index;

        lock (this.Lock)
        {
            this.OpenLocked();

            return this.indexAccessor;
        }
    }

    /// <summary>
    /// Makes this pack file usable without an index, for a pack which is still being indexed.
    /// Objects can only be found by their offset, and by their ID for those in <see cref="IndexCache"/>.
    /// </summary>
    internal void OpenPackOnly()
    {
        using var lease = this.Enter();

        lock (this.Lock)
        {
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

        // Once mapped the index is only read, so looking things up doesn't need the lock.
        using var lease = this.Enter();
        var view = this.OpenIndex();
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

            offset = NthPackedObjectOffset(view, rawPointer, position);
            foundId = new GitObjectID(this.OidType, current);
            return GitOdbPrefixResult.Found;
        }
        finally
        {
            viewHandle.ReleasePointer();
        }
    }

    private unsafe long NthPackedObjectOffset(MemoryMappedViewAccessor view, byte* rawPointer, uint n)
    {
        byte* end = rawPointer + view.Capacity;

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
        MemoryMappedViewAccessor view,
        ref ValueStack<PackChainElement> chain,
        long objectOffset)
    {
        try
        {
            while (true)
            {
                PackChainElement element = default;
                element.Offset = objectOffset;

                (element.Size, element.Type) = this.UnpackHeader(view, ref element.Offset);

                if (element.Type is not Offset_Delta_Object and not REF_Delta_Object)
                {
                    chain.Push(element);
                    break;
                }

                long baseOffset = this.GetDeltaBase(view, ref element.Offset, element.Type, objectOffset);

                if (baseOffset < 0) // Lookup failed without throwing. Report failure.
                {
                    chain.Clear();
                    return false;
                }

                chain.Push(element);

                // A delta based on an object ID can be based on itself, directly or through other deltas, which an offset can't.
                if (chain.Count > MaxDeltaChainDepth)
                {
                    throw GetExceptionForPackError("Delta chain is too deep, or loops back onto itself");
                }

                objectOffset = baseOffset;
            }

            return true;
        }
        catch
        {
            chain.Clear();
            throw;
        }
    }

    internal static GitObjectDatabaseException GetExceptionForPackError(string message)
    {
        return new GitObjectDatabaseException($"Invalid pack file - {message}!");
    }

    internal static GitObjectDatabaseException GetSizeMismatchException()
    {
        return new GitObjectDatabaseException(
            "Pack object uncompressed size does not match recorded size! (Potential file corruption)");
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