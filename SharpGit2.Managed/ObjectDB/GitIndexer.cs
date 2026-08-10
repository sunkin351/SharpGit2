using System.Buffers.Binary;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.IO.Hashing;
using System.IO.MemoryMappedFiles;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Security.Cryptography;

using CommunityToolkit.HighPerformance;

using SharpGit2.Managed.Internal;
using SharpGit2.Managed.ObjectDB.Backends.Pack;

namespace SharpGit2.Managed.ObjectDB;

[SuppressMessage("ReSharper", "LocalVariableHidesMember")]
public sealed class GitIndexer : IDisposable
{
    private const GitObjectType Offset_Delta_Object = GitPackFile.Offset_Delta_Object,
        REF_Delta_Object = GitPackFile.REF_Delta_Object;

    private FileStream packStream;

    private bool parsedHeader,
        packCommitted,
        haveStream,
        haveDelta,
        doFsync,
        doVerify;
    private readonly GitObjectIDType oidType;
    private GitPackHeader packHeader;
    private UnixFileMode mode;
    private long readPackPosition;
    private uint processedObjects;
    private GitObjectType entryType;
    //private GitPackFileStream stream;
    private uint objectCount;
    private List<Entry> objects = [];
    internal List<DeltaInfo> deltas = [];
    private readonly uint[] fanout = new uint[256];
    private IncrementalHash hashContext;
    private GitObjectID.IdByteArray checksum;
    private string? name;
    private readonly GitIndexerProgressCallback? progressCallback;
    private readonly byte[] objectBuffer = new byte[1024 * 8];

    private readonly Dictionary<GitObjectID, GitObjectID> expectedOids = [];

    private GitObjectDatabase? odb;

    private GitObjectID.IdByteArray inBuffer;
    private int inBufferLength;
    private IncrementalHash trailer;
    private bool disposed = false;

    public GitIndexer(string prefix, UnixFileMode mode, GitObjectDatabase? odb, GitIndexerProgressCallback? progress, bool doVerify = true, GitObjectIDType oidType = GitObjectIDType.SHA1)
    {
        const string suffix = "pack";

        if (!Enum.IsDefined(oidType))
            throw new ArgumentOutOfRangeException(nameof(oidType));

        this.oidType = oidType;
        this.odb = odb;
        this.progressCallback = progress;
        this.mode = mode == default ? Constants.PackFileMode : mode;

        string? tmpPath = null;
        try
        {
            var hashName = oidType.GetHashAlgorithmName();

            this.hashContext = IncrementalHash.CreateHash(hashName);
            this.trailer = IncrementalHash.CreateHash(hashName);

            this.doVerify = doVerify;

            if (GitRepository.FSyncGitDir)
                this.doFsync = true;

            string path = Path.Combine(Path.GetFullPath(prefix), suffix);

            tmpPath = path;

            this.packStream = FileSystemHelpers.MakeAndOpenTemporary(ref tmpPath, this.mode, FileOptions.RandomAccess);
        }
        catch
        {
            this.hashContext?.Dispose();
            this.trailer?.Dispose();

            if (this.packStream != null)
            {
                this.packStream.Dispose();

                Debug.Assert(tmpPath != null);

                FileSystemHelpers.p_unlink(tmpPath);
            }

            throw;
        }
    }
    
    public void Dispose()
    {
        if (this.disposed)
            return;

        this.disposed = true;

        this.hashContext.Dispose();
        this.trailer.Dispose();

        string path = this.packStream.Name;

        this.packStream.Dispose();

        try
        {
            File.Delete(path);
        }
        catch (FileNotFoundException)
        {
        }
    }

    internal string Name => this.name;

    public void Append(ReadOnlySpan<byte> data, ref GitIndexerProgress stats)
    {
        this.AppendToPack(data);

        this.HashPartially(data);

        if (!this.parsedHeader)
        {
            if (this.packStream.Length < Unsafe.SizeOf<GitPackHeader>())
            {
                return;
            }

            this.packHeader = this.ParseHeader();
            this.parsedHeader = true;
            this.objectCount = BinaryPrimitives.ReverseEndianness(this.packHeader.HeaderEntries);
            this.readPackPosition = Unsafe.SizeOf<GitPackHeader>();

            Debug.Assert(GitOptions.MaxPackObjects <= int.MaxValue);

            uint totalObjects = this.objectCount <= GitOptions.MaxPackObjects ? this.objectCount : throw new GitIndexerException("Too many objects!");

            this.objects.EnsureCapacity(int.CreateSaturating(totalObjects));
            this.deltas.EnsureCapacity((int)(totalObjects / 2));

            stats.ReceivedObjects = 0;
            stats.LocalObjects = 0;
            stats.TotalDeltas = 0;
            stats.IndexedDeltas = 0;
            stats.IndexedObjects = 0;
            stats.TotalObjects = totalObjects;

            this.progressCallback?.Invoke(in stats);
        }

        while (this.processedObjects < this.objectCount)
        {
            if (!this.ReadStreamObject(ref stats))
                break;
        }
    }

