using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.Tests.Config;
using SharpGit2.Managed.Tests.ObjectDB;

namespace SharpGit2.Managed.Tests;

/// <summary>
/// Reading the result of merged deltas as a stream, from bases which can and can't seek.
/// </summary>
// Serialized: some tests count the delta temporary files in the shared temp folder, which concurrent streaming adds to
[Collection(SearchPathCollection.Name)]
public sealed class GitDeltaStreamTests : SharpGit2BasicTests
{
    private static readonly byte[] Base = MakeBase(1000);

    private static byte[] MakeBase(int size)
    {
        var data = new byte[size];
        new Random(7).NextBytes(data);
        return data;
    }

    // Copies only move forward through the base, leaving gaps. The last one ends at 500.
    private static readonly byte[] SequentialDelta = TestDelta.Build(
        1000,
        20 + 3 + 50 + 200,
        TestDelta.Copy(10, 20),
        TestDelta.Insert("xyz"u8),
        TestDelta.Copy(100, 50),
        TestDelta.Copy(300, 200));

    // The second copy goes back to the start of the base.
    private static readonly byte[] RandomAccessDelta = TestDelta.Build(
        1000,
        100 + 50 + 3 + 10,
        TestDelta.Copy(500, 100),
        TestDelta.Copy(0, 50),
        TestDelta.Insert("abc"u8),
        TestDelta.Copy(200, 10));

    private static byte[] Expected(byte[] delta)
    {
        using var destination = new ArrayPoolBufferWriter<byte>();
        GitDelta.Apply(Base, delta, destination);
        return destination.WrittenSpan.ToArray();
    }

    /// <summary>A stream which can't seek and hands out data in small pieces, as a decompressor does.</summary>
    private sealed class OneWayStream(byte[] data, int chunk) : Stream
    {
        private int position;

        public long TotalRead { get; private set; }
        public bool IsDisposed { get; private set; }

        public override int Read(Span<byte> buffer)
        {
            int count = Math.Min(Math.Min(buffer.Length, chunk), data.Length - this.position);
            data.AsSpan(this.position, count).CopyTo(buffer);
            this.position += count;
            this.TotalRead += count;
            return count;
        }

        public override int Read(byte[] buffer, int offset, int count) => this.Read(buffer.AsSpan(offset, count));

        protected override void Dispose(bool disposing)
        {
            this.IsDisposed = true;
            base.Dispose(disposing);
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static byte[] ReadAll(Stream stream, int bufferSize = 4096)
    {
        using var result = new MemoryStream();
        var buffer = new byte[bufferSize];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            result.Write(buffer, 0, read);
        }

        return result.ToArray();
    }

    private static IEnumerable<string> TemporaryBaseFiles() => Directory.EnumerateFiles(Path.GetTempPath(), "sharpgit2-delta-*.tmp");

    [Theory(DisplayName = "A base which can't seek gives the same result as a span")]
    [InlineData(false, 1)]
    [InlineData(false, 7)]
    [InlineData(false, 4096)]
    [InlineData(true, 7)]
    [InlineData(true, 4096)]
    public void UnseekableBaseGivesSameResult(bool randomAccess, int chunk)
    {
        byte[] delta = randomAccess ? RandomAccessDelta : SequentialDelta;

        using var merger = new GitDelta.Merger();
        merger.AddDelta(delta);

        using var stream = merger.OpenReadStream(new OneWayStream(Base, chunk));

        Assert.Equal(Expected(delta), ReadAll(stream));
    }

    [Fact(DisplayName = "A sequential delta reads the base once, to its end")]
    public void SequentialDeltaReadsBaseToItsEnd()
    {
        using var merger = new GitDelta.Merger();
        merger.AddDelta(SequentialDelta);

        var input = new OneWayStream(Base, 4096);
        using (var stream = merger.OpenReadStream(input))
        {
            Assert.Equal(Expected(SequentialDelta), ReadAll(stream));
        }

        // Nothing was copied to memory or a file first. The unused tail of the base is read too, as that is where a
        // compressed base finds out whether its data was cut off.
        Assert.Equal(Base.Length, input.TotalRead);
        Assert.True(input.IsDisposed);
    }

