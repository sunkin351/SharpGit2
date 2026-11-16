using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Config;
using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Merge;
using SharpGit2.Managed.Status;
using SharpGit2.Managed.Transaction;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Stash;

/// <summary>
/// Saves, lists, applies, pops and drops stashed states.
/// </summary>
internal static class GitStash
{
    internal const string StashReference = "refs/stash";

    private const string ReferencesHeadsDirectory = "refs/heads/";

    // ASCII whitespace, trimmed from the ends of the state file contents.
    private static readonly char[] AsciiWhitespace = [' ', '\t', '\n', '\v', '\f', '\r'];

    // The text of a stash error: "cannot stash changes", followed by the reason
    private static string ErrorMessage(string message) => $"cannot stash changes - {message}";

    /// <summary>
    /// Stashes the working directory and index, and returns the stash commit.
    /// </summary>
    /// <remarks>
    /// With <paramref name="paths"/>, only those paths are reset afterwards, like <c>git stash push -- &lt;paths&gt;</c>;
    /// the other files keep their changes.
    /// </remarks>
    internal static GitObjectID Save(
        GitRepository repository,
        GitSignature stasher,
        string? message,
        GitStashFlags flags,
        IReadOnlyList<string>? paths)
    {
        ArgumentNullException.ThrowIfNull(stasher);

        bool hasPaths = paths is { Count: > 0 };

        // The repository must not be bare.
        if (repository.IsBare)
        {
            throw new GitBareRepositoryException(
                "cannot stash save. This operation is not allowed against bare repositories.");
        }

        var baseCommit = RetrieveBaseCommitAndMessage(repository, out string stashMessage);

        if (!hasPaths)
        {
            EnsureThereAreChangesToStash(repository, flags);
        }
        else
        {
            EnsureThereAreChangesToStashPaths(repository, flags, paths!);
        }

        var index = repository.Index;

        var indexCommit = CommitIndex(repository, index, stasher, stashMessage, baseCommit);

        GitObjectID? untrackedCommit = (flags & (GitStashFlags.IncludeUntracked | GitStashFlags.IncludeIgnored)) != 0
            ? CommitUntracked(repository, stasher, stashMessage, indexCommit, flags)
            : null;

        stashMessage = PrepareWorktreeCommitMessage(stashMessage, message);

        GitObjectID stashId;

        if (!hasPaths)
        {
            stashId = CommitWorktree(repository, stasher, stashMessage, in indexCommit, baseCommit, untrackedCommit);
        }
        else
        {
            var pathsIndex = new GitIndex(repository.ObjectIdType);
            pathsIndex.ReadTree(RetrieveHeadCommit(repository).GetTree());

            UpdateIndexFromPaths(repository, pathsIndex, paths!);

            stashId = BuildStashCommitFromIndex(
                repository,
                stasher,
                stashMessage,
                in indexCommit,
                baseCommit,
                untrackedCommit,
                pathsIndex);
        }

        UpdateReflog(repository, in stashId, stashMessage.TrimEnd(AsciiWhitespace));

        if ((flags & GitStashFlags.KeepAll) == 0)
        {
            var resetTo = (flags & GitStashFlags.KeepIndex) != 0
                ? repository.Objects.LookupCommit(in indexCommit)
                : baseCommit;

            ResetIndexAndWorkDir(repository, resetTo, flags, hasPaths ? paths : null);
        }

        return stashId;
    }

    /// <summary>
    /// The stashed states, most recent first.
    /// </summary>
    internal static IEnumerable<GitStashEntry> Enumerate(GitRepository repository)
    {
        if (!repository.References.TryLookup(StashReference, out _))
        {
            yield break;
        }

        var reflog = repository.ReferenceLogs.Read(StashReference);

        for (int i = 0; i < reflog.Count; i++)
        {
            var entry = reflog[i];

            yield return new GitStashEntry(i, entry.Message, entry.NewId);
        }
    }

