using System.Text;

using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Config;
using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Submodule;

namespace SharpGit2.Managed.Merge;

// The merge: the merge setup files, checking the result, and merge analysis.
internal static partial class GitMerge
{
    internal const string MergeHeadFile = "MERGE_HEAD";
    internal const string MergeModeFile = "MERGE_MODE";
    internal const string MergeMessageFile = "MERGE_MSG";
    private const string OrigHeadReference = "ORIG_HEAD";

    // Mode of the files written for a merge: user and group read and write.
    private const UnixFileMode MergeFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
        | UnixFileMode.GroupRead | UnixFileMode.GroupWrite
        | UnixFileMode.OtherRead | UnixFileMode.OtherWrite;

    private const string RefsHeads = "refs/heads/";
    private const string RefsRemotes = "refs/remotes/";
    private const string RefsTags = "refs/tags/";

    #region Setup

    private static void WriteRepositoryFile(GitRepository repository, string name, string content, bool append)
    {
        WriteRepositoryFile(repository, name, Encoding.UTF8.GetBytes(content), append);
    }

    // Cherry-pick and revert also write MERGE_MSG, with the same mode.
    internal static void WriteRepositoryFile(GitRepository repository, string name, ReadOnlySpan<byte> content, bool append)
    {
        var flags = append ? GitFileBuffer.Flags.Append : GitFileBuffer.Flags.CreateLeadingDirectories;

        using var file = new GitFileBuffer(Path.Join(repository.RepositoryPath, name), flags, MergeFileMode);

        file.Write(content);
        file.Commit();
    }

    // Writes MERGE_HEAD with the ids of the heads, one per line.
    private static void WriteMergeHead(GitRepository repository, ReadOnlySpan<GitAnnotatedCommit> heads)
    {
        var content = new StringBuilder();

        foreach (var head in heads)
        {
            content.Append(head.Id).Append('\n');
        }

        WriteRepositoryFile(repository, MergeHeadFile, content.ToString(), false);
    }

    // Writes MERGE_MODE, which is always no-ff.
    private static void WriteMergeMode(GitRepository repository)
    {
        WriteRepositoryFile(repository, MergeModeFile, "no-ff", false);
    }

    // A head to describe in MERGE_MSG, and whether it has been written.
    private sealed class MergeMessageEntry(GitAnnotatedCommit mergeHead)
    {
        public readonly GitAnnotatedCommit MergeHead = mergeHead;
        public bool Written;
    }

    private static bool IsUnwrittenRefIn(MergeMessageEntry entry, string prefix)
    {
        return !entry.Written
            && entry.MergeHead.RemoteUrl == null
            && entry.MergeHead.ReferenceName != null
            && entry.MergeHead.ReferenceName.StartsWith(prefix, StringComparison.Ordinal);
    }

    // Whether the entry is an unwritten branch from a remote. Only branches from the same remote as the first match.
    private static bool IsRemoteEntry(MergeMessageEntry entry, List<MergeMessageEntry> entries)
    {
        if (!entry.Written
            && entry.MergeHead.RemoteUrl != null
            && entry.MergeHead.ReferenceName != null
            && entry.MergeHead.ReferenceName.StartsWith(RefsHeads, StringComparison.Ordinal))
        {
            // Match only branches from the same remote
            return entries.Count == 0
                || string.Equals(entries[0].MergeHead.RemoteUrl, entry.MergeHead.RemoteUrl, StringComparison.Ordinal);
        }

        return false;
    }

    // Whether the entry is a commit id that has not been written yet.
    private static bool IsIdEntry(MergeMessageEntry entry)
    {
        return !entry.Written && entry.MergeHead.ReferenceName == null && entry.MergeHead.RemoteUrl == null;
    }

    // Collects the entries that the predicate matches, and returns how many.
    private static int MatchEntries(
        List<MergeMessageEntry> matching,
        MergeMessageEntry[] entries,
        Func<MergeMessageEntry, List<MergeMessageEntry>, bool> match)
    {
        matching.Clear();

        foreach (var entry in entries)
        {
            if (match(entry, matching))
            {
                matching.Add(entry);
            }
        }

        return matching.Count;
    }

