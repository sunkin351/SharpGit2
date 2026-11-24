using JetBrains.Annotations;

using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed;

/// <summary>
/// The kinds of reset.
/// </summary>
[PublicAPI]
public enum GitResetType
{
    /// <summary>Move the branch HEAD points to; the index and the working directory are left alone.</summary>
    Soft = 1,

    /// <summary>Soft, plus reset the index to the target's tree.</summary>
    Mixed = 2,

    /// <summary>Mixed, plus force the working directory to the target's tree (losing changes).</summary>
    Hard = 3
}

/// <summary>
/// An operation in progress in a repository.
/// </summary>
[PublicAPI]
public enum GitRepositoryState
{
    /// <summary>No operation is in progress.</summary>
    None,
    /// <summary>A merge is in progress (MERGE_HEAD exists).</summary>
    Merge,
    /// <summary>A revert of a single commit is in progress (REVERT_HEAD exists).</summary>
    Revert,
    /// <summary>A revert of several commits is in progress (REVERT_HEAD and "sequencer/todo" exist).</summary>
    RevertSequence,
    /// <summary>A cherry-pick of a single commit is in progress (CHERRY_PICK_HEAD exists).</summary>
    CherryPick,
    /// <summary>A cherry-pick of several commits is in progress (CHERRY_PICK_HEAD and "sequencer/todo" exist).</summary>
    CherryPickSequence,
    /// <summary>A bisect is in progress (BISECT_LOG exists).</summary>
    Bisect,
    /// <summary>A rebase with the apply backend is in progress ("rebase-apply/rebasing" exists).</summary>
    Rebase,
    /// <summary>An interactive rebase is in progress ("rebase-merge/interactive" exists).</summary>
    RebaseInteractive,
    /// <summary>A rebase with the merge backend is in progress ("rebase-merge" exists).</summary>
    RebaseMerge,
    /// <summary>A <c>git am</c> is in progress ("rebase-apply/applying" exists).</summary>
    ApplyMailbox,
    /// <summary>A <c>git am</c> or rebase with the apply backend is in progress, but which one isn't recorded ("rebase-apply" exists).</summary>
    ApplyMailboxOrRebase
}

// Reset, and the operation in progress (merge, rebase, ...) of a repository
public sealed partial class GitRepository
{
    private const string ResetErrorMessage = "Cannot perform reset";

    private const string MergeHeadFile = "MERGE_HEAD";
    private const string MergeModeFile = "MERGE_MODE";
    private const string MergeMessageFile = "MERGE_MSG";
    private const string BisectLogFile = "BISECT_LOG";
    private const string RebaseMergeDir = "rebase-merge/";
    private const string RebaseMergeInteractiveFile = RebaseMergeDir + "interactive";
    private const string RebaseApplyDir = "rebase-apply/";
    private const string RebaseApplyRebasingFile = RebaseApplyDir + "rebasing";
    private const string RebaseApplyApplyingFile = RebaseApplyDir + "applying";
    private const string SequencerDir = "sequencer/";
    private const string SequencerTodoFile = SequencerDir + "todo";
    private const string RevertHeadReference = "REVERT_HEAD";
    private const string CherryPickHeadReference = "CHERRY_PICK_HEAD";

