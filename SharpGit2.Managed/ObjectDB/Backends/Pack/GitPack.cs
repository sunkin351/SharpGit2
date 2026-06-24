using System.Buffers;
using System.Buffers.Binary;
using System.Collections;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.IO.MemoryMappedFiles;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

using CommunityToolkit.HighPerformance.Buffers;

using Microsoft.Win32.SafeHandles;

using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.ObjectDB.Backends.Pack;

internal delegate void GitPackForeachEntryOffsetCallback(in GitObjectID id, long offset);

internal struct GitPackHeader
{
    public uint HeaderSignature;
    public uint HeaderVersion;
    public uint HeaderEntries;
}

internal struct GitPackIdxHeader
{
    public uint IdxSignature;
    public uint IdxVersion;
}

internal sealed class GitPackCacheEntry
{
    public long LastUsage;
    public volatile int RefCount;
    public GitRawObject Raw;
}

internal struct PackChainElement
{
    public long BaseKey;
    public long Offset;
    public long Size;
    public GitObjectType Type;
}

internal sealed class GitPackCache
{
    public readonly Lock Lock = new();
    public readonly Dictionary<long, GitPackCacheEntry> Entries = new();
    public long MemoryUsed;
    public long MemoryLimit = Constants.PackCacheMemoryLimit;
    public long UseCtr;
    
    public GitPackCacheEntry? Get(long offset)
    {
        lock (this.Lock)
        {
            if (this.Entries.TryGetValue(offset, out var entry))
            {
                Interlocked.Increment(ref entry.RefCount);
                return entry;
            }
        }

        return null;
    }

    public bool Add(long baseKey, GitRawObject rawObj)
    {
        var entry = new GitPackCacheEntry()
        {
            RefCount = 1,
            Raw = rawObj
        };

        lock (this.Lock)
        {
            return this.Entries.TryAdd(baseKey, entry);
        }
    }
}

internal struct GitPackEntry
{
    /// <summary>
    /// Formerly 'p'
    /// </summary>
    public GitPackFile PackFile;
    public long Offset;
    public GitObjectID Id;
}

internal sealed partial class GitPackFile : IDisposable, IEnumerable<GitObjectID>
{
    internal const UnixFileMode FileMode = UnixFileMode.OtherRead | UnixFileMode.GroupRead | UnixFileMode.UserRead;
    internal const uint PackSignature = 0x5041434b; // "PACK"
    internal const int PackVersion = 2;
    internal const uint PackIdxSignature = 0xff744f63;

    internal static bool DisablePackKeepFileChecks { get; set; } = false;

    internal GitMWindowFile MWindowFile { get; } = new();
    internal MemoryMappedViewAccessor? IndexMap { get; private set; }
    internal Lock Lock { get; } = new();
    internal volatile int RefCount;

    internal uint ObjectCount;
    internal uint BadObjectCount;
    internal ImmutableArray<GitObjectID> BadObjectIDs = ImmutableArray<GitObjectID>.Empty;

    internal GitObjectIDType OidType;
    internal readonly ushort OidHexSize;
    internal readonly ushort OidSize;
    internal bool PackLocal, PackKeep, HasCache;

    internal int IndexVersion;
    internal DateTime ModifiedTime;
    internal Dictionary<GitObjectID, GitPackEntry> IndexCache = new();
    internal string PackName;

    internal GitPackCache Bases;

    internal DateTime LastFreshen;

    private volatile bool _disposed;

    public GitPackFile(string? path, GitObjectIDType oidType)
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

        this.MWindowFile.Size = stat.st_size;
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

    public void Free(bool unlinkPackFile)
    {
        if (Interlocked.Exchange(ref this._disposed, true))
        {
            return;
        }

        lock (this.Lock)
        {
            if (this.MWindowFile.File != null)
            {
                this.MWindowFile.FreeAll();
                this.MWindowFile.File.Dispose();
                this.MWindowFile.File = null;
            }

            long capacity = this.IndexMap.Capacity;
            this.IndexMap.Dispose();

            GitMetrics.RemoveMappedAllocation(capacity);

            if (unlinkPackFile)
            {
                File.Delete(this.PackName);
            }
        }
    }

