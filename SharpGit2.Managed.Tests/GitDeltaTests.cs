using CommunityToolkit.HighPerformance.Buffers;

namespace SharpGit2.Managed.Tests;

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
}