    /// <summary>
    /// The operation in progress (a merge, a rebase, ...), as the files in the repository directory say.
    /// </summary>
    public GitRepositoryState State
    {
        get
        {
            // A repository without a git directory has nothing in progress.
            if (this.GitDirectory is not { } gitDir)
            {
                return GitRepositoryState.None;
            }

            if (File.Exists(Path.Join(gitDir, RebaseMergeInteractiveFile)))
            {
                return GitRepositoryState.RebaseInteractive;
            }

            if (Directory.Exists(Path.Join(gitDir, RebaseMergeDir)))
            {
                return GitRepositoryState.RebaseMerge;
            }

            if (File.Exists(Path.Join(gitDir, RebaseApplyRebasingFile)))
            {
                return GitRepositoryState.Rebase;
            }

            if (File.Exists(Path.Join(gitDir, RebaseApplyApplyingFile)))
            {
                return GitRepositoryState.ApplyMailbox;
            }

            if (Directory.Exists(Path.Join(gitDir, RebaseApplyDir)))
            {
                return GitRepositoryState.ApplyMailboxOrRebase;
            }

            if (File.Exists(Path.Join(gitDir, MergeHeadFile)))
            {
                return GitRepositoryState.Merge;
            }

            bool sequence = File.Exists(Path.Join(gitDir, SequencerTodoFile));

            if (this.References.TryLookup(RevertHeadReference, out _))
            {
                return sequence ? GitRepositoryState.RevertSequence : GitRepositoryState.Revert;
            }

            if (this.References.TryLookup(CherryPickHeadReference, out _))
            {
                return sequence ? GitRepositoryState.CherryPickSequence : GitRepositoryState.CherryPick;
            }

            if (File.Exists(Path.Join(gitDir, BisectLogFile)))
            {
                return GitRepositoryState.Bisect;
            }

            return GitRepositoryState.None;
        }
    }

    /// <summary>
    /// Removes the files of an operation in progress (MERGE_HEAD, the rebase directories, ...), so
    /// <see cref="State"/> is <see cref="GitRepositoryState.None"/>.
    /// </summary>
    public void CleanupState()
    {
        // Remove the merge message file
        foreach (string file in (ReadOnlySpan<string>)
                 [MergeHeadFile, MergeModeFile, MergeMessageFile, BisectLogFile, RebaseMergeDir, RebaseApplyDir, SequencerDir])
        {
            string path = Path.Join(this.GitDirectory, file);

            if (File.Exists(path))
            {
                FileSystemHelpers.p_unlink(path, true);
            }
            else if (Directory.Exists(path))
            {
                FileSystemHelpers.RemoveDirectoryRecursive(
                    path,
                    null,
                    DirectoryRemoveOptions.RemoveFiles | DirectoryRemoveOptions.RemoveBlockers);
            }
        }

        foreach (string reference in (ReadOnlySpan<string>)[RevertHeadReference, CherryPickHeadReference])
        {
            if (this.References.Exists(reference))
            {
                this.References.Remove(reference);
            }
        }
    }

    /// <summary>
    /// Updates the index entries of <paramref name="pathspecs"/> to match <paramref name="target"/>'s tree (removing
    /// the ones it doesn't have), like <c>git reset [target] -- paths</c>.
    /// </summary>
    /// <param name="target">
    /// A commit, or an object that peels to one; <see langword="null"/> to remove the matching entries from the
    /// index.
    /// </param>
    /// <param name="pathspecs">The paths or patterns (like <see cref="GitPathspec"/>) to reset; at least one.</param>
    /// <exception cref="GitException"><paramref name="target"/> belongs to another repository.</exception>
    public void ResetDefault(GitObject? target, IReadOnlyList<string> pathspecs)
    {
        ArgumentNullException.ThrowIfNull(pathspecs);
        ArgumentOutOfRangeException.ThrowIfZero(pathspecs.Count);

        var index = this.Index;
        GitTree? tree = null;

        if (target != null)
        {
            if (target.Repository != this)
            {
                throw new GitException(
                    $"{ResetErrorMessage}_default - The given target does not belong to this repository.");
            }

            tree = ((GitCommit)target.Peel(GitObjectType.Commit)).GetTree();
        }

        var options = new GitDiffOptions { Flags = GitDiffOptionFlags.Reverse, Pathspec = pathspecs };
        var diff = GitDiff.TreeToIndex(this, tree, index, options);

        foreach (var delta in diff)
        {
            if (!index.RemoveConflict(delta.OldFile.Path) && delta.Status != GitDeltaType.Added)
            {
                throw new GitIndexException($"index does not contain '{delta.OldFile.Path}'");
            }

            if (delta.Status == GitDeltaType.Deleted)
            {
                index.Remove(delta.OldFile.Path, 0);
            }
            else
            {
                var entry = new GitIndexEntry
                {
                    Mode = (uint)delta.NewFile.Mode,
                    Id = delta.NewFile.Id,
                    Path = delta.NewFile.Path
                };

                index.Add(in entry);
            }
        }

        index.Write();
    }

