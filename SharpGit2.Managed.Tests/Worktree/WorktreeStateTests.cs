namespace SharpGit2.Managed.Tests.Worktree;

/// <summary>
/// The merge state files and references of a worktree are its own. Checked with the repository state query and its
/// cleanup (the merge itself is in <see cref="WorktreeMergeTests"/>).
/// </summary>
public class WorktreeStateTests : WorktreeTestBase
{
    private static readonly string[] MergeFiles = ["MERGE_HEAD", "MERGE_MODE", "MERGE_MSG"];

    public WorktreeStateTests()
    {
        this.SetupFixtureWorktree(nameof(WorktreeStateTests));
    }

    // What the merge setup writes, in the worktree's git directory
    private void WriteMergeState(GitRepository repo)
    {
        var theirs = repo.References.Lookup("refs/heads/merge-conflict").DirectTarget;

        File.WriteAllText(Path.Combine(repo.RepositoryPath!, "MERGE_HEAD"), theirs + "\n");
        File.WriteAllText(Path.Combine(repo.RepositoryPath, "MERGE_MODE"), "no-ff");
        File.WriteAllText(Path.Combine(repo.RepositoryPath, "MERGE_MSG"), "Merge branch 'merge-conflict'\n");
        repo.References.Create("ORIG_HEAD", in repo.GetHead()!.DirectTarget, true);
    }

    [Fact]
    public void MergeStateIsPerWorktree()
    {
        this.WriteMergeState(this.Worktree!);

        Assert.Equal(GitRepositoryState.Merge, this.Worktree!.State);
        Assert.Equal(GitRepositoryState.None, this.Repository!.State);

        // MERGE_HEAD and ORIG_HEAD aren't under "refs/": they're the worktree's
        Assert.True(this.Worktree.References.TryLookup("MERGE_HEAD", out _));
        Assert.True(this.Worktree.References.TryLookup("ORIG_HEAD", out _));
        Assert.False(this.Repository.References.TryLookup("MERGE_HEAD", out _));
        Assert.False(this.Repository.References.TryLookup("ORIG_HEAD", out _));
    }

    [Fact]
    public void CleanupStateOnlyCleansTheWorktree()
    {
        this.WriteMergeState(this.Worktree!);
        this.WriteMergeState(this.Repository!);

        this.Worktree!.CleanupState();

        Assert.Equal(GitRepositoryState.None, this.Worktree.State);
        foreach (string file in MergeFiles)
        {
            Assert.False(File.Exists(Path.Combine(this.Worktree.RepositoryPath!, file)));
            Assert.True(File.Exists(Path.Combine(this.Repository!.RepositoryPath!, file)));
        }

        Assert.Equal(GitRepositoryState.Merge, this.Repository!.State);
    }
}
