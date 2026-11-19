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
    /// <summary>
    /// Whether opening a buffer failed because its lock file already exists, i.e. another writer holds the lock
    /// (<c>EEXIST</c> from the exclusive create). Unlike checking for the lock file afterwards, this can't miss a lock
    /// that was released in between.
    /// </summary>
    internal static bool IsAlreadyLocked(GitOSException e) => e.InnerException is IOException io && IsFileExistsError(io);

    private static bool IsFileExistsError(IOException e) => OperatingSystem.IsWindows()
        ? e.HResult is unchecked((int)0x80070050) or unchecked((int)0x800700B7) // ERROR_FILE_EXISTS, ERROR_ALREADY_EXISTS
        : e.HResult == 17; // EEXIST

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

    private readonly IncrementalHash? hashState;

    private readonly FileStream fileStream;
    private readonly ZLibStream? compressor;
    private readonly Stream writeStream;
    private readonly bool fsync;

    public bool DidRename { get; private set; }
    private bool streamsClosed;
    private bool disposed;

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

        // Once the temporary/lock file exists on disk, removing it again is our responsibility if
        // construction fails, as there won't be an instance left for the caller to dispose.
        // (If creating the file itself fails, we must leave whatever is at that path alone,
        // as it may be another process's lock.)
        FileStream? created = null;
        try
        {
            if ((flags & Flags.HashSHA1) != 0)
            {
                this.hashState = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
            }
            else if ((flags & Flags.HashSHA256) != 0)
            {
                this.hashState = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            }

            if ((flags & Flags.Temporary) != 0)
            {
                created = FileSystemHelpers.CreateTemporary(path, mode, out string tempPath);
                this.PathLock = tempPath;
            }
            else
            {
                string resolvedPath = ResolveSymlink(path);

                this.PathOriginal = resolvedPath;
                this.PathLock = resolvedPath + ".lock";

                if (Directory.Exists(resolvedPath))
                {
                    throw new GitDirectoryException($"path '{this.PathOriginal}' is a directory");
                }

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
                    Share = FileShare.None
                };

                options.BufferSize = bufferSize;

                if (!OperatingSystem.IsWindows())
                {
                    options.UnixCreateMode = mode;
                }

                try
                {
                    created = new FileStream(this.PathLock, options);
                }
                catch (IOException e)
                {
                    string message = IsFileExistsError(e)
                        ? $"Failed to lock file '{this.PathLock}' for writing!"
                        : $"Failed to create locked file '{this.PathLock}'!";

                    throw new GitOSException(message, e);
                }
            }

            this.fileStream = created;

            if ((flags & Flags.Append) != 0 && this.PathOriginal != null && Path.Exists(this.PathOriginal))
            {
                // assert that compression isn't being used with append
                Debug.Assert(compressionOptions == null, "Compression is being used with append!");

                using var source = File.OpenRead(this.PathOriginal);

                var hashState = this.hashState;

                if (hashState == null)
                {
                    source.CopyTo(this.fileStream);
                }
                else
                {
                    byte[] array = ArrayPool<byte>.Shared.Rent(128 * 1024);
                    try
                    {
                        var destination = this.fileStream;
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

            // Neither wrapper owns the file stream (or the compressor, in the case of the hashing stream),
            // as we need to control the order they're closed in. See CloseStreams().
            Stream writeStream = this.fileStream;

            if (compressionOptions != null)
            {
                writeStream = this.compressor = new ZLibStream(writeStream, compressionOptions, true);
            }

            if (this.hashState != null || this.compressor == null)
            {
                writeStream = new HashingStream(writeStream, this.hashState, true);
            }

            this.writeStream = writeStream;

            this.fsync = (flags & Flags.FSync) != 0;
        }
        catch
        {
            this.hashState?.Dispose();

            if (created != null)
            {
                created.Dispose();
                TryDelete(created.Name);
            }

            throw;
        }
    }

    /// <summary>
    /// Discards the buffer if it hasn't been committed, deleting the temporary/lock file.
    /// </summary>
    public void Dispose()
    {
        if (this.disposed)
        {
            return;
        }

        this.disposed = true;

        try
        {
            this.CloseStreams(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The contents are being thrown away, so failing to flush them is irrelevant.
        }
        finally
        {
            // This has to happen after the file is closed, as Windows can't delete open files.
            // It's also the only thing that removes the file on a failed Commit().
            if (!this.DidRename)
            {
                TryDelete(this.PathLock);
            }

            this.hashState?.Dispose();
        }
    }

    public Stream GetWriteStream()
    {
        return this.writeStream;
    }

    public void Write(ReadOnlySpan<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        this.writeStream.Write(buffer);
    }

    public int Hash(Span<byte> hashOut)
    {
        return this.hashState?.GetCurrentHash(hashOut)
               ?? throw new InvalidOperationException($"Hashing was not enabled on this {nameof(GitFileBuffer)}!");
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

    /// <summary>
    /// Atomically replaces <paramref name="targetPath"/> with the buffered contents.
    /// </summary>
    /// <remarks>
    /// If this throws, the buffer is not committed, and disposing it will delete the temporary/lock file.
    /// </remarks>
    public void Commit(string targetPath, Span<byte> checksum)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);

        if (!checksum.IsEmpty)
        {
            ArgumentOutOfRangeException.ThrowIfNotEqual(checksum.Length, this.hashState?.HashLengthInBytes ?? 0);
        }

        // Closing the compressor is what writes the end of the zlib stream, so this has to
        // happen before the file is moved. The file also needs to be closed to be moved on Windows.
        this.CloseStreams(this.fsync);

        if (!checksum.IsEmpty && this.hashState != null)
        {
            this.hashState.GetCurrentHash(checksum);
        }

        // A rename within a filesystem replaces the target atomically,
        // so readers never observe a partially written file.
        File.Move(this.PathLock, targetPath, true);

        this.DidRename = true;

        // TODO: When FSync is set, also fsync the parent directory of targetPath after the rename, so the new directory entry
        // is durable and not just the file contents.
        // .NET can't open a directory handle portably (File.OpenHandle throws on directories), so this needs a
        // platform-specific approach, such as opening the directory and calling fsync on Unix.

        this.hashState?.Dispose();
        this.disposed = true;
    }

    /// <summary>
    /// Finishes and closes the write pipeline, in order from the outermost wrapper to the file.
    /// Safe to call more than once.
    /// </summary>
    private void CloseStreams(bool flushToDisk)
    {
        if (this.streamsClosed)
        {
            return;
        }

        // Set up front, so a failure here isn't retried (and the file is still released) by Dispose().
        this.streamsClosed = true;

        try
        {
            this.writeStream.Dispose();
            this.compressor?.Dispose();

            if (flushToDisk)
            {
                this.fileStream.Flush(true);
            }
        }
        finally
        {
            this.fileStream.Dispose();
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Best effort, there's nothing useful that can be done about it.
        }
    }

    public (DateTime, long) Stats()
    {
        if (this.fileStream.SafeFileHandle is { IsClosed: false } handle)
        {
            return (File.GetLastWriteTimeUtc(handle), this.fileStream.Length);
        }

        using (handle = File.OpenHandle(this.PathOriginal!, FileMode.Open, FileAccess.Read))
        {
            return (File.GetLastWriteTimeUtc(handle), RandomAccess.GetLength(handle));
        }
    }

    /// <summary>
    /// Follows <paramref name="path"/> through at most <see cref="MaxSymlinkDepth"/> symlinks (relative targets are
    /// relative to the link's directory); a path that doesn't exist is the result.
    /// </summary>
    private static string ResolveSymlink(string path)
    {
        string current = path;

        for (int i = 0; i < MaxSymlinkDepth; i++)
        {
            string? target;

            try
            {
                target = new FileInfo(current).LinkTarget;
            }
            catch (IOException e)
            {
                throw new GitOSException($"failed to read symlink '{current}'", e);
            }

            if (target == null)
            {
                return current;
            }

            current = Path.IsPathRooted(target)
                ? target
                : Path.Join(Path.GetDirectoryName(current), target);
        }

        throw new GitException("maximum symlink depth reached");
    }

    private const int WriteBufferSize = 4096 * 2;
    private const int MaxSymlinkDepth = 5;
}