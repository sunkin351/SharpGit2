using System.Buffers;
using System.IO.Compression;
using System.IO.MemoryMappedFiles;

using Microsoft.Win32.SafeHandles;

using SharpGit2.Managed.ObjectDB.Backends.Loose;
using SharpGit2.Managed.ObjectDB.Backends.Pack;

namespace SharpGit2.Managed.ObjectDB;

/// <summary>Where the zlib stream read by a <see cref="GitMappedInflateStream"/> comes from.</summary>
internal enum GitInflateSource
{
    /// <summary>An entry of a pack. Other entries follow it.</summary>
    PackEntry,

    /// <summary>A loose object, which is a file of its own, so nothing may follow the zlib stream.</summary>
    LooseObject,
}

/// <summary>
/// Reads the inflated contents of one zlib stream, straight from a memory mapping.
/// </summary>
/// <remarks>
/// <para>
/// The stream ends only where the zlib stream does, checksum included; data which is cut off or corrupt is an error,
/// not an early end. If the size of the contents is known, it is enforced as well. Once that many bytes have been read,
/// the end of the zlib stream is checked right away, so a reader which stops once it has the whole object is checked too.
/// </para>
/// <para>
/// Every error is a <see cref="GitObjectDatabaseException"/>, worded for the <see cref="GitInflateSource"/>.
/// </para>
/// </remarks>
internal sealed unsafe class GitMappedInflateStream : Stream
{
    private readonly ZLibDecoder decoder = new();
    private readonly long viewOffset;
    private readonly long end;
    private readonly GitInflateSource source;

    // Only set if the stream owns the mapping, and so disposes it
    private readonly MemoryMappedViewAccessor? ownedView;
    private readonly MemoryMappedFile? ownedFile;

    private SafeMemoryMappedViewHandle? handle;

    // Only set if the mapping is pinned for the lifetime of the stream
    private byte* pinnedBase;

    private bool sized;
    private long position;
    private long remaining;
    private bool finished;

    /// <param name="view">The mapping holding the zlib stream.</param>
    /// <param name="position">Where the zlib stream starts. It must be within <paramref name="length"/>.</param>
    /// <param name="length">
    /// How much of the mapping holds data. The capacity of a mapping can be rounded up beyond the end of its file.
    /// </param>
    /// <param name="size">The size of the contents, or -1 if it isn't known yet. See <see cref="SetSize"/>.</param>
    /// <param name="pinMapping">
    /// Keeps the mapping alive until the stream is disposed, even if its owner is disposed meanwhile.
    /// Otherwise the mapping is only held for the duration of each read, which is enough for a reader that finishes first.
    /// </param>
    /// <param name="source">Decides how errors are worded, and whether data may follow the zlib stream.</param>
    /// <param name="ownedFile">If given, the stream owns <paramref name="view"/> and this file, and disposes both.</param>
    public GitMappedInflateStream(
        MemoryMappedViewAccessor view,
        long position,
        long length,
        long size,
        bool pinMapping,
        GitInflateSource source,
        MemoryMappedFile? ownedFile = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(size, -1);

        if ((ulong)length > (ulong)view.Capacity)
        {
            throw new ArgumentOutOfRangeException(nameof(length));
        }

        if ((ulong)position >= (ulong)length)
        {
            throw new ArgumentOutOfRangeException(nameof(position));
        }

        var viewHandle = view.SafeMemoryMappedViewHandle;

        if (pinMapping)
        {
            byte* pointer = null;
            viewHandle.AcquirePointer(ref pointer);
            this.pinnedBase = pointer + view.PointerOffset;
        }

        this.handle = viewHandle;
        this.viewOffset = view.PointerOffset;
        this.end = length;
        this.position = position;
        this.sized = size >= 0;
        this.remaining = size;
        this.source = source;

        if (ownedFile != null)
        {
            this.ownedView = view;
            this.ownedFile = ownedFile;
        }
    }

    /// <summary>
    /// Sets the size of the contents still to be read, for a stream which was opened without one.
    /// A loose object's size is in a header at the start of its zlib stream, which has to be read first.
    /// </summary>
    public void SetSize(long size)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(size);

        if (this.sized)
        {
            throw new InvalidOperationException("The size of the stream is already set.");
        }

        this.sized = true;
        this.remaining = size;

