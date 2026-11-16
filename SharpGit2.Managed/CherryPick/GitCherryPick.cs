using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Merge;

namespace SharpGit2.Managed.CherryPick;

/// <summary>
/// Cherry-pick support: the state of a cherry-pick in progress, and the merge of a commit onto HEAD.
/// </summary>
internal static class GitCherryPick
{
    // The reference that holds the commit being cherry-picked: CHERRY_PICK_HEAD
    internal const string CherryPickHeadReference = "CHERRY_PICK_HEAD";

    // Points CHERRY_PICK_HEAD at the commit
    private static void WriteCherryPickHead(GitRepository repository, in GitObjectID commit)
    {
        repository.References.Create(CherryPickHeadReference, in commit, true);
    }

    // Writes the commit's message to MERGE_MSG
    private static void WriteMergeMessage(GitRepository repository, ReadOnlySpan<byte> message)
    {
        GitMerge.WriteRepositoryFile(repository, GitMerge.MergeMessageFile, message, false);
    }

    // Copies the caller's checkout options, and sets the strategy and labels a cherry-pick needs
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

    // Removes the state of the cherry-pick: MERGE_MSG and CHERRY_PICK_HEAD
    private static void StateCleanup(GitRepository repository)
    {
        // Remove the merge message file
        string path = Path.Join(repository.RepositoryPath, GitMerge.MergeMessageFile);

        if (File.Exists(path))
        {
            FileSystemHelpers.p_unlink(path, true);
        }

        // Removes the reference; a missing one is ignored
        if (repository.References.Exists(CherryPickHeadReference))
        {
            repository.References.Remove(CherryPickHeadReference);
        }
    }

    // Creates the exception for a cherry-pick error, naming the commit
    private static GitCherryPickException Error(GitCommit commit, string format)
    {
        return new GitCherryPickException(string.Format(format, commit.ObjectID.ToString()));
    }

    /// <summary>
    /// Merges a commit's changes into the tree of another commit, and returns the resulting index.
    /// </summary>
    internal static GitIndex CherryPickCommit(
        GitRepository repository,
        GitCommit cherryPickCommit,
        GitCommit ourCommit,
        int mainline,
        GitMergeOptions? mergeOptions)
    {
        ArgumentNullException.ThrowIfNull(cherryPickCommit);
        ArgumentNullException.ThrowIfNull(ourCommit);
        ArgumentOutOfRangeException.ThrowIfNegative(mainline);

        int parentCount = cherryPickCommit.Parents.Length;
        int parent;

        if (parentCount > 1)
        {
            if (mainline == 0)
            {
                throw Error(cherryPickCommit, "mainline branch is not specified but {0} is a merge commit");
            }

            // A mainline past the last parent is out of range
            ArgumentOutOfRangeException.ThrowIfGreaterThan(mainline, parentCount);

            parent = mainline;
        }
        else
        {
            if (mainline != 0)
            {
                throw Error(cherryPickCommit, "mainline branch specified but {0} is not a merge commit");
            }

            parent = parentCount;
        }

        // A root commit is picked from an empty tree
        var parentTree = parent != 0 ? cherryPickCommit.GetParent(parent - 1).GetTree() : null;

        var cherryPickTree = cherryPickCommit.GetTree();
        var ourTree = ourCommit.GetTree();

        return GitMerge.MergeTrees(repository, parentTree, ourTree, cherryPickTree, mergeOptions);
    }

    /// <summary>
    /// Cherry-picks a commit into the repository: the state files are written, the commit is merged, and the result is
    /// checked out.
    /// </summary>
    /// <returns><see langword="false"/> when <see cref="GitCheckoutOptions.Notify"/> canceled the checkout.</returns>
    internal static bool CherryPick(GitRepository repository, GitCommit commit, GitCherryPickOptions? options)
    {
        ArgumentNullException.ThrowIfNull(commit);

        if (repository.IsBare)
        {
            throw new GitBareRepositoryException("cannot cherry-pick. This operation is not allowed against bare repositories.");
        }

        // The label is the reflog summary of the message: an undecodable message is summarized as UTF-8, with replacement
        // characters
        string commitId = commit.ObjectID.ToString();
        string theirLabel = $"{commitId[..Math.Min(7, commitId.Length)]}... {commit.GetReflogSummary()}";

        bool done = false;

        try
        {
            WriteMergeMessage(repository, commit.GetMessageBytesWithoutLeadingNewlines());

            var checkoutOptions = NormalizeCheckoutOptions(options?.CheckoutOptions, theirLabel);
            var checkoutStrategy = checkoutOptions.Strategy;

            using var indexWriter = GitIndexWriter.InitializeForOperation(repository, ref checkoutStrategy);

            checkoutOptions.Strategy = checkoutStrategy;

            // Reloads the index, as the merge does, so a cached index isn't stale
            repository.Index.Read(false);

            WriteCherryPickHead(repository, in commit.ObjectID);

            // HEAD, peeled to its commit
            var head = repository.GetHead() ?? throw new GitUnbornBranchException(
                $"reference '{repository.References.Lookup(Constants.GitHeadFile).SymbolicTarget}' not found");
            var ourCommit = (GitCommit)head.Peel(GitObjectType.Commit);

            var index = CherryPickCommit(repository, commit, ourCommit, options?.Mainline ?? 0, options?.MergeOptions);

            GitMerge.CheckResult(repository, index);
            GitMerge.AppendConflictsToMergeMessage(repository, index);

            if (!repository.CheckoutIndex(index, checkoutOptions))
            {
                // A canceled checkout returns false; the cherry-pick state is cleaned up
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