    /// <summary>
    /// Applies the stashed state at <paramref name="index"/> to the working directory and index.
    /// </summary>
    /// <returns>
    /// <see langword="false"/> when <see cref="GitStashApplyOptions.Progress"/> or the checkout's
    /// <see cref="GitCheckoutOptions.Notify"/> stopped it.
    /// </returns>
    internal static bool Apply(GitRepository repository, int index, GitStashApplyOptions? givenOptions)
    {
        var flags = givenOptions?.Flags ?? GitStashApplyFlags.None;
        var progress = givenOptions?.Progress;

        // The apply works on a copy of the options
        var checkoutOptions = givenOptions?.CheckoutOptions?.Clone() ?? new GitCheckoutOptions();
        checkoutOptions.Strategy |= GitCheckoutStrategy.NoRefresh;
        checkoutOptions.OurLabel ??= "Updated upstream";
        checkoutOptions.TheirLabel ??= "Stashed changes";

        var checkoutStrategy = checkoutOptions.Strategy;

        if (!NotifyProgress(progress, GitStashApplyProgress.LoadingStash))
        {
            return false;
        }

        // Retrieve commit corresponding to the given stash
        var stashCommit = RetrieveStashCommit(repository, index);

        // Retrieve all trees in the stash
        var trees = RetrieveStashTrees(stashCommit);

        // Load repo index
        var repositoryIndex = repository.Index;

        if (!NotifyProgress(progress, GitStashApplyProgress.AnalyzeIndex))
        {
            return false;
        }

        EnsureCleanIndex(repository, repositoryIndex);

        GitIndex? unstashedIndex = null;

        if ((flags & GitStashApplyFlags.ReinstateIndex) != 0 && trees.Base.ObjectID != trees.Index.ObjectID)
        {
            // Restore index if required
            unstashedIndex = MergeIndexAndTree(repository, trees.IndexParent, repositoryIndex, trees.Index);

            if (unstashedIndex.HasConflicts())
            {
                // Report the conflict with a message of its own, rather than a bare conflict error
                throw new GitCheckoutConflictException("the stashed index conflicts with the current index");
            }
        }
        else if ((flags & GitStashApplyFlags.ReinstateIndex) == 0)
        {
            // Otherwise, stage the new files of the stash tree. Their unstaged contents are staged, not the staged ones.
            var stashAdds = StageNewFiles(repository, trees.Base, trees.Stash);

            unstashedIndex = MergeIndexes(repository, trees.Base, repositoryIndex, stashAdds);
        }

        if (!NotifyProgress(progress, GitStashApplyProgress.AnalyzeModified))
        {
            return false;
        }

        // Restore modified files in workdir
        var modifiedIndex = MergeIndexAndTree(repository, trees.Base, repositoryIndex, trees.Stash);

        // Restore the untracked and ignored files to the working directory, if the stash has them
        GitIndex? untrackedIndex = null;

        if (trees.Untracked != null)
        {
            if (!NotifyProgress(progress, GitStashApplyProgress.AnalyzeUntracked))
            {
                return false;
            }

            untrackedIndex = MergeIndexAndTree(repository, null, repositoryIndex, trees.Untracked);
        }

        if (untrackedIndex != null)
        {
            checkoutOptions.Strategy |= GitCheckoutStrategy.DontUpdateIndex;

            if (!NotifyProgress(progress, GitStashApplyProgress.CheckoutUntracked)
                || !repository.CheckoutIndex(untrackedIndex, checkoutOptions))
            {
                return false;
            }

            checkoutOptions.Strategy = checkoutStrategy;
        }

        // Conflicts in the modified index must be checked out as the repository's index. Otherwise the index isn't updated.
        bool modifiedHasConflicts = modifiedIndex.HasConflicts();

        if (!modifiedHasConflicts)
        {
            checkoutOptions.Strategy |= GitCheckoutStrategy.DontUpdateIndex;
        }

        // Check out the modified index with the repository's index as the baseline, so existing index changes
        // can be rewritten even when checking out safely.
        checkoutOptions.Baseline = repositoryIndex;

        if (!NotifyProgress(progress, GitStashApplyProgress.CheckoutModified)
            || !repository.CheckoutIndex(modifiedIndex, checkoutOptions))
        {
            return false;
        }

        if (unstashedIndex != null && !modifiedHasConflicts)
        {
            repositoryIndex.ReadIndex(unstashedIndex);
        }

        if (!NotifyProgress(progress, GitStashApplyProgress.Done))
        {
            return false;
        }

        repositoryIndex.Write();

        return true;
    }

    /// <summary>
    /// Applies the stashed state, then drops it when it was applied.
    /// </summary>
    internal static bool Pop(GitRepository repository, int index, GitStashApplyOptions? options)
    {
        if (!Apply(repository, index, options))
        {
            return false;
        }

        Drop(repository, index);

        return true;
    }

