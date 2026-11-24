using System.Buffers;

using CommunityToolkit.HighPerformance.Buffers;

namespace SharpGit2.Managed.Filter;

/// <summary>
/// A stream for <see cref="IGitFilter.WriteStream"/> that collects all the content written to it, and filters it at
/// once when disposed.
/// </summary>
public sealed class GitFilterBufferedStream : GitWriteStream
{
    private readonly GitFilterSource Source;
    private readonly Stream Next;
    private readonly ArrayPoolBufferWriter<byte> InputBuffer = new();
    private readonly Func<ReadOnlySpan<byte>, IBufferWriter<byte>, bool> ApplyOperation;
    private bool _disposed;

    /// <summary>Creates a buffered filter stream.</summary>
    /// <param name="source">The file being filtered.</param>
    /// <param name="next">The stream the filtered content is written to; it is disposed along with this stream.</param>
    /// <param name="applyOperation">
    /// Filters the whole content into the buffer; returns <see langword="false"/> to pass the content through unchanged.
    /// </param>
    public GitFilterBufferedStream(
        GitFilterSource source,
        Stream next,
        Func<ReadOnlySpan<byte>, IBufferWriter<byte>, bool> applyOperation)
    {
        this.Source = source;
        this.Next = next;
        this.ApplyOperation = applyOperation;
    }

    /// <inheritdoc/>
    public override void Flush()
    {
    }

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count)
    {
        this.Write(buffer.AsSpan(offset, count));
    }

    /// <inheritdoc/>
    public override void Write(ReadOnlySpan<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        if (buffer.IsEmpty)
        {
            return;
        }

        var writer = this.InputBuffer;
        var span = writer.GetSpan(buffer.Length);
        buffer.CopyTo(span);
        writer.Advance(buffer.Length);
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (this._disposed || !disposing)
        {
            return;
        }

        this._disposed = true;

        try
        {
            var inputBuffer = this.InputBuffer.WrittenSpan;

            using var outputBuffer = new ArrayPoolBufferWriter<byte>(inputBuffer.Length);

            if (this.ApplyOperation(inputBuffer, outputBuffer))
            {
                this.Next.Write(outputBuffer.WrittenSpan);
            }
            else
            {
                // Pass Through, 
                this.Next.Write(inputBuffer);
            }
        }
        finally
        {
            this.InputBuffer.Dispose();
            this.Next.Dispose();
        }
    }
}