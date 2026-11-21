using SharpGit2.Managed.CommitGraph;
using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed.Tests.Graph;

/// <summary>
/// More <see cref="GitCommitGraphWriter"/> tests than <see cref="CommitGraphTests.Writer"/>. The expected files were
/// written by git 2.56 with <c>commitGraph.generationVersion=1</c> and <c>commitGraph.changedPathsVersion=0</c>, the
/// format this writer produces.
/// </summary>
public sealed class CommitGraphWriterTests : SharpGit2RepositoryTestBase
{
    private static byte[] DumpReachable(GitRepository repo, GitObjectIDType oidType)
    {
        var writer = new GitCommitGraphWriter(
            Path.Combine(repo.RepositoryPath!, "objects/info"),
            new GitCommitGraphWriterOptions { OidType = oidType });

        writer.AddRevWalk(Reachable(repo));

        return writer.Dump();
    }

    private static GitRevWalk Reachable(GitRepository repo)
    {
        var walk = new GitRevWalk(repo);
        walk.PushGlob("refs/*");
        return walk;
    }

    [Fact]
    public void OctopusMergesMatchGit()
    {
        // merge-recursive has an octopus merge, so the graph has an extra edge list
        string gitDir = Path.Combine(Fixture("merge-recursive"), ".gitted");
        using var repo = GitRepository.Open(gitDir);

        byte[] graph = DumpReachable(repo, GitObjectIDType.SHA1);

        Assert.Equal(4, graph[6]); // OIDF, OIDL, CDAT, EDGE
        Assert.Equal(File.ReadAllBytes(Path.Combine(gitDir, "objects/info/commit-graph")), graph);
    }

    [Fact]
    public void Sha256MatchesGit()
    {
        using var repo = GitRepository.Open(Fixture("testrepo_256.git"));

        byte[] graph = DumpReachable(repo, GitObjectIDType.SHA256);

        Assert.Equal(2, graph[5]); // hash version
        Assert.Equal(File.ReadAllBytes(Path.Combine(Fixture("commitgraph"), "testrepo_256.git/commit-graph-v1")), graph);
    }

    [Fact]
    public void AddIndexFileMatchesGit()
    {
        // `git commit-graph write --stdin-packs` with every pack: the packs hold 278 commits, most unreachable
        using var repo = GitRepository.Open(Fixture("testrepo.git"));

        var writer = new GitCommitGraphWriter(Path.Combine(repo.RepositoryPath!, "objects/info"));

        foreach (string idx in Directory.EnumerateFiles(Path.Combine(repo.RepositoryPath!, "objects/pack"), "*.idx"))
        {
            writer.AddIndexFile(repo, idx);
        }

        Assert.Equal(278, writer.Count);
        Assert.Equal(File.ReadAllBytes(Path.Combine(Fixture("commitgraph"), "testrepo.git/commit-graph-packs")), writer.Dump());
    }

    [Fact]
    public void MergeOfADescendantGetsTheRightGeneration()
    {
        // A traversal that doesn't re-check parents gets this wrong: for M = merge(P, B) where B descends from P, it can
        // finish B before P (B gets generation 1), and every later commit is too low too. Git (and this writer)
        // re-check every parent.
        this.CreateSandbox(nameof(CommitGraphWriterTests), null);
        this.FixtureSandbox("testrepo.git");

        using var repo = GitRepository.Open(this.SandboxPath);
        var tree = repo.ObjectDatabase.Write(ReadOnlySpan<byte>.Empty, GitObjectType.Tree);
        var expected = new List<(GitObjectID Id, uint Generation)>();

        GitObjectID Create(string message, params GitObjectID[] parents)
        {
            var signature = new GitSignature("A U Thor", "author@example.com", DateTimeOffset.FromUnixTimeSeconds(1700000000 + expected.Count));
            return repo.CreateCommitInternal(null, signature, signature, message + "\n", null, in tree, parents, true);
        }

        // M0 <- B1 <- M1 = merge(M0, B1) <- B2 <- M2 = merge(M1, B2) ...
        var merge = Create("M0");
        expected.Add((merge, 1));

        for (uint k = 1; k <= 20; ++k)
        {
            var branch = Create($"B{k}", merge);
            expected.Add((branch, 2 * k));

            merge = Create($"M{k}", merge, branch);
            expected.Add((merge, 2 * k + 1));
        }

        var walk = new GitRevWalk(repo);
        walk.Push(in merge);

        var writer = new GitCommitGraphWriter(Path.Combine(this.SandboxPath, "objects/info"));
        writer.AddRevWalk(walk);
        writer.Commit();

        using var file = GitCommitGraphFile.Open(Path.Combine(this.SandboxPath, "objects/info/commit-graph"), GitObjectIDType.SHA1);
        file.Validate();
        Assert.Equal((uint)expected.Count, file.CommitCount);

        foreach (var (id, generation) in expected)
        {
            Assert.Equal(GitOdbPrefixResult.Found, file.TryFindPrefixEntry(in id, (ushort)GitObjectIDType.SHA1.HexSize, out var entry));
            Assert.Equal((id, generation), (id, (uint)entry!.Generation));
        }
    }

    [Fact]
    public void DuplicateCommitsAreWrittenOnce()
    {
        using var repo = GitRepository.Open(Fixture("testrepo.git"));

        var writer = new GitCommitGraphWriter(Path.Combine(repo.RepositoryPath!, "objects/info"));
        writer.AddRevWalk(Reachable(repo));
        writer.AddRevWalk(Reachable(repo));

        Assert.Equal(30, writer.Count);
        Assert.Equal(File.ReadAllBytes(Path.Combine(repo.RepositoryPath!, "objects/info/commit-graph")), writer.Dump());

        // Dumping again gives the same bytes
        Assert.Equal(writer.Dump(), writer.Dump());
    }