    /// <summary>
    /// Drops the stashed state at <paramref name="index"/>.
    /// </summary>
    internal static void Drop(GitRepository repository, int index)
    {
        using var transaction = new GitTransaction(repository);

        transaction.LockRef(StashReference);

        repository.References.Lookup(StashReference);

        var reflog = repository.ReferenceLogs.Read(StashReference);
        int max = reflog.Count;

        if ((uint)index >= (uint)max)
        {
            throw NoStashedState(index);
        }

        reflog.Drop(index, true);

        transaction.SetReflog(StashReference, reflog);

        if (max == 1)
        {
            transaction.Remove(StashReference);
        }
        else if (index == 0)
        {
            transaction.SetTarget(StashReference, reflog[0].NewId, null, null);
        }

        transaction.Commit();
    }

    private static GitReferenceNotFoundException NoStashedState(int index)
    {
        return new GitReferenceNotFoundException($"no stashed state at position {index}");
    }

    // Reports a step to the progress callback; returns false when the callback stops the apply
    private static bool NotifyProgress(GitStashApplyProgressCallback? progress, GitStashApplyProgress step)
    {
        return progress == null || progress(step);
    }

    // Finds the commit of the stashed state at the given position in the stash reflog
    private static GitCommit RetrieveStashCommit(GitRepository repository, int index)
    {
        repository.References.Lookup(StashReference);

        var reflog = repository.ReferenceLogs.Read(StashReference);

        if ((uint)index >= (uint)reflog.Count)
        {
            throw NoStashedState(index);
        }

        return repository.Objects.LookupCommit(reflog[index].NewId);
    }

    private readonly record struct StashTrees(GitTree Stash, GitTree Base, GitTree Index, GitTree IndexParent, GitTree? Untracked);

    // Gets the trees of a stash commit: its working directory, base, index and untracked files
    private static StashTrees RetrieveStashTrees(GitCommit stashCommit)
    {
        var stashTree = stashCommit.GetTree();
        var baseTree = stashCommit.GetParent(0).GetTree();

        var indexCommit = stashCommit.GetParent(1);
        var indexTree = indexCommit.GetTree();
        var indexParentTree = indexCommit.GetParent(0).GetTree();

        var untrackedTree = stashCommit.Parents.Length == 3 ? stashCommit.GetParent(2).GetTree() : null;

        return new StashTrees(stashTree, baseTree, indexTree, indexParentTree, untrackedTree);
    }

    // Three-way merges two indexes against an ancestor tree
    private static GitIndex MergeIndexes(GitRepository repository, GitTree ancestorTree, GitIndex ourIndex, GitIndex theirIndex)
    {
        var options = new GitIteratorOptions { Flags = GitIteratorFlags.DontIgnoreCase };

        return GitMerge.MergeIterators(
            repository,
            GitIterator.ForTree(ancestorTree, in options),
            GitIterator.ForIndex(repository, ourIndex, in options),
            GitIterator.ForIndex(repository, theirIndex, in options),
            null);
    }

    // Three-way merges an index with a tree, against an ancestor tree
    private static GitIndex MergeIndexAndTree(GitRepository repository, GitTree? ancestorTree, GitIndex ourIndex, GitTree theirTree)
    {
        var options = new GitIteratorOptions { Flags = GitIteratorFlags.DontIgnoreCase };

        return GitMerge.MergeIterators(
            repository,
            GitIterator.ForTree(ancestorTree, in options),
            GitIterator.ForIndex(repository, ourIndex, in options),
            GitIterator.ForTree(theirTree, in options),
            null);
    }

    // Throws when the index has uncommitted changes relative to HEAD
    private static void EnsureCleanIndex(GitRepository repository, GitIndex index)
    {
        var headTree = repository.GetHeadTree();
        var indexDiff = GitDiff.TreeToIndex(repository, headTree, index);

        if (indexDiff.Count > 0)
        {
            throw new GitUncommittedException($"{indexDiff.Count} uncommitted changes exist in the index");
        }
    }

    // Builds an index holding the files that the stash tree adds to its parent tree
    private static GitIndex StageNewFiles(GitRepository repository, GitTree parentTree, GitTree tree)
    {
        var index = new GitIndex(repository.ObjectIdType);
        var options = new GitIteratorOptions();

        foreach (var entries in GitIterator.Walk([GitIterator.ForTree(parentTree, in options), GitIterator.ForTree(tree, in options)]))
        {
            var entry = entries[0] ?? entries[1]!.Value;

            index.Add(in entry);
        }

        return index;
    }

    // The commit HEAD points to, peeled to a commit
    private static GitCommit RetrieveHeadCommit(GitRepository repository)
    {
        return RetrieveHead(repository).Peel(GitObjectType.Commit) as GitCommit
            ?? throw new GitInvalidObjectException("the HEAD does not point to a commit");
    }

