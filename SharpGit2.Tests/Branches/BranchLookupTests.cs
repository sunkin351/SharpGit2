namespace SharpGit2.Managed.Tests.Branches;

/// <summary>
/// Tests enumerating, looking up and naming branches.
/// </summary>
public class BranchLookupTests : SharpGit2RepositoryTestBase
{
    public BranchLookupTests()
    {
        this.CreateSandbox(nameof(BranchLookupTests), null);
    }

    private GitRepository Repo => this.Repository!;

    // Sets up the repository with a fake remote
    private void InitWithFakeRemote()
    {
        this.InitSandbox("testrepo.git");

        var id = GitObjectID.Parse("be3563ae3f795b2b4353bcce3a527ad0a4f7f644", GitObjectIDType.SHA1);
        this.Repo.References.Create("refs/remotes/nulltoken/master", in id, false, null);
    }

    [Fact]
    public void RetrieveAllBranches()
    {
        this.InitWithFakeRemote();

        Assert.Equal(15, this.Repo.Branches.Enumerate().Count());
    }

    [Fact]
    public void RetrieveRemoteBranches()
    {
        this.InitWithFakeRemote();

        var remotes = this.Repo.Branches.EnumerateRemote().ToList();

        Assert.Equal(2, remotes.Count);
        Assert.All(remotes, branch => Assert.StartsWith("refs/remotes/", branch.ReferenceName));
    }

    [Fact]
    public void RetrieveLocalBranches()
    {
        this.InitWithFakeRemote();

        var locals = this.Repo.Branches.EnumerateLocal().ToList();

        Assert.Equal(13, locals.Count);
        Assert.All(locals, branch => Assert.StartsWith("refs/heads/", branch.ReferenceName));
    }

    // Checks that each enumerated branch has the kind its name implies
    [Fact]
    public void AllBranchesHaveTheTypeOfTheirName()
    {
        this.InitWithFakeRemote();

        var all = this.Repo.Branches.Enumerate().ToList();

        Assert.Equal(13, all.OfType<GitLocalBranch>().Count());
        Assert.Equal(2, all.OfType<GitRemoteBranch>().Count());
        Assert.All(all.OfType<GitLocalBranch>(), branch => Assert.StartsWith("refs/heads/", branch.ReferenceName));
        Assert.All(all.OfType<GitRemoteBranch>(), branch => Assert.StartsWith("refs/remotes/", branch.ReferenceName));
    }

    // Checks that each expected branch is found exactly once
    private static void AssertContainsOnce(IEnumerable<GitBranch> branches, params string[] expected)
    {
        var shorthands = branches.Select(branch => branch.Name).ToList();

        foreach (string name in expected)
        {
            Assert.Single(shorthands, name);
        }
    }

    // Remote branches of the repository, from git branch -r:
    // $ git branch -r
    //  nulltoken/HEAD -> nulltoken/master
    //  nulltoken/master
    [Fact]
    public void RetrieveRemoteSymbolicHeadWhenPresent()
    {
        this.InitWithFakeRemote();
        var symbolic = this.Repo.References.Create("refs/remotes/nulltoken/HEAD", "refs/remotes/nulltoken/master", false, null);

        Assert.IsType<GitRemoteBranch>(symbolic);
        Assert.Equal(3, this.Repo.Branches.EnumerateRemote().Count());

        AssertContainsOnce(this.Repo.Branches.EnumerateRemote(), "nulltoken/HEAD", "nulltoken/master");
    }

    [Fact]
    public void MixOfPackedAndLoose()
    {
        this.InitSandbox("testrepo2");

        AssertContainsOnce(this.Repo.Branches.Enumerate(), "master", "origin/HEAD", "origin/master", "origin/packed");
    }

    // Lookups

    [Fact]
    public void CanRetrieveALocalBranch()
    {
        this.InitSandbox("testrepo.git");

        Assert.Equal("refs/heads/br2", this.Repo.Branches.Lookup("br2").ReferenceName);
        Assert.True(this.Repo.Branches.TryLookup("br2", out var branch));
        Assert.Equal("refs/heads/br2", branch.ReferenceName);
    }