    // Writes the matched entries to the message, with the given noun.
    private static void WriteEntries(
        StringBuilder message,
        List<MergeMessageEntry> entries,
        string itemName,
        string itemPluralName,
        int referenceNameSkip,
        string? source,
        char separator)
    {
        if (entries.Count == 0)
        {
            return;
        }

        if (separator != 0)
        {
            message.Append(separator).Append(' ');
        }

        message.Append(entries.Count == 1 ? itemName : itemPluralName).Append(' ');

        for (int i = 0; i < entries.Count; i++)
        {
            if (i > 0)
            {
                message.Append(i == entries.Count - 1 ? " and " : ", ");
            }

            message.Append('\'').Append(entries[i].MergeHead.ReferenceName.AsSpan(referenceNameSkip)).Append('\'');

            entries[i].Written = true;
        }

        if (source != null)
        {
            message.Append(" of ").Append(source);
        }
    }

    // Writes the commit's message to MERGE_MSG
    private static void WriteMergeMessage(GitRepository repository, ReadOnlySpan<GitAnnotatedCommit> heads)
    {
        var entries = new MergeMessageEntry[heads.Length];

        for (int i = 0; i < heads.Length; i++)
        {
            entries[i] = new MergeMessageEntry(heads[i]);
        }

        var matching = new List<MergeMessageEntry>(heads.Length);
        var message = new StringBuilder("Merge ");
        char separator = '\0';

        // This matches the MERGE_MSG format git writes.
        //
        // git lists the commits named by id, in the given order, until it reaches the first branch or tag name. After that
        // come the branches (in order), the tags, and finally the remote-tracking branches. Commits named by id that were
        // not listed yet go last.
        int idCount = 0;

        for (; idCount < entries.Length; idCount++)
        {
            if (!IsIdEntry(entries[idCount]))
            {
                break;
            }

            message.Append(idCount > 0 ? "; " : "").Append("commit '").Append(entries[idCount].MergeHead.Id).Append('\'');
            entries[idCount].Written = true;
        }

        if (idCount != 0)
        {
            separator = ';';
        }

        MatchEntries(matching, entries, (e, _) => IsUnwrittenRefIn(e, RefsHeads));
        WriteEntries(message, matching, "branch", "branches", RefsHeads.Length, null, separator);

        if (matching.Count != 0)
        {
            separator = ',';
        }

        MatchEntries(matching, entries, (e, _) => IsUnwrittenRefIn(e, RefsRemotes));
        WriteEntries(message, matching, "remote-tracking branch", "remote-tracking branches", 0, null, separator);

        if (matching.Count != 0)
        {
            separator = ',';
        }

        MatchEntries(matching, entries, (e, _) => IsUnwrittenRefIn(e, RefsTags));
        WriteEntries(message, matching, "tag", "tags", RefsTags.Length, null, separator);

        if (matching.Count != 0)
        {
            separator = ',';
        }

        // Several remote branches should not reach here, but they are handled anyway.
        while (MatchEntries(matching, entries, IsRemoteEntry) > 0)
        {
            WriteEntries(message, matching, "branch", "branches", RefsHeads.Length, matching[0].MergeHead.RemoteUrl, separator);

            separator = ',';
        }

        foreach (var entry in entries)
        {
            if (!entry.Written)
            {
                message.Append("; commit '").Append(entry.MergeHead.Id).Append('\'');
            }
        }

        message.Append('\n');

        WriteRepositoryFile(repository, MergeMessageFile, message.ToString(), false);
    }

    /// <summary>
    /// Writes ORIG_HEAD, MERGE_HEAD, MERGE_MODE and MERGE_MSG for a merge.
    /// </summary>
    internal static void Setup(GitRepository repository, GitAnnotatedCommit ourHead, ReadOnlySpan<GitAnnotatedCommit> heads)
    {
        // Records our head as ORIG_HEAD.
        repository.References.Create(OrigHeadReference, ourHead.Id, true);

        WriteMergeHead(repository, heads);
        WriteMergeMode(repository);
        WriteMergeMessage(repository, heads);
    }

