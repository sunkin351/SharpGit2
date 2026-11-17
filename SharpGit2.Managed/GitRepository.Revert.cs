using SharpGit2.Managed.Index;
using SharpGit2.Managed.Merge;
using SharpGit2.Managed.Revert;

namespace SharpGit2.Managed;

// Reverting a commit
public sealed partial class GitRepository
{
    /// <summary>
    /// Undoes the changes that <paramref name="revertCommit"/> made (against its parent, or against parent
    /// <paramref name="mainline"/> for a merge commit) on top of <paramref name="ourCommit"/>, into a new in-memory
    /// index that the caller owns, like <see cref="MergeTrees"/>. Neither the working directory nor the repository's
    /// index are touched.
    /// </summary>
    /// <param name="revertCommit">The commit to revert.</param>
    /// <param name="ourCommit">The commit to revert onto (like HEAD).</param>
    /// <param name="mainline">For a merge commit, the parent (counted from 1) whose side is kept; 0 for a commit that
    /// isn't a merge.</param>
    /// <param name="mergeOptions">The merge options; <see langword="null"/> for the defaults.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="mainline"/> is negative, or greater than the
    /// number of parents.</exception>
    /// <exception cref="GitRevertException"><paramref name="mainline"/> is given for a commit that isn't a merge, or
    /// isn't given for a merge commit.</exception>
    /// <exception cref="GitMergeConflictException">There are conflicts, with
    /// <see cref="GitMergeFlags.FailOnConflict"/>.</exception>
    public GitIndex RevertCommit(GitCommit revertCommit, GitCommit ourCommit, int mainline = 0, GitMergeOptions? mergeOptions = null)
    {
        return GitRevert.RevertCommit(this, revertCommit, ourCommit, mainline, mergeOptions);
    }

    /// <summary>
    /// Undoes the changes that <paramref name="commit"/> made, in the working directory and the index, like
    /// <c>git revert --no-commit</c>. Changes are staged for the commit, and conflicts are written to the index (with
    /// conflict markers in the working directory files); the caller resolves them and commits. The revert is recorded
    /// in REVERT_HEAD and MERGE_MSG (<c>Revert "&lt;summary&gt;"</c>, plus the conflicted files).
    /// </summary>
    /// <remarks>
    /// The repository's index is reloaded from disk first (like <see cref="Merge"/>). If the revert
    /// fails, REVERT_HEAD and MERGE_MSG are removed again.
    /// </remarks>
    /// <param name="commit">The commit to revert.</param>
    /// <param name="options">The revert options; <see langword="null"/> for the defaults.</param>
    /// <returns><see langword="false"/> when <see cref="Checkout.GitCheckoutOptions.Notify"/>
    /// canceled the checkout.</returns>
    /// <exception cref="GitBareRepositoryException">The repository is bare.</exception>
    /// <exception cref="GitUnbornBranchException">HEAD has no commit yet.</exception>
    /// <exception cref="GitIndexLockedException">The index is locked.</exception>
    /// <exception cref="GitCheckoutConflictException">Uncommitted changes would be overwritten.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="GitRevertOptions.Mainline"/> is negative, or greater
    /// than the number of parents.</exception>
    /// <exception cref="GitRevertException"><see cref="GitRevertOptions.Mainline"/> is given for a commit that isn't a
    /// merge, or isn't given for a merge commit.</exception>
    /// <exception cref="GitMergeConflictException">There are conflicts, with
    /// <see cref="GitMergeFlags.FailOnConflict"/>.</exception>
    public bool Revert(GitCommit commit, GitRevertOptions? options = null)
    {
        return GitRevert.Revert(this, commit, options);
    }
}