    [Theory(DisplayName = "A sequential delta rejects a base which isn't the size it expects")]
    [InlineData(-1)]
    [InlineData(1)]
    public void SequentialDeltaChecksBaseSize(int sizeDifference)
    {
        using var merger = new GitDelta.Merger();
        merger.AddDelta(SequentialDelta);

        // Even though the part the delta copies from is all there
        byte[] wrongBase = sizeDifference < 0 ? Base[..^1] : [.. Base, 0];

        using var stream = merger.OpenReadStream(new OneWayStream(wrongBase, 4096));

        Assert.Throws<GitException>(() => ReadAll(stream));
    }

    [Fact(DisplayName = "A delta which goes back in the base is buffered in memory when the base is small")]
    public void RandomAccessDeltaUsesMemoryForSmallBases()
    {
        var before = TemporaryBaseFiles().ToHashSet();

        using var merger = new GitDelta.Merger();
        merger.AddDelta(RandomAccessDelta);

        var input = new OneWayStream(Base, 4096);
        using (var stream = merger.OpenReadStream(input))
        {
            Assert.True(input.IsDisposed, "The base has been copied, so it is no longer needed");
            Assert.Empty(TemporaryBaseFiles().Except(before));
            Assert.Equal(Expected(RandomAccessDelta), ReadAll(stream));
        }
    }

    [Fact(DisplayName = "A delta which goes back in the base uses a temporary file when the base is over the limit")]
    public void RandomAccessDeltaUsesFileForLargeBases()
    {
        var before = TemporaryBaseFiles().ToHashSet();

        using var merger = new GitDelta.Merger { BaseMemoryLimit = 16 };
        merger.AddDelta(RandomAccessDelta);

        using (var stream = merger.OpenReadStream(new OneWayStream(Base, 4096)))
        {
            Assert.Single(TemporaryBaseFiles().Except(before));
            Assert.Equal(Expected(RandomAccessDelta), ReadAll(stream));
        }

        Assert.Empty(TemporaryBaseFiles().Except(before));
    }

    [Fact(DisplayName = "The temporary file is removed when the stream is disposed before it is read")]
    public void TemporaryFileIsRemovedWithoutReading()
    {
        var before = TemporaryBaseFiles().ToHashSet();

        using var merger = new GitDelta.Merger { BaseMemoryLimit = 16 };
        merger.AddDelta(RandomAccessDelta);

        merger.OpenReadStream(new OneWayStream(Base, 4096)).Dispose();

        Assert.Empty(TemporaryBaseFiles().Except(before));
    }

    [Theory(DisplayName = "A base which can seek is read in place")]
    [InlineData(false)]
    [InlineData(true)]
    public void SeekableBaseGivesSameResult(bool randomAccess)
    {
        byte[] delta = randomAccess ? RandomAccessDelta : SequentialDelta;

        using var merger = new GitDelta.Merger { BaseMemoryLimit = 16 };
        merger.AddDelta(delta);

        var before = TemporaryBaseFiles().ToHashSet();
        using var stream = merger.OpenReadStream(new MemoryStream(Base));

        Assert.Empty(TemporaryBaseFiles().Except(before));
        Assert.Equal(Expected(delta), ReadAll(stream));
    }

    [Fact(DisplayName = "The base stays open when asked to, and is disposed otherwise")]
    public void BaseOwnership()
    {
        using var merger = new GitDelta.Merger();
        merger.AddDelta(SequentialDelta);

        var kept = new OneWayStream(Base, 4096);
        merger.OpenReadStream(kept, leaveOpen: true).Dispose();
        Assert.False(kept.IsDisposed);

        var released = new OneWayStream(Base, 4096);
        merger.OpenReadStream(released).Dispose();
        Assert.True(released.IsDisposed);
    }

