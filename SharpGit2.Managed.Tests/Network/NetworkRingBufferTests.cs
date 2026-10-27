using System.Buffers;

using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Tests.Network;

public class NetworkRingBufferTests
{
    private static byte[] Bytes(int count, int start = 0)
    {
        var result = new byte[count];
        for (int i = 0; i < count; i++)
        {
            result[i] = (byte)((start + i) % 256);
        }
        return result;
    }

    private static int SegmentCount(ReadOnlySequence<byte> sequence)
    {
        int segments = 0;
        foreach (var _ in sequence)
        {
            segments++;
        }
        return segments;
    }

    /// <summary>
    /// Produces a buffer whose data wraps around the end of the internal array:
    /// capacity 256, head = 150, count = 150 (106 bytes at the end, 44 at the start).
    /// Returns the expected logical contents.
    /// </summary>
    private static List<byte> CreateWrappedBuffer(ref NetworkRingBuffer buffer)
    {
        var expected = new List<byte>();

        byte[] first = Bytes(200);
        buffer.Write(first);
        expected.AddRange(first);

        buffer.Advance(150);
        expected.RemoveRange(0, 150);

        byte[] second = Bytes(100, start: 200);
        buffer.Write(second);
        expected.AddRange(second);

        return expected;
    }

    [Fact]
    public void NewBuffer_IsEmpty()
    {
        var buffer = new NetworkRingBuffer();

        Assert.Equal(0, buffer.Length);
        Assert.True(buffer.TryGetSpan(out ReadOnlySpan<byte> span));
        Assert.True(span.IsEmpty);
        Assert.True(buffer.GetData().IsEmpty);
    }

    [Fact]
    public void Write_EmptySpan_DoesNothing()
    {
        var buffer = new NetworkRingBuffer();

        buffer.Write(ReadOnlySpan<byte>.Empty);

        Assert.Equal(0, buffer.Length);
        Assert.True(buffer.GetData().IsEmpty);
    }

    [Fact]
    public void Write_SmallData_IsContiguousAndMatches()
    {
        var buffer = new NetworkRingBuffer();
        byte[] data = { 1, 2, 3, 4, 5 };

        buffer.Write(data);

        Assert.Equal(5, buffer.Length);
        Assert.True(buffer.TryGetSpan(out ReadOnlySpan<byte> span));
        Assert.Equal(data, span.ToArray());

        ReadOnlySequence<byte> sequence = buffer.GetData();
        Assert.True(sequence.IsSingleSegment);
        Assert.Equal(data, sequence.ToArray());
    }