    // HEAD itself, as a reference
    private static GitReference RetrieveHead(GitRepository repository)
    {
        return repository.GetHead()
            ?? throw new GitUnbornBranchException(ErrorMessage("you do not have the initial commit yet."));
    }

    // The commit the stash is based on, and the stash message that describes it
    private static GitCommit RetrieveBaseCommitAndMessage(GitRepository repository, out string stashMessage)
    {
        var head = RetrieveHead(repository);

        // The branch prefix is cut off without checking that it's there
        string branch = head.ReferenceName == Constants.GitHeadFile
            ? "(no branch)"
            : head.ReferenceName.Substring(Math.Min(ReferencesHeadsDirectory.Length, head.ReferenceName.Length));

        var commit = repository.Objects.LookupCommit(head.DirectTarget);

        // The stash message: the branch, the first 7 hex digits of the commit, and its summary
        stashMessage = $"{branch}: {commit.ObjectID.ToString()[..7]} {commit.GetReflogSummary()}\n";

        return commit;
    }

    // Writes the index as a tree and returns its ID
    private static GitObjectID BuildTreeFromIndex(GitRepository repository, GitIndex index)
    {
        return index.WriteTree(repository);
    }

    // Commits the index as the stash's index commit, with "index on <message>" as the message
    private static GitObjectID CommitIndex(
        GitRepository repository,
        GitIndex index,
        GitSignature stasher,
        string message,
        GitCommit parent)
    {
        var tree = BuildTreeFromIndex(repository, index);

        return repository.CreateCommitInternal(
            null,
            stasher,
            stasher,
            $"index on {message}\n",
            null,
            in tree,
            [parent.ObjectID],
            false);
    }

    /// <summary>
    /// Stages a path into an index, like <see cref="GitIndex.AddByPath"/>, but for any index.
    /// </summary>
    private static void StashToIndex(GitRepository repository, GitIndex index, string path)
    {
        var repositoryIndex = repository.IsBare ? null : repository.Index;

        var entry = new GitIndexEntry
        {
            Path = path,
            Id = repository.CreateBlobFromPaths(out var stat, null, path, 0, tryLoadFilters: true),
        };

        GitIndex.InitFromStat(ref entry, in stat, repositoryIndex == null || !repositoryIndex.DistrustFileMode);

        index.Add(in entry);
    }

    // Updates the index for each path, according to its status in the working directory
    private static void UpdateIndexFromPaths(GitRepository repository, GitIndex index, IReadOnlyList<string> paths)
    {
        foreach (string path in paths)
        {
            // A path with no status gets NotFound here, so it is stashed from the working directory, which fails if
            // the file isn't there.
            var status = repository.GetFileStatus(path);

            if ((status & (GitStatusFlags.WorkTreeDeleted | GitStatusFlags.IndexDeleted)) != 0)
            {
                RemoveFromIndex(index, path);
            }
            else
            {
                StashToIndex(repository, index, path);
            }
        }
    }

    // Removes the path's entry from the index (stage 0)
    private static void RemoveFromIndex(GitIndex index, string path)
    {
        if (!index.Remove(path, 0))
        {
            throw new GitIndexException($"index does not contain {path} at stage 0");
        }
    }

    // The kinds of file that an index update includes
    private readonly record struct UpdateRules(bool IncludeChanged, bool IncludeUntracked, bool IncludeIgnored);

    // Updates the index from a diff, for the kinds of file the rules include
    private static void UpdateIndexFromDiff(GitRepository repository, GitIndex index, GitDiff diff, UpdateRules rules)
    {
        foreach (var delta in diff)
        {
            string? addPath = null;

            switch (delta.Status)
            {
                case GitDeltaType.Ignored:
                    if (rules.IncludeIgnored)
                    {
                        addPath = delta.newFile.Path;
                    }

                    break;

                case GitDeltaType.Untracked:
                    if (rules.IncludeUntracked && delta.newFile.Mode != GitFileMode.Tree)
                    {
                        addPath = delta.newFile.Path;
                    }

                    break;

                case GitDeltaType.Added:
                case GitDeltaType.Modified:
                    if (rules.IncludeChanged)
                    {
                        addPath = delta.newFile.Path;
                    }

                    break;

                case GitDeltaType.Deleted:
                    if (rules.IncludeChanged && index.TryFind(delta.oldFile.Path, out _))
                    {
                        RemoveFromIndex(index, delta.oldFile.Path);
                    }

                    break;

                default:
                    throw new GitException($"cannot update index. Unimplemented status ({(int)delta.Status})");
            }

            if (addPath != null)
            {
                StashToIndex(repository, index, addPath);
            }
        }
    }