    [Fact]
    public void MissingParentThrows()
    {
        using var repo = GitRepository.Open(Fixture("testrepo.git"));

        var walk = new GitRevWalk(repo);
        walk.PushHead();
        walk.Hide(repo.RevParseSingle("HEAD~1")!.ObjectID);

        var writer = new GitCommitGraphWriter(Path.Combine(repo.RepositoryPath!, "objects/info"));
        writer.AddRevWalk(walk);

        var ex = Assert.Throws<GitObjectNotFoundException>(writer.Dump);
        Assert.Contains("not found in commit graph", ex.Message);
    }

    [Fact]
    public void ObjectIdTypeMustMatchTheRepository()
    {
        // Mixing them would write a corrupt graph
        using var repo = GitRepository.Open(Fixture("testrepo.git"));
        string idx = Directory.EnumerateFiles(Path.Combine(repo.RepositoryPath!, "objects/pack"), "*.idx").First();

        var writer = new GitCommitGraphWriter(
            Path.Combine(repo.RepositoryPath!, "objects/info"),
            new GitCommitGraphWriterOptions { OidType = GitObjectIDType.SHA256 });

        Assert.Throws<ArgumentException>(() => writer.AddRevWalk(Reachable(repo)));
        Assert.Throws<ArgumentException>(() => writer.AddIndexFile(repo, idx));
        Assert.Equal(0, writer.Count);
    }

    [Fact]
    public void InvalidOptionsThrow()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new GitCommitGraphWriter("info", new GitCommitGraphWriterOptions { OidType = (GitObjectIDType)3 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GitCommitGraphWriter("info", new GitCommitGraphWriterOptions { SplitStrategy = (GitCommitGraphSplitStrategy)1 }));
        Assert.Throws<ArgumentException>(() => new GitCommitGraphWriter(""));

        var writer = new GitCommitGraphWriter("info");
        Assert.Equal(GitObjectIDType.SHA1, writer.OidType);
        Assert.Equal(2f, writer.SizeMultiple);
        Assert.Equal(64000, writer.MaxCommits);
    }

    [Fact]
    public void CommitWritesAReadableGraph()
    {
        this.CreateSandbox(nameof(CommitGraphWriterTests), null);
        this.FixtureSandbox("testrepo.git");

        string objectsDir = Path.Combine(this.SandboxPath, "objects");
        string infoDir = Path.Combine(objectsDir, "info");
        byte[] expected = File.ReadAllBytes(Path.Combine(infoDir, "commit-graph"));

        // Like git, objects/info is created when it's missing
        Directory.Delete(infoDir, recursive: true);

        using (var repo = GitRepository.Open(this.SandboxPath))
        {
            var writer = new GitCommitGraphWriter(infoDir);
            writer.AddRevWalk(Reachable(repo));
            writer.Commit();
        }

        Assert.Equal(expected, File.ReadAllBytes(Path.Combine(infoDir, "commit-graph")));
        Assert.Empty(Directory.EnumerateFiles(infoDir, "*.lock"));

        using var graph = GitCommitGraph.Open(objectsDir, GitObjectIDType.SHA1);

        using var reopened = GitRepository.Open(this.SandboxPath);
        var walk = Reachable(reopened);
        walk.Sorting(GitRevWalk.SortType.Topological);

        int count = 0;
        while (walk.Next(out _))
        {
            count++;
        }

        var headId = reopened.References.NameToId("HEAD");
        Assert.Equal(15, count);
        Assert.Equal(6u, walk.CommitLookup(in headId).Generation); // read from the graph
    }

    [Fact]
    public void CommitReplacesAnExistingGraph()
    {
        this.CreateSandbox(nameof(CommitGraphWriterTests), null);
        this.FixtureSandbox("testrepo.git");

        string infoDir = Path.Combine(this.SandboxPath, "objects/info");
        string graphPath = Path.Combine(infoDir, "commit-graph");

        using var repo = GitRepository.Open(this.SandboxPath);

        var writer = new GitCommitGraphWriter(infoDir);

        foreach (string idx in Directory.EnumerateFiles(Path.Combine(this.SandboxPath, "objects/pack"), "*.idx"))
        {
            writer.AddIndexFile(repo, idx);
        }

        writer.Commit();

        Assert.Equal(File.ReadAllBytes(Path.Combine(Fixture("commitgraph"), "testrepo.git/commit-graph-packs")), File.ReadAllBytes(graphPath));
    }

    [Fact]
    public void EmptyWriter()
    {
        // Like git, Commit writes nothing without commits, while Dump still returns an empty graph
        this.CreateSandbox(nameof(CommitGraphWriterTests), null);
        this.FixtureSandbox("testrepo.git");

        string infoDir = Path.Combine(this.SandboxPath, "objects/info");
        string graphPath = Path.Combine(infoDir, "commit-graph");
        byte[] before = File.ReadAllBytes(graphPath);

        var writer = new GitCommitGraphWriter(infoDir);
        writer.Commit();

        Assert.Equal(before, File.ReadAllBytes(graphPath));

        string dumpPath = Path.Combine(this.SandboxPath, "empty-graph");
        File.WriteAllBytes(dumpPath, writer.Dump());

        using var file = GitCommitGraphFile.Open(dumpPath, GitObjectIDType.SHA1);
        file.Validate();
        Assert.Equal(0u, file.CommitCount);
    }
}
