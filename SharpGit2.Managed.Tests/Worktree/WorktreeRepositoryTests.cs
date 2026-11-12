namespace SharpGit2.Managed.Tests.Worktree;

/// <summary>
/// Repositories of linked worktrees.
/// </summary>
public class WorktreeRepositoryTests : WorktreeTestBase
{
    public WorktreeRepositoryTests()
    {
        this.SetupFixtureWorktree(nameof(WorktreeRepositoryTests));
    }

    [Fact]
    public void Head()
    {
        var reference = this.Repository!.References.Lookup("refs/heads/testrepo-worktree");
        var head = this.Repository.GetHeadForWorktree(WorktreeRepo)!;

        Assert.Equal(0, reference.CompareTo(head));
        Assert.Same(this.Repository, reference.Repository);

        // The branch is shared, so it's returned as a reference of the parent repository
        Assert.Same(this.Repository, head.Repository);
    }

    [Fact]
    public void HeadFailsForInvalidWorktree()
    {
        Assert.Throws<GitWorktreeException>(() => this.Repository!.GetHeadForWorktree("invalid"));
    }

    [Fact]
    public void HeadDetached()
    {
        var reference = this.Repository!.References.Lookup("refs/heads/testrepo-worktree");
        this.Worktree!.SetHeadDetached(in reference.DirectTarget);

        Assert.True(this.Worktree.IsHeadDetached);
        Assert.True(this.Repository.IsHeadDetachedForWorktree(WorktreeRepo));
        var head = this.Repository.GetHeadForWorktree(WorktreeRepo)!;

        Assert.Equal(reference.DirectTarget, head.DirectTarget);

        // The worktree's detached HEAD isn't the parent's HEAD, so it's returned without a repository
        Assert.Equal("HEAD", head.ReferenceName);
        Assert.ThrowsAny<Exception>(() => head.Repository);
        Assert.False(this.Repository.IsHeadDetached);
    }

    [Fact]
    public void HeadDetachedFailsForInvalidWorktree()
    {
        Assert.Throws<GitWorktreeException>(() => this.Repository!.IsHeadDetachedForWorktree("invalid"));
    }

    [Fact]
    public void HeadForUnbornBranch()
    {
        // Like GetHead, HEAD pointing to a branch without commits is null
        this.Worktree!.References.Create("HEAD", "refs/heads/unborn", true);

        Assert.Null(this.Repository!.GetHeadForWorktree(WorktreeRepo));
        Assert.False(this.Repository.IsHeadDetachedForWorktree(WorktreeRepo));
    }
}
