using System.Buffers;
using System.Collections;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.IO.Enumeration;
using System.Runtime.CompilerServices;

using Mono.Unix;
using Mono.Unix.Native;

using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.ObjectDB.Backends.Loose;

internal sealed class GitOdbLooseBackend : IGitObjectDatabaseBackend
{
    private GitObjectDatabaseLooseBackendOptions options;
    private readonly ushort oidHexSize;
    private readonly string objectsDirectory;
    private volatile bool disposed;

    public GitOdbLooseBackend(string objectsDir, in GitObjectDatabaseLooseBackendOptions options)
    {
        this.options = options;

        if (this.options.CompressionLevel < 0)
            this.options.CompressionLevel = 1;

        if (this.options.DirectoryMode == 0)
            this.options.DirectoryMode = Constants.ObjectsDirMode;

        if (this.options.FileMode == 0)
            this.options.FileMode = Constants.ObjectsFileMode;

        this.objectsDirectory = objectsDir;

        this.oidHexSize = (ushort)this.options.ObjectIdType.HexSize;
        this.Database = null!;
    }
    
    public void Dispose()
    {
        this.disposed = true;
    }

    private static readonly EnumerationOptions _options = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = true,
        MaxRecursionDepth = 1
    };

    private FileSystemEnumerable<GitObjectID>.FindTransform? transform;
    private FileSystemEnumerable<GitObjectID>.FindPredicate? shouldRecurse;
    private FileSystemEnumerable<GitObjectID>.FindPredicate? shouldInclude;

    public IEnumerator<GitObjectID> GetEnumerator()
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        var transformCallback = this.transform ??= (ref entry) =>
        {
            Span<char> nameBuffer = stackalloc char[GitObjectID.MaxHexSize];

            Debug.Assert(Path.GetFileName(entry.Directory).Length == 2);

            Path.GetFileName(entry.Directory).CopyTo(nameBuffer);
            entry.FileName.CopyTo(nameBuffer[2..]);

            return GitObjectID.Parse(nameBuffer.Slice(0, this.oidHexSize), this.options.ObjectIdType);
        };

        var shouldRecursePred = this.shouldRecurse ??= (ref entry) =>
        {
            return entry.Directory.Length == entry.RootDirectory.Length
                && entry.FileName is { Length: 2 } name
                && char.IsAsciiHexDigit(name[0])
                && char.IsAsciiHexDigit(name[1]);
        };

        var shouldIncludePred = this.shouldInclude ??= (ref entry) =>
        {
            if (!entry.IsDirectory && entry.Directory.Length > entry.RootDirectory.Length)
            {
                var name = entry.FileName;

                return name.Length == this.oidHexSize - 2
                    && !name.ContainsAnyExcept(Utilities.HexCharacters);
            }

            return false;
        };

        return new FileSystemEnumerable<GitObjectID>(this.objectsDirectory, transformCallback, _options)
        {
            ShouldRecursePredicate = shouldRecursePred,
            ShouldIncludePredicate = shouldIncludePred
        }.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();

    public GitObjectDatabase Database { get; set; }

    public GitOdbBackendSupportedOperations SupportedOperations
    {
        get
        {
            return GitOdbBackendSupportedOperations.Freshen
                 | GitOdbBackendSupportedOperations.Exists
                 | GitOdbBackendSupportedOperations.ExistsPrefix
                 | GitOdbBackendSupportedOperations.ReadPrefix
                 | GitOdbBackendSupportedOperations.ReadStream
                 | GitOdbBackendSupportedOperations.ReadHeader
                 | GitOdbBackendSupportedOperations.Write
                 | GitOdbBackendSupportedOperations.WriteStream;
        }
    }

    public bool TryRead(in GitObjectID id, IBufferWriter<byte> destination, out GitObjectType type)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        GitObjectDatabase.ThrowIfWrongIdType(in id, this.options.ObjectIdType);

        string? location = this.FindObject(in id);

        if (location == null)
        {
            type = default;
            return false;
        }

        try
        {
            type = ReadLooseFromFile(location, destination);
            return true;
        }
        catch (IOException e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            type = default;
            return false;
        }
    }

    public GitOdbPrefixResult TryReadPrefix(in GitObjectID prefixId, ushort prefixLength, out GitObjectID foundId, IBufferWriter<byte> destination, out GitObjectType type)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        GitObjectDatabase.ThrowIfWrongIdType(in prefixId, this.options.ObjectIdType);

        var result = this.FindObjectWithPrefix(in prefixId, prefixLength, out foundId, out string? location);

        if (result != GitOdbPrefixResult.Found)
        {
            type = default;
            return result;
        }

        Debug.Assert(location != null);

        try
        {
            type = ReadLooseFromFile(location, destination);
            return GitOdbPrefixResult.Found;
        }
        catch (IOException e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            foundId = default;
            type = default;
            return GitOdbPrefixResult.NotFound;
        }
    }

    public bool TryReadHeader(in GitObjectID id, out long size, out GitObjectType type)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        GitObjectDatabase.ThrowIfWrongIdType(in id, this.options.ObjectIdType);

        string? location = this.FindObject(in id);

        if (location == null)
        {
            size = 0;
            type = default;
            return false;
        }

        try
        {
            (type, size) = ReadHeader(location);
            return true;
        }
        catch (IOException e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            size = 0;
            type = default;
            return false;
        }
    }

    public GitOdbPrefixResult TryReadHeaderPrefix(in GitObjectID prefixId, ushort prefixLength, out GitObjectID foundId, out long size, out GitObjectType type)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        GitObjectDatabase.ThrowIfWrongIdType(in prefixId, this.options.ObjectIdType);

        var result = this.FindObjectWithPrefix(in prefixId, prefixLength, out foundId, out string? location);

        if (result != GitOdbPrefixResult.Found)
        {
            size = 0;
            type = default;
            return result;
        }

        Debug.Assert(location != null);
        try
        {
            (type, size) = ReadHeader(location);
            return GitOdbPrefixResult.Found;
        }
        catch (IOException e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            foundId = default;
            size = 0;
            type = default;
            return GitOdbPrefixResult.NotFound;
        }
    }

    public bool TryReadStream(in GitObjectID id, out GitObjectType type, out long size, [NotNullWhen(true)] out Stream? stream)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        GitObjectDatabase.ThrowIfWrongIdType(in id, this.options.ObjectIdType);

        string? location = this.FindObject(in id);

        if (location == null)
        {
            type = default;
            size = 0;
            stream = null;
            return false;
        }

        try
        {
            var baseStream = ReadLooseStreamFromFile(location, out type, out size);

            stream = new SizeEnforcedReadStream(baseStream, size);
            return true;
        }
        catch (IOException e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            type = default;
            size = 0;
            stream = null;
            return false;
        }
    }

    public void Write(in GitObjectID id, ReadOnlySpan<byte> objectData, GitObjectType type)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        GitObjectDatabase.ThrowIfWrongIdType(in id, this.options.ObjectIdType);

        var flags = GitFileBuffer.Flags.Temporary;

        if (this.ShouldFsync)
            flags |= GitFileBuffer.Flags.FSync;

        using var fileBuffer = new GitFileBuffer(
            Path.Combine(this.objectsDirectory, "tmp_object"),
            flags,
            this.options.FileMode,
            new ZLibCompressionOptions() { CompressionLevel = this.options.CompressionLevel });

        Span<byte> buffer = stackalloc byte[32];

        int written = GitObjectDatabase.FormatObjectHeader(buffer, objectData.Length, type);

        fileBuffer.Write(buffer[..written]);
        fileBuffer.Write(objectData);

        string outputFile = this.GetObjectFileName(in id);
        this.ObjectMakeDirectory(outputFile);
        fileBuffer.Commit(outputFile);
    }

    public GitOdbStream WriteStream(long sizeHint, GitObjectType type)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        return new LooseWriteStream(this, sizeHint, type);
    }

    public bool Exists(in GitObjectID id)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        GitObjectDatabase.ThrowIfWrongIdType(in id, this.options.ObjectIdType);

        return this.FindObject(in id) != null;
    }

    public GitOdbPrefixResult ExistsPrefix(in GitObjectID prefixId, ushort prefixLength, out GitObjectID foundId)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        GitObjectDatabase.ThrowIfWrongIdType(in prefixId, this.options.ObjectIdType);

        return this.FindObjectWithPrefix(in prefixId, prefixLength, out foundId, out _);
    }

    public void Refresh()
    {
    }

    public IGitObjectDatabaseWritePack WritePack(GitObjectDatabase objectDatabase, GitIndexerProgressCallback? progressCallback)
    {
        throw new NotSupportedException();
    }

    public void WriteMultiPackIndex()
    {
        throw new NotSupportedException();
    }

    public bool Freshen(in GitObjectID id)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        GitObjectDatabase.ThrowIfWrongIdType(in id, this.options.ObjectIdType);

        string? location = this.FindObject(in id);

        if (location == null)
            return false;

        // The path-based setters work on read-only files and, benchmarked, are cheaper than opening a handle just for this.
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var now = DateTime.UtcNow;
                File.SetLastAccessTimeUtc(location, now);
                File.SetLastWriteTimeUtc(location, now);
            }
            else
            {
                // Same as the Windows version above, in a single system call.
                if (Syscall.utimensat(Syscall.AT_FDCWD, location, null, default) < 0)
                {
                    UnixMarshal.ThrowExceptionForLastError();
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        return true;
    }

    // The database's setting is looked up on every write, as it's only known once the repository that owns it has been set up,
    // which happens after this backend was created. Without a database (a standalone backend), only the options apply.
    internal bool ShouldFsync => (this.options.Flags & GitObjectDatabaseLooseBackendFlags.FSync) != 0
                                 || GitRepository.FSyncGitDir
                                 || (this.Database?.FsyncObjectFiles ?? false);

    private string GetObjectFileName(in GitObjectID id)
    {
        Span<char> buffer = stackalloc char[GitObjectID.MaxHexSize];

        bool success = id.TryFormat(buffer, out int written);

        Debug.Assert(success);

        return Path.Join(this.objectsDirectory, buffer[..2], buffer[2..written]);
    }

    private void ObjectMakeDirectory(string name)
    {
        Debug.Assert(Directory.Exists(this.objectsDirectory));

        FileSystemHelpers.CreateDirectory(
            name,
            this.options.DirectoryMode,
            DirectoryCreateOptions.Path | DirectoryCreateOptions.SkipLast | DirectoryCreateOptions.VerifyDirectory);
    }

    private static (GitObjectType type, long size) ParseHeaderPacklike(ReadOnlySpan<byte> data, out int consumed)
    {
        if (data.IsEmpty)
        {
            ThrowInvalidHeader();
        }

        var c = data[0];
        var type = (GitObjectType)((c >> 4) & 0b0111);

        long size = c & 0b1111;
        int shift = 4;
        int i = 1;

        while ((c & 0x80) != 0)
        {
            if ((uint)i >= (uint)data.Length)
            {
                ThrowInvalidHeader();
            }

            if (shift >= sizeof(long) * 8)
            {
                ThrowInvalidHeader();
            }

            c = data[i++];
            size |= checked((c & 0x7f) * (1L << shift));
            shift += 7;
        }

        consumed = i;
        return (type, size);
    }

    private static (GitObjectType type, long size) ParseHeader(ReadOnlySpan<byte> data, out int consumed)
    {
        int typeNameLength = data.IndexOf((byte)' ');

        if (typeNameLength < 0)
            ThrowInvalidHeader();

        GitObjectType type;

        var typeName = data.Slice(0, typeNameLength);

        if (typeName.SequenceEqual("commit"u8))
        {
            type = GitObjectType.Commit;
        }
        else if (typeName.SequenceEqual("tree"u8))
        {
            type = GitObjectType.Tree;
        }
        else if (typeName.SequenceEqual("blob"u8))
        {
            type = GitObjectType.Blob;
        }
        else if (typeName.SequenceEqual("tag"u8))
        {
            type = GitObjectType.Tag;
        }
        else
        {
            Unsafe.SkipInit(out type);
            ThrowInvalidHeader();
        }

        int originalLength = data.Length;
        int used = typeNameLength + 1;

        data = data.Slice(used);
        int sizeLen = data.IndexOf(byte.MinValue /* 0 */);

        if (sizeLen <= 0)
        {
            ThrowInvalidHeader();
        }

        if (!ulong.TryParse(data[..sizeLen], out ulong size))
        {
            ThrowInvalidHeader();
        }

        consumed = used + sizeLen + 1;
        Debug.Assert(consumed <= originalLength);

        return (type, checked((long)size));
    }

    [DoesNotReturn]
    private static void ThrowInvalidHeader()
    {
        throw new GitObjectDatabaseException("Failed to parse loose object: Invalid header.");
    }

    private static GitObjectType ReadLooseFromFile(string location, IBufferWriter<byte> destination)
    {
        using var stream = new FileStream(location, FileMode.Open, FileAccess.Read, FileShare.Read);

        Span<byte> buffer = stackalloc byte[32];

        int read = stream.ReadAtLeast(buffer, buffer.Length, false);

        ZLibStream? zstream = null;
        try
        {
            GitObjectType type;
            long size;

            long readSize = 0;
            if (IsZlibCompressedData(buffer[..read])) // Only reads the first 2 bytes
            {
                stream.Position = 0;

                // Everything was compressed in a zlib stream
                zstream = new ZLibStream(stream, CompressionMode.Decompress);

                read = zstream.ReadAtLeast(buffer, buffer.Length, false);

                (type, size) = ParseHeader(buffer[..read], out int consumed);

                if (size > int.MaxValue)
                    throw new NotImplementedException("Support for large objects (more than or equal to 2GB) is not yet implemented.");

                destination.Write(buffer[consumed..read]);
                readSize = read - consumed;
            }
            else
            {
                (type, size) = ParseHeaderPacklike(buffer[..read], out int consumed);

                stream.Position = consumed;

                zstream = new ZLibStream(stream, CompressionMode.Decompress);
            }

            while ((read = zstream.Read(destination.GetSpan(1))) > 0)
            {
                destination.Advance(read);
                readSize += read;

                if (readSize > size)
                {
                    goto size_mismatch;
                }
            }

            if (readSize != size)
            {
                goto size_mismatch;
            }

            return type;
        }
        finally
        {
            zstream?.Dispose();
        }

    size_mismatch:
        throw new InvalidDataException("Header reported size does not match object actual decompressed size!");
    }

    private static bool IsZlibCompressedData(ReadOnlySpan<byte> data)
    {
        if (data.Length < 2)
            return false;

        uint w = ((uint)data[0] << 8) | data[1];

        return (data[0] & 0x8F) == 0x08 && w % 31 == 0;
    }

    private static Stream ReadLooseStreamFromFile(string location, out GitObjectType type, out long expectedSize)
    {
        var stream = new FileStream(location, FileMode.Open, FileAccess.Read, FileShare.Read);

        try
        {
            Span<byte> buffer = stackalloc byte[32];

            int read = stream.ReadAtLeast(buffer, buffer.Length, false);
            int consumed;

            if (IsZlibCompressedData(buffer[..read])) // Only reads the first 2 bytes
            {
                stream.Position = 0;

                var decompressor = new ZLibStream(stream, CompressionMode.Decompress);
                try
                {
                    read = 0;

                    int byteValue;
                    while ((byteValue = decompressor.ReadByte()) > 0)
                    {
                        if ((uint)read < (uint)buffer.Length)
                        {
                            buffer[read++] = (byte)byteValue;
                        }
                        else
                        {
                           ThrowHeaderTooLong();
                        }
                    }

                    if (byteValue < 0)
                    {
                        throw new EndOfStreamException();
                    }

                    if ((uint)read >= (uint)buffer.Length)
                        ThrowHeaderTooLong();

                    buffer[read++] = 0;

                    Debug.Assert(byteValue == 0);

                    ReadOnlySpan<byte> header = buffer[..read];

                    (type, expectedSize) = ParseHeader(header, out consumed);

                    return decompressor;
                }
                catch
                {
                    decompressor.Dispose();
                    throw;
                }
            }

            (type, expectedSize) = ParseHeaderPacklike(buffer[..read], out consumed);

            stream.Position = consumed;

            return new ZLibStream(stream, CompressionMode.Decompress);
        }
        catch
        {
            stream.Dispose();
            throw;
        }

        static void ThrowHeaderTooLong()
        {
            throw new InvalidDataException("Invalid object header! (header too long)");
        }
    }

    private static (GitObjectType type, long size) ReadHeader(string location)
    {
        using var stream = new FileStream(location, FileMode.Open, FileAccess.Read, FileShare.Read);

        Span<byte> span = stackalloc byte[32];

        int read = stream.ReadAtLeast(span, 16, false);

        if (IsZlibCompressedData(span[..read]))
        {
            stream.Position = 0;

            using var zstream = new ZLibStream(stream, CompressionMode.Decompress);

            read = zstream.ReadAtLeast(span, 32, false);

            return ParseHeader(span[..read], out _);
        }
        else
        {
            return ParseHeaderPacklike(span[..read], out _);
        }
    }

    private string? FindObject(in GitObjectID id)
    {
        string location = this.GetObjectFileName(in id);

        return Path.Exists(location) ? location : null;
    }

    private GitOdbPrefixResult FindObjectWithPrefix(in GitObjectID id, ushort prefixLength, out GitObjectID out_id, out string? location)
    {
        // Not `default`, as that would be an ID of the default algorithm
        out_id = new GitObjectID(this.options.ObjectIdType);
        location = null;

        Span<char> hex = stackalloc char[GitObjectID.MaxHexSize];

        bool success = id.TryFormat(hex, out _);

        Debug.Assert(success);

        string containingFolder = Path.Join(this.objectsDirectory, hex[..2]);

        if (!Directory.Exists(containingFolder))
        {
            return GitOdbPrefixResult.NotFound;
        }

        try
        {
            using var enumerator = Directory.EnumerateFiles(
                containingFolder,
                string.Concat(hex[2..prefixLength], "*")).GetEnumerator();

            if (!enumerator.MoveNext())
            {
                return GitOdbPrefixResult.NotFound;
            }

            location = enumerator.Current;

            if (enumerator.MoveNext())
            {
                location = null;
                return GitOdbPrefixResult.Ambiguous;
            }
        }
        catch (DirectoryNotFoundException)
        {
            // Removed since the check above (by a prune, for example), so there's nothing in it.
            location = null;
            return GitOdbPrefixResult.NotFound;
        }

        out_id.Id[0] = id.Id[0];
        var result = Convert.FromHexString(
            Path.GetFileName(location.AsSpan()),
            ((Span<byte>)out_id.Id).Slice(1),
            out int consumed,
            out int written);

        Debug.Assert(result == OperationStatus.Done
                     && consumed == this.options.ObjectIdType.HexSize - 2
                     && written == this.options.ObjectIdType.HashSize - 1);

        return GitOdbPrefixResult.Found;
    }

    private sealed class LooseWriteStream : GitOdbStream
    {
        private readonly GitFileBuffer streamDestination;
        private volatile bool disposed;

        public LooseWriteStream(GitOdbLooseBackend backend, long expectedSize, GitObjectType type) : base(backend, GitOdbStreamType.WriteOnly)
        {
            bool fsync = backend.ShouldFsync;

            this.streamDestination = new GitFileBuffer(
                Path.Combine(backend.objectsDirectory, "tmp_object"),
                GitFileBuffer.Flags.Temporary | (fsync ? GitFileBuffer.Flags.FSync : 0),
                backend.options.FileMode,
                new ZLibCompressionOptions()
                {
                    CompressionLevel = backend.options.CompressionLevel,
                    CompressionStrategy = ZLibCompressionStrategy.Default
                });

            try
            {
                Span<byte> headerBuffer = stackalloc byte[32];
                int written = GitObjectDatabase.FormatObjectHeader(headerBuffer, expectedSize, type);

                this.streamDestination.Write(headerBuffer[..written]);
            }
            catch
            {
                this.streamDestination.Dispose();
                throw;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (this.disposed)
                return;

            this.disposed = true;

            if (disposing)
            {
                this.streamDestination.Dispose();
            }

            base.Dispose(disposing);
        }

        internal override void FinalizeWriteInternal(in GitObjectID id)
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);

            var backend = (GitOdbLooseBackend)this.Backend;

            string path = backend.GetObjectFileName(in id);
            backend.ObjectMakeDirectory(path);

            this.streamDestination.Commit(path);
        }

        protected override void WriteCore(ReadOnlySpan<byte> buffer)
        {
            this.streamDestination.Write(buffer);
        }
    }
}