    // Builds the tree of the untracked (and, if asked, ignored) files, relative to the index commit's tree
    private static GitObjectID BuildUntrackedTree(GitRepository repository, in GitObjectID indexCommit, GitStashFlags flags)
    {
        var untrackedIndex = new GitIndex(repository.ObjectIdType);
        var options = new GitDiffOptions();
        var rules = new UpdateRules();

        if ((flags & GitStashFlags.IncludeUntracked) != 0)
        {
            options.Flags |= GitDiffOptionFlags.IncludeUntracked | GitDiffOptionFlags.RecurseUntrackedDirectories;
            rules = rules with { IncludeUntracked = true };
        }

        if ((flags & GitStashFlags.IncludeIgnored) != 0)
        {
            options.Flags |= GitDiffOptionFlags.IncludeIgnored | GitDiffOptionFlags.RecurseIgnoredDirectories;
            rules = rules with { IncludeIgnored = true };
        }

        var indexTree = repository.Objects.LookupCommit(in indexCommit).GetTree();
        var diff = GitDiff.TreeToWorkDir(repository, indexTree, options);

        UpdateIndexFromDiff(repository, untrackedIndex, diff, rules);

        return BuildTreeFromIndex(repository, untrackedIndex);
    }

    // Commits the untracked files tree as the stash's untracked commit
    private static GitObjectID CommitUntracked(
        GitRepository repository,
        GitSignature stasher,
        string message,
        in GitObjectID indexCommit,
        GitStashFlags flags)
    {
        var tree = BuildUntrackedTree(repository, in indexCommit, flags);

        return repository.CreateCommitInternal(
            null,
            stasher,
            stasher,
            $"untracked files on {message}\n",
            null,
            in tree,
            [],
            false);
    }

    // Merges two diff deltas for the same path into one
    private static GitDiffDelta StashDeltaMerge(GitDiffDelta a, GitDiffDelta b)
    {
        // Special case: a file deleted in the index but present in the working directory is stashed as the
        // working directory copy.
        if (a.Status == GitDeltaType.Deleted && b.Status == GitDeltaType.Untracked)
        {
            var dup = b.Duplicate();
            dup.Status = GitDeltaType.Modified;
            return dup;
        }

        return GitDiff.MergeLikeCGit(a, b);
    }

    private static GitObjectID BuildWorkDirTree(GitRepository repository, GitIndex index, GitCommit baseCommit)
    {
        var options = new GitDiffOptions
        {
            Flags = GitDiffOptionFlags.IgnoreSubmodules | GitDiffOptionFlags.IncludeUntracked
        };

        var baseTree = baseCommit.GetTree();

        var diff = GitDiff.TreeToIndex(repository, baseTree, index, options);
        var indexToWorkDir = GitDiff.IndexToWorkDir(repository, index, options);

        diff.Merge(indexToWorkDir, StashDeltaMerge);

        UpdateIndexFromDiff(repository, index, diff, new UpdateRules(IncludeChanged: true, false, false));

        return BuildTreeFromIndex(repository, index);
    }

    // Builds the stash commit from a tree, with the base, index and untracked commits as parents
    private static GitObjectID BuildStashCommitFromTree(
        GitRepository repository,
        GitSignature stasher,
        string message,
        in GitObjectID indexCommit,
        GitCommit baseCommit,
        GitObjectID? untrackedCommit,
        in GitObjectID tree)
    {
        ReadOnlySpan<GitObjectID> parents = untrackedCommit is { } untracked
            ? [baseCommit.ObjectID, indexCommit, untracked]
            : [baseCommit.ObjectID, indexCommit];

        return repository.CreateCommitInternal(null, stasher, stasher, message, null, in tree, parents, false);
    }

    // Builds the stash commit from an index, with the same parents as the tree version
    private static GitObjectID BuildStashCommitFromIndex(
        GitRepository repository,
        GitSignature stasher,
        string message,
        in GitObjectID indexCommit,
        GitCommit baseCommit,
        GitObjectID? untrackedCommit,
        GitIndex index)
    {
        var tree = BuildTreeFromIndex(repository, index);

        return BuildStashCommitFromTree(repository, stasher, message, in indexCommit, baseCommit, untrackedCommit, in tree);
    }