    [Fact(DisplayName = "The disposal callback runs once, after the base was released")]
    public void DisposalCallback()
    {
        using var merger = new GitDelta.Merger();
        merger.AddDelta(SequentialDelta);

        var input = new OneWayStream(Base, 4096);
        int calls = 0;
        bool baseReleased = false;

        var stream = merger.OpenReadStream(input, onDisposed: () =>
        {
            ++calls;
            baseReleased = input.IsDisposed;
        });

        Assert.Equal(0, calls);

        stream.Dispose();
        stream.Dispose();

        Assert.Equal(1, calls);
        Assert.True(baseReleased);
        Assert.Throws<ObjectDisposedException>(() => stream.ReadByte());
    }

    [Fact(DisplayName = "A base which is shorter than expected fails")]
    public void ShortBaseFails()
    {
        byte[] shortBase = Base[..400];

        // Sequential: the last copy runs past the end of the data
        using (var merger = new GitDelta.Merger())
        {
            merger.AddDelta(SequentialDelta);
            using var stream = merger.OpenReadStream(new OneWayStream(shortBase, 4096));
            Assert.Throws<GitException>(() => ReadAll(stream));
        }

        // Not sequential: the base is copied first, and its size is checked
        using (var merger = new GitDelta.Merger())
        {
            merger.AddDelta(RandomAccessDelta);
            Assert.Throws<GitException>(() => merger.OpenReadStream(new OneWayStream(shortBase, 4096)));
        }
    }

    [Fact(DisplayName = "A base which is longer than expected fails when it has to be copied")]
    public void LongBaseFails()
    {
        using var merger = new GitDelta.Merger();
        merger.AddDelta(RandomAccessDelta);

        Assert.Throws<GitException>(() => merger.OpenReadStream(new OneWayStream([.. Base, 1], 4096)));
        Assert.Throws<GitException>(() => merger.OpenReadStream(new MemoryStream([.. Base, 1])));
    }

    [Fact(DisplayName = "Merged chains are read the same as they are applied")]
    public void MergedChainStreams()
    {
        // The second delta works on the 273 byte result of the sequential one, and goes back in it.
        byte[] second = TestDelta.Build(
            273,
            100 + 20,
            TestDelta.Copy(150, 100),
            TestDelta.Copy(0, 20));

        using var first = new ArrayPoolBufferWriter<byte>();
        GitDelta.Apply(Base, SequentialDelta, first);
        using var expected = new ArrayPoolBufferWriter<byte>();
        GitDelta.Apply(first.WrittenSpan, second, expected);

        using var merger = new GitDelta.Merger();
        merger.AddDelta(SequentialDelta);
        merger.AddDelta(second);

        using var stream = merger.OpenReadStream(new OneWayStream(Base, 64));

        Assert.Equal(expected.WrittenSpan.ToArray(), ReadAll(stream));
    }

    [Fact(DisplayName = "The Apply overloads which take streams still work for both access patterns")]
    public void ApplyOverloadsStillWork()
    {
        foreach (byte[] delta in new[] { SequentialDelta, RandomAccessDelta })
        {
            using var merger = new GitDelta.Merger();
            merger.AddDelta(delta);

            using var writer = new ArrayPoolBufferWriter<byte>();
            merger.Apply(new OneWayStream(Base, 100), writer);

            using var output = new MemoryStream();
            merger.Apply(new OneWayStream(Base, 100), output);

            using var seekable = new MemoryStream();
            merger.Apply(new MemoryStream(Base), seekable);

            byte[] expected = Expected(delta);
            Assert.Equal(expected, writer.WrittenSpan.ToArray());
            Assert.Equal(expected, output.ToArray());
            Assert.Equal(expected, seekable.ToArray());
        }
    }

    [Fact(DisplayName = "An empty read is not the end of the stream")]
    public void EmptyReadReturnsZero()
    {
        using var merger = new GitDelta.Merger();
        merger.AddDelta(SequentialDelta);

        using var stream = merger.OpenReadStream(new OneWayStream(Base, 4096));

        Assert.Equal(0, stream.Read(Span<byte>.Empty));
        Assert.Equal(Expected(SequentialDelta), ReadAll(stream));
    }
}
