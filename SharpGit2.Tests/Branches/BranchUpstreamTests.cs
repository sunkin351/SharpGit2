using SharpGit2.Managed.Remote;

namespace SharpGit2.Managed.Tests.Branches;

/// <summary>
/// Tests the upstream of branches, the upstream name, and the remote of a branch.
/// </summary>
public class BranchUpstreamTests : SharpGit2RepositoryTestBase
{
    public BranchUpstreamTests()
    {
        this.CreateSandbox(nameof(BranchUpstreamTests), null);
    }

    private GitRepository Repo => this.Repository!;

    private GitLocalBranch Branch(string referenceName) => (GitLocalBranch)this.Repo.References.Lookup(referenceName);

    private void AssertConfigEntryExistence(string name, bool expected)
    {
        Assert.Equal(expected, this.Repo.Config.TryGetEntry(name, out _));
    }

    private void AssertConfigEntryValue(string name, string expected)
    {
        Assert.Equal(expected, this.Repo.Config.GetString(name));
    }

    [Fact]
    public void CanRetrieveTheRemoteTrackingReferenceOfALocalBranch()
    {
        this.InitSandbox("testrepo.git");

        Assert.True(this.Branch("refs/heads/master").TryGetUpstream(out var upstream));

        Assert.Equal("refs/remotes/test/master", upstream.ReferenceName);
        Assert.IsType<GitRemoteBranch>(upstream);
    }

    [Fact]
    public void CanRetrieveTheLocalUpstreamReferenceOfALocalBranch()
    {
        this.InitSandbox("testrepo.git");

        Assert.True(this.Branch("refs/heads/track-local").TryGetUpstream(out var upstream));

        Assert.Equal("refs/heads/master", upstream.ReferenceName);
        Assert.IsType<GitLocalBranch>(upstream);
    }

    [Fact]
    public void CannotRetrieveARemoteUpstreamReferenceFromANonBranch()
    {
        this.InitSandbox("testrepo.git");

        // Only local branches have TryGetUpstream; a tag is not one, and its upstream name throws
        Assert.IsNotAssignableFrom<GitLocalBranch>(this.Repo.References.Lookup("refs/tags/e90810b"));
        Assert.Throws<GitReferenceException>(() => this.Repo.Branches.GetUpstreamName("refs/tags/e90810b"));
    }

    [Fact]
    public void TryingToRetrieveARemoteTrackingReferenceFromAPlainLocalBranchReturnsFalse()
    {
        this.InitSandbox("testrepo.git");

        Assert.False(this.Branch("refs/heads/subtrees").TryGetUpstream(out _));
    }

    [Fact]
    public void TryingToRetrieveARemoteTrackingReferenceFromABranchWithNoFetchspecReturnsFalse()
    {
        this.InitSandbox("testrepo.git");

        Assert.False(this.Branch("refs/heads/cannot-fetch").TryGetUpstream(out _));
    }

    [Fact]
    public void UpstreamRemote()
    {
        this.InitSandbox("testrepo.git");

        Assert.Equal("test", this.Repo.Branches.GetUpstreamRemote("refs/heads/master"));
    }

    [Fact]
    public void UpstreamMerge()
    {
        this.InitSandbox("testrepo.git");

        // check repository
        this.Branch("refs/heads/test").SetUpstream("test/master");

        this.AssertConfigEntryValue("branch.test.remote", "test");
        this.AssertConfigEntryValue("branch.test.merge", "refs/heads/master");

        // check merge branch
        Assert.Equal("refs/heads/master", this.Repo.Branches.GetUpstreamMerge("refs/heads/test"));
    }

    [Fact]
    public void UpstreamRemoteEmptyValue()
    {
        this.InitSandbox("testrepo.git");

        this.Repo.Config.Set("branch.master.remote", "");
        Assert.Null(this.Repo.Branches.GetUpstreamRemote("refs/heads/master"));

        this.Repo.Config.DeleteEntry("branch.master.remote");
        Assert.Null(this.Repo.Branches.GetUpstreamRemote("refs/heads/master"));
    }

    // The same applies to an empty branch.<name>.merge value
    [Fact]
    public void UpstreamMergeEmptyValue()
    {
        this.InitSandbox("testrepo.git");

        this.Repo.Config.Set("branch.master.merge", "");
        Assert.Null(this.Repo.Branches.GetUpstreamMerge("refs/heads/master"));

        this.Repo.Config.DeleteEntry("branch.master.merge");
        Assert.Null(this.Repo.Branches.GetUpstreamMerge("refs/heads/master"));
    }

    [Fact]
    public void RetrieveARemoteTrackingReferenceFromABranchWithNoRemoteReturnsFalse()
    {
        this.InitSandbox("testrepo.git");

        var head = this.Repo.GetHead();
        Assert.NotNull(head);
        var target = (GitCommit)head.Peel(GitObjectType.Commit);

        // Asserts that the merge or remote key is missing, or both
        foreach (string name in (string[])["remoteless", "mergeless", "mergeandremoteless"])
        {
            var branch = this.Repo.Branches.Create(name, target, false);

            Assert.False(branch.TryGetUpstream(out _));
        }
    }