    // Commits the working directory state, built from the repository's index, as the stash commit
    private static GitObjectID CommitWorktree(
        GitRepository repository,
        GitSignature stasher,
        string message,
        in GitObjectID indexCommit,
        GitCommit baseCommit,
        GitObjectID? untrackedCommit)
    {
        var repositoryIndex = repository.Index;

        // An index for the repository, filled from its current index
        var index = new GitIndex(repository.ObjectIdType);
        var entries = new List<GitIndexEntry>(repositoryIndex.EntryCount);

        for (int i = 0; i < repositoryIndex.EntryCount; i++)
        {
            entries.Add(repositoryIndex[i]);
        }

        index.Fill(entries);
        index.SetIgnoreCase(repository.ConfigMapLookup(GitConfigMapItem.IgnoreCase) != 0);

        var tree = BuildWorkDirTree(repository, index, baseCommit);

        return BuildStashCommitFromTree(repository, stasher, message, in indexCommit, baseCommit, untrackedCommit, in tree);
    }

    // The worktree commit's message: "WIP on" the stash message, or the user's message in its place
    private static string PrepareWorktreeCommitMessage(string stashMessage, string? userMessage)
    {
        if (userMessage == null)
        {
            return $"WIP on {stashMessage}";
        }

        int colon = stashMessage.IndexOf(':');

        if (colon < 0)
        {
            return stashMessage;
        }

        return $"On {stashMessage.AsSpan(0, colon)}: {userMessage}\n";
    }

    // Adds the stash commit to the reflog of refs/stash, with its message
    private static void UpdateReflog(GitRepository repository, in GitObjectID stashId, string message)
    {
        repository.ReferenceEnsureLog(StashReference);
        repository.ReferenceCreate(StashReference, in stashId, true, message);
    }

    // Throws when there is nothing to stash
    private static void EnsureThereAreChangesToStash(GitRepository repository, GitStashFlags flags)
    {
        var options = new GitStatusOptions
        {
            Show = GitStatusShow.IndexAndWorkDir,
            Flags = GitStatusOptionFlags.ExcludeSubmodules | StatusFlags(flags)
        };

        if (repository.GetStatus(options).Count == 0)
        {
            throw new GitUnchangedException(ErrorMessage("there is nothing to stash."));
        }
    }

    // Throws when one of the given paths has no changes to stash
    private static void EnsureThereAreChangesToStashPaths(GitRepository repository, GitStashFlags flags, IReadOnlyList<string> paths)
    {
        var options = new GitStatusOptions
        {
            Show = GitStatusShow.IndexAndWorkDir,
            Flags = GitStatusOptionFlags.ExcludeSubmodules
                | GitStatusOptionFlags.IncludeUnmodified
                | GitStatusOptionFlags.DisablePathSpecMatch
                | StatusFlags(flags),
            Pathspec = paths
        };

        foreach (var entry in repository.GetStatus(options))
        {
            if (entry.Status == GitStatusFlags.Current)
            {
                throw new GitUnchangedException(ErrorMessage("one of the files does not have any changes to stash."));
            }
        }
    }

    private static GitStatusOptionFlags StatusFlags(GitStashFlags flags)
    {
        var statusFlags = GitStatusOptionFlags.None;

        if ((flags & GitStashFlags.IncludeUntracked) != 0)
        {
            statusFlags |= GitStatusOptionFlags.IncludeUntracked | GitStatusOptionFlags.RecurseUntrackedDirectories;
        }

        if ((flags & GitStashFlags.IncludeIgnored) != 0)
        {
            statusFlags |= GitStatusOptionFlags.IncludeIgnored | GitStatusOptionFlags.RecurseIgnoredDirectories;
        }

        return statusFlags;
    }

    // Resets the index and working directory to the commit, limited to the given paths if there are any
    private static void ResetIndexAndWorkDir(GitRepository repository, GitCommit commit, GitStashFlags flags, IReadOnlyList<string>? paths)
    {
        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force };

        if ((flags & GitStashFlags.IncludeUntracked) != 0)
        {
            options.Strategy |= GitCheckoutStrategy.RemoveUntracked;
        }

        if ((flags & GitStashFlags.IncludeIgnored) != 0)
        {
            options.Strategy |= GitCheckoutStrategy.RemoveIgnored;
        }

        if (paths != null)
        {
            // Only the given paths are reset (see Save)
            options.Paths = paths;
            options.Strategy |= GitCheckoutStrategy.DisablePathspecMatch;
        }

        repository.CheckoutTree(commit, options);
    }
}
