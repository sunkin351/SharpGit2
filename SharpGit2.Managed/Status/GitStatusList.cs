using System.Collections;

using JetBrains.Annotations;

using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Status;

/// <summary>
/// The status of one file.
/// </summary>
/// <param name="Status">The status flags.</param>
/// <param name="HeadToIndex">The change from HEAD (or the baseline) to the index, if any.</param>
/// <param name="IndexToWorkDir">The change from the index to the working directory, if any.</param>
[PublicAPI]
public readonly record struct GitStatusEntry(GitStatusFlags Status, GitDiffDelta? HeadToIndex, GitDiffDelta? IndexToWorkDir)
{
    /// <summary>
    /// The path of the file: the old path of <see cref="HeadToIndex"/>, else that of <see cref="IndexToWorkDir"/>
    /// (the path a status callback receives).
    /// </summary>
    public string Path => this.HeadToIndex?.OldFile.Path ?? this.IndexToWorkDir!.OldFile.Path;
}

/// <summary>
/// The status of the files of a repository, made by <see cref="GitRepository.GetStatus"/>. Without sort or rename
/// flags, the entries are in index order.
/// </summary>
[PublicAPI]
public sealed class GitStatusList : IReadOnlyList<GitStatusEntry>
{
    private readonly GitStatusEntry[] entries;

    private GitStatusList(GitDiff? headToIndex, GitDiff? indexToWorkDir, GitStatusEntry[] entries)
    {
        this.HeadToIndexDiff = headToIndex;
        this.IndexToWorkDirDiff = indexToWorkDir;
        this.entries = entries;
    }

    internal GitDiff? HeadToIndexDiff { get; }

    internal GitDiff? IndexToWorkDirDiff { get; }

    /// <summary>The number of entries.</summary>
    public int Count => this.entries.Length;

    /// <summary>Gets an entry by its position.</summary>
    /// <param name="index">The position of the entry, from 0 to <see cref="Count"/> - 1.</param>
    public GitStatusEntry this[int index] => this.entries[index];

    /// <summary>The stat calls and hashed files of both diffs.</summary>
    public GitDiffPerformanceData PerformanceData
    {
        get
        {
            var a = this.HeadToIndexDiff?.PerformanceData ?? default;
            var b = this.IndexToWorkDirDiff?.PerformanceData ?? default;

            return new GitDiffPerformanceData(a.StatCalls + b.StatCalls, a.OidCalculations + b.OidCalculations);
        }
    }

    /// <summary>Enumerates the entries, in order.</summary>
    /// <returns>An enumerator over the entries.</returns>
    public IEnumerator<GitStatusEntry> GetEnumerator() => ((IEnumerable<GitStatusEntry>)this.entries).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();