    [Fact]
    public void SetUnsetUpstream()
    {
        this.InitSandbox("testrepo.git");

        // remote
        var branch = this.Branch("refs/heads/test");
        branch.SetUpstream("test/master");

        this.AssertConfigEntryValue("branch.test.remote", "test");
        this.AssertConfigEntryValue("branch.test.merge", "refs/heads/master");

        // local
        branch = this.Branch("refs/heads/test");
        branch.SetUpstream("master");

        this.AssertConfigEntryValue("branch.test.remote", ".");
        this.AssertConfigEntryValue("branch.test.merge", "refs/heads/master");

        // unset
        branch.UnsetUpstream();
        this.AssertConfigEntryExistence("branch.test.remote", false);
        this.AssertConfigEntryExistence("branch.test.merge", false);

        branch = this.Branch("refs/heads/master");
        branch.UnsetUpstream();
        this.AssertConfigEntryExistence("branch.test.remote", false);
        this.AssertConfigEntryExistence("branch.test.merge", false);
    }

    // Unsetting the upstream of a branch that has none configured fails, as it does in git
    [Fact]
    public void UnsetWithoutUpstreamThrows()
    {
        this.InitSandbox("testrepo.git");

        var branch = this.Branch("refs/heads/subtrees");

        Assert.Throws<GitConfigException>(branch.UnsetUpstream);
    }

    // The upstream branch must exist
    [Fact]
    public void SetUpstreamToAnUnknownBranchThrowsNotFound()
    {
        this.InitSandbox("testrepo.git");

        var branch = this.Branch("refs/heads/test");

        Assert.Throws<GitBranchNotFoundException>(() => branch.SetUpstream("nowhere/to/be/found"));
        this.AssertConfigEntryExistence("branch.test.remote", false);
    }

    [Fact]
    public void NoFetchRefspec()
    {
        this.InitSandbox("testrepo.git");

        this.Repo.Remotes.Create("matching", ".", null, GitRemoteCreateFlags.SkipDefaultFetchSpec).Dispose();
        this.Repo.Remotes.AddPush("matching", ":");

        var branch = this.Branch("refs/heads/test");
        this.Repo.References.Create("refs/remotes/matching/master", in branch.DirectTarget, true, "fetch");

        var e = Assert.Throws<GitReferenceException>(() => branch.SetUpstream("matching/master"));
        Assert.Equal("could not determine remote for 'refs/remotes/matching/master'", e.Message);

        // It cannot be set automatically, so test setting it by hand
        this.Repo.Config.Set("branch.test.remote", "matching");
        this.Repo.Config.Set("branch.test.merge", "refs/heads/master");

        // Lookup still fails: no rule matches this reference.
        Assert.False(branch.TryGetUpstream(out _));
    }

    // Upstream names

    [Fact]
    public void CanRetrieveTheRemoteTrackingReferenceNameOfALocalBranch()
    {
        this.InitSandbox("testrepo.git");

        Assert.Equal("refs/remotes/test/master", this.Repo.Branches.GetUpstreamName("refs/heads/master"));
    }

    [Fact]
    public void CanRetrieveTheLocalUpstreamReferenceNameOfALocalBranch()
    {
        this.InitSandbox("testrepo.git");

        Assert.Equal("refs/heads/master", this.Repo.Branches.GetUpstreamName("refs/heads/track-local"));
    }

    // An upstream whose remote does not exist
    [Fact]
    public void UpstreamNameWithAnUnknownRemoteIsNull()
    {
        this.InitSandbox("testrepo.git");

        this.Repo.Config.Set("branch.test.remote", "nonexistent");
        this.Repo.Config.Set("branch.test.merge", "refs/heads/master");

        Assert.Null(this.Repo.Branches.GetUpstreamName("refs/heads/test"));
        Assert.False(this.Branch("refs/heads/test").TryGetUpstream(out _));
    }

    // The remote of a branch

    private const string RemoteTrackingBranchName = "refs/remotes/test/master";

    [Fact]
    public void CanGetRemoteForBranch()
    {
        this.InitSandbox("testrepo");

        Assert.Equal("test", this.Repo.Branches.GetRemoteName(RemoteTrackingBranchName));
    }

    // The same, through the branch object. testrepo has no refs/remotes/test/master, but testrepo.git does.
    [Fact]
    public void CanGetRemoteFromARemoteBranch()
    {
        this.InitSandbox("testrepo.git");

        Assert.Equal("test", this.Repo.Branches.LookupRemote("test/master").GetRemoteName());
    }

    [Fact]
    public void NoMatchingRemoteReturnsNull()
    {
        this.InitSandbox("testrepo");

        Assert.Null(this.Repo.Branches.GetRemoteName("refs/remotes/nonexistent/master"));
    }

    [Fact]
    public void LocalRemoteThrows()
    {
        this.InitSandbox("testrepo");

        Assert.Throws<ArgumentException>(() => this.Repo.Branches.GetRemoteName("refs/heads/master"));
    }

    [Fact]
    public void AmbiguousRemoteThrows()
    {
        this.InitSandbox("testrepo");

        this.Repo.Remotes.Create("addtest", "http://github.com/libgit2/libgit2", "refs/heads/*:refs/remotes/test/*").Dispose();

        Assert.Throws<GitReferenceException>(() => this.Repo.Branches.GetRemoteName(RemoteTrackingBranchName));
    }
}
