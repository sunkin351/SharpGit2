using System.Buffers;
using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;

namespace SharpGit2.Managed.Internal;

/*
 * The implementation of this type is experimental: it is built on .NET BCL primitives, and some behavioral
 * differences still need to be resolved.
 */

internal sealed class GitFileBuffer : IDisposable
{
    [Flags]
    public enum Flags
    {
        HashSHA1 = 1 << 0,
        HashSHA256 = 1 << 1,
        Append = 1 << 2,
        CreateLeadingDirectories = 1 << 3,
        Temporary = 1 << 4,
        DoNotBuffer = 1 << 5,
        FSync = 1 << 6
    }

    internal const int DigestType_SHA1 = 1;
    internal const int DigestType_SHA256 = 2;

    public string? PathOriginal { get; }
    public string PathLock { get; }

    private readonly IncrementalHash? _hashState;

    private readonly FileStream _fileStream;
    private readonly Stream _writeStream;
    private bool _fsync;

    public bool DidRename { get; private set; }
    private bool _disposed = false;

    [ThreadStatic]
    private static FileStreamOptions? _lockFileOptions;

    public GitFileBuffer(
        string path,
        Flags flags,
        UnixFileMode mode,
        ZLibCompressionOptions? compressionOptions = null,
        int bufferSize = WriteBufferSize)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if ((flags & Flags.HashSHA1) != 0)
        {
            this._hashState = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        }
        else if ((flags & Flags.HashSHA256) != 0)
        {
            this._hashState = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        }

        if ((flags & Flags.Temporary) != 0)
        {
            this._fileStream = FileSystemHelpers.CreateTemporary(path, mode, out var tempPath, options: FileOptions.DeleteOnClose);
            this.PathLock = tempPath;
        }
        else
        {
            string resolvedPath = ResolveSymlink(path);

            this.PathOriginal = resolvedPath;
            this.PathLock = resolvedPath + ".lock";

            if (Directory.Exists(resolvedPath))
            {
                throw new InvalidOperationException($"Path '{this.PathOriginal}' is a directory!");
            }

            // The lock file is created inline here
            if ((flags & Flags.CreateLeadingDirectories) != 0)
            {
                string? parent = Path.GetDirectoryName(this.PathLock);

                Debug.Assert(parent != null);

                FileSystemHelpers.CreateDirectory(parent, FileSystemHelpers.AllPerms);
            }

            var options = _lockFileOptions ??= new FileStreamOptions()
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.ReadWrite,
                Share = FileShare.None,
                Options = FileOptions.DeleteOnClose
            };

            options.BufferSize = bufferSize;
            
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = mode;
            }

            try
            {
                this._fileStream = new FileStream(this.PathLock, options);
            }
            catch (IOException e)
            {
                string message = Path.Exists(this.PathLock)
                    ? $"Failed to lock file '{this.PathLock}' for writing!"
                    : $"Failed to create locked file '{this.PathLock}'!";

                throw new GitOSException(message, e);
            }

            if ((flags & Flags.Append) != 0 && Path.Exists(this.PathOriginal))
            {
                // assert that compression isn't being used with append
                Debug.Assert(compressionOptions == null, "Compression is being used with append!");

                using var source = File.OpenRead(this.PathOriginal);

                var hashState = this._hashState;

                if (hashState == null)
                {
                    source.CopyTo(this._fileStream);
                }
                else
                {
                    byte[] array = ArrayPool<byte>.Shared.Rent(128 * 1024);
                    try
                    {
                        var destination = this._fileStream;
                        int read;

                        while ((read = source.Read(array, 0, array.Length)) > 0)
                        {
                            destination.Write(array, 0, read);
                            hashState.AppendData(array, 0, read);
                        }
                    }
                    finally
                    {
                        ArrayPool<byte>.Shared.Return(array);
                    }
                }
            }
        }

        Stream writeStream = this._fileStream;

        if (compressionOptions != null)
        {
            writeStream = new DeflateStream(writeStream, compressionOptions, true);
        }

        if (this._hashState != null || writeStream == this._fileStream)
        {
            writeStream = new HashingStream(writeStream, this._hashState);
        }

        this._writeStream = writeStream;

        this._fsync = (flags & Flags.FSync) != 0;
    }

    public void Dispose()
    {
        if (this._disposed)
        {
            return;
        }

        if (this._writeStream != this._fileStream)
        {
            this._writeStream.Dispose();
        }

        this._fileStream.Dispose(); // Automatically deletes the file, as `DeleteOnClose` was passed in its creation
        this._hashState?.Dispose();

        this._disposed = true;
    }

    public Stream GetWriteStream()
    {
        return this._writeStream;
    }

    public void Write(ReadOnlySpan<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        this._writeStream.Write(buffer);
        this._hashState?.AppendData(buffer);
    }

    public int Hash(Span<byte> hashOut)
    {
        if (this._hashState == null)
        {
            throw new InvalidOperationException($"Hashing was not enabled on this {nameof(GitFileBuffer)}!");
        }

        return this._hashState.GetCurrentHash(hashOut);
    }

    public void Commit()
    {
        this.Commit(this.PathOriginal!, default);
    }

    public void Commit(Span<byte> checksum)
    {
        this.Commit(this.PathOriginal!, checksum);
    }

    public void Commit(string targetPath)
    {
        this.Commit(targetPath, default);
    }

    public void Commit(string targetPath, Span<byte> checksum)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);

        if (!checksum.IsEmpty)
        {
            ArgumentOutOfRangeException.ThrowIfNotEqual(checksum.Length, this._hashState?.HashLengthInBytes ?? 0);
        }

        if (this._writeStream is not FileStream)
        {
            this._writeStream.Flush();
        }

        using (var stream = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            var temp = this._fileStream;

            temp.Position = 0;
            temp.CopyTo(stream);

            if (this._fsync)
            {
                stream.Flush(true);
            }
        }

        this.DidRename = true;

        this._writeStream.Dispose();
        this._fileStream.Dispose();

        if (!checksum.IsEmpty && this._hashState != null)
        {
            this._hashState.GetCurrentHash(checksum);
        }

        this._hashState?.Dispose();
        this._disposed = true;
    }

    public (DateTime, long) Stats()
    {
        if (this._fileStream.SafeFileHandle is { IsClosed: false } handle)
        {
            return (File.GetLastWriteTimeUtc(handle), this._fileStream.Length);
        }

        using (handle = File.OpenHandle(this.PathOriginal!, FileMode.Open, FileAccess.Read))
        {
            return (File.GetLastWriteTimeUtc(handle), RandomAccess.GetLength(handle));
        }
    }

    private static string ResolveSymlink(string path)
    {
        try
        {
            return File.ResolveLinkTarget(path, true)?.FullName ?? path;
        }
        catch (IOException e)
        {
            if (e is FileNotFoundException or DirectoryNotFoundException)
            {
                return path;
            }

            throw;
        }
    }

    private const int WriteBufferSize = 4096 * 2;
    private const int MaxSymlinkDepth = 5;
}