    public void Commit(ref GitIndexerProgress stats)
    {
        if (!this.parsedHeader)
            throw new InvalidDataException("Incomplete pack header!");

        int checksumSize = this.oidType.HashSize;

        var flags = this.oidType switch
        {
            GitObjectIDType.SHA1 => GitFileBuffer.Flags.HashSHA1,
            GitObjectIDType.SHA256 => GitFileBuffer.Flags.HashSHA256,
            _ => throw new UnreachableException()
        };

        long expectedEnd = this.readPackPosition + checksumSize;
        long end = this.packStream.Length;
        if (expectedEnd != end)
        {
            throw new InvalidDataException(
                expectedEnd < end
                ? "Unexpected data at the end of the pack!"
                : "Missing Trailer at the end of the pack!");
        }

        this.packStream.Seek(-checksumSize, SeekOrigin.End);

        GitObjectID.IdByteArray inlineArray = default;
        Span<byte> buffer = ((Span<byte>)inlineArray)[..checksumSize];

        this.packStream.ReadExactly(buffer);

        Debug.Assert(buffer.SequenceEqual(((Span<byte>)this.inBuffer)[..checksumSize]));

        byte[] hash = this.trailer.GetCurrentHash();

        Debug.Assert(hash.Length == buffer.Length);

        if (!buffer.SequenceEqual(hash))
        {
            throw new InvalidDataException("Pack file trailer mismatch!");
        }

        stats.TotalDeltas = stats.TotalObjects - stats.IndexedObjects;

        throw new NotImplementedException();
    }

    internal void SetFSync(bool doFsync) => this.doFsync = doFsync;

    private void AppendToPack(ReadOnlySpan<byte> data)
    {
        this.packStream.Seek(0, SeekOrigin.End);
        this.packStream.Write(data);
    }

    private void WriteAt(ReadOnlySpan<byte> data, long offset)
    {
        this.packStream.Position = offset;
        this.packStream.Write(data);
    }

    private void HashPartially(ReadOnlySpan<byte> data)
    {
        int oidSize = this.oidType.HashSize;
        Span<byte> inBuffer = ((Span<byte>)this.inBuffer)[..oidSize];

        if (data.Length >= oidSize)
        {
            if (this.inBufferLength > 0)
            {
                this.trailer.AppendData(inBuffer[..this.inBufferLength]);
            }

            this.trailer.AppendData(data[..^oidSize]);

            data[^oidSize..].CopyTo(inBuffer);
            this.inBufferLength = oidSize;
            return;
        }

        if (this.inBufferLength + data.Length <= oidSize)
        {
            data.CopyTo(((Span<byte>)this.inBuffer)[this.inBufferLength..]);
            this.inBufferLength += data.Length;
            return;
        }

        int toKeep = oidSize - data.Length,
            toExpel = this.inBufferLength - toKeep;

        this.trailer.AppendData(inBuffer[..toExpel]);

        inBuffer.Slice(toExpel, toKeep).CopyTo(inBuffer);
        data.CopyTo(inBuffer.Slice(toKeep));
        this.inBufferLength += data.Length - toExpel;

        Debug.Assert(this.inBufferLength <= oidSize);
    }

    private GitPackHeader ParseHeader()
    {
        this.packStream.Position = 0;
        var header = this.packStream.Read<GitPackHeader>(); // CommunityToolkit.HighPerformance extension

        if (BinaryPrimitives.ReverseEndianness(header.HeaderSignature) != GitPackFile.PackSignature)
        {
            throw new InvalidDataException("Wrong pack signature");
        }

        if (!Constants.SupportedPackVersion((int)BinaryPrimitives.ReverseEndianness(header.HeaderVersion)))
        {
            throw new NotSupportedException("Unsupported pack version");
        }

        return header;
    }