    #endregion

    // Finds the merge base of our head and the heads, or null if there is none.
    private static GitAnnotatedCommit? AncestorHead(
        GitRepository repository,
        GitAnnotatedCommit ourHead,
        ReadOnlySpan<GitAnnotatedCommit> theirHeads)
    {
        var ids = new GitObjectID[theirHeads.Length + 1];

        ids[0] = ourHead.Commit!.Oid;

        for (int i = 0; i < theirHeads.Length; i++)
        {
            ids[i + 1] = theirHeads[i].Id;
        }

        return repository.TryFindMergeBase(ids, out var ancestorId)
            ? repository.GetAnnotatedCommit(in ancestorId)
            : null;
    }

    // The label for their side: the branch name without its path, or "theirs".
    private static string TheirLabel(string branchName)
    {
        int slash = branchName.LastIndexOf('/');

        if (slash < 0)
        {
            return branchName;
        }

        if (slash == branchName.Length - 1)
        {
            return "theirs";
        }

        return branchName[(slash + 1)..];
    }

    // Fills in the checkout labels for the merge (ancestor, ours and theirs).
    private static GitCheckoutOptions NormalizeCheckoutOptions(
        GitCheckoutOptions? given,
        GitCheckoutStrategy strategy,
        GitAnnotatedCommit? ancestor,
        GitAnnotatedCommit ourHead,
        ReadOnlySpan<GitAnnotatedCommit> theirHeads)
    {
        var options = given?.Clone() ?? new GitCheckoutOptions();

        options.Strategy = strategy;

        if (options.AncestorLabel == null)
        {
            if (ancestor is { Type: GitAnnotatedCommitType.Real })
            {
                var commit = ancestor.Commit!;

                // A message that couldn't be decoded has no summary; use git's label for a single merge base instead.
                options.AncestorLabel = commit.Message is string ? commit.Summary : commit.GetShortId();
            }
            else if (ancestor != null)
            {
                options.AncestorLabel = "merged common ancestors";
            }
            else
            {
                options.AncestorLabel = "empty base";
            }
        }

        options.OurLabel ??= ourHead.ReferenceName ?? "ours";

        if (options.TheirLabel == null)
        {
            if (theirHeads.Length == 1 && theirHeads[0].ReferenceName != null)
            {
                options.TheirLabel = TheirLabel(theirHeads[0].ReferenceName!);
            }
            else if (theirHeads.Length == 1)
            {
                options.TheirLabel = theirHeads[0].Id.ToString();
            }
            else
            {
                options.TheirLabel = "theirs";
            }
        }

        return options;
    }

    #region Checking the result

    // Counts the staged changes that differ from the merge result.
    private static int CheckIndex(GitRepository repository, GitIndex newIndex)
    {
        // Staged changes are allowed only if they equal the merge result, so the merge can be applied by hand and then run.
        // Any other staged change would be overwritten by the reset.
        var headTree = repository.GetHeadTree();
        var repositoryIndex = repository.Index;
        var stagedDiff = GitDiff.TreeToIndex(repository, headTree, repositoryIndex);

        if (stagedDiff.Count == 0)
        {
            return 0;
        }

        var stagedPaths = new List<string?>(stagedDiff.Count);

        foreach (var delta in stagedDiff)
        {
            stagedPaths.Add(delta.NewFile.Path);
        }

        var iteratorOptions = new GitIteratorOptions { Flags = GitIteratorFlags.DontIgnoreCase, PathList = stagedPaths };

        var repositoryIterator = GitIterator.ForIndex(repository, repositoryIndex, in iteratorOptions);
        var newIterator = GitIterator.ForIndex(repository, newIndex, in iteratorOptions);

        return GitDiff.FromIterators(repository, repositoryIterator, newIterator, null).Count;
    }

