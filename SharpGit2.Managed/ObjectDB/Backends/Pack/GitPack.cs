using System.Buffers.Binary;
using System.Collections;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO.MemoryMappedFiles;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using CommunityToolkit.HighPerformance.Buffers;
using Mono.Unix.Native;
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
    public long size;
    public GitObjectType Type;
}

internal class GitPackCache
{
    public long MemoryUsed;
    public long MemoryLimit;
    public long UseCtr;
    public Lock Lock = new();
    public Dictionary<long, GitPackCacheEntry> Entries = new();
}

internal class GitPackEntry
{
    public long Offset;
    public GitObjectID Id;
    /// <summary>
    /// Formerly 'p'
    /// </summary>
    public GitPackFile PackFile;
}

internal sealed partial class GitPackFile : IDisposable, IEnumerable<GitObjectID>
{
    internal GitMWindowFile mwf;
    internal MemoryMappedFile IndexMap;
    internal Lock Lock;
    internal volatile int RefCount;

    internal uint ObjectCount;
    internal uint BadObjectCount;
    internal GitObjectID[] BadObjectIDs;
    
    internal GitObjectIDType OidType;
    internal ushort OidHexSize;
    internal ushort OidSize;
    internal bool PackLocal, PackKeep, HasCache;

    internal int IndexVersion;
    internal DateTime ModifiedTime;
    internal string PackName;

    private bool _disposed;

    public GitPackFile(string path, GitObjectIDType oidType)
    {
        throw new NotImplementedException();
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

    public (long size, GitObjectType type) UnpackHeader(ref GitMWindow currentWindow, ref long currentPosition)
    {
        throw new NotImplementedException();
    }

    public (long size, GitObjectType type) ResolveHeader(long offset)
    {
        throw new NotImplementedException();
    }

    public GitRawObject Unpack(ref long objectOffset)
    {
        throw new NotImplementedException();
    }

    public Stream OpenStream(long currentPosition)
    {
        throw new NotImplementedException();
    }

    public long GetDeltaBase(
        ref GitMWindow currentWindow,
        ref long currentPosition,
        GitObjectType type,
        long deltaObjectOffset)
    {
        throw new NotImplementedException();
    }

    public void Free(bool unlinkPackfile)
    {
        if (_disposed)
            return;

        throw new NotImplementedException();
        _disposed = true;
    }
    
    public void Dispose()
    {
        this.Free(false);
    }

    public GitOdbPrefixResult FindEntry(in GitObjectID shortId, ushort length, out GitPackEntry? entry)
    {
        throw new NotImplementedException();
    }

    public IEnumerator<GitObjectID> GetEnumerator()
    {
        throw new NotImplementedException();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return this.GetEnumerator();
    }

    public IEnumerable<(GitObjectID id, long offset)> EnumerateEntryOffsets()
    {
        throw new NotImplementedException();
    }
}

internal static class GitPack
{
    public static unsafe int LookupId(
        byte* idLookupTable,
        int stride,
        uint low,
        uint high,
        byte* idPrefix,
        GitObjectIDType oidType)
    {
        throw new NotImplementedException();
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

    
    internal readonly MemoryMappedFile IndexFile;
    internal readonly MemoryMappedViewAccessor IndexMap;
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
    internal readonly GitObjectIDType OidType;

    internal string FileName;

    public GitMultiPackIndexFile(string path, GitObjectIDType oidType)
    {
        this.OidType = oidType;
        try
        {
            this.IndexFile = MemoryMappedFile.CreateFromFile(path, FileMode.Open, null, 0 /*Map Everything*/, MemoryMappedFileAccess.Read);

            this.IndexMap = this.IndexFile.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read); // View everything
            
            this.ParseData();
        }
        catch
        {
            IndexMap?.Dispose();
            IndexFile?.Dispose();
            throw;
        }
    }
    
    public void Dispose()
    {
        IndexMap.Dispose();
        IndexFile.Dispose();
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
                ? BinaryPrimitives.ReverseEndianness(_signature)
                : _signature;
            set => _signature = BitConverter.IsLittleEndian
                ? BinaryPrimitives.ReverseEndianness(value)
                : value;
        }

