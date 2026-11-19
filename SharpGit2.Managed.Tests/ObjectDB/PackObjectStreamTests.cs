using System.Buffers;
using System.Collections.Concurrent;

using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.ObjectDB.Backends.Pack;
using SharpGit2.Managed.Tests.Config;

namespace SharpGit2.Managed.Tests.ObjectDB;

/// <summary>
/// Streaming objects out of a pack: plain objects, and deltas which read their base in order or not.
/// </summary>
// Serialized: LargeRandomAccessBaseUsesFile counts the delta temporary files in the shared temp folder, which a
// concurrent test streaming a large delta adds to
[Collection(SearchPathCollection.Name)]
public sealed class PackObjectStreamTests : SharpGit2BasicTests, IDisposable
{
    private const byte BaseLabel = 0x10, SequentialLabel = 0x20, RandomLabel = 0x30, ChainLabel = 0x40, LargeLabel = 0x50;

    private static readonly byte[] BaseData = MakeData(100_000, 1);
    private static readonly byte[] LargeData = MakeData(3_000_000, 2);

    private readonly string directory = Directory.CreateTempSubdirectory("SharpGit2-ObjectStream-").FullName;
    private readonly string indexPath;
    private readonly GitPackFile pack;
    private readonly Dictionary<byte, (long offset, byte[] content)> objects = [];

    private static byte[] MakeData(int size, int seed)
    {
        // Mixes noise and repeats, so that it compresses somewhat but not to nothing
        var data = new byte[size];
        var random = new Random(seed);
        for (int i = 0; i < size; i += 64)
        {
            var span = data.AsSpan(i, Math.Min(64, size - i));
            if (random.Next(2) == 0)
            {
                random.NextBytes(span);
            }
            else
            {
                span.Fill((byte)random.Next(256));
            }
        }

        return data;
    }

    private static byte[] Apply(byte[] @base, byte[] delta)
    {
        using var destination = new ArrayPoolBufferWriter<byte>();
        GitDelta.Apply(@base, delta, destination);
        return destination.WrittenSpan.ToArray();
    }

    public PackObjectStreamTests()
    {
        var builder = new TestPackBuilder();

        long baseOffset = builder.AddBlob(BaseLabel, BaseData);
        this.objects[BaseLabel] = (baseOffset, BaseData);

        // Copies which only move forward, with gaps
        byte[] sequential = TestDelta.Build(
            BaseData.Length,
            5_000 + 3 + 20_000,
            TestDelta.Copy(1_000, 5_000),
            TestDelta.Insert("xyz"u8),
            TestDelta.Copy(50_000, 20_000));
        long sequentialOffset = builder.AddOffsetDelta(SequentialLabel, baseOffset, sequential);
        byte[] sequentialData = Apply(BaseData, sequential);
        this.objects[SequentialLabel] = (sequentialOffset, sequentialData);

        // Copies which go back in the base
        byte[] random = TestDelta.Build(
            BaseData.Length,
            30_000 + 10_000 + 3,
            TestDelta.Copy(60_000, 30_000),
            TestDelta.Copy(0, 10_000),
            TestDelta.Insert("abc"u8));
        long randomOffset = builder.AddOffsetDelta(RandomLabel, baseOffset, random);
        this.objects[RandomLabel] = (randomOffset, Apply(BaseData, random));

        // A delta of a delta, which goes back in the result of the first
        byte[] chain = TestDelta.Build(
            sequentialData.Length,
            8_000 + 4_000,
            TestDelta.Copy(15_000, 8_000),
            TestDelta.Copy(100, 4_000));
        long chainOffset = builder.AddOffsetDelta(ChainLabel, sequentialOffset, chain);
        this.objects[ChainLabel] = (chainOffset, Apply(sequentialData, chain));

        long largeOffset = builder.AddBlob(LargeLabel, LargeData);
        this.objects[LargeLabel] = (largeOffset, LargeData);

        this.indexPath = builder.Save(this.directory, "pack-objectstream");
        this.pack = new GitPackFile(this.indexPath, GitObjectIDType.SHA1);
    }

    public void Dispose()
    {
        this.pack.Free(false);

        try
        {
            Directory.Delete(this.directory, true);
        }
        catch (DirectoryNotFoundException)
        {
        }
    }

