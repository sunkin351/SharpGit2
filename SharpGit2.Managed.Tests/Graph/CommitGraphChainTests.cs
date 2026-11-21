using System.Security.Cryptography;

using SharpGit2.Managed.CommitGraph;
using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed.Tests.Graph;

/// <summary>
/// Commit-graph chains (<c>objects/info/commit-graphs</c>), read the way git reads them. The fixtures in
/// <c>commitgraph/</c> were written by git 2.56 with <c>git commit-graph write --split=no-merge</c>:
/// <list type="bullet">
/// <item>testrepo.git: 3 layers (5b5b025 and 41bc8c6, then be3563a, then the rest), with parents in lower
/// layers.</item>
/// <item>merge-recursive: 2 layers, the octopus merge d71c24b in the tip and its 3 parents in the base.</item>
/// <item>testrepo_256.git: 2 SHA-256 layers (cb282e7, then the rest), plus a single SHA-256 commit-graph.</item>
/// </list>
/// </summary>
public sealed class CommitGraphChainTests : SharpGit2RepositoryTestBase
{
    private const string ChainFile = "commit-graph-chain";

    [Theory]
    [InlineData("testrepo.git", "", 3)]
    [InlineData("merge-recursive", ".gitted", 2)]
    public void ChainMatchesSingleFile(string fixture, string gitDir, int layers)
    {
        string objectsDir = this.SandboxWithChain(fixture, gitDir, keepSingleFile: false);
        string singleFile = Path.Combine(Fixture(fixture), gitDir, "objects/info/commit-graph");

        using var single = GitCommitGraphFile.Open(singleFile, GitObjectIDType.SHA1);
        using var graph = GitCommitGraph.Open(objectsDir, GitObjectIDType.SHA1);

        var tip = graph.GetFile();
        Assert.NotNull(tip);
        Assert.Equal(layers, CountLayers(tip));

        using var repo = GitRepository.Open(Path.GetDirectoryName(objectsDir)!);
        var walk = Walk(repo);

        Assert.NotEmpty(walk.Ids);
        Assert.NotEqual(0u, walk.HeadGeneration);
        AssertSameEntries(single, tip, walk.Ids, GitObjectIDType.SHA1);

        // The chain gives the same walk as the object database
        string singleRepo = Path.Combine(Fixture(fixture), gitDir);
        using var withoutGraph = GitRepository.Open(singleRepo);
        withoutGraph.ObjectDatabase.SetCommitGraph(null, true);

        var expected = Walk(withoutGraph);
        Assert.Equal(expected.Ids, walk.Ids);
        Assert.Equal(0u, expected.HeadGeneration);
    }

    [Fact]
    public void Sha256ChainAndSingleFile()
    {
        string objectsDir = this.SandboxWithChain("testrepo_256.git", "", keepSingleFile: false);
        string singleFile = Path.Combine(Fixture("commitgraph/testrepo_256.git"), "commit-graph");

        using var single = GitCommitGraphFile.Open(singleFile, GitObjectIDType.SHA256);
        using var graph = GitCommitGraph.Open(objectsDir, GitObjectIDType.SHA256);

        var tip = graph.GetFile();
        Assert.NotNull(tip);
        Assert.Equal(2, CountLayers(tip));

        using var repo = GitRepository.Open(Path.GetDirectoryName(objectsDir)!);
        var walk = Walk(repo);
        Assert.Equal(15, walk.Ids.Count);
        Assert.NotEqual(0u, walk.HeadGeneration);

        AssertSameEntries(single, tip, walk.Ids, GitObjectIDType.SHA256);

        // The single file is read the same way
        File.Copy(singleFile, Path.Combine(objectsDir, "info/commit-graph"));
        using var singleRepo = GitRepository.Open(Path.GetDirectoryName(objectsDir)!);
        Assert.Null(singleRepo.ObjectDatabase.GetCommitGraphFile()!.BaseGraph);
        var singleWalk = Walk(singleRepo);
        Assert.Equal(walk.Ids, singleWalk.Ids);
        Assert.Equal(walk.HeadGeneration, singleWalk.HeadGeneration);
    }

