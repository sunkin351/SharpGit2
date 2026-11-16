using SharpGit2.Managed.CherryPick;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Merge;

namespace SharpGit2.Managed;

public sealed partial class GitRepository
{
    /// <summary>
    /// Applies the changes that <paramref name="cherryPickCommit"/> made (against its parent, or against
    /// parent <paramref name="mainline"/> for a merge commit) to <paramref name="ourCommit"/>, into a new in-memory
    /// index that the caller owns, like <see cref="MergeTrees"/>. Neither the working directory nor the repository's
    /// index are touched.
    /// </summary>
    /// <param name="cherryPickCommit">The commit to cherry-pick.</param>
    /// <param name="ourCommit">The commit to cherry-pick onto (like HEAD).</param>
    /// <param name="mainline">For a merge commit, the parent (counted from 1) to take the changes against; 0 for a
    /// commit that isn't a merge.</param>
    /// <param name="mergeOptions">The merge options; <see langword="null"/> for the defaults.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="mainline"/> is negative, or greater than the
    /// number of parents.</exception>
    /// <exception cref="GitCherryPickException"><paramref name="mainline"/> is given for a commit that isn't a merge, or
    /// isn't given for a merge commit.</exception>
    /// <exception cref="GitMergeConflictException">There are conflicts, with <see cref="GitMergeFlags.FailOnConflict"/>.</exception>
    public GitIndex CherryPickCommit(GitCommit cherryPickCommit, GitCommit ourCommit, int mainline = 0, GitMergeOptions? mergeOptions = null)
    {
        return GitCherryPick.CherryPickCommit(this, cherryPickCommit, ourCommit, mainline, mergeOptions);
    }

    /// <summary>
    /// Applies the changes that <paramref name="commit"/> made to HEAD, in the working directory and the index, like
    /// <c>git cherry-pick --no-commit</c>. Changes are staged for the commit, and conflicts are written to the index
    /// (with conflict markers in the working directory files); the caller resolves them and commits. The cherry-pick is
    /// recorded in CHERRY_PICK_HEAD and MERGE_MSG (the commit's message, plus the conflicted files).
    /// </summary>
    /// <remarks>
    /// The repository's index is reloaded from disk first (like <see cref="Merge"/>). If the
    /// cherry-pick fails, CHERRY_PICK_HEAD and MERGE_MSG are removed again.
    /// </remarks>
    /// <param name="commit">The commit to cherry-pick.</param>
    /// <param name="options">The cherry-pick options; <see langword="null"/> for the defaults.</param>
    /// <returns><see langword="false"/> when <see cref="Checkout.GitCheckoutOptions.Notify"/> canceled the checkout.</returns>
    /// <exception cref="GitBareRepositoryException">The repository is bare.</exception>
    /// <exception cref="GitUnbornBranchException">HEAD has no commit yet.</exception>
    /// <exception cref="GitIndexLockedException">The index is locked.</exception>
    /// <exception cref="GitCheckoutConflictException">Uncommitted changes would be overwritten.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="GitCherryPickOptions.Mainline"/> is negative, or
    /// greater than the number of parents.</exception>
    /// <exception cref="GitCherryPickException"><see cref="GitCherryPickOptions.Mainline"/> is given for a commit that
    /// isn't a merge, or isn't given for a merge commit.</exception>
    /// <exception cref="GitMergeConflictException">There are conflicts, with <see cref="GitMergeFlags.FailOnConflict"/>.</exception>
    public bool CherryPick(GitCommit commit, GitCherryPickOptions? options = null)
    {
        return GitCherryPick.CherryPick(this, commit, options);
    }
}