    private static byte[] ReadAll(Stream stream)
    {
        using var result = new MemoryStream();
        stream.CopyTo(result);
        return result.ToArray();
    }

    public static TheoryData<byte> Labels => [BaseLabel, SequentialLabel, RandomLabel, ChainLabel, LargeLabel];

    [Theory(DisplayName = "A packed object can be read as a stream")]
    [MemberData(nameof(Labels))]
    public void ObjectsStream(byte label)
    {
        var (offset, content) = this.objects[label];

        Assert.True(this.pack.TryOpenObjectStream(offset, out var type, out long size, out var stream));

        using (stream)
        {
            Assert.Equal(GitObjectType.Blob, type);
            Assert.Equal(content.Length, size);
            Assert.True(content.AsSpan().SequenceEqual(ReadAll(stream)));
        }
    }

    [Theory(DisplayName = "A streamed object matches what Unpack gives")]
    [MemberData(nameof(Labels))]
    public void StreamMatchesUnpack(byte label)
    {
        var (offset, content) = this.objects[label];

        var writer = new ArrayBufferWriter<byte>();
        this.pack.Unpack(offset, writer);

        Assert.True(content.AsSpan().SequenceEqual(writer.WrittenSpan));
    }

    [Fact(DisplayName = "Small reads give the same data as large ones")]
    public void SmallReads()
    {
        foreach (byte label in new[] { BaseLabel, SequentialLabel, RandomLabel })
        {
            var (offset, content) = this.objects[label];

            Assert.True(this.pack.TryOpenObjectStream(offset, out _, out _, out var stream));

            using (stream)
            {
                var buffer = new byte[13];
                var result = new List<byte>();
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    result.AddRange(buffer.AsSpan(0, read).ToArray());
                }

                Assert.True(content.AsSpan().SequenceEqual(result.ToArray()));
            }
        }
    }

    [Fact(DisplayName = "Streams stay readable after the pack is freed")]
    public void StreamsSurviveFreeingThePack()
    {
        var streams = new List<(byte label, Stream stream)>();

        // The pack is only freed here, and the streams are still open
        using (var own = new GitPackFile(this.indexPath, GitObjectIDType.SHA1))
        {
            foreach (var (label, (offset, _)) in this.objects)
            {
                Assert.True(own.TryOpenObjectStream(offset, out _, out _, out var stream));
                streams.Add((label, stream));
            }

            own.Free(false);
        }

        foreach (var (label, stream) in streams)
        {
            using (stream)
            {
                Assert.True(this.objects[label].content.AsSpan().SequenceEqual(ReadAll(stream)));
            }
        }
    }

    [Fact(DisplayName = "Disposed and unread streams return what they held, and the pack keeps working")]
    public void DisposingUnreadStreams()
    {
        for (int i = 0; i < 20; ++i)
        {
            foreach (var (offset, _) in this.objects.Values)
            {
                Assert.True(this.pack.TryOpenObjectStream(offset, out _, out _, out var stream));
                stream.Dispose();
                stream.Dispose();
            }
        }

        foreach (var (offset, content) in this.objects.Values)
        {
            var writer = new ArrayBufferWriter<byte>();
            this.pack.Unpack(offset, writer);
            Assert.True(content.AsSpan().SequenceEqual(writer.WrittenSpan));
        }
    }

    [Fact(DisplayName = "Several streams can be read at the same time from different threads")]
    public void ConcurrentStreams()
    {
        var failures = new ConcurrentQueue<string>();
        var all = this.objects.Values.ToArray();

        Parallel.For(0, 40, i =>
        {
            var (offset, content) = all[i % all.Length];

            if (!this.pack.TryOpenObjectStream(offset, out _, out _, out var stream))
            {
                failures.Enqueue("Not found");
                return;
            }

            using (stream)
            {
                if (!content.AsSpan().SequenceEqual(ReadAll(stream)))
                {
                    failures.Enqueue($"Wrong data for {offset}");
                }
            }
        });

        Assert.Empty(failures);
    }

    [Fact(DisplayName = "An object which is smaller than its header says fails when read")]
    public void ShortObjectFails()
    {
        var builder = new TestPackBuilder();
        long offset = builder.AddBlob(0x01, new byte[100], declaredSize: 200);
        string index = builder.Save(this.directory, "pack-short");
        var own = new GitPackFile(index, GitObjectIDType.SHA1);

        try
        {
            Assert.True(own.TryOpenObjectStream(offset, out _, out long size, out var stream));
            Assert.Equal(200, size);

            using (stream)
            {
                Assert.Throws<GitObjectDatabaseException>(() => ReadAll(stream));
            }
        }
        finally
        {
            own.Free(false);
        }
    }

    [Fact(DisplayName = "An object which is larger than its header says fails when read")]
    public void LongObjectFails()
    {
        var builder = new TestPackBuilder();
        long offset = builder.AddBlob(0x01, new byte[100], declaredSize: 50);
        string index = builder.Save(this.directory, "pack-long");
        var own = new GitPackFile(index, GitObjectIDType.SHA1);

        try
        {
            Assert.True(own.TryOpenObjectStream(offset, out _, out _, out var stream));

            using (stream)
            {
                Assert.Throws<GitObjectDatabaseException>(() => ReadAll(stream));
            }
        }
        finally
        {
            own.Free(false);
        }
    }

    [Fact(DisplayName = "A stream of a freed pack can't be opened")]
    public void OpeningFromAFreedPackFails()
    {
        var own = new GitPackFile(this.indexPath, GitObjectIDType.SHA1);
        own.Free(false);

        Assert.Throws<ObjectDisposedException>(() => own.TryOpenObjectStream(this.objects[BaseLabel].offset, out _, out _, out _));
    }

    [Fact(DisplayName = "A delta of a base over the memory limit that goes back in it streams through a temporary file")]
    public void LargeRandomAccessBaseUsesFile()
    {
        // Just over the limit for buffering in memory
        byte[] largeBase = MakeData(Constants.DeltaBaseMemoryLimit + 4096, 3);

        byte[] delta = TestDelta.Build(
            largeBase.Length,
            200_000 + 100_000,
            TestDelta.Copy(Constants.DeltaBaseMemoryLimit - 200_000, 200_000),
            TestDelta.Copy(10, 100_000));

        var builder = new TestPackBuilder();
        long baseOffset = builder.AddBlob(0x01, largeBase);
        long deltaOffset = builder.AddOffsetDelta(0x02, baseOffset, delta);
        string index = builder.Save(this.directory, "pack-large");

        byte[] expected = Apply(largeBase, delta);
        var before = Directory.EnumerateFiles(Path.GetTempPath(), "sharpgit2-delta-*.tmp").ToHashSet();
        var own = new GitPackFile(index, GitObjectIDType.SHA1);

        try
        {
            Assert.True(own.TryOpenObjectStream(deltaOffset, out _, out long size, out var stream));
            Assert.Equal(expected.Length, size);

            using (stream)
            {
                Assert.Single(Directory.EnumerateFiles(Path.GetTempPath(), "sharpgit2-delta-*.tmp").Except(before));
                Assert.True(expected.AsSpan().SequenceEqual(ReadAll(stream)));
            }

            Assert.Empty(Directory.EnumerateFiles(Path.GetTempPath(), "sharpgit2-delta-*.tmp").Except(before));
        }
        finally
        {
            own.Free(false);
        }
    }

    [Fact(DisplayName = "The pack backend advertises and serves streams")]
    public void BackendStreams()
    {
        using var backend = GitObjectDatabase.OnePackBackend(this.indexPath, new GitObjectDatabasePackBackendOptions(GitObjectIDType.SHA1));

        Assert.True((backend.SupportedOperations & GitOdbBackendSupportedOperations.ReadStream) != 0);

        foreach (var (label, (_, content)) in this.objects)
        {
            var id = new GitObjectID(GitObjectIDType.SHA1, TestPackBuilder.IdOf(label));

            Assert.True(backend.TryReadStream(in id, out var type, out long size, out var stream));

            using (stream)
            {
                Assert.Equal(GitObjectType.Blob, type);
                Assert.Equal(content.Length, size);
                Assert.True(content.AsSpan().SequenceEqual(ReadAll(stream)));
            }
        }

        var missing = new GitObjectID(GitObjectIDType.SHA1, TestPackBuilder.IdOf(0x99));
        Assert.False(backend.TryReadStream(in missing, out _, out long missingSize, out var none));
        Assert.Equal(0, missingSize);
        Assert.Null(none);
    }
}
