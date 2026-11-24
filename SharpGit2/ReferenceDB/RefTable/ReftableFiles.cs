using System.Diagnostics;

namespace SharpGit2.Managed.ReferenceDB.RefTable;

/// <summary>
/// A lock on a file, held by exclusively creating "&lt;path&gt;.lock".
/// </summary>
internal sealed class ReftableLockFile : IDisposable
{
    private FileStream? stream;
    private bool active;

    private ReftableLockFile(string targetPath, string lockPath, FileStream stream)
    {
        this.TargetPath = targetPath;
        this.LockPath = lockPath;
        this.stream = stream;
        this.active = true;
    }

    public string TargetPath { get; }

    public string LockPath { get; }

    /// <summary>
    /// Acquires the lock of <paramref name="targetPath"/>, waiting up to <paramref name="timeoutMilliseconds"/> for
    /// an existing lock to go away: 0 doesn't wait, negative waits forever.
    /// </summary>
    /// <exception cref="ReftableException"><see cref="ReftableError.Lock"/> when the file stays locked.</exception>
    public static ReftableLockFile Acquire(string targetPath, int timeoutMilliseconds)
    {
        string lockPath = targetPath + ".lock";
        long deadline = timeoutMilliseconds < 0 ? long.MaxValue : Environment.TickCount64 + timeoutMilliseconds;
        int multiplier = 1, n = 1, unexplained = 0;

        while (true)
        {
            try
            {
                var stream = new FileStream(lockPath, new FileStreamOptions
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.Write,
                    Share = FileShare.None,
                });

                return new ReftableLockFile(targetPath, lockPath, stream);
            }
            catch (IOException e) when (e is not (DirectoryNotFoundException or PathTooLongException))
            {
                // Only an existing lock file means "locked" (EEXIST). Without one, it was either just released, so
                // retry at once, or the failure is something else.
                if (!File.Exists(lockPath))
                {
                    if (++unexplained > 3)
                    {
                        throw new ReftableException(ReftableError.IO, $"cannot create lock file '{lockPath}'", e);
                    }

                    continue;
                }
            }
            catch (Exception e) when (e is DirectoryNotFoundException or PathTooLongException or UnauthorizedAccessException)
            {
                throw new ReftableException(ReftableError.IO, $"cannot create lock file '{lockPath}'", e);
            }

            if (Environment.TickCount64 > deadline)
            {
                throw new ReftableException(ReftableError.Lock, $"'{targetPath}' is locked");
            }

            // The waits grow quadratically, up to about a second
            int wait = (750 + Random.Shared.Next(500)) * multiplier / 1000;

            multiplier += 2 * n + 1;

            if (multiplier > 1000)
            {
                multiplier = 1000;
            }
            else
            {
                n++;
            }

            Thread.Sleep(wait);
        }
    }

    public void SetPermissions(UnixFileMode? mode)
    {
        if (mode is { } value && !OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(this.LockPath, value);
        }
    }

    /// <summary>Writes all of <paramref name="data"/> to the lock file.</summary>
    public void Write(ReadOnlySpan<byte> data)
    {
        Debug.Assert(this.stream is not null);
        this.stream.Write(data);
    }

    public void Flush(bool toDisk) => this.stream?.Flush(toDisk);

    /// <summary>Closes the lock file's handle without removing the lock.</summary>
    public void Close()
    {
        this.stream?.Dispose();
        this.stream = null;
    }

    /// <summary>Releases the lock by deleting the lock file; a no-op when already released or committed.</summary>
    public void Release()
    {
        if (!this.active)
        {
            return;
        }

        this.Close();
        this.active = false;

        try
        {
            File.Delete(this.LockPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ReftableException(ReftableError.IO, $"cannot remove lock file '{this.LockPath}'", e);
        }
    }

    /// <summary>Commits the lock by renaming the lock file into place.</summary>
    public void Commit()
    {
        if (!this.active)
        {
            throw ReftableException.Api($"the lock of '{this.TargetPath}' is not held");
        }

        this.Close();
        this.active = false;

        try
        {
            File.Move(this.LockPath, this.TargetPath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            TryDelete(this.LockPath);
            throw new ReftableException(ReftableError.IO, $"cannot commit lock file '{this.LockPath}'", e);
        }
    }

    public void Dispose()
    {
        if (!this.active)
        {
            this.Close();
            return;
        }

        this.Close();
        this.active = false;
        TryDelete(this.LockPath);
    }

    internal static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Best effort: a failure to delete is ignored
        }
    }
}

/// <summary>
/// A temporary file named after a pattern ending in ".XXXXXX".
/// </summary>
internal sealed class ReftableTempFile : IDisposable
{
    private ReftableTempFile(string path, FileStream stream)
    {
        this.Path = path;
        this.Stream = stream;
    }

    public string? Path { get; private set; }

    public FileStream? Stream { get; private set; }

    /// <summary>Creates the file, replacing the pattern's trailing "XXXXXX" with random hex.</summary>
    public static ReftableTempFile Create(string pattern, UnixFileMode? mode)
    {
        if (!pattern.EndsWith(".XXXXXX", StringComparison.Ordinal))
        {
            throw ReftableException.Api($"invalid temporary file pattern '{pattern}'");
        }

        string prefix = pattern[..^6];
        Span<byte> random = stackalloc byte[6];
        IOException? last = null;

        for (int tries = 0; tries < 32; tries++)
        {
            Random.Shared.NextBytes(random);
            string path = prefix + Convert.ToHexStringLower(random);

            try
            {
                var stream = new FileStream(path, new FileStreamOptions
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.ReadWrite,
                    Share = FileShare.None,
                });
                var file = new ReftableTempFile(path, stream);

                // Set the mode explicitly, so the umask doesn't apply
                if (mode is { } value && !OperatingSystem.IsWindows())
                {
                    try
                    {
                        File.SetUnixFileMode(path, value);
                    }
                    catch
                    {
                        file.Dispose();
                        throw;
                    }
                }

                return file;
            }
            catch (IOException e) when (e is not (DirectoryNotFoundException or PathTooLongException))
            {
                last = e;
            }
        }

        throw new ReftableException(ReftableError.IO, $"cannot create a temporary file for '{pattern}'", last);
    }

    /// <summary>Closes the handle without removing the file.</summary>
    public void Close()
    {
        this.Stream?.Dispose();
        this.Stream = null;
    }

    /// <summary>Renames the file to <paramref name="path"/>; it is no longer temporary then.</summary>
    public void Rename(string path)
    {
        if (this.Path is null)
        {
            throw ReftableException.Api("the temporary file is gone");
        }

        this.Close();

        try
        {
            File.Move(this.Path, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ReftableException(ReftableError.IO, $"cannot rename '{this.Path}' to '{path}'", e);
        }

        this.Path = null;
    }

    /// <summary>Closes and deletes the file unless it was renamed.</summary>
    public void Dispose()
    {
        this.Close();

        if (this.Path is not null)
        {
            ReftableLockFile.TryDelete(this.Path);
            this.Path = null;
        }
    }
}
