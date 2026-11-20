using SharpGit2.Managed.CommitGraph;
using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed.Tests.Graph;

/// <summary>
/// Tests of the commit-graph reader. The writer and the validation of an opened commit graph aren't implemented yet
/// (<see cref="GitCommitGraphWriter.AddRevWalk"/>, <see cref="GitCommitGraphWriter.Dump"/> and
/// <c>GitCommitGraph.Validate</c> throw), so those tests skip.
/// </summary>
public sealed class CommitGraphTests : SharpGit2RepositoryTestBase
{
    private static GitObjectID Oid(string hex) => GitObjectID.Parse(hex, GitObjectIDType.SHA1);

    private static GitCommitGraph.Entry Find(GitCommitGraphFile file, string hex)
    {
        var id = Oid(hex);

        Assert.Equal(GitOdbPrefixResult.Found, file.TryFindPrefixEntry(in id, (ushort)GitObjectIDType.SHA1.HexSize, out var entry));
        Assert.NotNull(entry);
        Assert.Equal(id, entry.CommitOid);

        return entry;
    }

    [Fact]
    public void Parse()
    {
        using var repo = GitRepository.Open(Fixture("testrepo.git"));
        string path = Path.Combine(repo.RepositoryPath!, "objects/info/commit-graph");

        using var file = GitCommitGraphFile.Open(path, GitObjectIDType.SHA1);
        Assert.False(file.NeedsRefresh(path));

        var e = Find(file, "5001298e0c09ad9c34e4249bc5801c75e9754fa5");
        Assert.Equal(Oid("418382dff1ffb8bdfba833f4d8bbcde58b1e7f47"), e.TreeOid);
        Assert.Equal(1, e.Generation);
        Assert.Equal(1273610423, e.CommitTime);
        Assert.Equal(0, e.ParentCount);

        e = Find(file, "be3563ae3f795b2b4353bcce3a527ad0a4f7f644");
        Assert.Equal(5, e.Generation);
        Assert.Equal(1274813907, e.CommitTime);
        Assert.Equal(2, e.ParentCount);

        var parent = file.EntryParent(e, 0);
        Assert.Equal(Oid("9fd738e8f7967c078dceed8190330fc8648ee56a"), parent.CommitOid);
        Assert.Equal(4, parent.Generation);

        parent = file.EntryParent(e, 1);
        Assert.Equal(Oid("c47800c7266a2be04c571c04d5a6614691ea99bd"), parent.CommitOid);
        Assert.Equal(3, parent.Generation);
    }

    [Fact]
    public void ParseOctopusMerge()
    {
        using var repo = GitRepository.Open(Fixture("merge-recursive/.gitted"));
        string path = Path.Combine(repo.RepositoryPath!, "objects/info/commit-graph");

        using var file = GitCommitGraphFile.Open(path, GitObjectIDType.SHA1);

        var e = Find(file, "d71c24b3b113fd1d1909998c5bfe33b86a65ee03");
        Assert.Equal(Oid("348f16ffaeb73f319a75cec5b16a0a47d2d5e27c"), e.TreeOid);
        Assert.Equal(7, e.Generation);
        Assert.Equal(1447083009, e.CommitTime);
        Assert.Equal(3, e.ParentCount);

        var parent = file.EntryParent(e, 0);
        Assert.Equal(Oid("ad2ace9e15f66b3d1138922e6ffdc3ea3f967fa6"), parent.CommitOid);
        Assert.Equal(6, parent.Generation);

        parent = file.EntryParent(e, 1);
        Assert.Equal(Oid("483065df53c0f4a02cdc6b2910b05d388fc17ffb"), parent.CommitOid);
        Assert.Equal(2, parent.Generation);

        parent = file.EntryParent(e, 2);
        Assert.Equal(Oid("815b5a1c80ca749d705c7aa0cb294a00cbedd340"), parent.CommitOid);
        Assert.Equal(6, parent.Generation);
    }

    [Fact(Skip = "The commit-graph writer isn't ported (GitCommitGraphWriter.AddRevWalk/Dump, commit data chunk)")]
    public void Writer()
    {
    }

    [Fact(Skip = "GitCommitGraph.Open's validation (git_commit_graph_validate) isn't ported")]
    public void Validate()
    {
    }

    [Fact(Skip = "GitCommitGraph.Open's validation (git_commit_graph_validate) isn't ported")]
    public void ValidateCorrupt()
    {
    }
}