    // Counts the workdir changes that would conflict with the merge's paths.
    private static int CheckWorkDir(GitRepository repository, List<string> mergedPaths)
    {
        // Workdir conflicts can only arise when the merge changed at least one file. Without a pathspec every file in the
        // workdir is examined, so pre-existing untracked files can also conflict. Cherry-picking a commit whose changes
        // already exist in the workdir is one such case.
        if (mergedPaths.Count == 0)
        {
            return 0;
        }

        // Workdir changes are allowed only if they don't touch paths the merge will change, including conflicts.
        // Make sure there are no workdir changes at those paths.
        var options = new GitDiffOptions
        {
            Flags = GitDiffOptionFlags.IncludeUntracked | GitDiffOptionFlags.DisablePathSpecMatch,
            Pathspec = mergedPaths,
            IgnoreSubmodules = GitSubmoduleIgnoreType.All
        };

        return GitDiff.IndexToWorkDir(repository, null, options).Count;
    }

    /// <summary>
    /// Makes sure that the staged and working directory changes don't get in the way of checking out
    /// <paramref name="newIndex"/>.
    /// </summary>
    /// <exception cref="GitCheckoutConflictException">Uncommitted changes would be overwritten.</exception>
    internal static void CheckResult(GitRepository repository, GitIndex newIndex)
    {
        var iteratorOptions = new GitIteratorOptions { Flags = GitIteratorFlags.DontIgnoreCase };

        var headIterator = GitIterator.ForTree(repository.GetHeadTree(), in iteratorOptions);
        var newIterator = GitIterator.ForIndex(repository, newIndex, in iteratorOptions);
        var mergedDiff = GitDiff.FromIterators(repository, headIterator, newIterator, null);

        var paths = new List<string>();

        foreach (var delta in mergedDiff)
        {
            paths.Add(delta.NewFile.Path);
        }

        for (int i = 0; i < newIndex.EntryCount; i++)
        {
            ref readonly var entry = ref newIndex[i];

            if (entry.IsConflict && (paths.Count == 0 || !string.Equals(paths[^1], entry.Path, StringComparison.Ordinal)))
            {
                paths.Add(entry.Path);
            }
        }

        // Make sure the index and workdir state don't block the merge.
        int conflicts = CheckIndex(repository, newIndex) + CheckWorkDir(repository, paths);

        if (conflicts > 0)
        {
            throw new GitCheckoutConflictException(
                $"{conflicts} uncommitted change{(conflicts != 1 ? "s" : "")} would be overwritten by merge");
        }
    }

    /// <summary>
    /// Lists the conflicted paths of <paramref name="index"/> in MERGE_MSG.
    /// </summary>
    internal static void AppendConflictsToMergeMessage(GitRepository repository, GitIndex index)
    {
        if (!index.HasConflicts())
        {
            return;
        }

        var message = new StringBuilder("\n#Conflicts:\n");
        string? last = null;

        for (int i = 0; i < index.EntryCount; i++)
        {
            ref readonly var entry = ref index[i];

            if (!entry.IsConflict)
            {
                continue;
            }

            if (last == null || !string.Equals(entry.Path, last, StringComparison.Ordinal))
            {
                message.Append("#\t").Append(entry.Path).Append('\n');
            }

            last = entry.Path;
        }

        WriteRepositoryFile(repository, MergeMessageFile, message.ToString(), true);
    }

    #endregion

    // Removes the merge state files: MERGE_HEAD, MERGE_MODE and MERGE_MSG.
    private static void StateCleanup(GitRepository repository)
    {
        foreach (string name in (ReadOnlySpan<string>)[MergeHeadFile, MergeModeFile, MergeMessageFile])
        {
            string path = Path.Join(repository.RepositoryPath, name);

            if (File.Exists(path))
            {
                FileSystemHelpers.p_unlink(path, true);
            }
        }
    }