    /// <summary>
    /// Makes the list: the HEAD-to-index and index-to-working-directory diffs, paired into entries and sorted as the
    /// options ask.
    /// </summary>
    internal static GitStatusList Create(GitRepository repository, GitStatusOptions? options)
    {
        var (flags, show, index, head, diffOptions) = Prepare(repository, options);

        var findOptions = new GitDiffFindOptions { Flags = GitDiffFindFlags.FindForUntracked };

        if ((flags & GitStatusOptionFlags.RenamesFromRewrites) != 0)
        {
            findOptions.Flags |= GitDiffFindFlags.FindAndBreakRewrites
                | GitDiffFindFlags.FindRenamesFromRewrites
                | GitDiffFindFlags.BreakRewritesForRenamesOnly;
        }

        if (options != null && options.RenameThreshold != 0)
        {
            findOptions.RenameThreshold = options.RenameThreshold;
        }

        GitDiff? headToIndex = null;
        GitDiff? indexToWorkDir = null;

        if (show != GitStatusShow.WorkDirOnly)
        {
            headToIndex = GitDiff.TreeToIndex(repository, head, index, diffOptions);

            if ((flags & GitStatusOptionFlags.RenamesHeadToIndex) != 0)
            {
                headToIndex.FindSimilar(findOptions);
            }
        }

        if (show != GitStatusShow.IndexOnly)
        {
            indexToWorkDir = GitDiff.IndexToWorkDir(repository, index, diffOptions);

            if ((flags & GitStatusOptionFlags.RenamesIndexToWorkDir) != 0)
            {
                indexToWorkDir.FindSimilar(findOptions);
            }
        }

        // Pair the deltas of both diffs into entries
        var paired = new List<GitStatusEntry>();
        bool excludeSubmodules = (flags & GitStatusOptionFlags.ExcludeSubmodules) != 0;

        foreach (var (h2i, i2w) in GitDiff.PairedEnumerate(headToIndex, indexToWorkDir))
        {
            if (excludeSubmodules && !IsIncluded(h2i, i2w))
            {
                continue;
            }

            var status = GitStatusFlags.Current;

            if (h2i != null)
            {
                status |= IndexDeltaToStatus(h2i);
            }

            if (i2w != null)
            {
                status |= WorkDirDeltaToStatus(indexToWorkDir!, i2w);
            }

            paired.Add(new GitStatusEntry(status, h2i, i2w));
        }

        var entries = paired.ToArray();

        // The default order (by the index's case sensitivity) is only applied with renames; the sort flags pick it
        // (the case-sensitive flag is applied first, so the case-insensitive one wins when both are given).
        bool ignoreCase = index.IgnoreCase;

        if ((flags & GitStatusOptionFlags.SortCaseSensitively) != 0)
        {
            ignoreCase = false;
        }

        if ((flags & GitStatusOptionFlags.SortCaseInsensitively) != 0)
        {
            ignoreCase = true;
        }

        const GitStatusOptionFlags sortFlags = GitStatusOptionFlags.RenamesHeadToIndex
            | GitStatusOptionFlags.RenamesIndexToWorkDir
            | GitStatusOptionFlags.SortCaseSensitively
            | GitStatusOptionFlags.SortCaseInsensitively;

        if ((flags & sortFlags) != 0)
        {
            StableSort(entries, ignoreCase);
        }

        return new GitStatusList(headToIndex, indexToWorkDir, entries);
    }