        if (this.finished && size != 0)
        {
            throw this.SizeMismatch();
        }
    }

    public override int Read(Span<byte> buffer)
    {
        var handle = this.handle;
        ObjectDisposedException.ThrowIf(handle is null, this);

        // An empty read returns zero without being the end of the stream.
        if (buffer.IsEmpty || this.finished)
        {
            return 0;
        }

        byte* basePointer = this.pinnedBase;
        bool acquired = false;

        try
        {
            if (basePointer == null)
            {
                handle.AcquirePointer(ref basePointer);
                acquired = true;
                basePointer += this.viewOffset;
            }

            int total = 0;

            while (true)
            {
                if (this.sized && this.remaining == 0)
                {
                    this.Finish(basePointer);
                    return total;
                }

                var destination = buffer[total..];
                if (this.sized && destination.Length > this.remaining)
                {
                    destination = destination[..(int)this.remaining];
                }

                var status = this.Decompress(basePointer, destination, out int written);

                total += written;

                if (this.sized)
                {
                    this.remaining -= written;
                }

                switch (status)
                {
                    case OperationStatus.Done:
                        if (this.sized && this.remaining != 0)
                        {
                            throw this.SizeMismatch();
                        }

                        this.OnEnd();
                        return total;
                    case OperationStatus.DestinationTooSmall:
                        // Either the caller's buffer is full, or the declared size has been reached, which is checked on the next round
                        if (total == buffer.Length)
                        {
                            if (this.sized && this.remaining == 0)
                            {
                                this.Finish(basePointer);
                            }

                            return total;
                        }

                        break;
                    case OperationStatus.NeedMoreData:
                        // More of the mapping than a span can cover is read through a sliding window
                        if (this.position >= this.end)
                        {
                            throw this.Error("Compressed object data ends prematurely");
                        }

                        break;
                    default:
                        throw this.Error("Compressed object data is corrupt");
                }
            }
        }
        finally
        {
            if (acquired)
            {
                handle.ReleasePointer();
            }
        }
    }

    private OperationStatus Decompress(byte* basePointer, Span<byte> destination, out int written)
    {
        var source = new ReadOnlySpan<byte>(basePointer + this.position, (int)Math.Min(this.end - this.position, int.MaxValue));

        var status = this.decoder.Decompress(source, destination, out int consumed, out written);

        this.position += consumed;

        return status;
    }

    /// <summary>All of the declared contents have been read, so the zlib stream has to end here.</summary>
    private void Finish(byte* basePointer)
    {
        // ZLibDecoder reads nothing without room for output, not even the checksum, so a spare byte is offered.
        // Anything written to it is more data than was declared.
        Span<byte> spare = stackalloc byte[1];

        while (true)
        {
            var status = this.Decompress(basePointer, spare, out int written);

            if (written != 0)
            {
                throw this.SizeMismatch();
            }

            switch (status)
            {
                case OperationStatus.Done:
                    this.OnEnd();
                    return;
                case OperationStatus.NeedMoreData when this.position < this.end:
                    continue;
                case OperationStatus.NeedMoreData:
                    throw this.Error("Compressed object data ends prematurely");
                default:
                    throw this.Error("Compressed object data is corrupt");
            }
        }
    }

    /// <summary>The zlib stream has ended, checksum included.</summary>
    private void OnEnd()
    {
        if (this.source == GitInflateSource.LooseObject && this.position != this.end)
        {
            throw this.Error(GitOdbLooseBackend.TrailingDataMessage);
        }

        this.finished = true;
    }

    private GitObjectDatabaseException Error(string message) => this.source == GitInflateSource.LooseObject
        ? GitOdbLooseBackend.GetExceptionForLooseError(message)
        : GitPackFile.GetExceptionForPackError(message);

    private GitObjectDatabaseException SizeMismatch() => this.source == GitInflateSource.LooseObject
        ? GitOdbLooseBackend.GetSizeMismatchException()
        : GitPackFile.GetSizeMismatchException();

    public override int Read(byte[] buffer, int offset, int count)
    {
        ValidateBufferArguments(buffer, offset, count);
        return this.Read(buffer.AsSpan(offset, count));
    }

    public override int ReadByte()
    {
        Span<byte> one = stackalloc byte[1];
        return this.Read(one) == 0 ? -1 : one[0];
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            var handle = Interlocked.Exchange(ref this.handle, null);

            if (handle != null)
            {
                this.decoder.Dispose();

                if (this.pinnedBase != null)
                {
                    this.pinnedBase = null;
                    handle.ReleasePointer();
                }

                this.ownedView?.Dispose();
                this.ownedFile?.Dispose();
            }
        }

        base.Dispose(disposing);
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override void Flush() { }

    public override bool CanRead => this.handle is not null;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }
}