    public void Dispose()
    {
        this.Free(false);
    }

    public partial void PutPack();

    public static long ObjectHeader(ReadOnlySpan<byte> header, GitObjectType type)
    {
        throw new NotImplementedException();
    }

    public static string Name(string path)
    {
        throw new NotImplementedException();
    }

    public (long size, GitObjectType type) UnpackHeader(ref GitMWindow? currentWindow, ref long currentPosition)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        MemoryMappedViewAccessor @base;
        uint left;

        lock (this.Lock)
        {
            lock (this.MWindowFile.Lock)
            {
                if (this.MWindowFile.File == null)
                {
                    this.OpenLocked();
                }

                @base = this.MWindowFile.Open(ref currentWindow!, currentPosition, this.OidSize, out left);
            }
        }

        (long used, long size, var type) = UnpackHeaderOne(@base, left);

        GitMWindow.Close(ref currentWindow);

        currentPosition += used;

        return (size, type);
    }

    private static unsafe (long used, long size, GitObjectType type) UnpackHeaderOne(
        MemoryMappedViewAccessor view,
        uint length)
    {
        byte* rawPointer = null;
        view.SafeMemoryMappedViewHandle.AcquirePointer(ref rawPointer);
        try
        {
            rawPointer += view.PointerOffset;

            byte c = rawPointer[0];
            var type = (GitObjectType)((c >> 4) & 7);
            long size = c & 15;
            int shift = 4;

            int used = 1;

            while ((c & 0x80) != 0)
            {
                if (length <= used)
                {
                    throw new GitObjectDatabaseException("Buffer too small!");
                }

                if (shift >= sizeof(long) * 8)
                {
                    throw new GitObjectDatabaseException("Corrupted Packfile!");
                }

                c = rawPointer[used++];
                size += (c & 0xf7) << shift;
                shift += 7;
            }

            return (used, size, type);
        }
        finally
        {
            view.SafeMemoryMappedViewHandle.ReleasePointer();
        }
    }

    public (long size, GitObjectType type) ResolveHeader(long offset)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        GitMWindow? currentWindow = null;
        long currentPosition = offset;

        (long size, var type) = this.UnpackHeader(ref currentWindow, ref currentPosition);

        if (type is GitObjectType.Offset_Delta or GitObjectType.REF_Delta)
        {
        }

        throw new NotImplementedException();
    }

    public GitRawObject Unpack(ref long objectOffset)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        lock (this.Lock)
        {
            lock (this.MWindowFile.Lock)
            {
                if (this.MWindowFile.File == null)
                {
                    this.OpenLocked();
                }
            }
        }

        ValueCollections.ValueStack<PackChainElement> chain = new(64);

        GitPackCacheEntry? cached = null;
        try
        {
            long currentPosition = objectOffset;
            
            if (!this.GetPackDependencyChain(ref chain, currentPosition, out cached, out objectOffset))
            {
                throw new GitObjectDatabaseException("Unable to unpack object!");
            }

            GitRawObject obj = new();
            GitObjectType baseType;
            PackChainElement element = default;
            
            if (cached != null)
            {
                obj = cached.Raw;
                baseType = obj.Type;
            }
            else
            {
                element = chain.Pop();
                baseType = element.Type;
            }

            switch (baseType)
            {
                case GitObjectType.Commit:
                case GitObjectType.Tree:
                case GitObjectType.Blob:
                case GitObjectType.Tag:
                    if (cached == null)
                    {
                        GitMWindow? currentWindow = null;
                        currentPosition = element.Offset;

                        try
                        {
                            obj = this.UnpackCompressed(ref currentWindow, ref currentPosition, element.Size, element.Type);
                        }
                        finally
                        {
                            GitMWindow.Close(ref currentWindow);
                        }
                        
                        baseType = element.Type;
                    }

                    break;
                case GitObjectType.Offset_Delta or GitObjectType.REF_Delta:
                    throw new GitObjectDatabaseException("Pack Dependency Chain ends in a delta!");
                default:
                    throw new GitObjectDatabaseException("Invalid Pack File type in header!");
            }

            if (cached != null && chain.Count == 1)
            {
                Interlocked.Decrement(ref cached.RefCount);
                return obj;
            }

            bool save = chain.Count > 0;

            while (chain.TryPop(out element))
            {
                if (cached == null)
                {
                    this.Bases.Add(element.BaseKey, obj);
                }

                currentPosition = element.Offset;
                GitMWindow? currentwindow = null;
                GitRawObject delta, @base;

                try
                {
                    delta = this.UnpackCompressed(ref currentwindow, ref currentPosition, element.Size, element.Type);
                }
                finally
                {
                    GitMWindow.Close(ref currentwindow);
                }

                @base = obj;

                using (var destination = new ArrayPoolBufferWriter<byte>())
                {
                    GitDelta.Apply(@base.Data.AsSpan(), delta.Data.AsSpan(), destination);

                    obj = new GitRawObject() { Type = baseType, Data = [..destination.WrittenSpan] };
                }

                if (cached != null)
                {
                    Interlocked.Decrement(ref cached.RefCount);
                    cached = null;
                }
            }

            if (save)
            {
                objectOffset = currentPosition;
            }

            return obj;
        }
        finally
        {
            chain.Dispose();

            if (cached != null)
            {
                Interlocked.Decrement(ref cached.RefCount);
                cached = null;
            }
        }
    }

    private GitRawObject UnpackCompressed(ref GitMWindow? currentWindow, ref long currentPosition, long elementSize, GitObjectType elementType)
    {
        int size = checked((int)(ulong)elementSize);

        byte[] buffer = ArrayPool<byte>.Shared.Rent(checked(size + 1));
        try
        {
            using (var mappedStream = this.MWindowFile.File!.CreateViewStream(currentPosition, 0, MemoryMappedFileAccess.Read))
            using (var zstream = new DeflateStream(mappedStream, CompressionMode.Decompress))
            {
                int read = zstream.ReadAtLeast(buffer, size + 1, false);

                if (read != elementSize)
                {
                    throw new GitObjectDatabaseException("Pack object uncompressed size does not match recorded size! (Potential file corruption)");
                }

                currentPosition += mappedStream.Position - Utilities.GetExcessRead(zstream);
            }

            return new GitRawObject()
            {
                Data = [..buffer.AsSpan(0, size)],
                Type = elementType
            };
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public Stream OpenStream(long currentPosition)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        throw new NotImplementedException();
    }

    public unsafe long GetDeltaBase(
        ref GitMWindow currentWindow,
        ref long currentPosition,
        GitObjectType type,
        long deltaObjectOffset)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        ArgumentOutOfRangeException.ThrowIfNegative(deltaObjectOffset);

        var baseInfo = this.OpenWindow(ref currentWindow!, currentPosition, out uint left);

        if (baseInfo == null)
        {
            throw new GitObjectDatabaseException("File too small!");
        }

        byte* rawPointer = null;
        baseInfo.SafeMemoryMappedViewHandle.AcquirePointer(ref rawPointer);
        try
        {
            rawPointer += baseInfo.PointerOffset;
            long baseOffset;

            if (type == GitObjectType.Offset_Delta)
            {
                uint used = 0;
                byte c = rawPointer[used++];
                ulong unsignedBaseOffset = (uint)c & 127;

                while ((c & 128) != 0)
                {
                    if (left <= used)
                    {
                        throw new GitObjectDatabaseException("Buffer is too small!");
                    }

                    c = rawPointer[used++];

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
                currentPosition += used;
            }
            else if (type == GitObjectType.REF_Delta)
            {
                var baseOid = new GitObjectID(this.OidType, new ReadOnlySpan<byte>(rawPointer, this.OidSize));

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
            baseInfo.SafeMemoryMappedViewHandle.ReleasePointer();
        }
    }

    [SuppressMessage("ReSharper", "ForCanBeConvertedToForeach")]
    public GitOdbPrefixResult FindEntry(in GitObjectID shortId, ushort length, out GitPackEntry entry)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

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

    public IEnumerator<GitObjectID> GetEnumerator()
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        throw new NotImplementedException();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return this.GetEnumerator();
    }

    public IEnumerable<(GitObjectID id, long offset)> EnumerateEntryOffsets()
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        throw new NotImplementedException();
    }

    private void OpenLocked()
    {
        this.IndexOpenLocked();

        var mwf = this.MWindowFile;

        if (mwf.File != null)
        {
            return;
        }

        var handle = File.OpenHandle(this.PackName, System.IO.FileMode.Open, FileAccess.Read);

        try
        {
            long size = RandomAccess.GetLength(handle);
            if (mwf.Size == 0)
            {
                mwf.Size = size;
            }
            else if (mwf.Size != size)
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
                || this.ObjectCount != entryCount)
            {
                throw new GitObjectDatabaseException("Invalid Pack File");
            }

            GitObjectID.IdByteArray indexChecksum = default, packChecksum = default;
            Span<byte> indexChecksumSpan = indexChecksum, packChecksumSpan = packChecksum;

            indexChecksumSpan = indexChecksumSpan.Slice(0, this.OidSize);
            packChecksumSpan = packChecksumSpan.Slice(0, this.OidSize);

            this.IndexMap.SafeMemoryMappedViewHandle.ReadSpan(
                checked((ulong)this.IndexMap.Capacity - (uint)this.OidSize * 2),
                indexChecksumSpan);
            RandomAccess.ReadExactly(handle, packChecksumSpan, size - this.OidSize);

            if (!indexChecksumSpan.SequenceEqual(packChecksumSpan))
            {
                throw new GitObjectDatabaseException("Invalid Pack File");
            }

            mwf.File = MemoryMappedFile.CreateFromFile(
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

        try
        {
            mwf.Register();
        }
        catch
        {
            mwf.File.Dispose();
            mwf.File = null;
            throw;
        }
    }

    [MemberNotNull(nameof(IndexMap))]
    private void IndexOpenLocked()
    {
        if (this.IndexVersion >= 0)
        {
            Debug.Assert(this.IndexMap != null);
            return;
        }

        const string dotPack = ".pack", dotIdx = ".idx";

        string packName = this.PackName;
        Debug.Assert(packName.Length > dotPack.Length && Path.GetExtension(packName.AsSpan()).SequenceEqual(dotPack));

        string idxName = Path.ChangeExtension(packName, dotIdx);

        this.IndexCheckedLocked(idxName);
    }

    private unsafe void IndexCheckedLocked(string path)
    {
        MemoryMappedViewAccessor map;
        ulong indexSize;

        using (var mappedFile = MemoryMappedFile.CreateFromFile(
                   path,
                   System.IO.FileMode.Open,
                   null,
                   0,
                   MemoryMappedFileAccess.Read))
        {
            indexSize = checked((ulong)GetCapacity(mappedFile.SafeMemoryMappedFileHandle));

            if (indexSize < 4 * 256 + (ulong)this.OidSize * 2)
            {
                throw new GitObjectDatabaseException($"Invalid pack index '{path}'");
            }

            map = this.IndexMap = mappedFile.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
        }

        try
        {
            GitMetrics.AddMappedAllocation(map.Capacity);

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
                    uint n = index[i];
                    if (BitConverter.IsLittleEndian)
                    {
                        n = BinaryPrimitives.ReverseEndianness(n);
                    }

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
                            maxSize += (nr - 1) * 8;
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
            // Ensure consistent state on failure.

            // Need to test if this runs when a memory access violation occurs,
            // or determine if it should in such a scenario
            long capacity = map.Capacity;
            map.Dispose();
            this.IndexMap = null;
            GitMetrics.RemoveMappedAllocation(capacity);
            throw;
        }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_capacity")]
    private static extern ref readonly long GetCapacity(SafeMemoryMappedFileHandle handle);

    private MemoryMappedViewAccessor OpenWindow(ref GitMWindow? currentWindow, long offset, out uint left)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);

        lock (this.Lock)
        {
            lock (this.MWindowFile.Lock)
            {
                if (this.MWindowFile.File == null)
                {
                    this.OpenLocked();
                }

                // Packfiles end with a hash of their contents, so an offset landing inside that trailing hash is meaningless,
                // and GitMWindow.Contains() would never match it. Offsets landing in that region are therefore rejected.
                // Negative offsets are rejected as well, since they mean the value wrapped around.
                ArgumentOutOfRangeException.ThrowIfGreaterThan(offset, this.MWindowFile.Size - this.OidSize);

                return this.MWindowFile.Open(ref currentWindow, offset, this.OidSize, out left);
            }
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

            if (this.IndexMap == null)
            {
                throw new GitInternalException("this.IndexMap was null!");
            }

            var view = this.IndexMap;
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

                uint hi = level1_ofs[shortOid.Id[0]];
                uint lo = shortOid.Id[0] == 0 ? 0 : level1_ofs[shortOid.Id[0] - 1];

                if (BitConverter.IsLittleEndian)
                {
                    hi = BinaryPrimitives.ReverseEndianness(hi);
                    lo = BinaryPrimitives.ReverseEndianness(lo);
                }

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
        byte* end = rawPointer + this.IndexMap!.Capacity;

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

        if (index >= end - 8)
        {
            throw new GitInternalException("Index out of bounds!");
        }

        long value64 = *(long*)index;
        return BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness(value64) : value64;
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="chain"></param>
    /// <param name="objectOffset"></param>
    /// <param name="cachedOut"></param>
    /// <param name="cachedOffset"></param>
    /// <returns>
    /// <see langword="true"/> if the chain is complete,
    /// <see langword="false"/> if any element of the chain was not found in this pack.
    /// </returns>
    private bool GetPackDependencyChain(
        ref ValueCollections.ValueStack<PackChainElement> chain,
        long objectOffset,
        out GitPackCacheEntry? cachedOut,
        out long cachedOffset)
    {
        GitMWindow? currentWindow = null;

        try
        {
            while (true)
            {
                var cached = this.Bases.Get(objectOffset);

                if (cached != null)
                {
                    cachedOut = cached;
                    cachedOffset = objectOffset;
                    break;
                }

                PackChainElement element = default;
                element.Offset = objectOffset;

                (element.Size, GitObjectType type) = this.UnpackHeader(ref currentWindow, ref element.Offset);

                element.BaseKey = objectOffset;
                element.Type = type;
            
                if (type is not GitObjectType.Offset_Delta and not GitObjectType.REF_Delta)
                {
                    chain.Push(element);
                    break;
                }

                long baseOffset;

                try
                {
                    baseOffset = this.GetDeltaBase(ref currentWindow, ref element.Offset, type, objectOffset);
                }
                finally
                {
                    GitMWindow.Close(ref currentWindow);
                }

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

    private struct PackHeader
    {
        public uint Signature;
        public uint Version;
        public uint Entries;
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
}

internal static class GitPack
{
    internal static unsafe (bool exactMatch, uint index) LookupIdInternal(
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
}

internal sealed unsafe class GitMultiPackIndexFile : IDisposable
{
    private const uint MidxSignature = 0x4d494458; // "MIDX"
    private const int MidxVersion = 1;
    private const int MidxObjectIdVersion = 1;

    private const uint MidxPackFileNamesId = 0x504e414d; // "PNAM"
    private const uint MidxOidFanoutId = 0x4f494446; // "OIDF"
    private const uint MidxOidLookupId = 0x4f49444c; // "OIDL"
    private const uint MidxObjectOffsetsId = 0x4f4f4646; // "OOFF"
    private const uint MidxObjectLargeOffsetsId = 0x4c4f4646; // "LOFF"


    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint ReadUInt32BigEndianPointer(void* location)
    {
        var value = Unsafe.ReadUnaligned<uint>(location);
        return BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness(value) : value;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong ReadUInt64BigEndianPointer(void* location)
    {
        var value = Unsafe.ReadUnaligned<ulong>(location);
        return BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness(value) : value;
    }


    internal MemoryMappedFile IndexFile { get; }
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

    private bool _disposed;

    public GitMultiPackIndexFile(string path, GitObjectIDType oidType)
    {
        this.OidType = oidType;
        try
        {
            this.IndexFile = MemoryMappedFile.CreateFromFile(
                path,
                FileMode.Open,
                null,
                0 /*Map Everything*/,
                MemoryMappedFileAccess.Read);

            this.IndexMap = this.IndexFile.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read); // View everything

            this.ParseData();
        }
        catch
        {
            this.IndexMap?.Dispose();
            this.IndexFile?.Dispose();
            throw;
        }

        GitMetrics.AddMappedAllocation(this.IndexMap.Capacity);
    }

    public void Dispose()
    {
        if (this._disposed)
        {
            return;
        }

        GitMetrics.RemoveMappedAllocation(this.IndexMap.Capacity);
        this.IndexMap.Dispose();
        this.IndexFile.Dispose();
        this._disposed = true;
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
            set =>
                this._signature = BitConverter.IsLittleEndian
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
                uint chunkId = ReadUInt32BigEndianPointer(chunkHeader);
                long chunkOffset = checked((long)ReadUInt64BigEndianPointer(unchecked(chunkHeader + 4)));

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
            throw new NotImplementedException($"Support for a pack file names chunk larger than {int.MaxValue} is currently not implemented.");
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

            if (name.Length <= dotIdx.Length || !name.EndsWith(dotIdx))
            {
                throw new GitObjectDatabaseException("Non-.idx packfile name!");
            }

            if (name.AsSpan().IndexOfAny(['/', '\\']) >= 0)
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
            uint n = ReadUInt32BigEndianPointer(oidFanout + i);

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
        int hashSize = this.OidType.HashSize;
        ArgumentOutOfRangeException.ThrowIfGreaterThan(prefixLength, hashSize);

        var viewHandle = this.IndexMap.SafeMemoryMappedViewHandle;

        byte* rawPointer = null;
        viewHandle.AcquirePointer(ref rawPointer);
        try
        {
            uint fanoutPosition = id.Id[0];
            uint hi = ReadUInt32BigEndianPointer(checked(rawPointer + (nuint)this.OidFanout + fanoutPosition * 4));
            uint lo = fanoutPosition == 0
                ? 0
                : ReadUInt32BigEndianPointer(checked(rawPointer + (nuint)this.OidFanout + (fanoutPosition - 1) * 4));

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

            if (found && prefixLength != hashSize && position + 1 < this.ObjectCount)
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

            int packIndex = checked((int)ReadUInt32BigEndianPointer(objectOffsets));

            if (packIndex >= this.PackFileNames.Count)
            {
                throw new InvalidDataException("Invalid index into the pack file names table!");
            }

            long offset = ReadUInt32BigEndianPointer(objectOffsets + 4);

            if (this.LargeObjectOffsets != 0 && (offset & 0x80000000) != 0)
            {
                uint largeObjectOffsetsPosition = (uint)(offset & 0x7fffffff);

                if (largeObjectOffsetsPosition >= this.LargeObjectCount)
                {
                    throw new InvalidDataException("Invalid index into the large object offsets table!");
                }

                byte* largeObjectOffsetsIndex =
                    checked(rawPointer + this.LargeObjectOffsets + largeObjectOffsetsPosition * 8);

                offset = checked((long)ReadUInt64BigEndianPointer(largeObjectOffsetsIndex));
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
        int oidSize = this.OidType.HashSize;
        uint count = this.ObjectCount;

        using var view = this.IndexFile.CreateViewAccessor(this.OidLookup, (long)count * oidSize, MemoryMappedFileAccess.Read);
        var viewHandle = view.SafeMemoryMappedViewHandle;
        long pointerOffset = view.PointerOffset;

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
            var pack = GitMWindow.GetPack(indexPath, this.OidType);
            this.Packs.Add(pack!);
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

            offset += (long)objectEntries.Count * 12;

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
            using ValueCollections.ValueList<ulong> largeOffsets = [];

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
                pack.PutPack();
            }

            this.Packs.Clear();

            this._disposed = true;
        }
    }
}

internal sealed class GitMultiPackIndexEntry
{
    public GitObjectID Id;
    public long Offset;
    public int PackIndex;
}