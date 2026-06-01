using System.Buffers.Binary;
using System.Collections;
using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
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
    private const int ObjectIdVersion = 1;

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
    internal GitObjectIDType OidType;

    internal string FileName;

    public GitMultiPackIndexFile(string path, GitObjectIDType oidType)
    {
        OidType = oidType;
        try
        {
            IndexFile = MemoryMappedFile.CreateFromFile(path, FileMode.Open, null, 0 /*Map Everything*/, MemoryMappedFileAccess.Read);

            IndexMap = IndexFile.CreateViewAccessor(); // View everything
            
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
    private readonly struct MultiPackIndexHeader
    {
        private readonly uint _signature;
        public readonly byte Version;
        public readonly byte ObjectIDVersion;
        public readonly byte Chunks;
        public readonly byte BaseMidxFiles;
        private readonly uint _packFiles;

        public uint Signature => BitConverter.IsLittleEndian
            ? BinaryPrimitives.ReverseEndianness(_signature)
            : _signature;
        
        public uint PackFiles => BitConverter.IsLittleEndian
            ? BinaryPrimitives.ReverseEndianness(_packFiles)
            : _packFiles;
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
            var header = (MultiPackIndexHeader*)rawPointer;

            if (header->Signature != MidxSignature
                || header->Version != MidxVersion
                || header->ObjectIDVersion != ObjectIdVersion)
                throw new GitObjectDatabaseException("Unsupported multi-pack index version!");

            if (header->Chunks == 0)
                throw new GitObjectDatabaseException("No chunks in multi-pack index!");

            ulong lastChunkOffset = (uint)sizeof(MultiPackIndexHeader) + (1u + header->Chunks) * 12u;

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
            
            for (int i = 0; i < header->Chunks; ++i, chunkHeader += 12)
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
            
            this.ParsePackFileNames(rawPointer, header->PackFiles, in chunkPackfileNames);

            this.ParseOidFanout(rawPointer, in chunkOidFanout);
            
            this.ParseOidLookup(rawPointer, in chunkOidLookup);
            
            this.ParseObjectOffsets(rawPointer, in chunkObjectOffsets);
            
            this.ParseLargeObjectOffsets(rawPointer, in chunkObjectLargeOffsets);
        }
        finally
        {
            viewHandle.ReleasePointer();
        }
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
            throw new NotImplementedException($"A pack file names chunk larger than {int.MaxValue} is currently not implemented.");
        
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
            
            if (name.Length <= ".idx".Length || !name.EndsWith(".idx"))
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

    [InlineArray(GitObjectID.MaxByteSizeConst)]
    public struct ChecksumStruct
    {
        public byte Element;
    }
}

internal sealed class GitMultiPackIndexEntry
{
    public GitObjectID Id;
    public long Offset;
    public int PackIndex;
}