    /// <summary>
    /// Points the branch HEAD points to (or HEAD, when detached) at <paramref name="target"/>; a mixed reset also
    /// resets the index, a hard reset also the working directory.
    /// </summary>
    /// <param name="target">A commit, or an object that peels to one.</param>
    /// <param name="resetType">What to reset.</param>
    /// <param name="checkoutOptions">
    /// For a hard reset, the options of the checkout; the strategy is always <see cref="GitCheckoutStrategy.Force"/>.
    /// </param>
    /// <exception cref="GitException"><paramref name="target"/> belongs to another repository.</exception>
    /// <exception cref="GitBareRepositoryException">A mixed or hard reset of a bare repository.</exception>
    /// <exception cref="GitUnmergedException">A soft reset in the middle of a merge.</exception>
    /// <returns>
    /// <see langword="false"/> when <see cref="GitCheckoutOptions.Notify"/> canceled the checkout of a hard reset;
    /// then nothing else was reset.
    /// </returns>
    public bool Reset(GitObject target, GitResetType resetType, GitCheckoutOptions? checkoutOptions = null)
    {
        ArgumentNullException.ThrowIfNull(target);

        return this.Reset(target, target.ObjectID.ToString(), resetType, checkoutOptions);
    }

    /// <summary>
    /// <see cref="Reset(GitObject, GitResetType, GitCheckoutOptions?)"/> to an annotated commit, whose description
    /// goes in the reflog.
    /// </summary>
    public bool Reset(GitAnnotatedCommit commit, GitResetType resetType, GitCheckoutOptions? checkoutOptions = null)
    {
        ArgumentNullException.ThrowIfNull(commit);

        return this.Reset(commit.Commit!, commit.Description, resetType, checkoutOptions);
    }

    /// <summary>
    /// Resets HEAD, the index and, for a hard reset, the working directory to the target commit.
    /// </summary>
    private bool Reset(GitObject target, string to, GitResetType resetType, GitCheckoutOptions? checkoutOptions)
    {
        if (target.Repository != this)
        {
            throw new GitException($"{ResetErrorMessage} - The given target does not belong to this repository.");
        }

        if (resetType != GitResetType.Soft && this.IsBare)
        {
            throw new GitBareRepositoryException(
                $"cannot {(resetType == GitResetType.Mixed ? "reset mixed" : "reset hard")}. This operation is not allowed against bare repositories.");
        }

        var commit = (GitCommit)target.Peel(GitObjectType.Commit);
        var index = this.Index;
        var tree = commit.GetTree();

        if (resetType == GitResetType.Soft && (this.State == GitRepositoryState.Merge || index.HasConflicts()))
        {
            throw new GitUnmergedException($"{ResetErrorMessage} (soft) in the middle of a merge");
        }

        string logMessage = $"reset: moving to {to}";

        if (resetType == GitResetType.Hard)
        {
            // Overwrite the working directory with the new tree
            var options = checkoutOptions?.Clone() ?? new GitCheckoutOptions();
            options.Strategy = GitCheckoutStrategy.Force;

            if (!this.CheckoutTree(tree, options))
            {
                return false;
            }
        }

        // Move HEAD to the new target
        this.ReferenceUpdateTerminal(Constants.GitHeadFile, commit.ObjectID, null, logMessage);

        if (resetType > GitResetType.Soft)
        {
            // Reset the index to the target's content
            index.ReadTree(tree);
            index.Write();

            try
            {
                this.CleanupState();
            }
            catch (GitException e)
            {
                throw new GitIndexException($"{ResetErrorMessage} - failed to clean up merge data", e);
            }
        }

        return true;
    }
}