    private bool ReadStreamObject(ref GitIndexerProgress stats)
    {
        var packStream = this.packStream;
        long entryStart = this.readPackPosition;
        long fileLength = packStream.Length;

        if (fileLength <= entryStart + this.oidType.HashSize)
        {
            return false;
        }

        packStream.Position = entryStart;

        Span<byte> buffer = this.objectBuffer.AsSpan(0, 32);
        buffer.Clear();

        int read = packStream.ReadAtLeast(buffer, 32, false);

        Debug.Assert(read >= 0);

        if (!GitPackFile.TryParseObjectHeader(
            buffer.Slice(0, read),
            out int consumed,
            out var type,
            out long size))
        {
            return false;
        }

        Debug.Assert((uint)consumed < 16);

        switch (type)
        {
            case REF_Delta_Object:
            {
                long newPosition = packStream.Position + (consumed + this.oidType.HashSize - read);

                if (newPosition > fileLength)
                    return false;

                packStream.Position = newPosition;
                break;
            }
            case Offset_Delta_Object:
            {
                ReadOnlySpan<byte> input = buffer.Slice(consumed, 16);
                int idx;
                if (Vector128.IsHardwareAccelerated) // Special vector index-of
                {
                    // Vector128<byte> is 16 elements long, and we do not expect the length of a variable-length number to go beyond that.
                    idx = Vector128.IndexOfWhereAllBitsSet(Vector128.LessThan(Vector128.Create(input), Vector128.Create((byte)128)));
                }
                else
                {
                    idx = input.IndexOfAnyInRange((byte)0, (byte)127);
                }

                if ((uint)idx >= 9)
                {
                    throw new InvalidDataException("Pack delta offset too large!");
                }

                if (idx + 1 >= read - consumed)
                {
                    return false;
                }

                long newPosition = packStream.Position - (read - (consumed + idx + 1));
                packStream.Position = newPosition;
                break;
            }
            default:
            {
                packStream.Position -= read - consumed;

                // Prime the hash context with the object header
                int written = GitObjectDatabase.FormatObjectHeader(buffer, size, type);

                this.hashContext.Reset();
                this.hashContext.AppendData(buffer[..written]);

                break;
            }
        }

        if (packStream.Position >= packStream.Length)
            return false;

        long actualSize = 0, nextPosition;

        try
        {
            buffer = this.objectBuffer;

            using var zstream = new ZLibStream(packStream, CompressionMode.Decompress, leaveOpen: true);

            if (type is Offset_Delta_Object or REF_Delta_Object)
            {
                while ((read = zstream.Read(buffer)) > 0)
                {
                    actualSize += read;
                }
            }
            else
            {
                while ((read = zstream.Read(buffer)) > 0)
                {
                    actualSize += read;

                    this.hashContext.AppendData(buffer[..read]);
                }
            }

            nextPosition = packStream.Position - Utilities.GetExcessRead(zstream);
        }
        catch (EndOfStreamException)
        {
            return false;
        }

        if (actualSize != size)
        {
            throw new InvalidDataException("Decompressed object size does not match expected size!");
        }

        long position = this.readPackPosition;

        packStream.Position = position;
        uint crc = Utilities.GetCrc32ForStream(packStream, nextPosition - position);

        if (type is Offset_Delta_Object or REF_Delta_Object)
        {
            this.deltas.Add(new DeltaInfo() { Offset = this.readPackPosition, Crc32 = crc });
        }
        else
        {
            Entry entry = default;

            entry.Offset = position;

            this.hashContext.GetHashAndReset(entry.Oid.Id);
            entry.Oid.IdType = this.oidType;
            entry.Crc32 = crc;

            this.objects.Add(entry);

            for (int i = entry.Oid.Id[0]; i < this.fanout.Length; ++i)
            {
                this.fanout[i] += 1;
            }

            stats.IndexedObjects += 1;
        }

        this.readPackPosition = nextPosition;
        this.processedObjects += 1;
        return true;
    }

    private void ResolveDeltas(ref GitIndexerProgress stats)
    {
        bool progressed, nonnull;
        while (this.deltas.Count > 0)
        {
            progressed = false;
            nonnull = false;

            for (int i = 0; i < this.deltas.Count; ++i)
            {
                var delta = this.deltas[i];

                if (delta.Offset == 0)
                    continue;

                nonnull = true;




                this.deltas[i] = default;
            }


            if (!nonnull)
                break;

            if (!progressed)
            {
                this.FixThinPack();
            }
        }
    }

    private void FixThinPack()
    {

    }

    internal struct DeltaInfo
    {
        public long Offset;
        public uint Crc32;
    }

    private struct Entry
    {
        public GitObjectID Oid;
        public uint Crc32;
        public long Offset;
    }
}