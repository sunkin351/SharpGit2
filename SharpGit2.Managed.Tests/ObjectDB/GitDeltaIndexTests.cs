using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed.Tests.ObjectDB;

/// <summary>
/// Delta creation, checked by applying the deltas again.
/// </summary>
public class GitDeltaIndexTests
{
    private static byte[] RandomBytes(Random random, int length)
    {
        var bytes = new byte[length];
        random.NextBytes(bytes);
        return bytes;
    }

    private static byte[] Apply(byte[] baseData, byte[] delta)
    {
        using var result = new ArrayPoolBufferWriter<byte>();
        GitDelta.Apply(baseData, delta, result);
        return result.WrittenSpan.ToArray();
    }

    private static byte[] AssertRoundTrip(byte[] baseData, byte[] target)
    {
        byte[]? delta = GitDeltaIndex.Create(baseData, target, 0);

        Assert.NotNull(delta);
        Assert.Equal(target, Apply(baseData, delta));

        return delta;
    }

    [Fact]
    public void SmallEditsMakeASmallDelta()
    {
        var random = new Random(1);
        byte[] baseData = RandomBytes(random, 10_000);

        byte[] target = [.. baseData[..3000], .. "an insertion"u8, .. baseData[3000..7000], .. baseData[7100..]];

        byte[] delta = AssertRoundTrip(baseData, target);

        Assert.True(delta.Length < 100, $"The delta is {delta.Length} bytes");
    }

    [Fact]
    public void IdenticalBuffersMakeATinyDelta()
    {
        byte[] data = RandomBytes(new Random(2), 5000);

        Assert.True(AssertRoundTrip(data, data).Length < 20);
    }

    [Fact]
    public void CopiesLongerThan64KAreSplit()
    {
        // A copy op is limited to 64KB (pack v2)
        byte[] data = RandomBytes(new Random(3), 200_000);

        Assert.True(AssertRoundTrip(data, data).Length < 64);
    }

    [Fact]
    public void UnrelatedDataIsInserted()
    {
        var random = new Random(4);

        // Inserts are at most 127 bytes each
        AssertRoundTrip(RandomBytes(random, 1000), RandomBytes(random, 1000));
    }

    [Fact]
    public void MaximumSizeIsRespected()
    {
        var random = new Random(5);

        Assert.Null(GitDeltaIndex.Create(RandomBytes(random, 1000), RandomBytes(random, 1000), 100));
    }

    [Fact]
    public void EmptyBuffersMakeNoDelta()
    {
        Assert.Null(GitDeltaIndex.Create([]));
        Assert.Null(GitDeltaIndex.Create(RandomBytes(new Random(6), 100), [], 0));
    }

    [Theory]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    public void RandomEditsRoundTrip(int seed)
    {
        var random = new Random(seed);
        var data = new List<byte>(RandomBytes(random, random.Next(50, 50_000)));
        byte[] baseData = [.. data];

        for (int edit = random.Next(1, 50); edit > 0; edit--)
        {
            int position = random.Next(data.Count);

            switch (random.Next(3))
            {
                case 0:
                    data.InsertRange(position, RandomBytes(random, random.Next(1, 300)));
                    break;
                case 1:
                    data.RemoveRange(position, Math.Min(random.Next(1, 300), data.Count - position));
                    break;
                default:
                    data[position] ^= 0xff;
                    break;
            }
        }

        if (data.Count > 0)
        {
            AssertRoundTrip(baseData, [.. data]);
        }
    }

    [Fact]
    public void RepetitiveDataRoundTrips()
    {
        // Many identical blocks fill a hash bucket past the limit, which culls it
        byte[] baseData = [.. Enumerable.Repeat("abcdefghijklmnopqrstuvwxyz0123456789"u8.ToArray(), 2000).SelectMany(b => b)];
        byte[] target = [.. baseData[..30000], .. "x"u8, .. baseData[30000..]];

        AssertRoundTrip(baseData, target);
    }
}
