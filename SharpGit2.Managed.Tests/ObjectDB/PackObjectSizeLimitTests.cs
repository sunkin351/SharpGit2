using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.ObjectDB.Backends.Pack;

namespace SharpGit2.Managed.Tests.ObjectDB;

/// <summary>
/// <see cref="GitOptions.MaxPackObjectSize"/>, and the delta size checks that make it meaningful.
/// Includes the pack limit tests.
/// </summary>
public class PackObjectSizeLimitTests : SharpGit2BasicTests
{
    private static readonly byte[] Base = "abcd"u8.ToArray();

    // A delta needs a base to copy from, and a base of 0x10000 bytes makes the longest copy a single instruction can express legal
    private static readonly byte[] LargeBase = new byte[0x10000];

    private sealed class Overrides : GitOptions.IOverride
    {
        public int? MaxPackObjectSize { get; set; }
    }

    private static void WithLimit(int limit, Action action)
    {
        GitOptions.OverrideForThread(new Overrides { MaxPackObjectSize = limit });
        try
        {
            action();
        }
        finally
        {
            GitOptions.OverrideForThread(null);
        }
    }

    // ---- building deltas ----

    private static byte[] Delta(int baseSize, int resultSize, params byte[][] instructions)
    {
        var delta = new List<byte>();

        WriteSize(delta, (ulong)baseSize);
        WriteSize(delta, (ulong)resultSize);

        foreach (var instruction in instructions)
        {
            delta.AddRange(instruction);
        }

        return [.. delta];
    }

    private static void WriteSize(List<byte> delta, ulong size)
    {
        do
        {
            byte value = (byte)(size & 0x7f);
            size >>= 7;
            delta.Add(size != 0 ? (byte)(value | 0x80) : value);
        }
        while (size != 0);
    }

    /// <summary>Copy <paramref name="length"/> bytes from the base at <paramref name="offset"/>. A length of 0 means 0x10000.</summary>
    private static byte[] Copy(byte offset, byte length) => [0x80 | 0x01 | 0x10, offset, length];

    private static byte[] Insert(params byte[] data) => [(byte)data.Length, .. data];

    private static void Apply(byte[] @base, byte[] delta)
    {
        using var destination = new ArrayPoolBufferWriter<byte>();

        GitDelta.Apply(@base, delta, destination);
    }

    // ---- the option ----

    [Fact(DisplayName = "MaxPackObjectSize defaults to int.MaxValue, as in libgit2")]
    public void DefaultValue()
    {
        Assert.Equal(int.MaxValue, GitOptions.MaxPackObjectSize);
    }

