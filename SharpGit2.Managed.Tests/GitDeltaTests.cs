using CommunityToolkit.HighPerformance.Buffers;

namespace SharpGit2.Managed.Tests;

/// <summary>
/// Tests of <see cref="GitDelta"/>, including applying deltas and a base size header that shifts up to 63 places.
/// </summary>
public class GitDeltaTests
{
    [Fact]
    public void HeaderSizeTests()
    {
        ReadOnlySpan<byte> data = [0xff, 0xff, 0xff, 0x7f];

        uint value = checked((uint)GitDelta.HeaderSize(data, out int consumed));
        
        Assert.Equal(0x0fffffffu, value);
        Assert.Equal(data.Length, consumed);

        Assert.Throws<InvalidDataException>(() =>
        {
            ReadOnlySpan<byte> data2 = [0xff, 0xff, 0xff, 0xff];

            return GitDelta.HeaderSize(data2, out _);
        });

        data = [0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x01];
        
        Assert.Equal(ulong.MaxValue, GitDelta.HeaderSize(data, out consumed));
        Assert.Equal(data.Length, consumed);
        
        Assert.Throws<InvalidDataException>(() =>
        {
            ReadOnlySpan<byte> data2 = [0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x02];

            return GitDelta.HeaderSize(data2, out _);
        });
    }

    [Fact]
    public void ReadAtOffset()
    {
        byte[] delta = [0x10, 0x10, 0xff, 0xff, 0xff, 0xff, 0xff, 0x10, 0x00, 0x00];
        Assert.Throws<InvalidDataException>(() =>
        {
            Span<byte> @base = stackalloc byte[16];

            using var destination = new ArrayPoolBufferWriter<byte>();

            GitDelta.Apply(@base, delta, destination);
        });

        Assert.Throws<InvalidDataException>(() =>
        {
            using var merger = new GitDelta.Merger();

            merger.AddDelta(delta);
        });
    }

    [Fact]
    public void ReadAfterLimit()
    {
        Assert.Throws<InvalidDataException>(() =>
        {
            Span<byte> @base = stackalloc byte[16];
            Span<byte> delta = [0x10, 0x70, 0xff];

            using var destination = new ArrayPoolBufferWriter<byte>();

            GitDelta.Apply(@base, delta, destination);
        });
    }

    // A base size header that shifts a bit as far as 63 places
    [Fact]
    public void HeaderSizeShiftLimit()
    {
        byte[] delta = [0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x01];

        Assert.Throws<InvalidDataException>(() =>
        {
            Span<byte> @base = stackalloc byte[16];

            using var destination = new ArrayPoolBufferWriter<byte>();

            GitDelta.Apply(@base, delta, destination);
        });
    }

    [Fact]
    public void MergeWithEmptyBaseAndResult()
    {
        // 4 bytes become nothing, and then nothing becomes "abc"
        byte[] toEmpty = [0x04, 0x00];
        byte[] fromEmpty = [0x00, 0x03, 0x03, (byte)'a', (byte)'b', (byte)'c'];

        using var merger = new GitDelta.Merger();

        merger.AddDelta(toEmpty);
        merger.AddDelta(fromEmpty);

        Assert.Equal(4, merger.ExpectedInputSize);
        Assert.Equal(3, merger.ExpectedOutputSize);

        using var destination = new ArrayPoolBufferWriter<byte>();
        merger.Apply("1234"u8, destination);

        Assert.Equal("abc"u8.ToArray(), destination.WrittenSpan.ToArray());
    }

    [Fact]
    public void MergeEmptyResultOnly()
    {
        using var merger = new GitDelta.Merger();

        merger.AddDelta([0x04, 0x00]);

        using var destination = new ArrayPoolBufferWriter<byte>();
        merger.Apply("1234"u8, destination);

        Assert.Equal(0, destination.WrittenCount);
    }

    [Fact]
    public void MergeWithWrongInputSizeIsInvalidData()
    {
        // The first delta makes 3 bytes, and the second claims to start from 5
        byte[] first = [0x04, 0x03, 0x03, (byte)'a', (byte)'b', (byte)'c'];
        byte[] second = [0x05, 0x01, 0x01, (byte)'x'];

        using var merger = new GitDelta.Merger();

        merger.AddDelta(first);

        Assert.Throws<InvalidDataException>(() => merger.AddDelta(second));
    }

