namespace SharpGit2.Managed.Tests.Worktree;

/// <summary>
/// Worktrees of a bare repository.
/// </summary>
public class WorktreeBareTests : WorktreeTestBase
{
    private const string BareRepo = "testrepo.git";
    private const string BareWorktree = "worktree";

    public WorktreeBareTests()
    {
        this.SetupFixtureWorktree(nameof(WorktreeBareTests), BareRepo, null);

        Assert.True(this.Repository!.IsBare);
        Assert.False(this.Repository.IsWorktree);
    }

    [Fact]
    public void List()
    {
        Assert.Empty(this.Repository!.Worktrees.EnumerateNames());
    }

    [Fact]
    public void Add()
    {
        var wt = this.Repository!.Worktrees.Add("name", this.P(BareWorktree));

        Assert.Single(this.Repository.Worktrees.EnumerateNames());

        wt.Validate();

        using var wtrepo = GitRepository.Open(this.P(BareWorktree));
        Assert.False(wtrepo.IsBare);
        Assert.True(wtrepo.IsWorktree);

        // A worktree of a bare repository has the files of HEAD
        Assert.True(File.Exists(this.P(BareWorktree, "README")));
    }

    [Fact]
    public void RepositoryPath()
    {
        var wt = this.Repository!.Worktrees.Add("name", this.P(BareWorktree));
        Assert.Equal(this.P(BareWorktree), wt.WorktreePath);

        using var wtrepo = GitRepository.Open(this.P(BareWorktree));
        Assert.Equal(this.P(BareRepo, "worktrees", "name") + "/", wtrepo.RepositoryPath);

        Assert.Equal(this.Repository.CommonDirectory, wtrepo.CommonDirectory);
        Assert.Equal(this.P(BareWorktree) + "/", wtrepo.WorkingDirectory);
    }
}
