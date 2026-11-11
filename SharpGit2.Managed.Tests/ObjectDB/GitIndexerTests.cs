using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed.Tests.ObjectDB;

/// <summary>
/// Indexing packs.
/// </summary>
public sealed class GitIndexerTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"{nameof(GitIndexerTests)}_{Guid.NewGuid():N}");

    private string ObjectsDirectory => Path.Combine(this.root, "objects");
    private string PackDirectory => Path.Combine(this.ObjectsDirectory, "pack");

    public GitIndexerTests()
    {
        Directory.CreateDirectory(this.PackDirectory);
    }

    public void Dispose()
    {
        foreach (string file in Directory.EnumerateFiles(this.root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(this.root, true);
    }

    private GitIndexer NewIndexer(
        bool verify = true,
        GitObjectDatabase? odb = null,
        GitIndexerProgressCallback? progress = null,
        GitObjectIDType type = GitObjectIDType.SHA1,
        string? directory = null)
    {
        return new GitIndexer(directory ?? this.PackDirectory, 0, odb, progress, verify, type);
    }

    private string[] FileNames(string? directory = null) =>
        Directory.GetFiles(directory ?? this.PackDirectory).Select(f => Path.GetFileName(f)).Order().ToArray();

    private static GitIndexerProgress Index(GitIndexer indexer, byte[] pack)
    {
        var stats = new GitIndexerProgress();

        indexer.Append(pack, stats);
        indexer.Commit(stats);

        return stats;
    }

    // ---- building packs ----

    private static byte[] BuildPack(GitObjectIDType oidType, params (GitObjectType Type, byte[] Data)[] objects)
    {
        using var pack = new MemoryStream();

        pack.Write("PACK"u8);
        pack.Write(BitConverter.GetBytes(BinaryPrimitives.ReverseEndianness(2u)));
        pack.Write(BitConverter.GetBytes(BinaryPrimitives.ReverseEndianness((uint)objects.Length)));

        foreach (var (type, data) in objects)
        {
            long size = data.Length;
            byte first = (byte)(((int)type << 4) | (int)(size & 0x0f));
            size >>= 4;

            if (size > 0)
            {
                first |= 0x80;
            }

            pack.WriteByte(first);

            while (size > 0)
            {
                byte next = (byte)(size & 0x7f);
                size >>= 7;
                pack.WriteByte(size > 0 ? (byte)(next | 0x80) : next);
            }

            using (var compressor = new ZLibStream(pack, CompressionLevel.Optimal, leaveOpen: true))
            {
                compressor.Write(data); // Data is never empty here, as that would compress to nothing at all
            }
        }

        using var hash = IncrementalHash.CreateHash(oidType.GetHashAlgorithmName());
        hash.AppendData(pack.ToArray());
        pack.Write(hash.GetHashAndReset());

        return pack.ToArray();
    }

    private static GitObjectID IdOf(GitObjectType type, byte[] data, GitObjectIDType oidType = GitObjectIDType.SHA1) =>
        GitObjectDatabase.Hash(data, type, oidType);

    private static byte[] RawId(GitObjectID id, GitObjectIDType oidType = GitObjectIDType.SHA1) =>
        ((ReadOnlySpan<byte>)id.Id)[..oidType.HashSize].ToArray();

    private static byte[] TreeData(GitObjectIDType oidType, params (string Mode, string Name, GitObjectID Id)[] entries) =>
        [.. entries.SelectMany(e => Encoding.UTF8.GetBytes($"{e.Mode} {e.Name}\0").Concat(RawId(e.Id, oidType)))];

    private static byte[] CommitData(GitObjectID tree, params GitObjectID[] parents) =>
        Encoding.UTF8.GetBytes(
            $"tree {tree}\n{string.Concat(parents.Select(p => $"parent {p}\n"))}author A <a@example.com> 0 +0000\ncommitter A <a@example.com> 0 +0000\n\nmessage\n");

    private static byte[] BlobData(string text) => Encoding.UTF8.GetBytes(text);

    [Theory(DisplayName = "Indexer: out of order (libgit2: out_of_order, out_of_order_with_connectivity_checks)")]
    [InlineData(true)]
    [InlineData(false)]
    public void OutOfOrder(bool verify)
    {
        using var indexer = this.NewIndexer(verify);

        var stats = Index(indexer, IndexerPackData.OutOfOrder);

        Assert.Equal(3u, stats.TotalObjects);
        Assert.Equal(3u, stats.ReceivedObjects);
        Assert.Equal(3u, stats.IndexedObjects);
        Assert.Equal(2u, stats.TotalDeltas);
        Assert.Equal(2u, stats.IndexedDeltas);
    }

    [Fact(DisplayName = "Indexer: a pack without a trailer can't be committed (libgit2: missing_trailer)")]
    public void MissingTrailer()
    {
        using var indexer = this.NewIndexer();
        var stats = new GitIndexerProgress();

        indexer.Append(IndexerPackData.MissingTrailer, stats);

        Assert.Throws<InvalidDataException>(() => indexer.Commit(stats));
    }

    [Fact(DisplayName = "Indexer: a leaky pack can't be committed (libgit2: leaky)")]
    public void Leaky()
    {
        using var indexer = this.NewIndexer();
        var stats = new GitIndexerProgress();

        indexer.Append(IndexerPackData.Leaky, stats);

        Assert.Throws<InvalidDataException>(() => indexer.Commit(stats));
    }

    [Fact(DisplayName = "Indexer: an incomplete pack fails with verification (libgit2: incomplete_pack_fails_with_strict)")]
    public void IncompleteFailsWithVerification()
    {
        using var indexer = this.NewIndexer(verify: true);
        var stats = new GitIndexerProgress();

        indexer.Append(IndexerPackData.Incomplete, stats);

        Assert.Throws<InvalidDataException>(() => indexer.Commit(stats));

        Assert.Equal(2u, stats.TotalObjects);
        Assert.Equal(2u, stats.ReceivedObjects);
        Assert.Equal(2u, stats.IndexedObjects);
    }

    [Fact(DisplayName = "Indexer: an incomplete pack is accepted without verification")]
    public void IncompleteWithoutVerification()
    {
        using var indexer = this.NewIndexer(verify: false);

        var stats = Index(indexer, IndexerPackData.Incomplete);

        Assert.Equal(2u, stats.IndexedObjects);
    }

    [Fact(DisplayName = "Indexer: no temporary files are left behind (libgit2: no_tmp_files)")]
    public void NoTemporaryFiles()
    {
        Assert.Empty(this.FileNames());

        using (var indexer = this.NewIndexer())
        {
            Assert.Single(this.FileNames()); // The pack being written
        }

        Assert.Empty(this.FileNames());

        using (var indexer = this.NewIndexer())
        {
            var stats = new GitIndexerProgress();

            indexer.Append(IndexerPackData.MissingTrailer, stats);
            Assert.ThrowsAny<Exception>(() => indexer.Commit(stats));
        }

        Assert.Empty(this.FileNames());
    }

    // ---- thin packs: only recognised for now ----

    [Fact(DisplayName = "Indexer: a thin pack can't be fixed without an object database")]
    public void ThinPackWithoutOdb()
    {
        using var indexer = this.NewIndexer();
        var stats = new GitIndexerProgress();

        indexer.Append(IndexerPackData.Thin, stats);

        var exception = Assert.Throws<GitIndexerException>(() => indexer.Commit(stats));
        Assert.Contains("thin pack without an ODB", exception.Message);
    }

    [Fact(DisplayName = "Indexer: a thin pack can't be fixed if the object database lacks the base")]
    public void ThinPackMissingBase()
    {
        using var odb = new GitObjectDatabase(GitObjectIDType.SHA1);
        using var indexer = this.NewIndexer(odb: odb);
        var stats = new GitIndexerProgress();

        indexer.Append(IndexerPackData.Thin, stats);

        Assert.Throws<GitIndexerException>(() => indexer.Commit(stats));
    }

    [Fact(DisplayName = "Indexer: fix thin (libgit2: fix_thin)")]
    public void FixThin()
    {
        using var odb = this.NewOdbWithBase();
        using var indexer = this.NewIndexer(odb: odb);

        var stats = Index(indexer, IndexerPackData.Thin);

        Assert.Equal(2u, stats.TotalObjects);
        Assert.Equal(2u, stats.ReceivedObjects);
        Assert.Equal(2u, stats.IndexedObjects);
        Assert.Equal(1u, stats.LocalObjects);
        Assert.Equal("fefdb2d740a3a6b6c03a0c7d6ce431c6d5810e13", indexer.Name);

        // The fixed pack, with the base added to it, must itself be a valid and complete pack
        byte[] fixedPack = File.ReadAllBytes(Path.Combine(this.PackDirectory, "pack-fefdb2d740a3a6b6c03a0c7d6ce431c6d5810e13.pack"));
        string second = Path.Combine(this.root, "second");
        Directory.CreateDirectory(second);

        using var again = this.NewIndexer(directory: second);
        var secondStats = Index(again, fixedPack);

        Assert.Equal(3u, secondStats.TotalObjects);
        Assert.Equal(3u, secondStats.ReceivedObjects);
        Assert.Equal(3u, secondStats.IndexedObjects);
        Assert.Equal(0u, secondStats.LocalObjects);
    }

    [Fact(DisplayName = "Indexer: a thin pack with a corrupt length fails (libgit2: corrupt_length)")]
    public void CorruptLength()
    {
        using var odb = this.NewOdbWithBase();
        using var indexer = this.NewIndexer(odb: odb);
        var stats = new GitIndexerProgress();

        // The size of a delta is checked before it is resolved, so a bad one fails here rather than at commit
        Assert.Throws<InvalidDataException>(() =>
        {
            indexer.Append(IndexerPackData.CorruptThin, stats);
            indexer.Commit(stats);
        });
    }

    private GitObjectDatabase NewOdbWithBase()
    {
        string objects = Path.Combine(this.root, "odb");
        Directory.CreateDirectory(objects);

        var odb = new GitObjectDatabase(GitObjectIDType.SHA1);
        odb.AddBackend(
            GitObjectDatabase.LooseBackend(objects, new GitObjectDatabaseLooseBackendOptions { ObjectIdType = GitObjectIDType.SHA1 }),
            1);

        var id = odb.Write(IndexerPackData.BaseObject, GitObjectType.Blob);
        Assert.Equal("e68fe8129b546b101aee9510c5328e7f21ca1d18", id.ToString());

        return odb;
    }

    // ---- the files that come out ----

    [Fact(DisplayName = "Indexer: the pack and its index are written, named after the pack's checksum")]
    public void WritesPackAndIndex()
    {
        using var indexer = this.NewIndexer();

        Index(indexer, IndexerPackData.OutOfOrder);

        string name = indexer.Name!;
        Assert.Equal(40, name.Length);
        Assert.Equal([$"pack-{name}.idx", $"pack-{name}.pack"], this.FileNames());

        // The pack is the one that was sent, and the name is its checksum
        byte[] pack = File.ReadAllBytes(Path.Combine(this.PackDirectory, $"pack-{name}.pack"));
        Assert.Equal(IndexerPackData.OutOfOrder, pack);
        Assert.Equal(Convert.ToHexStringLower(pack[^20..]), name);
    }

    [Fact(DisplayName = "Indexer: the index has the layout of a version 2 index")]
    public void IndexLayout()
    {
        using var indexer = this.NewIndexer();

        Index(indexer, IndexerPackData.OutOfOrder);

        byte[] pack = File.ReadAllBytes(Path.Combine(this.PackDirectory, $"pack-{indexer.Name}.pack"));
        byte[] idx = File.ReadAllBytes(Path.Combine(this.PackDirectory, $"pack-{indexer.Name}.idx"));

        Assert.Equal([0xff, 0x74, 0x4f, 0x63, 0, 0, 0, 2], idx[..8]);

        var fanout = Enumerable.Range(0, 256).Select(i => BinaryPrimitives.ReadUInt32BigEndian(idx.AsSpan(8 + i * 4))).ToArray();
        Assert.Equal(3u, fanout[255]);
        Assert.Equal(fanout.Order(), fanout); // Counts only ever go up

        const int namesStart = 8 + 256 * 4;
        for (int i = 1; i < 3; ++i)
        {
            Assert.True(idx.AsSpan(namesStart + i * 20, 20).SequenceCompareTo(idx.AsSpan(namesStart + (i - 1) * 20, 20)) > 0, "Names are sorted");
        }

        // 3 names, 3 CRCs and 3 offsets, then the checksum of the pack and the checksum of the index
        Assert.Equal(namesStart + 3 * (20 + 4 + 4) + 40, idx.Length);
        Assert.Equal(pack[^20..], idx[^40..^20]);
        Assert.Equal(SHA1.HashData(idx.AsSpan(..^20)), idx[^20..]);

        // The offsets are those of the three objects, which follow the 12 byte header
        var offsets = Enumerable.Range(0, 3)
            .Select(i => BinaryPrimitives.ReadUInt32BigEndian(idx.AsSpan(namesStart + 3 * 24 + i * 4)))
            .Order().ToArray();
        Assert.Equal(12u, offsets[0]);
        Assert.All(offsets, offset => Assert.True(offset < pack.Length - 20));
    }

    [Fact(DisplayName = "Indexer: the written pack can be read, and its objects (including deltas) are what their names say")]
    public void WrittenPackCanBeRead()
    {
        using (var indexer = this.NewIndexer())
        {
            Index(indexer, IndexerPackData.OutOfOrder);
        }

        using var backend = GitObjectDatabase.PackBackend(this.ObjectsDirectory, new GitObjectDatabasePackBackendOptions(GitObjectIDType.SHA1));

        var ids = backend.ToList();
        Assert.Equal(3, ids.Count);

        foreach (var id in ids)
        {
            using var destination = new ArrayPoolBufferWriter<byte>();

            Assert.True(backend.TryRead(in id, destination, out var type));

            var actual = GitObjectDatabase.Hash(destination.WrittenSpan, type, GitObjectIDType.SHA1);
            Assert.True(GitObjectID.Equals(in id, in actual));
        }
    }

    [Fact(DisplayName = "Indexer: packs of SHA256 objects can be indexed and read")]
    public void Sha256()
    {
        byte[] blob1 = BlobData("first blob\n"), blob2 = BlobData("second blob\n");
        byte[] pack = BuildPack(GitObjectIDType.SHA256, (GitObjectType.Blob, blob1), (GitObjectType.Blob, blob2));

        using (var indexer = this.NewIndexer(type: GitObjectIDType.SHA256))
        {
            var stats = Index(indexer, pack);

            Assert.Equal(2u, stats.IndexedObjects);
            Assert.Equal(64, indexer.Name!.Length);
        }

        using var backend = GitObjectDatabase.PackBackend(this.ObjectsDirectory, new GitObjectDatabasePackBackendOptions(GitObjectIDType.SHA256));

        var expected = IdOf(GitObjectType.Blob, blob1, GitObjectIDType.SHA256);
        Assert.True(backend.Exists(in expected));
        Assert.Equal(2, backend.Count());
    }

    // ---- chunks ----

    [Fact(DisplayName = "Indexer: the pack can be split up anywhere, even byte by byte")]
    public void SplitAnywhere()
    {
        byte[] pack = IndexerPackData.OutOfOrder;
        string? expectedName = null;

        for (int split = 1; split < pack.Length; ++split)
        {
            string directory = Path.Combine(this.root, $"split{split}");
            Directory.CreateDirectory(directory);

            using var indexer = this.NewIndexer(directory: directory);
            var stats = new GitIndexerProgress();

            indexer.Append(pack.AsSpan(..split), stats);
            indexer.Append(pack.AsSpan(split..), stats);
            indexer.Commit(stats);

            Assert.True(stats is { TotalObjects: 3, ReceivedObjects: 3, IndexedObjects: 3 }, $"Split at {split}");
            expectedName ??= indexer.Name;
            Assert.Equal(expectedName, indexer.Name);
        }

        string byByte = Path.Combine(this.root, "bytes");
        Directory.CreateDirectory(byByte);

        using var byteIndexer = this.NewIndexer(directory: byByte);
        var byteStats = new GitIndexerProgress();

        foreach (byte value in pack)
        {
            byteIndexer.Append([value], byteStats);
        }

        byteIndexer.Commit(byteStats);

        Assert.Equal(3u, byteStats.IndexedObjects);
        Assert.Equal(expectedName, byteIndexer.Name);
    }

    [Fact(DisplayName = "Indexer: a pack with a delta can be split up anywhere")]
    public void SplitAnywhereWithOffsetDelta()
    {
        byte[] pack = File.ReadAllBytes(SharpGit2BasicTests.Fixture("delta_100mb.pack"));

        for (int split = 1; split < pack.Length; ++split)
        {
            string directory = Path.Combine(this.root, $"delta{split}");
            Directory.CreateDirectory(directory);

            using var indexer = this.NewIndexer(directory: directory);
            var stats = new GitIndexerProgress();

            indexer.Append(pack.AsSpan(..split), stats);
            indexer.Append(pack.AsSpan(split..), stats);

            // Both entries are read once everything is there. (The delta isn't resolved without a commit.)
            Assert.True(stats is { TotalObjects: 2, ReceivedObjects: 2, IndexedObjects: 1 }, $"Split at {split}");
        }
    }

    [Theory(DisplayName = "Indexer: a large object which arrives in many pieces is carried on with between appends")]
    [InlineData(1)]
    [InlineData(997)]
    [InlineData(70_000)] // Larger than the inflater reads at once
    public void LargeObjectInManyPieces(int chunkSize)
    {
        var random = new Random(42);
        byte[] large = new byte[200_000];
        random.NextBytes(large.AsSpan(0, large.Length / 2)); // Half of it incompressible, so the entry stays large

        byte[] pack = BuildPack(GitObjectIDType.SHA1,
            (GitObjectType.Blob, "before\n"u8.ToArray()),
            (GitObjectType.Blob, large),
            (GitObjectType.Blob, "after\n"u8.ToArray()));

        using var whole = this.NewIndexer(directory: Directory.CreateDirectory(Path.Combine(this.root, "whole")).FullName);
        Index(whole, pack);

        using var indexer = this.NewIndexer(directory: Directory.CreateDirectory(Path.Combine(this.root, "pieces")).FullName);
        var stats = new GitIndexerProgress();

        for (int start = 0; start < pack.Length; start += chunkSize)
        {
            indexer.Append(pack.AsSpan(start, Math.Min(chunkSize, pack.Length - start)), stats);
        }

        // Everything is read as it arrives, without waiting for the commit
        Assert.Equal(3u, stats.IndexedObjects);

        indexer.Commit(stats);

        Assert.Equal(whole.Name, indexer.Name);
    }

    [Theory(DisplayName = "Indexer: the index of a pack git wrote is the same as git's")]
    [InlineData(int.MaxValue)]
    [InlineData(4093)]
    public void IndexMatchesGit(int chunkSize)
    {
        const string name = "a81e489679b7d3418f9ab594bda8ceb37dd4c695";
        string packDirectory = SharpGit2BasicTests.Fixture("testrepo.git/objects/pack");
        byte[] pack = File.ReadAllBytes(Path.Combine(packDirectory, $"pack-{name}.pack"));

        // The other objects of the repository aren't there, so what the pack refers to isn't checked
        using var indexer = this.NewIndexer(verify: false);
        var stats = new GitIndexerProgress();

        for (int start = 0; start < pack.Length; start += chunkSize)
        {
            indexer.Append(pack.AsSpan(start, Math.Min(chunkSize, pack.Length - start)), stats);
        }

        indexer.Commit(stats);

        // The pack is named after its checksum. The git that wrote it named it after the hash of its object names.
        Assert.Equal(Convert.ToHexStringLower(pack.AsSpan(^20)), indexer.Name);
        Assert.Equal(
            File.ReadAllBytes(Path.Combine(packDirectory, $"pack-{name}.idx")),
            File.ReadAllBytes(Path.Combine(this.PackDirectory, $"pack-{indexer.Name}.idx")));
    }

    // ---- progress and cancellation ----

    [Fact(DisplayName = "Indexer: progress is reported as objects are read and deltas resolved")]
    public void Progress()
    {
        var reports = new List<(uint Received, uint Indexed, uint IndexedDeltas)>();

        using var indexer = this.NewIndexer(progress: s => reports.Add((s.ReceivedObjects, s.IndexedObjects, s.IndexedDeltas)));

        Index(indexer, IndexerPackData.OutOfOrder);

        // Once for the header, once for each object read, and once for each delta resolved
        Assert.Equal(1 + 3 + 2, reports.Count);
        Assert.Equal((0u, 0u, 0u), reports[0]);
        Assert.Equal((3u, 3u, 2u), reports[^1]);
        Assert.Equal(reports.Select(r => r.Received).Order(), reports.Select(r => r.Received));
    }

    [Fact(DisplayName = "Indexer: appending with a cancelled token is cancelled")]
    public void CancelledBeforeAppend()
    {
        using var indexer = this.NewIndexer();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => indexer.Append(IndexerPackData.OutOfOrder, new GitIndexerProgress(), cancellation.Token));
    }

    [Fact(DisplayName = "Indexer: committing with a cancelled token is cancelled")]
    public void CancelledBeforeCommit()
    {
        using var indexer = this.NewIndexer();
        var stats = new GitIndexerProgress();

        indexer.Append(IndexerPackData.OutOfOrder, stats);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => indexer.Commit(stats, cancellation.Token));
        Assert.Empty(this.FileNames().Where(n => n.StartsWith("pack-"))); // Nothing was finished
    }

    [Fact(DisplayName = "Indexer: an append cancelled from a progress callback can be carried on with")]
    public void CancelledFromCallbackThenContinued()
    {
        using var cancellation = new CancellationTokenSource();
        int calls = 0;

        using var indexer = this.NewIndexer(progress: _ =>
        {
            if (++calls == 2)
            {
                cancellation.Cancel();
            }
        });

        var stats = new GitIndexerProgress();

        Assert.Throws<OperationCanceledException>(() => indexer.Append(IndexerPackData.OutOfOrder, stats, cancellation.Token));
        Assert.Equal(1u, stats.ReceivedObjects);

        indexer.Append([], stats); // Picks up where it left off
        indexer.Commit(stats);

        Assert.Equal(3u, stats.IndexedObjects);
    }

    // ---- state ----

    [Fact(DisplayName = "Indexer: committing needs the pack header, and can only be done once")]
    public void CommitState()
    {
        using var indexer = this.NewIndexer();
        var stats = new GitIndexerProgress();

        Assert.Throws<InvalidDataException>(() => indexer.Commit(stats)); // Nothing was appended

        Index(indexer, IndexerPackData.OutOfOrder);

        Assert.Throws<InvalidOperationException>(() => indexer.Commit(stats));
    }

    [Fact(DisplayName = "Indexer: the committed pack stays when the indexer is disposed")]
    public void CommittedPackStays()
    {
        string name;
        using (var indexer = this.NewIndexer())
        {
            Index(indexer, IndexerPackData.OutOfOrder);
            name = indexer.Name!;
        }

        Assert.Equal([$"pack-{name}.idx", $"pack-{name}.pack"], this.FileNames());
    }

    // ---- what is in the pack ----

    [Fact(DisplayName = "Indexer: the same object twice in a pack is rejected")]
    public void DuplicateObject()
    {
        byte[] blob = BlobData("twice\n");
        byte[] pack = BuildPack(GitObjectIDType.SHA1, (GitObjectType.Blob, blob), (GitObjectType.Blob, blob));

        using var indexer = this.NewIndexer();

        var exception = Assert.Throws<InvalidDataException>(() => indexer.Append(pack, new GitIndexerProgress()));
        Assert.Contains("duplicate object", exception.Message);
    }

    [Fact(DisplayName = "Indexer: verification finds a commit whose tree is missing")]
    public void MissingTree()
    {
        var tree = IdOf(GitObjectType.Tree, TreeData(GitObjectIDType.SHA1, ("100644", "file", IdOf(GitObjectType.Blob, BlobData("x\n")))));
        byte[] pack = BuildPack(GitObjectIDType.SHA1, (GitObjectType.Commit, CommitData(tree)));

        using (var indexer = this.NewIndexer(verify: true))
        {
            var stats = new GitIndexerProgress();
            indexer.Append(pack, stats);

            var exception = Assert.Throws<InvalidDataException>(() => indexer.Commit(stats));
            Assert.Contains("missing 1 objects", exception.Message);
        }

        string without = Path.Combine(this.root, "without");
        Directory.CreateDirectory(without);

        using (var indexer = this.NewIndexer(verify: false, directory: without))
        {
            Assert.Equal(1u, Index(indexer, pack).IndexedObjects);
        }
    }

    [Fact(DisplayName = "Indexer: verification accepts a pack in which everything that is referred to is present, in any order")]
    public void ConnectedPack()
    {
        var blob = BlobData("content\n");
        var blobId = IdOf(GitObjectType.Blob, blob);
        var treeData = TreeData(GitObjectIDType.SHA1, ("100644", "file", blobId));
        var treeId = IdOf(GitObjectType.Tree, treeData);
        var commitData = CommitData(treeId);

        // The commit refers to what comes after it in the pack, and the tree to what comes before it
        byte[] pack = BuildPack(
            GitObjectIDType.SHA1,
            (GitObjectType.Commit, commitData),
            (GitObjectType.Blob, blob),
            (GitObjectType.Tree, treeData));

        using var indexer = this.NewIndexer(verify: true);

        Assert.Equal(3u, Index(indexer, pack).IndexedObjects);
    }

    [Fact(DisplayName = "Indexer: submodule entries of trees do not have to be present")]
    public void SubmoduleEntries()
    {
        var treeData = TreeData(GitObjectIDType.SHA1, ("160000", "submodule", IdOf(GitObjectType.Blob, BlobData("not in this repository\n"))));
        byte[] pack = BuildPack(GitObjectIDType.SHA1, (GitObjectType.Tree, treeData));

        using var indexer = this.NewIndexer(verify: true);

        Assert.Equal(1u, Index(indexer, pack).IndexedObjects);
    }

    [Fact(DisplayName = "Indexer: objects which are in the object database do not have to be in the pack")]
    public void ReferencesToTheObjectDatabase()
    {
        string odbDirectory = Path.Combine(this.root, "odb");
        Directory.CreateDirectory(odbDirectory);

        using var odb = new GitObjectDatabase(GitObjectIDType.SHA1);
        odb.AddBackend(
            GitObjectDatabase.LooseBackend(odbDirectory, new GitObjectDatabaseLooseBackendOptions { ObjectIdType = GitObjectIDType.SHA1 }),
            1);

        var blobId = odb.Write(BlobData("in the object database\n"), GitObjectType.Blob);
        byte[] pack = BuildPack(GitObjectIDType.SHA1, (GitObjectType.Tree, TreeData(GitObjectIDType.SHA1, ("100644", "file", blobId))));

        using (var indexer = this.NewIndexer(verify: true, odb: odb))
        {
            Assert.Equal(1u, Index(indexer, pack).IndexedObjects);
        }

        string without = Path.Combine(this.root, "without");
        Directory.CreateDirectory(without);

        using (var indexer = this.NewIndexer(verify: true, directory: without))
        {
            var stats = new GitIndexerProgress();
            indexer.Append(pack, stats);

            Assert.Throws<InvalidDataException>(() => indexer.Commit(stats));
        }
    }
}