        public uint PackFiles
        {
            readonly get => BitConverter.IsLittleEndian
                ? BinaryPrimitives.ReverseEndianness(_packFiles)
                : _packFiles;
            set => _packFiles = BitConverter.IsLittleEndian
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
        var oidSize = (uint)OidType.HashSize;

        var viewHandle = this.IndexMap.SafeMemoryMappedViewHandle;
        
        ulong size = viewHandle.ByteLength;

        if (size < (uint)sizeof(MultiPackIndexHeader) + oidSize)
            throw new GitObjectDatabaseException("Multi-pack index is too short!");
        
        byte* rawPointer = null;
        viewHandle.AcquirePointer(ref rawPointer);
        try
        {
            ref readonly var header = ref *(MultiPackIndexHeader*)rawPointer; // We must not write to any of this memory

            if (header.Signature != MidxSignature
                || header.Version != MidxVersion
                || header.ObjectIDVersion != MidxObjectIdVersion)
                throw new GitObjectDatabaseException("Unsupported multi-pack index version!");

            if (header.Chunks == 0)
                throw new GitObjectDatabaseException("No chunks in multi-pack index!");

            ulong lastChunkOffset = (uint)sizeof(MultiPackIndexHeader) + (1u + header.Chunks) * 12u;

            var checksumSize = oidSize;
            var trailerOffset = size - checksumSize;

            if (trailerOffset < lastChunkOffset)
            {
                throw new GitObjectDatabaseException("Wrong Index Size");
            }
            
            new ReadOnlySpan<byte>(rawPointer + trailerOffset, (int)checksumSize).CopyTo(Checksum);
            
            var chunkHeader = rawPointer + sizeof(MultiPackIndexHeader);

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
                ulong chunkOffset = ReadUInt64BigEndianPointer(chunkHeader + 4);
                
                Debug.Assert(lastChunkOffset > 0);
                if (chunkOffset < (uint)lastChunkOffset)
                    throw new GitObjectDatabaseException("Chunks are non-monotonic!");
                
                Debug.Assert(trailerOffset > 0);
                if (chunkOffset >= trailerOffset)
                    throw new GitObjectDatabaseException("Chunks extend beyond the trailer!");
                
                if (lastChunk != null)
                    lastChunk->Length = checked((uint)(chunkOffset - lastChunkOffset));

                lastChunkOffset = chunkOffset;

                switch (chunkId)
                {
                    case MidxPackFileNamesId:
                        chunkPackfileNames.Offset = (long)chunkOffset;
                        lastChunk = &chunkPackfileNames;
                        break;
                    case MidxOidFanoutId:
                        chunkOidFanout.Offset = (long)chunkOffset;
                        lastChunk = &chunkOidFanout;
                        break;
                    case MidxOidLookupId:
                        chunkOidLookup.Offset = (long)chunkOffset;
                        lastChunk = &chunkOidLookup;
                        break;
                    case MidxObjectOffsetsId:
                        chunkObjectOffsets.Offset = (long)chunkOffset;
                        lastChunk = &chunkObjectOffsets;
                        break;
                    case MidxObjectLargeOffsetsId:
                        chunkObjectLargeOffsets.Offset = (long)chunkOffset;
                        lastChunk = &chunkObjectLargeOffsets;
                        break;
                    default:
                        chunkUnknown.Offset = (long)chunkOffset;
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
            throw new GitObjectDatabaseException("Missing Packfile Names chunk!");
        
        if (chunkSize == 0)
            throw new GitObjectDatabaseException("Empty Packfile Names chunk!");

        if (chunkSize > int.MaxValue)
            throw new NotImplementedException($"Support for a pack file names chunk larger than {int.MaxValue} is currently not implemented.");
        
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
                throw new GitObjectDatabaseException("Index is non-monotonic!");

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
            return;

        if (chunk.Length % 8 != 0)
            throw new GitObjectDatabaseException("Malformed Large Object Offsets chunk!");
        
        this.LargeObjectOffsets = chunk.Offset;
        this.LargeObjectCount = (int)(chunk.Length / 8);
    }
    
    public GitOdbPrefixResult FindEntry(in GitObjectID id, ushort prefixLength, out GitMultiPackIndexEntry? entry)
    {
        int hashSize = OidType.HashSize;
        ArgumentOutOfRangeException.ThrowIfGreaterThan(prefixLength, hashSize);

        var viewHandle = this.IndexMap.SafeMemoryMappedViewHandle;
        
        byte* rawPointer = null;
        viewHandle.AcquirePointer(ref rawPointer);
        try
        {
            uint fanoutPosition = id.Id[0];
            uint hi = ReadUInt32BigEndianPointer(
                checked(rawPointer + (nuint)this.OidFanout + fanoutPosition * 4));
            uint lo = fanoutPosition == 0
                ? 0
                : ReadUInt32BigEndianPointer(
                    checked(rawPointer + (nuint)this.OidFanout + (fanoutPosition - 1) * 4));

            var oidLookupTable = rawPointer + OidLookup;
            var (found, position) = LookupIdInternal(
                oidLookupTable, hashSize, lo, hi, ((ReadOnlySpan<byte>)id.Id).Slice(0, hashSize));

            ReadOnlySpan<byte> current = default;
            if (found)
            {
                current = new ReadOnlySpan<byte>(
                    checked(oidLookupTable + (nuint)position * (uint)hashSize), hashSize);
            }
            else if (position < ObjectCount)
            {
                current = new ReadOnlySpan<byte>(
                    checked(oidLookupTable + (nuint)position * (uint)hashSize), hashSize);

                if (GitObjectID.RawEqualsCompare(in id, current, prefixLength))
                {
                    found = true;
                }
            }

            if (found && prefixLength != hashSize && position + 1 < ObjectCount)
            {
                ReadOnlySpan<byte> next = new ReadOnlySpan<byte>(
                    checked(oidLookupTable + ((nuint)position + 1) * (uint)hashSize), hashSize);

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

            byte* objectOffsets = checked(rawPointer + (nuint)ObjectOffsets + (nuint)position * 8);

            int packIndex = checked((int)ReadUInt32BigEndianPointer(objectOffsets));

            if (packIndex >= PackFileNames.Count)
                throw new InvalidDataException("Invalid index into the pack file names table!");

            long offset = ReadUInt32BigEndianPointer(objectOffsets + 4);

            if (LargeObjectOffsets != 0 && (offset & 0x80000000) != 0)
            {
                uint largeObjectOffsetsPosition = (uint)(offset & 0x7fffffff);

                if (largeObjectOffsetsPosition >= LargeObjectCount)
                    throw new InvalidDataException("Invalid index into the large object offsets table!");

                byte* largeObjectOffsetsIndex =
                    checked(rawPointer + LargeObjectOffsets + largeObjectOffsetsPosition * 8);

                offset = checked((long)ReadUInt64BigEndianPointer(largeObjectOffsetsIndex));
            }

            entry = new GitMultiPackIndexEntry
            {
                Id = new GitObjectID(OidType, current),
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

        if ((stat.st_mode & FilePermissions.S_IFMT) != FilePermissions.S_IFREG
            || stat.st_size != this.IndexMap.Capacity)
        {
            return true;
        }

        Span<byte> checksum = stackalloc byte[OidType.HashSize];
        int read = RandomAccess.Read(handle, checksum, stat.st_size - checksum.Length);

        if (read != checksum.Length)
            return true;

        Debug.Assert(checksum.Length <= Unsafe.SizeOf<ChecksumStruct>());
        var currentChecksum = MemoryMarshal.CreateReadOnlySpan(
            ref Unsafe.As<ChecksumStruct, byte>(ref this.Checksum),
            checksum.Length);

        return !checksum.SequenceEqual(currentChecksum);
    }

    private static (bool exactMatch, uint index) LookupIdInternal(
        byte* oidLookup, int stride, uint lo, uint hi, ReadOnlySpan<byte> idPrefix)
    {
        while (lo < hi)
        {
            uint mi = (lo + hi) / 2;

            var current = new ReadOnlySpan<byte>(
                checked(oidLookup + (nuint)mi * (uint)stride), idPrefix.Length);
            int cmp = current.SequenceCompareTo(idPrefix);
            
            if (cmp == 0)
            {
                return (true, mi);
            }

            if (cmp > 0)
                hi = mi;
            else
                lo = mi + 1;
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
                throw new ArgumentOutOfRangeException(nameof(oidType));
            
            this.PackDirectory = Path.GetFullPath(packDirectory);
            this.OidType = oidType;
        }

        public void Add(string indexPath)
        {
            indexPath = GitRepository.PrettifyPath(indexPath, this.PackDirectory);
            var pack = GitMWindow.GetPack(indexPath, this.OidType);
            this.Packs.Add(pack!);
        }

        public void Write(Action<ReadOnlySpan<byte>> writeCallback)
        {
            var header = new MultiPackIndexHeader()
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

                writeCallback(data);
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
                    relativeIndex = relativeIndex.Replace('\\', '/');

                const string dotPack = ".pack";
                const string dotIdx = ".idx";

                if (relativeIndex.Length <= dotPack.Length || !relativeIndex.EndsWith(dotPack))
                {
                    throw new GitObjectDatabaseException($"Invalid Packfile name: '{pack.PackName}'");
                }

                Span<byte> destination = buffer.GetSpan(utf8Encoding.GetMaxByteCount(relativeIndex.Length));
                
                // copy everything except the ".pack" at the end
                int written = utf8Encoding.GetBytes(relativeIndex.AsSpan(0, relativeIndex.Length - dotPack.Length), destination);
                
                // Copy ".idx" to replace the extension
                written += utf8Encoding.GetBytes(dotIdx, destination[written..]);
                
                // Null terminate
                destination[written++] = 0;
                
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
            
            var fanout = objectEntries.Keys.Select(id => id.Id[0])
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
                    fanout[i - 1] = BinaryPrimitives.ReverseEndianness(last);
            }
            
            if (BitConverter.IsLittleEndian)
                fanout[^1] = BinaryPrimitives.ReverseEndianness(fanout[^1]);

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
                    largeOffsets.Add(BitConverter.IsLittleEndian ? (ulong)BinaryPrimitives.ReverseEndianness(other.offset) : (ulong)other.offset);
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

            var written2 = hashContext.GetHashAndReset(checksum);
            
            Debug.Assert(written2 == oidSize);
            
            writeCallback(checksum.Slice(0, written2));
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            foreach (var pack in this.Packs)
            {
                pack.PutPack();
            }
            this.Packs.Clear();
            
            _disposed = true;
        }
    }
}

internal sealed class GitMultiPackIndexEntry
{
    public GitObjectID Id;
    public long Offset;
    public int PackIndex;
}