    [Fact]
    public void MergerCanBeReusedAfterReset()
    {
        byte[] first = [0x04, 0x03, 0x03, (byte)'a', (byte)'b', (byte)'c'];

        using var merger = new GitDelta.Merger();
        using var destination = new ArrayPoolBufferWriter<byte>();

        for (int i = 0; i < 3; ++i)
        {
            destination.Clear();
            merger.Reset();
            merger.AddDelta(first);
            merger.Apply("1234"u8, destination);

            Assert.Equal("abc"u8.ToArray(), destination.WrittenSpan.ToArray());
        }
    }

    [Fact]
    public void DisposedMergerCannotBeUsed()
    {
        var merger = new GitDelta.Merger();
        merger.AddDelta([0x04, 0x03, 0x03, (byte)'a', (byte)'b', (byte)'c']);
        merger.Dispose();
        merger.Dispose(); // Twice is fine

        Assert.Throws<ObjectDisposedException>(() => merger.AddDelta([0x04, 0x00]));
        Assert.Throws<ObjectDisposedException>(() =>
        {
            using var destination = new ArrayPoolBufferWriter<byte>();
            merger.Apply("1234"u8, destination);
        });
    }

    [Fact]
    public void MergerIsUsableAfterFailedDelta()
    {
        using var merger = new GitDelta.Merger();
        using var destination = new ArrayPoolBufferWriter<byte>();

        merger.AddDelta([0x04, 0x03, 0x03, (byte)'a', (byte)'b', (byte)'c']);

        // The output size is declared as 1 but produces 2
        Assert.Throws<InvalidDataException>(() => merger.AddDelta([0x03, 0x01, 0x02, (byte)'x', (byte)'y']));

        // It starts over, rather than keeping a half merged state
        Assert.Equal(0, merger.ExpectedInputSize);

        merger.AddDelta([0x04, 0x02, 0x02, (byte)'o', (byte)'k']);
        merger.Apply("1234"u8, destination);

        Assert.Equal("ok"u8.ToArray(), destination.WrittenSpan.ToArray());
    }

    // Builds a delta with runs of copies that follow on from each other, and of inserts, which merging folds together
    private static byte[] BuildDelta(Random random, int baseSize, out int resultSize)
    {
        var body = new List<byte>();
        int produced = 0;
        int nextOffset = 0;

        for (int i = 0; i < 400; ++i)
        {
            if (random.Next(3) == 0)
            {
                int length = random.Next(1, 6);
                body.Add((byte)length);
                for (int j = 0; j < length; ++j)
                {
                    body.Add((byte)random.Next(256));
                }

                produced += length;
            }
            else
            {
                // Mostly carries on from the previous copy, so that it can be merged with it
                if (random.Next(4) == 0 || nextOffset + 8 > baseSize)
                {
                    nextOffset = random.Next(baseSize - 8);
                }

                int length = random.Next(1, 8);

                body.Add(0x93); // a copy with two bytes of offset and one of length
                body.Add((byte)nextOffset);
                body.Add((byte)(nextOffset >> 8));
                body.Add((byte)length);

                nextOffset += length;
                produced += length;
            }
        }

        resultSize = produced;

        var delta = new List<byte>();
        AddVarint(delta, baseSize);
        AddVarint(delta, produced);
        delta.AddRange(body);

        return delta.ToArray();

        static void AddVarint(List<byte> list, int value)
        {
            while (value >= 0x80)
            {
                list.Add((byte)(value | 0x80));
                value >>= 7;
            }

            list.Add((byte)value);
        }
    }

    [Fact]
    public void MergedChainsGiveTheSameResultAsApplyingOneByOne()
    {
        var random = new Random(42);

        for (int round = 0; round < 50; ++round)
        {
            byte[] @base = new byte[2000];
            random.NextBytes(@base);

            byte[] first = BuildDelta(random, @base.Length, out int firstSize);
            byte[] second = BuildDelta(random, firstSize, out _);

            using var middle = new ArrayPoolBufferWriter<byte>();
            GitDelta.Apply(@base, first, middle);

            using var expected = new ArrayPoolBufferWriter<byte>();
            GitDelta.Apply(middle.WrittenSpan, second, expected);

            using var merger = new GitDelta.Merger();
            merger.AddDelta(first);
            merger.AddDelta(second);

            using var actual = new ArrayPoolBufferWriter<byte>();
            merger.Apply(@base, actual);

            Assert.Equal(expected.WrittenSpan.ToArray(), actual.WrittenSpan.ToArray());
        }
    }
}
