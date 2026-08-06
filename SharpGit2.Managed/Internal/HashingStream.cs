using System.Security.Cryptography;

namespace SharpGit2.Managed.Internal;

/// <summary>
/// A stream that automatically hashes the data as it's being streamed in.
/// This type doubles as a stream that won't dispose the wrapped stream if <see cref="hash"/> is null.
/// </summary>
/// <remarks>
/// This object does not own the <see cref="IncrementalHash"/> instance passed into the constructor, and will not dispose of it.
/// </remarks>
internal sealed class HashingStream : Stream
{
    private readonly Stream stream;
    private readonly IncrementalHash? hash;
    private readonly bool leaveOpen;

    public HashingStream(Stream stream, IncrementalHash? hashctx, bool leaveOpen = false)
    {
        this.stream = stream;
        this.hash = hashctx;
        this.leaveOpen = leaveOpen;
    }

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override void Flush()
    {
        this.stream.Flush();
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        throw new NotSupportedException();
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        throw new NotSupportedException();
    }

    public override void SetLength(long value)
    {
        throw new NotSupportedException();
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        this.stream.Write(buffer, offset, count);
        this.hash?.AppendData(buffer.AsSpan(offset, count));
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        this.stream.Write(buffer);
        this.hash?.AppendData(buffer);
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled(cancellationToken);
        }

        var task = this.stream.WriteAsync(buffer, offset, count, cancellationToken);

        this.hash?.AppendData(buffer, offset, count);

        return task;
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled(cancellationToken);
        }

        var task = this.stream.WriteAsync(buffer, cancellationToken);

        this.hash?.AppendData(buffer.Span);

        return task;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !this.leaveOpen)
        {
            this.stream.Dispose();

            // We do not own the IncrementalHash instance, so we don't dispose it.
        }
    }
}