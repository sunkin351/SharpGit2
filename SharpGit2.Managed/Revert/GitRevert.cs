using System.Text;

using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Merge;

namespace SharpGit2.Managed.Revert;

/// <summary>
/// Reverts a commit: applies the inverse of its changes to the index and the working directory.
/// </summary>
internal static class GitRevert
{
    // The reference (REVERT_HEAD) that records the commit being reverted
    internal const string RevertHeadReference = "REVERT_HEAD";

    // Points REVERT_HEAD at the commit being reverted
    private static void WriteRevertHead(GitRepository repository, in GitObjectID commit)
    {
        repository.References.Create(RevertHeadReference, in commit, true);
    }

    // Writes the commit's message to MERGE_MSG
    private static void WriteMergeMessage(GitRepository repository, string commitId, string commitMessageLine)
    {
        string message = $"Revert \"{commitMessageLine}\"\n\nThis reverts commit {commitId}.\n";

        GitMerge.WriteRepositoryFile(repository, GitMerge.MergeMessageFile, Encoding.UTF8.GetBytes(message), false);
    }

    // The checkout options, on a copy of the caller's
    private static GitCheckoutOptions NormalizeCheckoutOptions(GitCheckoutOptions? given, string theirLabel)
    {
        var options = given?.Clone() ?? new GitCheckoutOptions();

        // An explicit Safe is replaced too, since it is the default value
        if (options.Strategy == GitCheckoutStrategy.Safe)
        {
            options.Strategy = GitCheckoutStrategy.AllowConflicts;
        }

        options.OurLabel ??= "HEAD";
        options.TheirLabel ??= theirLabel;

        return options;
    }

    // Removes the state a revert leaves behind: MERGE_MSG and REVERT_HEAD
    private static void StateCleanup(GitRepository repository)
    {
        // Remove the merge message file
        string path = Path.Join(repository.RepositoryPath, GitMerge.MergeMessageFile);

        if (File.Exists(path))
        {
            FileSystemHelpers.p_unlink(path, true);
        }

        // Removes the reference; a missing one is ignored
        if (repository.References.Exists(RevertHeadReference))
        {
            repository.References.Remove(RevertHeadReference);
        }
    }

    // Builds the error for a commit that can't be reverted, with the commit's ID in the message
    private static GitRevertException Error(GitCommit commit, string format)
    {
        return new GitRevertException(string.Format(format, commit.ObjectID.ToString()));
    }

    /// <summary>
    /// Reverts a commit onto <paramref name="ourCommit"/> and returns the resulting index.
    /// </summary>
    internal static GitIndex RevertCommit(
        GitRepository repository,
        GitCommit revertCommit,
        GitCommit ourCommit,
        int mainline,
        GitMergeOptions? mergeOptions)
    {
        ArgumentNullException.ThrowIfNull(revertCommit);
        ArgumentNullException.ThrowIfNull(ourCommit);
        ArgumentOutOfRangeException.ThrowIfNegative(mainline);

        int parentCount = revertCommit.Parents.Length;
        int parent;

        if (parentCount > 1)
        {
            if (mainline == 0)
            {
                throw Error(revertCommit, "mainline branch is not specified but {0} is a merge commit");
            }

            // A mainline past the last parent is out of range
            ArgumentOutOfRangeException.ThrowIfGreaterThan(mainline, parentCount);

            parent = mainline;
        }
        else
        {
            if (mainline != 0)
            {
                throw Error(revertCommit, "mainline branch specified but {0} is not a merge commit");
            }

            parent = parentCount;
        }

        // Reverting a root commit merges towards an empty tree
        var parentTree = parent != 0 ? revertCommit.GetParent(parent - 1).GetTree() : null;

        var revertTree = revertCommit.GetTree();
        var ourTree = ourCommit.GetTree();

        // The reverse of a cherry-pick: from the commit back to its parent
        return GitMerge.MergeTrees(repository, revertTree, ourTree, parentTree, mergeOptions);
    }

    /// <summary>
    /// Reverts a commit into the repository's index and working directory.
    /// </summary>
    /// <returns><see langword="false"/> when <see cref="GitCheckoutOptions.Notify"/> canceled the checkout.</returns>
    internal static bool Revert(GitRepository repository, GitCommit commit, GitRevertOptions? options)
    {
        ArgumentNullException.ThrowIfNull(commit);

        if (repository.IsBare)
        {
            throw new GitBareRepositoryException("cannot revert. This operation is not allowed against bare repositories.");
        }

        string commitId = commit.ObjectID.ToString();

        // The summary comes from the message, as the reflog summary does: an undecodable message is summarized as
        // UTF-8, with replacement characters.
        string commitMessage = commit.GetReflogSummary();
        string theirLabel = $"parent of {commitId[..Math.Min(7, commitId.Length)]}... {commitMessage}";

        bool done = false;

        try
        {
            var checkoutOptions = NormalizeCheckoutOptions(options?.CheckoutOptions, theirLabel);
            var checkoutStrategy = checkoutOptions.Strategy;

            using var indexWriter = GitIndexWriter.InitializeForOperation(repository, ref checkoutStrategy);

            checkoutOptions.Strategy = checkoutStrategy;

            // Reloads the index, as the merge does, so a cached index isn't stale
            repository.Index.Read(false);

            WriteRevertHead(repository, in commit.ObjectID);
            WriteMergeMessage(repository, commitId, commitMessage);

            // HEAD, peeled to its commit
            var head = repository.GetHead() ?? throw new GitUnbornBranchException(
                $"reference '{repository.References.Lookup(Constants.GitHeadFile).SymbolicTarget}' not found");
            var ourCommit = (GitCommit)head.Peel(GitObjectType.Commit);

            var index = RevertCommit(repository, commit, ourCommit, options?.Mainline ?? 0, options?.MergeOptions);

            GitMerge.CheckResult(repository, index);
            GitMerge.AppendConflictsToMergeMessage(repository, index);

            if (!repository.CheckoutIndex(index, checkoutOptions))
            {
                // The notification callback stopped the checkout: return false without committing the index
                return false;
            }

            indexWriter.Commit();

            done = true;
            return true;
        }
        finally
        {
            if (!done)
            {
                StateCleanup(repository);
            }
        }
    }
}