    [Fact]
    public void Write_MultipleTimes_AppendsInOrder()
    {
        var buffer = new NetworkRingBuffer();

        buffer.Write([1, 2, 3]);
        buffer.Write([4, 5]);
        buffer.Write([6]);

        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6 }, buffer.GetData().ToArray());
    }

    [Fact]
    public void Advance_RemovesDataFromFront()
    {
        var buffer = new NetworkRingBuffer();
        buffer.Write([1, 2, 3, 4, 5]);

        buffer.Advance(2);

        Assert.Equal(3, buffer.Length);
        Assert.True(buffer.TryGetSpan(out ReadOnlySpan<byte> span));
        Assert.Equal(new byte[] { 3, 4, 5 }, span.ToArray());
    }

    [Fact]
    public void Advance_EverythingThenWrite_StaysContiguous()
    {
        var buffer = new NetworkRingBuffer();

        // Repeatedly fill and drain; because head resets when empty, data should never wrap.
        for (int i = 0; i < 20; i++)
        {
            byte[] data = Bytes(200, start: i);
            buffer.Write(data);
            Assert.True(buffer.TryGetSpan(out ReadOnlySpan<byte> span));
            Assert.Equal(data, span.ToArray());
            buffer.Advance(200);
            Assert.Equal(0, buffer.Length);
        }
    }

    [Fact]
    public void Advance_NegativeOrTooLarge_Throws()
    {
        var buffer = new NetworkRingBuffer();
        buffer.Write([1, 2, 3]);

        Assert.Throws<ArgumentOutOfRangeException>(() => buffer.Advance(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => buffer.Advance(4));
        Assert.Equal(3, buffer.Length);
    }

    [Fact]
    public void Clear_ResetsLength()
    {
        var buffer = new NetworkRingBuffer();
        buffer.Write(Bytes(50));

        buffer.Clear();

        Assert.Equal(0, buffer.Length);
        Assert.True(buffer.GetData().IsEmpty);

        buffer.Write([9, 8]);
        Assert.Equal(new byte[] { 9, 8 }, buffer.GetData().ToArray());
    }

    [Fact]
    public void WrappedData_TryGetSpanReturnsFalse()
    {
        var buffer = new NetworkRingBuffer();
        CreateWrappedBuffer(ref buffer);

        Assert.False(buffer.TryGetSpan(out ReadOnlySpan<byte> span));
        Assert.True(span.IsEmpty);
    }

    [Fact]
    public void WrappedData_GetDataReturnsTwoSegmentsWithCorrectContents()
    {
        var buffer = new NetworkRingBuffer();
        List<byte> expected = CreateWrappedBuffer(ref buffer);

        Assert.Equal(expected.Count, buffer.Length);

        ReadOnlySequence<byte> sequence = buffer.GetData();

        Assert.False(sequence.IsSingleSegment);
        Assert.Equal(2, SegmentCount(sequence));
        Assert.Equal(expected.Count, sequence.Length);
        Assert.Equal(expected.ToArray(), sequence.ToArray());
    }

    [Fact]
    public void WrappedData_SequenceSupportsSlicing()
    {
        var buffer = new NetworkRingBuffer();
        List<byte> expected = CreateWrappedBuffer(ref buffer);

        ReadOnlySequence<byte> sequence = buffer.GetData();
        // Slice across the segment boundary (first segment is 106 bytes long).
        ReadOnlySequence<byte> slice = sequence.Slice(100, 20);

        Assert.Equal(expected.Skip(100).Take(20).ToArray(), slice.ToArray());
    }

    [Fact]
    public void Write_WhenWrapping_PreservesData()
    {
        var buffer = new NetworkRingBuffer();
        List<byte> expected = CreateWrappedBuffer(ref buffer);

        Assert.Equal(expected.ToArray(), buffer.GetData().ToArray());
    }

    [Fact]
    public void Grow_WhenNotWrapped_PreservesData()
    {
        var buffer = new NetworkRingBuffer();
        var expected = new List<byte>();

        for (int i = 0; i < 10; i++)
        {
            byte[] chunk = Bytes(100, start: i * 100);
            buffer.Write(chunk);
            expected.AddRange(chunk);
        }

        Assert.Equal(1000, buffer.Length);
        Assert.True(buffer.TryGetSpan(out ReadOnlySpan<byte> span));
        Assert.Equal(expected.ToArray(), span.ToArray());
    }

    [Fact]
    public void Grow_WhenWrapped_LinearizesAndPreservesData()
    {
        var buffer = new NetworkRingBuffer();
        List<byte> expected = CreateWrappedBuffer(ref buffer);
        Assert.False(buffer.TryGetSpan(out _));

        // 150 existing + 200 new = 350 > 256 capacity, so this forces a resize while wrapped.
        byte[] more = Bytes(200, start: 77);
        buffer.Write(more);
        expected.AddRange(more);

        Assert.Equal(expected.Count, buffer.Length);
        Assert.True(buffer.TryGetSpan(out ReadOnlySpan<byte> span));
        Assert.Equal(expected.ToArray(), span.ToArray());
        Assert.True(buffer.GetData().IsSingleSegment);
    }

    [Fact]
    public void Write_SingleLargeChunk_ExceedingInitialCapacity()
    {
        var buffer = new NetworkRingBuffer();
        byte[] data = Bytes(100_000);

        buffer.Write(data);

        Assert.Equal(data.Length, buffer.Length);
        Assert.True(buffer.TryGetSpan(out ReadOnlySpan<byte> span));
        Assert.Equal(data, span.ToArray());
    }

    [Fact]
    public void Write_ExactlyFillingCapacity_ThenWrapping()
    {
        var buffer = new NetworkRingBuffer();

        // Fill the minimum capacity (256) exactly.
        byte[] initial = Bytes(256);
        buffer.Write(initial);
        Assert.True(buffer.TryGetSpan(out ReadOnlySpan<byte> full));
        Assert.Equal(initial, full.ToArray());

        // Free some space at the front and write again so that the tail wraps to index 0.
        buffer.Advance(10);
        byte[] extra = Bytes(10, start: 250);
        buffer.Write(extra);

        var expected = initial.Skip(10).Concat(extra).ToArray();
        Assert.Equal(256, buffer.Length);
        Assert.Equal(expected, buffer.GetData().ToArray());
    }

    [Fact]
    public void DefaultStruct_BehavesLikeNewBuffer()
    {
        NetworkRingBuffer buffer = default;

        Assert.Equal(0, buffer.Length);
        buffer.Write(new byte[] { 1, 2, 3 });
        Assert.Equal(new byte[] { 1, 2, 3 }, buffer.GetData().ToArray());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(1234)]
    public void RandomOperations_MatchReferenceModel(int seed)
    {
        var random = new Random(seed);
        var buffer = new NetworkRingBuffer();
        var model = new List<byte>();

        for (int i = 0; i < 2000; i++)
        {
            if (model.Count == 0 || random.Next(3) != 0)
            {
                // Write a chunk, occasionally a large one to trigger growth.
                int length = random.Next(20) == 0 ? random.Next(500, 2000) : random.Next(0, 80);
                byte[] chunk = new byte[length];
                random.NextBytes(chunk);

                buffer.Write(chunk);
                model.AddRange(chunk);
            }
            else
            {
                int consume = random.Next(0, model.Count + 1);
                buffer.Advance(consume);
                model.RemoveRange(0, consume);
            }

            Assert.Equal(model.Count, buffer.Length);
            Assert.Equal(model.ToArray(), buffer.GetData().ToArray());

            if (buffer.TryGetSpan(out ReadOnlySpan<byte> span))
            {
                Assert.Equal(model.ToArray(), span.ToArray());
                Assert.True(buffer.GetData().IsSingleSegment || model.Count == 0);
            }
            else
            {
                Assert.False(buffer.GetData().IsSingleSegment);
            }
        }
    }
}