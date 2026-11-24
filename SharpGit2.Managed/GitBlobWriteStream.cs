using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed;

/// <summary>
/// A stream that writes a blob, from <see cref="GitRepository.CreateBlobFromStream(string?)"/>: write the contents,
/// then <see cref="Commit"/>. Disposing it without committing discards what was written.
/// </summary>
public sealed class GitBlobWriteStream : GitWriteStream
{
    private readonly GitRepository repository;
    private readonly string? hintPath;
    private readonly FileStream file;
    private readonly string tempPath;

    internal GitBlobWriteStream(GitRepository repository, string path, string? hintPath)
    {
        this.repository = repository;
        this.hintPath = hintPath;

        // A temporary file, mode 0666 (the buffer size is FileStream's default)
        this.file = FileSystemHelpers.CreateTemporary(path, Constants.FileModeReadWritePermissions, out this.tempPath);
    }

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        this.file.Write(buffer, offset, count);
    }

    /// <inheritdoc/>
    public override void Write(ReadOnlySpan<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        this.file.Write(buffer);
    }

    /// <inheritdoc/>
    public override void Flush()
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        this.file.Flush();
    }

    /// <summary>
    /// Writes what was written to the stream to the object database as a blob, through the filters of the hint path,
    /// and disposes the stream.
    /// </summary>
    /// <returns>The id of the blob.</returns>
    public GitObjectID Commit()
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        try
        {
            // The file is closed (not just flushed) so it can be read again on every platform
            this.file.Dispose();

            return this.repository.CreateBlobFromPaths(out _, this.tempPath, this.hintPath, 0, this.hintPath != null);
        }
        finally
        {
            this.Dispose();
        }
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (!this._disposed)
        {
            this._disposed = true;

            if (disposing)
            {
                this.file.Dispose();
            }

            try
            {
                File.Delete(this.tempPath);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Best effort
            }
        }

        base.Dispose(disposing);
    }
}
