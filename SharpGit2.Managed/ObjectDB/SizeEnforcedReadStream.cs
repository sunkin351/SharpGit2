namespace SharpGit2.Managed.ObjectDB;

internal sealed class SizeEnforcedReadStream : Stream
{
    private readonly Stream baseStream;
    private readonly long expectedSize;
    private long actualSize;

    public SizeEnforcedReadStream(Stream baseStream, long expectedSize)
    {
        ArgumentNullException.ThrowIfNull(baseStream);
        ArgumentOutOfRangeException.ThrowIfNegative(expectedSize);

        if (!baseStream.CanRead)
        {
            throw new ArgumentException("Given stream cannot be read from!");
        }

        this.baseStream = baseStream;
        this.expectedSize = expectedSize;
    }

    private void UpdateSizeRead(int added)
    {
        if (added == 0)
        {
            if (this.actualSize != this.expectedSize)
            {
                ThrowSizeMismatch();
            }
        }
        else
        {
            long total = this.actualSize + added;

            this.actualSize = total;

            if (total > this.expectedSize)
            {
                ThrowSizeMismatch();
            }
        }
    }

    private static void ThrowSizeMismatch()
    {
        throw new GitObjectDatabaseException("The size of the object did not match the declared size!");
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        if (count == 0)
        {
            return 0;
        }

        int read = this.baseStream.Read(buffer, offset, count);

        this.UpdateSizeRead(read);

        return read;
    }

    public override int Read(Span<byte> buffer)
    {
        // An empty read returns zero without being the end of the stream.
        if (buffer.IsEmpty)
        {
            return 0;
        }

        int read = this.baseStream.Read(buffer);

        this.UpdateSizeRead(read);

        return read;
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
        throw new NotSupportedException();
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        throw new NotSupportedException();
    }

    public override void Flush()
    {
        throw new NotSupportedException();
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            this.baseStream.Dispose();
        }

        base.Dispose(disposing);
    }
}