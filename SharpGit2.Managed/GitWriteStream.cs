namespace SharpGit2.Managed;

/// <summary>
/// Write only stream: reading from it is not supported.
/// </summary>
public abstract class GitWriteStream : Stream
{
    /// <summary>Whether the stream was disposed; <see cref="CanWrite"/> is <see langword="false"/> once it is.</summary>
    protected bool _disposed;

    /// <inheritdoc/>
    public sealed override bool CanRead => false;
    /// <inheritdoc/>
    public sealed override bool CanSeek => false;
    /// <inheritdoc/>
    public sealed override bool CanWrite => !this._disposed;

    /// <inheritdoc/>
    public sealed override long Length => throw new NotSupportedException();

    /// <inheritdoc/>
    public sealed override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    /// <inheritdoc/>
    public sealed override int Read(byte[] buffer, int offset, int count)
    {
        throw new NotSupportedException();
    }

    /// <inheritdoc/>
    public sealed override long Seek(long offset, SeekOrigin origin)
    {
        throw new NotSupportedException();
    }

    /// <inheritdoc/>
    public sealed override void SetLength(long value)
    {
        throw new NotSupportedException();
    }
}