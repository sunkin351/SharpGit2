using System.Buffers;
using System.Collections;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.IO.Enumeration;
using System.IO.MemoryMappedFiles;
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
            stream = ReadLooseStreamFromFile(location, out type, out size);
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

        // Only the four object types are stored loose; a delta can't be stored loose
        if (type is not (GitObjectType.Commit or GitObjectType.Tree or GitObjectType.Blob or GitObjectType.Tag))
        {
            ThrowInvalidHeader();
        }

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

    // A standard header is the type name, a space, the size in decimal and a NUL: "commit 18446744073709551615\0" at most
    private const int MaxHeaderLength = 32;
    private const int InflateChunkSize = 81920;

    internal const string TrailingDataMessage = "Compressed object data is followed by garbage";

    internal static GitObjectDatabaseException GetExceptionForLooseError(string message)
    {
        return new GitObjectDatabaseException($"Invalid loose object - {message}!");
    }

    internal static GitObjectDatabaseException GetSizeMismatchException()
    {
        return new GitObjectDatabaseException(
            "Loose object uncompressed size does not match recorded size! (Potential file corruption)");
    }

    private static GitObjectDatabaseException GetExceptionForStatus(OperationStatus status) => status == OperationStatus.NeedMoreData
        ? GetExceptionForLooseError("Compressed object data ends prematurely")
        : GetExceptionForLooseError("Compressed object data is corrupt");

    /// <summary>Reads a whole loose object: the file is read into memory first.</summary>
    private static GitObjectType ReadLooseFromFile(string location, IBufferWriter<byte> destination)
    {
        using var handle = File.OpenHandle(location, FileMode.Open, FileAccess.Read, FileShare.Read);

        long length = RandomAccess.GetLength(handle);

        if (length > Array.MaxLength)
            throw new NotImplementedException("Support for large objects (more than or equal to 2GB) is not yet implemented.");

        byte[] file = ArrayPool<byte>.Shared.Rent((int)length);
        try
        {
            int total = 0;
            int read;

            while (total < length && (read = RandomAccess.Read(handle, file.AsSpan(total, (int)length - total), total)) > 0)
            {
                total += read;
            }

            return InflateLoose(file.AsSpan(0, total), destination);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(file);
        }
    }

    /// <summary>
    /// Inflates a loose object held in memory. The data must inflate to exactly the size in the header, and the zlib stream
    /// must end properly, checksum included, at the end of the file.
    /// </summary>
    private static GitObjectType InflateLoose(ReadOnlySpan<byte> file, IBufferWriter<byte> destination)
    {
        using var decoder = new ZLibDecoder();

        GitObjectType type;
        long size, remaining;

        if (IsZlibCompressedData(file)) // Only looks at the first 2 bytes
        {
            // Everything was compressed in a zlib stream, the header included
            Span<byte> header = stackalloc byte[MaxHeaderLength];

            var status = decoder.Decompress(file, header, out int consumed, out int written);
            file = file[consumed..];

            if (status is not (OperationStatus.Done or OperationStatus.DestinationTooSmall))
            {
                throw GetExceptionForStatus(status);
            }

            (type, size) = ParseHeader(header[..written], out int headerLength);

            if (size > int.MaxValue)
                throw new NotImplementedException("Support for large objects (more than or equal to 2GB) is not yet implemented.");

            var start = header[headerLength..written];

            if (start.Length > size)
            {
                throw GetSizeMismatchException();
            }

            destination.Write(start);
            remaining = size - start.Length;

            if (status == OperationStatus.Done)
            {
                if (remaining != 0)
                {
                    throw GetSizeMismatchException();
                }

                if (!file.IsEmpty)
                {
                    throw GetExceptionForLooseError(TrailingDataMessage);
                }

                return type;
            }
        }
        else
        {
            (type, size) = ParseHeaderPacklike(file, out int consumed);

            if (size > int.MaxValue)
                throw new NotImplementedException("Support for large objects (more than or equal to 2GB) is not yet implemented.");

            file = file[consumed..];
            remaining = size;
        }

        while (true)
        {
            // One byte more than is still expected is always asked for. ZLibDecoder doesn't read anything when it has
            // nowhere to write, not even the checksum at the end, and the spare byte catches data that is too long.
            int wanted = remaining < InflateChunkSize ? (int)remaining + 1 : InflateChunkSize;
            Span<byte> output = destination.GetSpan(wanted);
            if (output.Length > wanted)
            {
                output = output[..wanted];
            }

            var status = decoder.Decompress(file, output, out int consumed, out int written);
            file = file[consumed..];

            if (written > remaining)
            {
                throw GetSizeMismatchException();
            }

            destination.Advance(written);
            remaining -= written;

            switch (status)
            {
                case OperationStatus.Done:
                    if (remaining != 0)
                    {
                        throw GetSizeMismatchException();
                    }

                    // All of the input must be used up: git treats any data after the object as garbage
                    if (!file.IsEmpty)
                    {
                        throw GetExceptionForLooseError(TrailingDataMessage);
                    }

                    return type;
                case OperationStatus.DestinationTooSmall:
                    break;
                default:
                    // All of the file is given at once, so needing more data means that it is cut off
                    throw GetExceptionForStatus(status);
            }
        }
    }

    private static bool IsZlibCompressedData(ReadOnlySpan<byte> data)
    {
        if (data.Length < 2)
            return false;

        uint w = ((uint)data[0] << 8) | data[1];

        return (data[0] & 0x8F) == 0x08 && w % 31 == 0;
    }

    /// <summary>Opens a stream over a loose object, inflating it straight from a mapping of the file.</summary>
    /// <remarks>The stream enforces the size from the header, and checks that the zlib stream ends properly at the
    /// end of the file.</remarks>
    private static Stream ReadLooseStreamFromFile(string location, out GitObjectType type, out long expectedSize)
    {
        var file = new FileStream(location, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 0);
        MemoryMappedFile? map = null;
        MemoryMappedViewAccessor? view = null;
        GitMappedInflateStream? stream = null;

        try
        {
            long length = file.Length;

            Span<byte> buffer = stackalloc byte[MaxHeaderLength];

            int read = file.ReadAtLeast(buffer, buffer.Length, false);
            bool compressed = IsZlibCompressedData(buffer[..read]); // Only looks at the first 2 bytes
            int start = 0;

            if (compressed)
            {
                Unsafe.SkipInit(out type);
                expectedSize = -1;
            }
            else
            {
                (type, expectedSize) = ParseHeaderPacklike(buffer[..read], out start);
            }

            if (start >= length)
            {
                throw GetExceptionForLooseError("Compressed object data ends prematurely");
            }

            map = MemoryMappedFile.CreateFromFile(file, null, 0, MemoryMappedFileAccess.Read, HandleInheritability.None, leaveOpen: false);
            view = map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
            stream = new GitMappedInflateStream(view, start, length, expectedSize, pinMapping: true, GitInflateSource.LooseObject, ownedFile: map);

            if (compressed)
            {
                // The header is inside of the zlib stream, so it is read through the stream, a byte at a time so as not to take any of the data
                read = 0;

                int byteValue;
                while ((byteValue = stream.ReadByte()) > 0)
                {
                    if (read == buffer.Length - 1)
                    {
                        ThrowInvalidHeader();
                    }

                    buffer[read++] = (byte)byteValue;
                }

                if (byteValue < 0)
                {
                    ThrowInvalidHeader();
                }

                buffer[read++] = 0;

                (type, expectedSize) = ParseHeader(buffer[..read], out _);

                stream.SetSize(expectedSize);
            }

            return stream;
        }
        catch
        {
            // Disposing twice is harmless, and the stream owns the mapping once it exists
            stream?.Dispose();
            view?.Dispose();
            map?.Dispose();
            file.Dispose();
            throw;
        }
    }

    /// <summary>Reads only as much of a loose object as its header needs.</summary>
    private static (GitObjectType type, long size) ReadHeader(string location)
    {
        using var file = new FileStream(location, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 0);

        Span<byte> input = stackalloc byte[256];

        int read = file.ReadAtLeast(input, input.Length, false);

        if (!IsZlibCompressedData(input[..read]))
        {
            return ParseHeaderPacklike(input[..read], out _);
        }

        using var decoder = new ZLibDecoder();

        Span<byte> header = stackalloc byte[MaxHeaderLength];
        var pending = input[..read];
        int written = 0;

        while (true)
        {
            var status = decoder.Decompress(pending, header[written..], out int consumed, out int added);
            pending = pending[consumed..];
            written += added;

            if (status == OperationStatus.InvalidData)
            {
                throw GetExceptionForStatus(status);
            }

            // Inflating stops once the header is complete. The rest of the object isn't needed, and isn't checked.
            if (status != OperationStatus.NeedMoreData || header[..written].Contains((byte)0))
            {
                break;
            }

            read = file.Read(input);

            if (read == 0)
            {
                break; // The header is cut off, which parsing reports
            }

            pending = input[..read];
        }

        return ParseHeader(header[..written], out _);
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