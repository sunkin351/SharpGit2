using System.Buffers;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

namespace SharpGit2.Managed.Internal;

internal struct NetworkRingBuffer
{
    private const int MinimumCapacity = 256;

    private byte[]? buffer;
    private int head; // index of the first unread byte
    private int count; // number of unread bytes

    /// <summary>Number of bytes currently stored.</summary>
    public readonly int Length => this.count;

    /// <summary>Appends data to the end of the buffer, growing it if necessary.</summary>
    public void Write(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
        {
            return;
        }

        int required = checked(this.count + data.Length);
        if (this.buffer is null || required > this.buffer.Length)
        {
            this.Grow(required);
        }

        byte[] buffer = this.buffer!;

        int tail = this.head + this.count;
        if (tail >= buffer.Length)
        {
            tail -= buffer.Length;
        }

        // Copy up to the end of the array, then wrap around for the remainder.
        int firstPart = Math.Min(data.Length, buffer.Length - tail);
        data.Slice(0, firstPart).CopyTo(buffer.AsSpan(tail));
        data.Slice(firstPart).CopyTo(buffer.AsSpan(0));

        this.count += data.Length;
    }

    /// <summary>
    /// Returns true (and the data) when all buffered data is contiguous in memory.
    /// Returns false if the data wraps around the end of the internal array;
    /// use <see cref="GetData"/> in that case.
    /// </summary>
    public readonly bool TryGetSpan(out ReadOnlySpan<byte> buffer)
    {
        if (this.count == 0)
        {
            buffer = ReadOnlySpan<byte>.Empty;
            return true;
        }

        if (this.head + this.count <= this.buffer!.Length)
        {
            buffer = new ReadOnlySpan<byte>(this.buffer, this.head, this.count);
            return true;
        }

        buffer = default;
        return false;
    }

    /// <summary>
    /// Returns all buffered data as a sequence (one segment if contiguous, two if wrapped).
    /// The result is only valid until the next call to Write, Advance or Clear.
    /// </summary>
    public readonly ReadOnlySequence<byte> GetData()
    {
        if (this.count == 0)
        {
            return ReadOnlySequence<byte>.Empty;
        }

        byte[] buffer = this.buffer!;

        if (this.head + this.count <= buffer.Length)
        {
            return new ReadOnlySequence<byte>(buffer, this.head, this.count);
        }

        int firstLength = buffer.Length - this.head;
        int secondLength = this.count - firstLength;

        var first = new Segment(new ReadOnlyMemory<byte>(buffer, this.head, firstLength));
        var last = first.Append(new ReadOnlyMemory<byte>(buffer, 0, secondLength));

        Debug.Assert(last.Memory.Length == secondLength);

        return new ReadOnlySequence<byte>(first, 0, last, secondLength);
    }

    /// <summary>Discards <paramref name="count"/> bytes from the front of the buffer.</summary>
    public void Advance(int count)
    {
        if ((uint)count > (uint)this.count)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        int count2 = this.count -= count;

        if (count2 == 0)
        {
            this.head = 0; // reset so subsequent writes are contiguous
        }
        else
        {
            int head = this.head + count;
            if (head >= this.buffer!.Length)
            {
                head -= this.buffer.Length;
            }

            this.head = head;
        }
    }

    /// <summary>Discards all buffered data (keeps the allocated storage).</summary>
    public void Clear()
    {
        this.head = 0;
        this.count = 0;
    }

    [MemberNotNull(nameof(buffer))]
    private void Grow(int required)
    {
        int current = this.buffer?.Length ?? 0;
        int newCapacity = Math.Max(Math.Max(current * 2, required), MinimumCapacity);

        byte[] newBuffer = new byte[newCapacity];

        if (this.count > 0)
        {
            // Linearize existing data to the start of the new array.
            byte[] old = this.buffer!;
            int firstPart = Math.Min(this.count, old.Length - this.head);
            Buffer.BlockCopy(old, this.head, newBuffer, 0, firstPart);
            Buffer.BlockCopy(old, 0, newBuffer, firstPart, this.count - firstPart);
        }

        this.buffer = newBuffer;
        this.head = 0;
    }

    private sealed class Segment : ReadOnlySequenceSegment<byte>
    {
        public Segment(ReadOnlyMemory<byte> memory)
        {
            this.Memory = memory;
        }

        public Segment Append(ReadOnlyMemory<byte> memory)
        {
            var next = new Segment(memory)
            {
                RunningIndex = this.RunningIndex + this.Memory.Length
            };
            this.Next = next;
            return next;
        }
    }
}