    [Fact]
    public void TryingToRetrieveALocalBranchAsRemote()
    {
        this.InitSandbox("testrepo.git");

        Assert.Throws<GitBranchNotFoundException>(() => this.Repo.Branches.LookupRemote("br2"));
        Assert.False(this.Repo.Branches.TryLookupRemote("br2", out _));
    }

    [Fact]
    public void CanRetrieveARemoteTrackingBranch()
    {
        this.InitSandbox("testrepo.git");

        Assert.Equal("refs/remotes/test/master", this.Repo.Branches.LookupRemote("test/master").ReferenceName);
        Assert.True(this.Repo.Branches.TryLookupRemote("test/master", out var branch));
        Assert.Equal("refs/remotes/test/master", branch.ReferenceName);
    }

    [Fact]
    public void TryingToRetrieveARemoteTrackingBranchAsLocal()
    {
        this.InitSandbox("testrepo.git");

        Assert.Throws<GitBranchNotFoundException>(() => this.Repo.Branches.Lookup("test/master"));
        Assert.False(this.Repo.Branches.TryLookup("test/master", out _));
    }

    [Fact]
    public void TryingToRetrieveAnUnknownBranchThrowsNotFound()
    {
        this.InitSandbox("testrepo.git");

        Assert.Throws<GitBranchNotFoundException>(() => this.Repo.Branches.Lookup("where/are/you"));
        Assert.Throws<GitBranchNotFoundException>(() => this.Repo.Branches.LookupRemote("over/here"));
        Assert.False(this.Repo.Branches.TryLookup("maybe/here", out _));
        Assert.False(this.Repo.Branches.TryLookupRemote("maybe/here", out _));
    }

    [Fact]
    public void TryingToRetrieveABranchWithAnInvalidNameThrowsInvalidSpec()
    {
        this.InitSandbox("testrepo.git");

        Assert.Throws<GitInvalidReferenceNameException>(() => this.Repo.Branches.Lookup("are/you/inv@{id"));
        Assert.Throws<GitInvalidReferenceNameException>(() => this.Repo.Branches.LookupRemote("yes/i am"));
        Assert.Throws<GitInvalidReferenceNameException>(() => this.Repo.Branches.TryLookup("inv al/id", out _));
    }

    // Names

    [Fact]
    public void CanGetLocalBranchName()
    {
        this.InitSandbox("testrepo.git");

        var branch = this.Repo.Branches.Lookup("master");

        Assert.Equal("master", branch.Name);
        Assert.Equal("master", branch.NameSpan.ToString());
    }

    [Fact]
    public void CanGetRemoteBranchName()
    {
        this.InitSandbox("testrepo.git");

        var branch = this.Repo.Branches.LookupRemote("test/master");

        Assert.Equal("test/master", branch.Name);
        Assert.Equal("test/master", branch.NameSpan.ToString());
    }

    [Fact]
    public void ErrorWhenRefIsNoBranch()
    {
        this.InitSandbox("testrepo.git");

        // Only branches have a Name here; other references do not
        Assert.IsNotAssignableFrom<GitBranch>(this.Repo.References.Lookup("refs/notes/fanout"));
    }

    [Theory]
    [InlineData("master", true)]
    [InlineData("test/master", true)]
    [InlineData("", false)]
    [InlineData("HEAD", false)]
    [InlineData("-dash", false)]
    [InlineData(null, false)]
    public void IsNameValid(string? name, bool expected)
    {
        Assert.Equal(expected, GitBranch.IsValidBranchName(name));
    }

    // "refs/heads/<name>" is built on the stack up to 256 chars and in a pooled array beyond
    [Theory]
    [InlineData(245)]
    [InlineData(246)]
    [InlineData(1000)]
    public void LongNamesAreValidatedWholly(int length)
    {
        string name = new('a', length);

        Assert.True(GitBranch.IsValidBranchName(name));
        Assert.False(GitBranch.IsValidBranchName(name[..^2] + ".."));
    }
}