    /// <summary>
    /// Merges the given heads into HEAD, writing the index and checking out the result.
    /// </summary>
    /// <returns><see langword="false"/> when <see cref="GitCheckoutOptions.Notify"/> canceled the checkout.</returns>
    internal static bool Merge(
        GitRepository repository,
        ReadOnlySpan<GitAnnotatedCommit> theirHeads,
        GitMergeOptions? mergeOptions,
        GitCheckoutOptions? givenCheckoutOptions)
    {
        if (theirHeads.Length == 0)
        {
            throw new ArgumentException("at least one head is required to merge", nameof(theirHeads));
        }

        bool done = false;

        try
        {
            if (repository.IsBare)
            {
                throw new GitBareRepositoryException("cannot merge. This operation is not allowed against bare repositories.");
            }

            var checkoutStrategy = givenCheckoutOptions?.Strategy ?? GitCheckoutStrategy.Safe;

            using var indexWriter = GitIndexWriter.InitializeForOperation(repository, ref checkoutStrategy);

            repository.Index.Read(false);

            // Write the merge setup files (ORIG_HEAD, MERGE_HEAD, MERGE_MODE and MERGE_MSG).
            var ourHead = repository.GetAnnotatedCommitFromHead();

            Setup(repository, ourHead, theirHeads);

            GitIndex index;
            GitAnnotatedCommit? @base = null;

            if (theirHeads.Length == 1)
            {
                index = MergeAnnotatedCommits(repository, ourHead, theirHeads[0], 0, mergeOptions, out @base);
            }
            else
            {
                index = MergeAnnotatedCommitsOctopus(repository, ourHead, theirHeads.ToArray(), mergeOptions);
            }

            CheckResult(repository, index);
            AppendConflictsToMergeMessage(repository, index);

            // Check out the merge results
            var checkoutOptions = NormalizeCheckoutOptions(givenCheckoutOptions, checkoutStrategy, @base, ourHead, theirHeads);

            if (!repository.CheckoutIndex(index, checkoutOptions))
            {
                // Canceled by the notify callback: return false, and the merge state is cleaned up.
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

    #region Analysis

    // The merge.ff setting: none, no fast-forward, or fast-forward only.
    private static GitMergePreference Preference(GitRepository repository)
    {
        using var config = repository.GetConfigSnapshot();

        if (config == null || !config.TryGetEntry("merge.ff", out var entry) || entry.Value == null)
        {
            return GitMergePreference.None;
        }

        if (GitConfig.TryParseBoolean(entry.Value, out bool value))
        {
            return value ? GitMergePreference.None : GitMergePreference.NoFastForward;
        }

        return string.Equals(entry.Value, "only", StringComparison.OrdinalIgnoreCase)
            ? GitMergePreference.FastForwardOnly
            : GitMergePreference.None;
    }

    /// <summary>
    /// Analyzes a merge of the given heads into a reference: up to date, fast-forward, or normal.
    /// </summary>
    internal static GitMergeAnalysis Analyze(
        GitRepository repository,
        GitReference ourReference,
        ReadOnlySpan<GitAnnotatedCommit> theirHeads,
        out GitMergePreference preference)
    {
        ArgumentNullException.ThrowIfNull(ourReference);

        if (theirHeads.Length == 0)
        {
            throw new ArgumentException("at least one head is required to analyze a merge", nameof(theirHeads));
        }

        if (theirHeads.Length != 1)
        {
            throw new GitMergeException("can only merge a single branch");
        }

        preference = Preference(repository);

        // An unborn head can only fast-forward.
        if (ourReference.IsUnbornHead)
        {
            return GitMergeAnalysis.FastForward | GitMergeAnalysis.Unborn;
        }

        // Our head, and the common ancestor of it and the heads being merged.
        var ourHead = repository.GetAnnotatedCommit(ourReference);
        var ancestorHead = AncestorHead(repository, ourHead, theirHeads);

        // Up to date: their head is already an ancestor of ours.
        if (ancestorHead != null && GitObjectID.Equals(ancestorHead.Id, theirHeads[0].Id))
        {
            return GitMergeAnalysis.UpToDate;
        }

        // Fast-forward: our head is the common ancestor.
        if (ancestorHead != null && GitObjectID.Equals(ancestorHead.Id, ourHead.Id))
        {
            return GitMergeAnalysis.FastForward | GitMergeAnalysis.Normal;
        }

        // Otherwise, just a normal merge is possible.
        return GitMergeAnalysis.Normal;
    }

    #endregion
}