    /// <summary>
    /// Whether <see cref="Create"/> would make any entry, stopping at the first one: like <c>Create(...).Count &gt; 0</c>
    /// without generating every delta, finding renames or sorting (none of which changes whether there is an entry).
    /// </summary>
    internal static bool HasEntries(GitRepository repository, GitStatusOptions? options)
    {
        var (flags, show, index, head, diffOptions) = Prepare(repository, options);

        // With ExcludeSubmodules, a pair is left out only when every side is a submodule, so
        // there is an entry exactly when some delta isn't a submodule.
        diffOptions.StopAfter = (flags & GitStatusOptionFlags.ExcludeSubmodules) != 0
            ? static delta => IsNonSubmodule(delta)
            : static _ => true;

        // UpdateIndex asks for the stat data of every unchanged file to be written: compare the whole working
        // directory first, so the index is updated like with Create.
        bool updateIndex = (flags & GitStatusOptionFlags.UpdateIndex) != 0;

        if (updateIndex && show != GitStatusShow.IndexOnly)
        {
            var fullOptions = diffOptions.Clone();
            fullOptions.StopAfter = null;

            if (AnyIncluded(GitDiff.IndexToWorkDir(repository, index, fullOptions), flags))
            {
                return true;
            }
        }

        // HEAD to index first: it reads no files, unlike the working directory comparison
        if (show != GitStatusShow.WorkDirOnly && AnyIncluded(GitDiff.TreeToIndex(repository, head, index, diffOptions), flags))
        {
            return true;
        }

        return !updateIndex
            && show != GitStatusShow.IndexOnly
            && AnyIncluded(GitDiff.IndexToWorkDir(repository, index, diffOptions), flags);

        static bool AnyIncluded(GitDiff diff, GitStatusOptionFlags flags)
        {
            if ((flags & GitStatusOptionFlags.ExcludeSubmodules) == 0)
            {
                return diff.Count > 0;
            }

            foreach (var delta in diff)
            {
                if (IsNonSubmodule(delta))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// Starts making the status list: validates the options, finds the HEAD tree, refreshes the index and makes the
    /// diff options.
    /// </summary>
    private static (GitStatusOptionFlags Flags, GitStatusShow Show, GitIndex Index, GitTree? Head, GitDiffOptions DiffOptions) Prepare(
        GitRepository repository,
        GitStatusOptions? options)
    {
        var show = options?.Show ?? GitStatusShow.IndexAndWorkDir;
        var flags = options?.Flags ?? GitStatusOptionFlags.Defaults;

        // Validate the options
        if (show is < GitStatusShow.IndexAndWorkDir or > GitStatusShow.WorkDirOnly)
        {
            throw new ArgumentOutOfRangeException(nameof(options), show, "unknown status 'show' option");
        }

        if ((flags & GitStatusOptionFlags.NoRefresh) != 0 && (flags & GitStatusOptionFlags.UpdateIndex) != 0)
        {
            throw new ArgumentException("updating index from status is not allowed when index refresh is disabled", nameof(options));
        }

        if (repository.IsBare)
        {
            throw new GitBareRepositoryException("cannot status. This operation is not allowed against bare repositories.");
        }

        var index = repository.Index;
        GitTree? head = options?.Baseline;

        // Without a HEAD, compare against an empty tree
        if (head == null)
        {
            try
            {
                if (GitCheckout.TryLookupHeadTree(repository, out var headTree))
                {
                    head = headTree;
                }
            }
            catch (GitReferenceNotFoundException)
            {
            }
        }

        // Refresh the index from disk unless prevented; a failure is ignored
        if ((flags & GitStatusOptionFlags.NoRefresh) == 0)
        {
            try
            {
                index.ReadSafely();
            }
            catch (Exception ex) when (ex is GitException or IOException or UnauthorizedAccessException)
            {
            }
        }

        var diffOptions = new GitDiffOptions
        {
            Flags = GitDiffOptionFlags.IncludeTypeChange | MapDiffFlags(flags),
            Pathspec = options?.Pathspec
        };

        return (flags, show, index, head, diffOptions);
    }

    private static GitDiffOptionFlags MapDiffFlags(GitStatusOptionFlags flags)
    {
        var result = GitDiffOptionFlags.Normal;

        if ((flags & GitStatusOptionFlags.IncludeUntracked) != 0)
        {
            result |= GitDiffOptionFlags.IncludeUntracked;
        }

        if ((flags & GitStatusOptionFlags.IncludeIgnored) != 0)
        {
            result |= GitDiffOptionFlags.IncludeIgnored;
        }

        if ((flags & GitStatusOptionFlags.IncludeUnmodified) != 0)
        {
            result |= GitDiffOptionFlags.IncludeUnmodified;
        }

        if ((flags & GitStatusOptionFlags.RecurseUntrackedDirectories) != 0)
        {
            result |= GitDiffOptionFlags.RecurseUntrackedDirectories;
        }

        if ((flags & GitStatusOptionFlags.DisablePathSpecMatch) != 0)
        {
            result |= GitDiffOptionFlags.DisablePathSpecMatch;
        }

        if ((flags & GitStatusOptionFlags.RecurseIgnoredDirectories) != 0)
        {
            result |= GitDiffOptionFlags.RecurseIgnoredDirectories;
        }

        if ((flags & GitStatusOptionFlags.ExcludeSubmodules) != 0)
        {
            result |= GitDiffOptionFlags.IgnoreSubmodules;
        }

        if ((flags & GitStatusOptionFlags.UpdateIndex) != 0)
        {
            result |= GitDiffOptionFlags.UpdateIndex;
        }

        if ((flags & GitStatusOptionFlags.IncludeUnreadable) != 0)
        {
            result |= GitDiffOptionFlags.IncludeUnreadable;
        }

        if ((flags & GitStatusOptionFlags.IncludeUnreadableAsUntracked) != 0)
        {
            result |= GitDiffOptionFlags.IncludeUnreadableAsUntracked;
        }

        return result;
    }

    // Whether the pair is included with ExcludeSubmodules: false only when every valid mode is a gitlink
    private static bool IsIncluded(GitDiffDelta? headToIndex, GitDiffDelta? indexToWorkDir)
    {
        return (headToIndex != null && IsNonSubmodule(headToIndex))
            || (indexToWorkDir != null && IsNonSubmodule(indexToWorkDir));
    }

    // One side of IsIncluded: whether a valid mode of the delta isn't a gitlink
    private static bool IsNonSubmodule(GitDiffDelta delta)
    {
        return (delta.Status != GitDeltaType.Added && delta.OldFile.Mode != GitFileMode.Commit)
            || (delta.Status != GitDeltaType.Deleted && delta.NewFile.Mode != GitFileMode.Commit);
    }

    // Maps the HEAD-to-index delta to status flags
    private static GitStatusFlags IndexDeltaToStatus(GitDiffDelta headToIndex)
    {
        switch (headToIndex.Status)
        {
            case GitDeltaType.Added:
            case GitDeltaType.Copied:
                return GitStatusFlags.IndexNew;
            case GitDeltaType.Deleted:
                return GitStatusFlags.IndexDeleted;
            case GitDeltaType.Modified:
                return GitStatusFlags.IndexModified;
            case GitDeltaType.Renamed:
                return headToIndex.OldFile.Id == headToIndex.NewFile.Id
                    ? GitStatusFlags.IndexRenamed
                    : GitStatusFlags.IndexRenamed | GitStatusFlags.IndexModified;
            case GitDeltaType.TypeChange:
                return GitStatusFlags.IndexTypeChange;
            case GitDeltaType.Conflicted:
                return GitStatusFlags.Conflicted;
            default:
                return GitStatusFlags.Current;
        }
    }

    // Maps the index-to-working-directory delta to status flags
    private static GitStatusFlags WorkDirDeltaToStatus(GitDiff diff, GitDiffDelta indexToWorkDir)
    {
        switch (indexToWorkDir.Status)
        {
            case GitDeltaType.Added:
            case GitDeltaType.Copied:
            case GitDeltaType.Untracked:
                return GitStatusFlags.WorkTreeNew;
            case GitDeltaType.Unreadable:
                return GitStatusFlags.WorkTreeUnreadable;
            case GitDeltaType.Deleted:
                return GitStatusFlags.WorkTreeDeleted;
            case GitDeltaType.Modified:
                return GitStatusFlags.WorkTreeModified;
            case GitDeltaType.Ignored:
                return GitStatusFlags.Ignored;
            case GitDeltaType.Renamed:
            {
                var status = GitStatusFlags.WorkTreeRenamed;

                if (indexToWorkDir.oldFile.Id != indexToWorkDir.newFile.Id)
                {
                    // If the ids don't match, they may need to be computed now to tell RENAMED from RENAMED+MODIFIED
                    if (indexToWorkDir.oldFile.Id.IsZero && diff.OldSource == GitIteratorType.WorkDir
                        && diff.TryOidForFile(in indexToWorkDir.oldFile, out var oldId))
                    {
                        indexToWorkDir.oldFile.Id = oldId;
                        indexToWorkDir.oldFile.Flags |= GitDiffFlags.ValidID;
                    }

                    if (indexToWorkDir.newFile.Id.IsZero && diff.NewSource == GitIteratorType.WorkDir
                        && diff.TryOidForFile(in indexToWorkDir.newFile, out var newId))
                    {
                        indexToWorkDir.newFile.Id = newId;
                        indexToWorkDir.newFile.Flags |= GitDiffFlags.ValidID;
                    }

                    if (indexToWorkDir.oldFile.Id != indexToWorkDir.newFile.Id)
                    {
                        status |= GitStatusFlags.WorkTreeModified;
                    }
                }

                return status;
            }
            case GitDeltaType.TypeChange:
                return GitStatusFlags.WorkTreeTypeChange;
            case GitDeltaType.Conflicted:
                return GitStatusFlags.Conflicted;
            default:
                return GitStatusFlags.Current;
        }
    }

    // A stable sort, so entries that compare equal keep their order
    private static void StableSort(GitStatusEntry[] entries, bool ignoreCase)
    {
        var order = new int[entries.Length];

        for (int i = 0; i < order.Length; i++)
        {
            order[i] = i;
        }

        var keys = (GitStatusEntry[])entries.Clone();

        Array.Sort(order, (x, y) =>
        {
            int cmp = CompareEntries(in keys[x], in keys[y], ignoreCase);
            return cmp != 0 ? cmp : x.CompareTo(y);
        });

        for (int i = 0; i < order.Length; i++)
        {
            entries[i] = keys[order[i]];
        }
    }

    // Compares by the new path of the index-to-working-directory delta, else of the HEAD-to-index one
    private static int CompareEntries(in GitStatusEntry a, in GitStatusEntry b, bool ignoreCase)
    {
        var deltaA = a.IndexToWorkDir ?? a.HeadToIndex;
        var deltaB = b.IndexToWorkDir ?? b.HeadToIndex;

        if (deltaA == null)
        {
            return deltaB == null ? 0 : -1;
        }

        if (deltaB == null)
        {
            return 1;
        }

        return GitIndexPath.Compare(deltaA.NewFile.Path, deltaB.NewFile.Path, ignoreCase);
    }
}