    [Fact]
    public void ParentsInLowerLayers()
    {
        string objectsDir = this.SandboxWithChain("testrepo.git", "", keepSingleFile: false);

        using var graph = GitCommitGraph.Open(objectsDir, GitObjectIDType.SHA1);
        var tip = graph.GetFile()!;
        var middle = tip.BaseGraph!;
        var bottom = middle.BaseGraph!;

        Assert.Null(bottom.BaseGraph);
        Assert.Equal(4u, bottom.CommitCount);
        Assert.Equal(4u, middle.CommitCount);
        Assert.Equal(7u, tip.CommitCount);

        // a65fedf (tip) -> be3563a (middle) -> 9fd738e (middle), c47800c (middle) -> 5b5b025 (bottom)
        var head = Find(tip, "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        Assert.Same(tip, head.Layer);
        Assert.Equal(6, head.Generation);

        var merge = tip.EntryParent(head, 0);
        Assert.Equal(Oid("be3563ae3f795b2b4353bcce3a527ad0a4f7f644"), merge.CommitOid);
        Assert.Same(middle, merge.Layer);
        Assert.Equal(5, merge.Generation);

        var second = tip.EntryParent(merge, 1);
        Assert.Equal(Oid("c47800c7266a2be04c571c04d5a6614691ea99bd"), second.CommitOid);
        Assert.Same(middle, second.Layer);

        var root = tip.EntryParent(second, 0);
        Assert.Equal(Oid("5b5b025afb0b4c913b4c338a42934a3863bf3644"), root.CommitOid);
        Assert.Same(bottom, root.Layer);
        Assert.Equal(2, root.Generation);
    }

    [Fact]
    public void OctopusParentsInBaseLayer()
    {
        string objectsDir = this.SandboxWithChain("merge-recursive", ".gitted", keepSingleFile: false);

        using var graph = GitCommitGraph.Open(objectsDir, GitObjectIDType.SHA1);
        var tip = graph.GetFile()!;
        var bottom = tip.BaseGraph!;

        // The extra edge list is the tip's, and its positions are in the base layer
        var octopus = Find(tip, "d71c24b3b113fd1d1909998c5bfe33b86a65ee03");
        Assert.Same(tip, octopus.Layer);
        Assert.Equal(3, octopus.ParentCount);
        Assert.Equal(7, octopus.Generation);

        string[] parents =
        [
            "ad2ace9e15f66b3d1138922e6ffdc3ea3f967fa6",
            "483065df53c0f4a02cdc6b2910b05d388fc17ffb",
            "815b5a1c80ca749d705c7aa0cb294a00cbedd340",
        ];
        int[] generations = [6, 2, 6];

        for (int i = 0; i < parents.Length; ++i)
        {
            var parent = tip.EntryParent(octopus, (uint)i);
            Assert.Equal(Oid(parents[i]), parent.CommitOid);
            Assert.Equal(generations[i], parent.Generation);
            Assert.Same(bottom, parent.Layer);
        }
    }

    [Fact]
    public void PrefixLookupAcrossLayers()
    {
        string objectsDir = this.SandboxWithChain("testrepo.git", "", keepSingleFile: false);

        using var graph = GitCommitGraph.Open(objectsDir, GitObjectIDType.SHA1);
        var tip = graph.GetFile()!;

        // 5b5b025 is in the bottom layer
        var id = Oid("5b5b025afb0b4c913b4c338a42934a3863bf3644");
        Assert.Equal(GitOdbPrefixResult.Found, tip.TryFindPrefixEntry(in id, 7, out var entry));
        Assert.Equal(id, entry!.CommitOid);

        // a65fedf (tip) and a4a7dce (tip) share "a"; 41bc8c6 (bottom) and 4a202b3 (middle) share "4"
        var four = Oid("4000000000000000000000000000000000000000");
        Assert.Equal(GitOdbPrefixResult.Ambiguous, tip.TryFindPrefixEntry(in four, 1, out entry));
        Assert.Null(entry);

        var missing = Oid("ffff000000000000000000000000000000000000");
        Assert.Equal(GitOdbPrefixResult.NotFound, tip.TryFindPrefixEntry(in missing, 4, out _));
    }

    [Fact]
    public void SingleFileWinsOverChain()
    {
        // Git reads the single file first, then the chain
        string objectsDir = this.SandboxWithChain("testrepo.git", "", keepSingleFile: true);

        using var repo = GitRepository.Open(Path.GetDirectoryName(objectsDir)!);
        var file = repo.ObjectDatabase.GetCommitGraphFile();

        Assert.NotNull(file);
        Assert.Null(file.BaseGraph);
        Assert.Equal(15u, file.CommitCount);
    }

    [Fact]
    public void CorruptSingleFileFallsBackToChain()
    {
        // When the single file fails to load, the chain is read
        string objectsDir = this.SandboxWithChain("testrepo.git", "", keepSingleFile: true);
        File.WriteAllBytes(Path.Combine(objectsDir, "info/commit-graph"), "not a commit-graph, at all"u8.ToArray());

        using var repo = GitRepository.Open(Path.GetDirectoryName(objectsDir)!);
        Assert.Equal(3, CountLayers(repo.ObjectDatabase.GetCommitGraphFile()));
        Assert.Equal((15, 6u), (Walk(repo).Ids.Count, Walk(repo).HeadGeneration));

        // Opening it is strict
        Assert.Throws<GitObjectDatabaseException>(() => GitCommitGraph.Open(objectsDir, GitObjectIDType.SHA1));
    }

    [Fact]
    public void MissingLayerKeepsTheLayersBelow()
    {
        // Git: "unable to find all commit-graph files", and the layers read so far are used
        string objectsDir = this.SandboxWithChain("testrepo.git", "", keepSingleFile: false);
        string[] lines = ReadChain(objectsDir);
        File.Delete(LayerPath(objectsDir, lines[2]));

        using var repo = GitRepository.Open(Path.GetDirectoryName(objectsDir)!);
        Assert.Equal(2, CountLayers(repo.ObjectDatabase.GetCommitGraphFile()));

        // Commits of the missing layer come from the object database
        var walk = Walk(repo);
        Assert.Equal(15, walk.Ids.Count);
        Assert.Equal(0u, walk.HeadGeneration);

        Assert.Throws<FileNotFoundException>(() => GitCommitGraph.Open(objectsDir, GitObjectIDType.SHA1));
    }

    [Fact]
    public void InvalidLineKeepsTheLayersAbove()
    {
        // Git: "invalid commit-graph chain: line '...' not a hash", and the layers read so far are used
        string objectsDir = this.SandboxWithChain("testrepo.git", "", keepSingleFile: false);
        string[] lines = ReadChain(objectsDir);
        WriteChain(objectsDir, lines[0], lines[1], new string('z', 40));

        using var repo = GitRepository.Open(Path.GetDirectoryName(objectsDir)!);
        Assert.Equal(2, CountLayers(repo.ObjectDatabase.GetCommitGraphFile()));
        Assert.Equal(15, Walk(repo).Ids.Count);

        Assert.Throws<GitObjectDatabaseException>(() => GitCommitGraph.Open(objectsDir, GitObjectIDType.SHA1));
    }

    [Fact]
    public void EmptyChainHasNoGraph()
    {
        string objectsDir = this.SandboxWithChain("testrepo.git", "", keepSingleFile: false);
        File.WriteAllText(Path.Combine(objectsDir, "info/commit-graphs", ChainFile), "");

        using var repo = GitRepository.Open(Path.GetDirectoryName(objectsDir)!);
        Assert.Null(repo.ObjectDatabase.GetCommitGraphFile());
        Assert.Equal((15, 0u), (Walk(repo).Ids.Count, Walk(repo).HeadGeneration));
    }

    [Fact]
    public void ReorderedChainIsRejected()
    {
        // Git keeps a layer listed below its own base and dies on its first parent ("invalid parent position");
        // a layer whose base count isn't its position in the chain is rejected instead
        string objectsDir = this.SandboxWithChain("testrepo.git", "", keepSingleFile: false);
        string[] lines = ReadChain(objectsDir);
        WriteChain(objectsDir, lines[1], lines[0], lines[2]);

        using var repo = GitRepository.Open(Path.GetDirectoryName(objectsDir)!);
        Assert.Null(repo.ObjectDatabase.GetCommitGraphFile());
        Assert.Equal((15, 0u), (Walk(repo).Ids.Count, Walk(repo).HeadGeneration));

        Assert.Throws<GitObjectDatabaseException>(() => GitCommitGraph.Open(objectsDir, GitObjectIDType.SHA1));
    }

    [Fact]
    public void MismatchedBaseChunkDropsTheLayer()
    {
        // The error is "commit-graph chain does not match", as git reports it
        string objectsDir = this.SandboxWithChain("testrepo.git", "", keepSingleFile: false);
        string[] lines = ReadChain(objectsDir);
        string tipPath = LayerPath(objectsDir, lines[2]);

        // The tip's BASE chunk is the last one, right before the checksum: change its second base, keep the checksum valid
        byte[] data = File.ReadAllBytes(tipPath)[..^20];
        data[^1] ^= 0xff;
        File.WriteAllBytes(tipPath, [.. data, .. SHA1.HashData(data)]);

        using var repo = GitRepository.Open(Path.GetDirectoryName(objectsDir)!);
        Assert.Equal(2, CountLayers(repo.ObjectDatabase.GetCommitGraphFile()));

        Assert.Throws<GitObjectDatabaseException>(() => GitCommitGraph.Open(objectsDir, GitObjectIDType.SHA1));
    }

    [Fact]
    public void OpenValidatesEveryLayer()
    {
        string objectsDir = this.SandboxWithChain("testrepo.git", "", keepSingleFile: false);
        string[] lines = ReadChain(objectsDir);
        string bottomPath = LayerPath(objectsDir, lines[0]);

        // Corrupt a commit time in the bottom layer, leaving its checksum (which names it, so the chain still matches)
        byte[] data = File.ReadAllBytes(bottomPath);
        data[^25] ^= 0xff;
        File.WriteAllBytes(bottomPath, data);

        Assert.Throws<GitObjectDatabaseException>(() => GitCommitGraph.Open(objectsDir, GitObjectIDType.SHA1));
    }

    [Fact]
    public void OpenWithoutCommitGraphThrows()
    {
        string objectsDir = this.SandboxWithChain("testrepo.git", "", keepSingleFile: false);
        Directory.Delete(Path.Combine(objectsDir, "info/commit-graphs"), true);

        Assert.Throws<FileNotFoundException>(() => GitCommitGraph.Open(objectsDir, GitObjectIDType.SHA1));
    }

    [Fact]
    public void RefreshPicksUpChainChanges()
    {
        // git maintenance rewrites the chain file as it adds and merges layers
        string objectsDir = this.SandboxWithChain("testrepo.git", "", keepSingleFile: false);
        string[] lines = ReadChain(objectsDir);
        WriteChain(objectsDir, lines[0], lines[1]);

        using var repo = GitRepository.Open(Path.GetDirectoryName(objectsDir)!);
        var odb = repo.ObjectDatabase;

        var first = odb.GetCommitGraphFile();
        Assert.Equal(2, CountLayers(first));

        // An unchanged chain is kept
        odb.Refresh();
        Assert.Same(first, odb.GetCommitGraphFile());

        WriteChain(objectsDir, lines);
        odb.Refresh();
        Assert.Equal(3, CountLayers(odb.GetCommitGraphFile()));

        // A single file written meanwhile wins
        File.Copy(Path.Combine(Fixture("testrepo.git"), "objects/info/commit-graph"), Path.Combine(objectsDir, "info/commit-graph"));
        odb.Refresh();
        Assert.Equal(1, CountLayers(odb.GetCommitGraphFile()));
    }

    [Fact]
    public void RefreshKeepsAcquiredFileOpen()
    {
        // A refresh must not free the file a walk may be reading
        string objectsDir = this.SandboxWithChain("testrepo.git", "", keepSingleFile: false);
        string[] lines = ReadChain(objectsDir);

        using var repo = GitRepository.Open(Path.GetDirectoryName(objectsDir)!);
        var odb = repo.ObjectDatabase;

        var held = odb.AcquireCommitGraphFile();
        Assert.NotNull(held);

        WriteChain(objectsDir, lines[0]);
        odb.Refresh();
        Assert.NotSame(held, odb.GetCommitGraphFile());

        // Still readable, with all its layers, until released
        var head = Find(held, "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        Assert.Equal(Oid("5b5b025afb0b4c913b4c338a42934a3863bf3644"), held.EntryParent(held.EntryParent(held.EntryParent(head, 0), 1), 0).CommitOid);

        held.Release();

        var id = Oid("a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        Assert.Throws<ObjectDisposedException>(() => held.TryFindPrefixEntry(in id, 40, out _));
    }

    private static GitObjectID Oid(string hex) => GitObjectID.Parse(hex, hex.Length == 64 ? GitObjectIDType.SHA256 : GitObjectIDType.SHA1);

    private static GitCommitGraph.Entry Find(GitCommitGraphFile file, string hex)
    {
        var id = Oid(hex);

        Assert.Equal(GitOdbPrefixResult.Found, file.TryFindPrefixEntry(in id, (ushort)id.IdType.HexSize, out var entry));
        Assert.NotNull(entry);
        Assert.Equal(id, entry.CommitOid);

        return entry;
    }

    private static int CountLayers(GitCommitGraphFile? file)
    {
        int count = 0;

        for (; file != null; file = file.BaseGraph)
        {
            count++;
        }

        return count;
    }

    /// <summary>
    /// Every commit has the same data in both graphs, and the same parents in the same order.
    /// </summary>
    private static void AssertSameEntries(GitCommitGraphFile expected, GitCommitGraphFile actual, IReadOnlyList<string> ids, GitObjectIDType type)
    {
        Assert.Equal(expected.CommitCount, CountCommits(actual));

        foreach (string hex in ids)
        {
            var e = Find(expected, hex);
            var a = Find(actual, hex);

            Assert.Equal(e.TreeOid, a.TreeOid);
            Assert.Equal(e.Generation, a.Generation);
            Assert.Equal(e.CommitTime, a.CommitTime);
            Assert.Equal(e.ParentCount, a.ParentCount);

            for (uint i = 0; i < e.ParentCount; ++i)
            {
                var ep = expected.EntryParent(e, i);
                var ap = actual.EntryParent(a, i);

                Assert.Equal(ep.CommitOid, ap.CommitOid);
                Assert.Equal(ep.Generation, ap.Generation);
            }

            Assert.Equal(type, a.CommitOid.IdType);
        }
    }

    private static uint CountCommits(GitCommitGraphFile? file)
    {
        uint count = 0;

        for (; file != null; file = file.BaseGraph)
        {
            count += file.CommitCount;
        }

        return count;
    }

    private static (List<string> Ids, uint HeadGeneration) Walk(GitRepository repository)
    {
        var walk = new GitRevWalk(repository);
        walk.Sorting(GitRevWalk.SortType.Topological | GitRevWalk.SortType.Time);
        walk.PushGlob("*");

        var ids = new List<string>();
        while (walk.Next(out var oid))
        {
            ids.Add(oid.ToString());
        }

        var headId = repository.References.NameToId("HEAD");

        return (ids, walk.CommitLookup(in headId).Generation);
    }

    /// <summary>
    /// Copies <paramref name="fixture"/> into the sandbox and installs its commit-graph chain from <c>commitgraph/</c>.
    /// </summary>
    /// <returns>The sandboxed object directory.</returns>
    private string SandboxWithChain(string fixture, string gitDir, bool keepSingleFile)
    {
        this.CreateSandbox(nameof(CommitGraphChainTests), null);
        this.FixtureSandbox(fixture);

        string objectsDir = Path.Combine(this.SandboxPath, gitDir, "objects");
        string singleFile = Path.Combine(objectsDir, "info/commit-graph");

        if (!keepSingleFile && File.Exists(singleFile))
        {
            File.Delete(singleFile);
        }

        FileSystemCopyDirectory(Path.Combine(Fixture("commitgraph"), fixture, "commit-graphs"), Path.Combine(objectsDir, "info/commit-graphs"));

        return objectsDir;
    }

    private static string[] ReadChain(string objectsDir)
    {
        return File.ReadAllLines(Path.Combine(objectsDir, "info/commit-graphs", ChainFile));
    }

    private static void WriteChain(string objectsDir, params string[] lines)
    {
        File.WriteAllText(Path.Combine(objectsDir, "info/commit-graphs", ChainFile), string.Concat(lines.Select(l => l + "\n")));
    }

    private static string LayerPath(string objectsDir, string hash)
    {
        return Path.Combine(objectsDir, "info/commit-graphs", $"graph-{hash}.graph");
    }
}
