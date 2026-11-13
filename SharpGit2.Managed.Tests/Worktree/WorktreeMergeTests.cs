using SharpGit2.Managed.Merge;

namespace SharpGit2.Managed.Tests.Worktree;

/// <summary>
/// Merges in linked worktrees.
/// </summary>
public class WorktreeMergeTests : WorktreeTestBase
{
    private const string MasterBranch = "refs/heads/master";
    private const string ConflictBranch = "refs/heads/merge-conflict";

    private const string ConflictBranchFileTxt =
        "<<<<<<< HEAD\n" +
        "hi\n" +
        "bye!\n" +
        "=======\n" +
        "conflict\n" +
        ">>>>>>> merge-conflict\n";

    private static readonly string[] MergeFiles = ["MERGE_HEAD", "MERGE_MODE", "MERGE_MSG"];

    private static readonly string[] MergeRefs = ["ORIG_HEAD"];

    public WorktreeMergeTests()
    {
        this.SetupFixtureWorktree(nameof(WorktreeMergeTests));
    }

    [Fact]
    public void MergeHead()
    {
        var worktree = this.Worktree!;
        var theirs = worktree.GetAnnotatedCommit(worktree.References.Lookup(ConflictBranch));

        worktree.Merge([theirs]);

        Assert.True(worktree.References.TryLookup("MERGE_HEAD", out _));
    }

    [Fact]
    public void MergeSetup()
    {
        var worktree = this.Worktree!;
        var ours = worktree.GetAnnotatedCommit(worktree.References.Lookup(MasterBranch));
        var theirs = worktree.GetAnnotatedCommit(worktree.References.Lookup(ConflictBranch));

        GitMerge.Setup(worktree, ours, [theirs]);

        foreach (string file in MergeFiles)
        {
            Assert.True(File.Exists(Path.Join(worktree.RepositoryPath, file)));
        }

        foreach (string reference in MergeRefs)
        {
            Assert.True(worktree.References.TryLookup(reference, out _));
        }
    }

    [Fact]
    public void MergeConflict()
    {
        var worktree = this.Worktree!;
        var theirs = worktree.GetAnnotatedCommit(worktree.References.Lookup(ConflictBranch));

        worktree.Merge([theirs]);

        var index = worktree.Index;
        int conflicts = 0;

        for (int i = 0; i < index.EntryCount; i++)
        {
            if (index[i].IsConflict)
            {
                conflicts++;
            }
        }

        Assert.Equal(3, conflicts);

        Assert.Equal(ConflictBranchFileTxt, File.ReadAllText(Path.Join(worktree.WorkingDirectory!, "branch_file.txt")));
    }

    // Managed extras

    /// <summary>
    /// The merge state is the worktree's own: the main repository isn't merging.
    /// </summary>
    [Fact]
    public void MergeStateIsTheWorktrees()
    {
        var worktree = this.Worktree!;
        var theirs = worktree.GetAnnotatedCommit(worktree.References.Lookup(ConflictBranch));

        worktree.Merge([theirs]);

        Assert.Equal(GitRepositoryState.Merge, worktree.State);
        Assert.Equal(GitRepositoryState.None, this.Repository!.State);
        Assert.False(this.Repository.References.TryLookup("MERGE_HEAD", out _));
        Assert.False(this.Repository.References.TryLookup("ORIG_HEAD", out _));
    }
}
