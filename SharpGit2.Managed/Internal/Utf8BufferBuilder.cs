using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;

namespace SharpGit2.Managed.Internal;

internal ref struct Utf8BufferBuilder(IBufferWriter<byte> bufferWriter)
{
    private const int MinSizeHint = 256;
    private const int MaxSizeHint = 0x10000;

    private readonly IBufferWriter<byte> writer = bufferWriter;
    private Span<byte> span = bufferWriter.GetSpan(MinSizeHint);
    private int writtenCount = 0;

    public Span<byte> GetSpan(int sizeHint = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sizeHint);

        if (this.span.Length < sizeHint)
        {
            this.writer.Advance(this.writtenCount);
            this.writtenCount = 0;

            this.span = this.writer.GetSpan(Math.Max(sizeHint, MinSizeHint));
        }

        return this.span;
    }

    public void Advance(int written)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(written);

        this.span = this.span.Slice(written);
        this.writtenCount += written;
    }

    public void Write(scoped ReadOnlySpan<byte> utf8)
    {
        this.EnsureBufferSize(utf8.Length);
        var currentSpan = this.span;

        if ((uint)utf8.Length <= (uint)currentSpan.Length)
        {
            utf8.CopyTo(currentSpan);
            this.span = currentSpan[utf8.Length..];
            this.writtenCount += utf8.Length;
            return;
        }

        this.WriteMultiChunk(utf8);
    }

    private void WriteMultiChunk(scoped ReadOnlySpan<byte> utf8)
    {
        Debug.Assert(utf8.Length > 0);

        var writer = this.writer;
        var span = this.span;
        int writtenCount = this.writtenCount;

        while (true)
        {
            Debug.Assert(utf8.Length > 0);

            if (span.Length > 0)
            {
                int toWrite = Math.Min(utf8.Length, span.Length);

                utf8[..toWrite].CopyTo(span);

                if (utf8.Length == toWrite)
                {
                    this.span = span[toWrite..];
                    this.writtenCount = writtenCount + toWrite;
                    return;
                }

                utf8 = utf8[toWrite..];

                writer.Advance(writtenCount + toWrite);
                writtenCount = 0;
            }

            span = writer.GetSpan(Math.Clamp(utf8.Length, MinSizeHint, MaxSizeHint));
        }
    }

    public void Write(scoped ReadOnlySpan<char> utf16)
    {
        this.EnsureBufferSize(Encoding.UTF8.GetMaxByteCount(utf16.Length));

        if (Encoding.UTF8.TryGetBytes(utf16, this.span, out int written))
        {
            this.Advance(written);
            return;
        }

        this.WriteUtf16MultiChunk(utf16, Encoding.UTF8.GetEncoder(), true);
    }

    public void Write(in ReadOnlySequence<char> utf16)
    {
        if (utf16.IsEmpty)
        {
            return;
        }

        if (utf16.IsSingleSegment)
        {
            this.Write(utf16.FirstSpan);
        }
        else
        {
            var enumerator = utf16.GetEnumerator();

            bool nextblock = enumerator.MoveNext();
            Debug.Assert(nextblock);

            var encoder = Encoding.UTF8.GetEncoder();

            do
            {
                var block = enumerator.Current.Span;

                nextblock = enumerator.MoveNext();

                this.WriteUtf16MultiChunk(block, encoder, !nextblock);
            }
            while (nextblock);
        }
    }

    public void Write(StringBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        if (builder.Length == 0)
            return;

        if (builder.TryGetSpan(out var span))
        {
            this.Write(span);
            return;
        }

        var encoder = Encoding.UTF8.GetEncoder();

        var enumerator = builder.GetChunks();

        bool nextChunk = enumerator.MoveNext();
        Debug.Assert(nextChunk);

        do
        {
            var currentChunk = enumerator.Current.Span;

            nextChunk = enumerator.MoveNext();

            this.WriteUtf16MultiChunk(currentChunk, encoder, !nextChunk);
        }
        while (nextChunk);
    }

    public void Write<T>(T value, string? format = null, IFormatProvider? provider = null) where T : IUtf8SpanFormattable, ISpanFormattable
    {
        this.EnsureBufferSize(MinSizeHint);

        if (value.TryFormat(this.span, out int written, format, provider))
        {
            this.Advance(written);
            return;
        }

        Span<byte> buffer = stackalloc byte[128];

        if (value.TryFormat(buffer, out written, format, provider))
        {
            this.Write(buffer[..written]);
            return;
        }

        this.Write(value.ToString(format, provider));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Write(char c)
    {
        if ((uint)c <= 127)
        {
            this.Write((byte)c);
        }
        else
        {
            this.Write(new Rune(c));
        }
    }

    public void Write(byte c)
    {
        this.EnsureBufferSize(1);

        this.span[0] = c;
        this.Advance(1);
    }

    public void Write(Rune rune)
    {
        this.EnsureBufferSize(rune.Utf8SequenceLength);

        this.Advance(rune.EncodeToUtf8(this.span));
    }

    public void Flush()
    {
        Debug.Assert(this.writtenCount >= 0);

        if (this.writtenCount > 0)
        {
            this.writer.Advance(this.writtenCount);
            this.writtenCount = 0;
        }

        this.span = default;
    }

    private void EnsureBufferSize(int expectedSize)
    {
        if (this.span.Length < expectedSize && this.span.Length < MaxSizeHint)
        {
            if (this.writtenCount > 0)
            {
                this.writer.Advance(this.writtenCount);
                this.writtenCount = 0;
            }

            this.span = this.writer.GetSpan(Math.Clamp(expectedSize, MinSizeHint, MaxSizeHint));
        }
    }

    private void WriteUtf16MultiChunk(scoped ReadOnlySpan<char> value, Encoder encoder, bool flush)
    {
        Debug.Assert(value.Length > 0);

        var writer = this.writer;
        var span = this.span;
        int writtenCount = this.writtenCount;

        while (value.Length > 0)
        {
            int sizeHint = value.Length <= 0x10000
                ? encoder.GetByteCount(value, flush)
                : encoder.GetByteCount(value[..0x10000], false);

            if (span.Length < sizeHint)
            {
                if (writtenCount > 0)
                {
                    writer.Advance(writtenCount);
                    writtenCount = 0;
                }

                span = writer.GetSpan(Math.Max(sizeHint, MinSizeHint));
            }

            encoder.Convert(value, span, flush, out int read, out int written, out bool completed);

            writtenCount += written;
            span = span[written..];

            if (completed)
            {
                break;
            }

            value = value[read..];
        }

        this.span = span;
        this.writtenCount = writtenCount;
    }
}