    [Fact(DisplayName = "MaxPackObjectSize rejects negative values")]
    public void RejectsNegative()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => GitOptions.MaxPackObjectSize = -1);
        Assert.Equal(int.MaxValue, GitOptions.MaxPackObjectSize);
    }

    [Fact(DisplayName = "MaxPackObjectSize can be overridden for a thread")]
    public void ThreadOverride()
    {
        WithLimit(1234, () => Assert.Equal(1234, GitOptions.MaxPackObjectSize));

        Assert.Equal(int.MaxValue, GitOptions.MaxPackObjectSize);
    }

    // ---- GitDelta.Apply ----

    [Fact(DisplayName = "Apply produces the declared result")]
    public void ApplyValid()
    {
        using var destination = new ArrayPoolBufferWriter<byte>();

        GitDelta.Apply(Base, Delta(4, 6, Copy(1, 3), Insert(0x78, 0x79, 0x7a)), destination);

        Assert.Equal("bcdxyz"u8.ToArray(), destination.WrittenSpan.ToArray());
    }

    [Fact(DisplayName = "Apply rejects a result larger than the limit")]
    public void ApplyOverLimit()
    {
        byte[] delta = Delta(4, 6, Copy(1, 3), Insert(0x78, 0x79, 0x7a));

        WithLimit(5, () => Assert.Throws<GitObjectDatabaseException>(() => Apply(Base, delta)));
        WithLimit(6, () => Apply(Base, delta)); // Exactly at the limit is fine
    }

    [Fact(DisplayName = "Apply reports an enormous result size as too large rather than overflowing")]
    public void ApplyEnormousSize()
    {
        // The result size is ulong.MaxValue, encoded in 10 bytes
        byte[] delta = [0x04, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x01, .. Copy(0, 4)];

        Assert.Throws<GitObjectDatabaseException>(() => Apply(Base, delta));

        // The merger reads its header the same way as when only the size of an object is wanted, and
        // 2^64 - 1 isn't a possible size for it. It doesn't overflow though.
        using var merger = new GitDelta.Merger();
        Assert.Throws<InvalidDataException>(() => merger.AddDelta(delta));
    }

    [Fact(DisplayName = "Apply rejects a size header that is too long to be valid")]
    public void ApplyOverlongSizeHeader()
    {
        // 11 bytes is more than a 64 bit value can need
        byte[] delta = [0x04, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x01, .. Copy(0, 4)];

        Assert.Throws<InvalidDataException>(() => Apply(Base, delta));
    }

    [Fact(DisplayName = "Apply fails before writing more than the declared result")]
    public void ApplyOverproduces()
    {
        using var destination = new ArrayPoolBufferWriter<byte>();

        Assert.Throws<InvalidDataException>(() => GitDelta.Apply(Base, Delta(4, 2, Copy(0, 4)), destination));
        Assert.Equal(0, destination.WrittenCount);

        Assert.Throws<InvalidDataException>(() => GitDelta.Apply(Base, Delta(4, 2, Insert(1, 2, 3)), destination));
        Assert.Equal(0, destination.WrittenCount);
    }

    [Fact(DisplayName = "Apply fails if the result is shorter than declared")]
    public void ApplyUnderproduces()
    {
        Assert.Throws<InvalidDataException>(() => Apply(Base, Delta(4, 8, Copy(0, 4))));
    }

    [Fact(DisplayName = "Apply fails on an insert that runs past the end of the delta")]
    public void ApplyTruncatedInsert()
    {
        // An insert of 5 bytes with only 2 present
        Assert.Throws<InvalidDataException>(() => Apply(Base, [0x04, 0x05, 0x05, 0x01, 0x02]));
    }

    // ---- GitDelta.Merger: the path packs actually use ----

    [Fact(DisplayName = "Merger accepts a delta that produces what it declares")]
    public void MergerValid()
    {
        using var merger = new GitDelta.Merger();
        merger.AddDelta(Delta(4, 6, Copy(1, 3), Insert(0x78, 0x79, 0x7a)));

        using var destination = new ArrayPoolBufferWriter<byte>();
        merger.Apply(Base, destination);

        Assert.Equal("bcdxyz"u8.ToArray(), destination.WrittenSpan.ToArray());
    }

    [Fact(DisplayName = "Merger rejects a result larger than the limit")]
    public void MergerOverLimit()
    {
        byte[] delta = Delta(4, 6, Copy(1, 3), Insert(0x78, 0x79, 0x7a));

        WithLimit(5, () =>
        {
            using var merger = new GitDelta.Merger();

            Assert.Throws<GitObjectDatabaseException>(() => merger.AddDelta(delta));
        });

        WithLimit(6, () =>
        {
            using var merger = new GitDelta.Merger();

            merger.AddDelta(delta);
        });
    }

    [Fact(DisplayName = "Merger rejects a first delta that produces more or less than it declares")]
    public void MergerFirstDeltaSizeMismatch()
    {
        using var merger1 = new GitDelta.Merger();
        Assert.Throws<InvalidDataException>(() => merger1.AddDelta(Delta(4, 2, Copy(0, 4))));

        using var merger2 = new GitDelta.Merger();
        Assert.Throws<InvalidDataException>(() => merger2.AddDelta(Delta(4, 8, Copy(0, 4))));
    }

    [Fact(DisplayName = "A small delta can't expand far beyond its declared size")]
    public void MergerAmplification()
    {
        // Declares a result of 2 bytes, then asks for 50 copies of 64 KiB (3 MiB). Each copy takes 3 bytes of delta.
        var instructions = Enumerable.Repeat(Copy(0, 0), 50).ToArray();
        byte[] delta = Delta(LargeBase.Length, 2, instructions);

        using var merger = new GitDelta.Merger();

        Assert.Throws<InvalidDataException>(() => merger.AddDelta(delta));
    }

    [Fact(DisplayName = "Merger rejects a later delta of a chain whose result is over the limit")]
    public void MergerChainOverLimit()
    {
        byte[] first = Delta(4, 6, Copy(1, 3), Insert(0x78, 0x79, 0x7a));
        byte[] second = Delta(6, 12, Copy(0, 6), Copy(0, 6));

        WithLimit(11, () =>
        {
            using var merger = new GitDelta.Merger();

            merger.AddDelta(first);

            Assert.Throws<GitObjectDatabaseException>(() => merger.AddDelta(second));
        });

        WithLimit(12, () =>
        {
            using var merger = new GitDelta.Merger();

            merger.AddDelta(first);
            merger.AddDelta(second);

            using var destination = new ArrayPoolBufferWriter<byte>();
            merger.Apply(Base, destination);

            Assert.Equal("bcdxyzbcdxyz"u8.ToArray(), destination.WrittenSpan.ToArray());
        });
    }

    [Fact(DisplayName = "Merger rejects a later delta of a chain that overproduces")]
    public void MergerChainOverproduces()
    {
        using var merger = new GitDelta.Merger();
        merger.AddDelta(Delta(4, 6, Copy(1, 3), Insert(0x78, 0x79, 0x7a)));

        Assert.Throws<InvalidDataException>(() => merger.AddDelta(Delta(6, 3, Copy(0, 6))));
    }

    // ---- pack limit tests ----

    // The fixture is a pack of two objects, the second a delta that declares a result of about 100 MB.
    // The indexer can't be driven all the way yet, as GitIndexer.Commit() doesn't resolve deltas, so the delta is
    // taken out of the pack the way the indexer would, and handed to the merger that will apply it.
    private static GitDelta.Merger? AddFixtureDelta(string fixturePath)
    {
        byte[] pack = File.ReadAllBytes(fixturePath);
        string directory = Path.Combine(Path.GetTempPath(), nameof(PackObjectSizeLimitTests) + "_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(directory, "pack"));

        var merger = new GitDelta.Merger();
        try
        {
            using var indexer = new GitIndexer(directory, 0, null, null);

            indexer.Append(pack, new GitIndexerProgress());

            var delta = indexer.deltas.Single();
            var memory = pack.AsMemory((int)delta.Offset);

            Assert.True(GitPackFile.TryParseObjectHeader(memory.Span, out int consumed, out var type, out _));

            int skip = consumed;
            if (type == GitPackFile.REF_Delta_Object)
            {
                skip += 20;
            }
            else
            {
                Assert.Equal(GitPackFile.Offset_Delta_Object, type);

                while ((memory.Span[skip++] & 0x80) != 0)
                {
                }
            }

            using var zstream = new System.IO.Compression.ZLibStream(
                new MemoryStream(memory[skip..].ToArray()),
                System.IO.Compression.CompressionMode.Decompress);

            merger.AddDelta(zstream);
            return merger;
        }
        catch
        {
            merger.Dispose();
            throw;
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact(DisplayName = "The delta in libgit2's delta_100mb.pack is refused when it is over the limit")]
    public void FixtureDeltaOverLimit()
    {
        WithLimit(42 * 1024 * 1024, () =>
        {
            var exception = Assert.Throws<GitObjectDatabaseException>(() => AddFixtureDelta(Fixture("delta_100mb.pack")));

            Assert.Contains("Overly large object", exception.Message);
        });
    }

    [Fact(DisplayName = "The delta in libgit2's delta_100mb.pack is accepted when the limit allows it")]
    public void FixtureDeltaWithinLimit()
    {
        using var merger = AddFixtureDelta(Fixture("delta_100mb.pack"))!;

        // About 100 MB, built from copies of 64 KiB
        Assert.InRange(merger.ExpectedOutputSize, 90L * 1024 * 1024, 110L * 1024 * 1024);
    }

    private static void DeleteDirectory(string directory)
    {
        foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(directory, true);
    }

    [Fact(DisplayName = "Indexing a pack with an object over the limit fails (libgit2: pack/limits max_object_size)")]
    public void IndexerMaxObjectSize()
    {
        byte[] pack = File.ReadAllBytes(Fixture("delta_100mb.pack"));
        string directory = Path.Combine(Path.GetTempPath(), nameof(PackObjectSizeLimitTests) + "_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        try
        {
            WithLimit(42 * 1024 * 1024, () =>
            {
                using var indexer = new GitIndexer(directory, 0, null, null);
                var stats = new GitIndexerProgress();

                indexer.Append(pack, stats);

                var exception = Assert.Throws<GitObjectDatabaseException>(() => indexer.Commit(stats));

                Assert.Contains("Overly large object", exception.Message);
            });

            Assert.Empty(Directory.GetFiles(directory)); // Nothing was left behind
        }
        finally
        {
            DeleteDirectory(directory);
        }
    }

    [Fact(DisplayName = "The same pack is indexed when the limit allows its objects")]
    public void IndexerWithinLimit()
    {
        byte[] pack = File.ReadAllBytes(Fixture("delta_100mb.pack"));
        string directory = Path.Combine(Path.GetTempPath(), nameof(PackObjectSizeLimitTests) + "_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        try
        {
            using var indexer = new GitIndexer(directory, 0, null, null);
            var stats = new GitIndexerProgress();

            indexer.Append(pack, stats);
            indexer.Commit(stats);

            Assert.Equal(2u, stats.IndexedObjects);
            Assert.Equal(1u, stats.IndexedDeltas);
            Assert.Equal(2, Directory.GetFiles(directory).Length); // The pack and its index
        }
        finally
        {
            DeleteDirectory(directory);
        }
    }
}
