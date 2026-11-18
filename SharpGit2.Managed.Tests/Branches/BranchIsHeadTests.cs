using SharpGit2.Managed.Tests.Worktree;

namespace SharpGit2.Managed.Tests.Branches;

/// <summary>
/// Tests checking whether a branch is HEAD, and whether it is checked out.
/// </summary>
public class BranchIsHeadTests : SharpGit2RepositoryTestBase
{
    private const string NonExistingHead = "refs/heads/hide/and/seek";

    public BranchIsHeadTests()
    {
        this.CreateSandbox(nameof(BranchIsHeadTests), null);
    }

    private GitRepository Repo => this.Repository!;

    [Fact]
    public void CanTellIfABranchIsPointedAtByHead()
    {
        this.InitSandbox("testrepo.git");

        var branch = (GitLocalBranch)this.Repo.References.Lookup("refs/heads/master");

        Assert.True(branch.IsHead);
    }

    [Fact]
    public void CanProperlyHandleUnbornHead()
    {
        this.InitSandbox("testrepo.git");
        this.Repo.References.Create("HEAD", NonExistingHead, true, null);

        var branch = (GitLocalBranch)this.Repo.References.Lookup("refs/heads/master");

        Assert.False(branch.IsHead);
    }

    [Fact]
    public void CanProperlyHandleMissingHead()
    {
        this.InitSandbox("testrepo.git");
        this.Repo.ReferenceDatabase.Delete("HEAD");

        var branch = (GitLocalBranch)this.Repo.References.Lookup("refs/heads/master");

        Assert.False(branch.IsHead);
    }

    [Fact]
    public void CanTellIfABranchIsNotPointedAtByHead()
    {
        this.InitSandbox("testrepo.git");

        var branch = (GitLocalBranch)this.Repo.References.Lookup("refs/heads/br2");

        Assert.False(branch.IsHead);
    }

    [Fact]
    public void WontBeFooledByANonBranch()
    {
        this.InitSandbox("testrepo.git");

        // A tag is not a GitLocalBranch at all, so it cannot be HEAD
        var reference = this.Repo.References.Lookup("refs/tags/e90810b");

        Assert.IsNotAssignableFrom<GitBranch>(reference);
    }

    // Repository setup, as git commands:
    // $ git init .
    // $ touch a && git add a
    // $ git commit -m" boom"
    // $ echo "ref: refs/heads/master" > .git/refs/heads/linked
    // $ echo "ref: refs/heads/linked" > .git/refs/heads/super
    // $ echo "ref: refs/heads/super" > .git/HEAD
    //
    // $ git branch
    //   linked -> master
    // * master
    //   super -> master
    [Fact]
    public void OnlyDirectReferencesAreConsidered()
    {
        this.InitSandbox("testrepo.git");

        var linked = (GitLocalBranch)this.Repo.References.Create("refs/heads/linked", "refs/heads/master", false, null);
        var super = (GitLocalBranch)this.Repo.References.Create("refs/heads/super", "refs/heads/linked", false, null);
        this.Repo.References.Create("HEAD", "refs/heads/super", true, null);

        Assert.False(linked.IsHead);
        Assert.False(super.IsHead);

        var head = this.Repo.GetHead();
        Assert.NotNull(head);
        Assert.Equal("refs/heads/master", head.ReferenceName);
    }

    // Checked-out branches

    private static void AssertCheckedOut(GitRepository repo, string branch, bool checkedOut)
    {
        var reference = repo.References.Lookup(branch);

        // A non-branch reference is never checked out
        Assert.Equal(checkedOut, reference is GitLocalBranch { IsCheckedOut: true });
    }

    [Fact]
    public void CheckedOutSimpleRepo()
    {
        this.InitSandbox("testrepo");

        AssertCheckedOut(this.Repo, "refs/heads/master", true);
        AssertCheckedOut(this.Repo, "refs/heads/executable", false);
    }

    [Fact]
    public void HeadIsNotCheckedOut()
    {
        this.InitSandbox("testrepo");

        AssertCheckedOut(this.Repo, "HEAD", false);
    }

    [Fact]
    public void MasterInBareRepoIsNotCheckedOut()
    {
        this.InitSandbox("testrepo.git");

        AssertCheckedOut(this.Repo, "refs/heads/master", false);
    }
}

/// <summary>
/// Tests whether a branch is checked out in a linked worktree.
/// </summary>
public class BranchCheckedOutWorktreeTests : WorktreeTestBase
{
    [Fact]
    public void CheckedOutInWorktree()
    {
        this.SetupFixtureWorktree(nameof(BranchCheckedOutWorktreeTests));

        foreach (var repo in (GitRepository[])[this.Repository!, this.Worktree!])
        {
            Assert.True(repo.Branches.Lookup("master").IsCheckedOut);
            Assert.True(repo.Branches.Lookup("testrepo-worktree").IsCheckedOut);
        }
    }
}
