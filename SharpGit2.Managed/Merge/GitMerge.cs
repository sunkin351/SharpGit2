using System.Runtime.InteropServices;

using SharpGit2.Managed.Config;
using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Merge;

/// <summary>
/// The merge engine: conflict resolution, building the merged index, and merging iterators.
/// </summary>
internal static partial class GitMerge
{
    private const int TreeIndexAncestor = 0;
    private const int TreeIndexOurs = 1;
    private const int TreeIndexTheirs = 2;

    #region Conflict resolution

    // Resolves a conflict that needs no content merge: one side kept the entry, or both made the same change.
    private static bool ResolveTrivial(GitMergeDiffList diffList, GitMergeDiff conflict)
    {
        if (conflict.Type is GitMergeDiffType.DirectoryFile or GitMergeDiffType.RenamedAdded)
        {
            return false;
        }

        if (conflict.OurStatus == GitDeltaType.Renamed || conflict.TheirStatus == GitDeltaType.Renamed)
        {
            return false;
        }

        bool oursEmpty = !GitMergeDiff.Exists(in conflict.OurEntry);
        bool theirsEmpty = !GitMergeDiff.Exists(in conflict.TheirEntry);

        bool oursChanged = conflict.OurStatus != GitDeltaType.Unmodified;
        bool theirsChanged = conflict.TheirStatus != GitDeltaType.Unmodified;
        bool oursTheirsDiffer = oursChanged && theirsChanged
            && GitMergeDiffList.IndexEntryCompare(in conflict.OurEntry, in conflict.TheirEntry) != 0;

        // With only one ancestor, some of these cases are not distinct. The cases that involve directory/file conflicts
        // need no explicit check, since those conflicts fail the empty test.
        //
        // ancestor anc1/anc2, ours anc1, theirs anc2 => no merge
        // ancestor (empty)^, ours head, theirs (empty) => no merge
        // ancestor (empty)^, ours (empty), theirs remote => no merge
        //
        // ancestor (empty)+, ours head, theirs *empty* => head
        // ancestor (empty)+, ours *empty*, theirs remote => remote
        //
        // Many cases degrade to all-different, so they need no explicit test:
        // ancestor (empty)^, ours head, theirs remote => no merge
        // ancestor ancestor+, ours (empty), theirs remote => no merge
        // ancestor ancestor+, ours head, theirs (empty) => no merge
        // ancestor ancestor+, ours head, theirs remote => no merge

        GitIndexEntry? result = null;

        // Ours changed to a non-empty entry and theirs made the same change or none: take ours.
        if (oursChanged && !oursEmpty && !oursTheirsDiffer)
        {
            result = conflict.OurEntry;
        }
        // Both sides deleted it: not resolved here.
        else if (oursChanged && oursEmpty && theirsEmpty)
        {
        }
        // Ours deleted it and theirs left it unchanged: not resolved here.
        else if (oursEmpty && !theirsChanged)
        {
        }
        // Theirs deleted it and ours left it unchanged: not resolved here.
        else if (!oursChanged && theirsEmpty)
        {
        }
        // Only ours changed: take ours.
        else if (oursChanged && !theirsChanged)
        {
            result = conflict.OurEntry;
        }
        // Only theirs changed: take theirs.
        else if (!oursChanged && theirsChanged)
        {
            result = conflict.TheirEntry;
        }

        if (result is { } entry && GitMergeDiff.Exists(in entry))
        {
            diffList.Staged.Add(entry);

            // Trivial resolution leaves the REUC unchanged.
            return true;
        }

        return false;
    }

    // Resolves a conflict where one side removed the path.
    private static bool ResolveOneRemoved(GitMergeDiffList diffList, GitMergeDiff conflict)
    {
        if (conflict.Type is GitMergeDiffType.DirectoryFile or GitMergeDiffType.RenamedAdded)
        {
            return false;
        }

        bool oursEmpty = !GitMergeDiff.Exists(in conflict.OurEntry);
        bool theirsEmpty = !GitMergeDiff.Exists(in conflict.TheirEntry);

        bool oursChanged = conflict.OurStatus != GitDeltaType.Unmodified;
        bool theirsChanged = conflict.TheirStatus != GitDeltaType.Unmodified;

        bool resolved =
            // Removed in both
            (oursChanged && oursEmpty && theirsEmpty)
            // Removed in ours
            || (oursEmpty && !theirsChanged)
            // Removed in theirs
            || (!oursChanged && theirsEmpty);

        if (resolved)
        {
            diffList.Resolved.Add(conflict);
        }

        return resolved;
    }

    // Resolves a conflict where one side renamed the path.
    private static bool ResolveOneRenamed(GitMergeDiffList diffList, GitMergeDiff conflict)
    {
        if (!GitMergeDiff.Exists(in conflict.OurEntry) || !GitMergeDiff.Exists(in conflict.TheirEntry))
        {
            return false;
        }

        bool oursRenamed = conflict.OurStatus == GitDeltaType.Renamed;
        bool theirsRenamed = conflict.TheirStatus == GitDeltaType.Renamed;

        if (!oursRenamed && !theirsRenamed)
        {
            return false;
        }

        // A two-to-one rename conflict (two files renamed to one name) is not resolved here.
        if (conflict.Type is GitMergeDiffType.BothRenamed2To1 or GitMergeDiffType.BothRenamed1To2 or GitMergeDiffType.RenamedAdded)
        {
            return false;
        }

        bool oursChanged = !GitObjectID.Equals(in conflict.AncestorEntry.Id, in conflict.OurEntry.Id)
            || conflict.AncestorEntry.Mode != conflict.OurEntry.Mode;

        bool theirsChanged = !GitObjectID.Equals(in conflict.AncestorEntry.Id, in conflict.TheirEntry.Id)
            || conflict.AncestorEntry.Mode != conflict.TheirEntry.Mode;

        // Both sides modified the file to different content: a content merge is needed.
        if (oursChanged && theirsChanged && !GitObjectID.Equals(in conflict.OurEntry.Id, in conflict.TheirEntry.Id))
        {
            return false;
        }

        var merged = oursChanged ? conflict.OurEntry : conflict.TheirEntry;

        merged.Path = oursRenamed ? conflict.OurEntry.Path : conflict.TheirEntry.Path;

        diffList.Staged.Add(merged);
        diffList.Resolved.Add(conflict);

        return true;
    }

    // Whether the contents of a conflict can go through a content merge.
    private static bool CanResolveContents(GitMergeDiff conflict)
    {
        if (!GitMergeDiff.Exists(in conflict.OurEntry) || !GitMergeDiff.Exists(in conflict.TheirEntry))
        {
            return false;
        }

        // Reject D/F conflicts
        if (conflict.Type == GitMergeDiffType.DirectoryFile)
        {
            return false;
        }

        // Reject submodules
        if (GitIndexEntry.IsGitLinkMode(conflict.AncestorEntry.Mode)
            || GitIndexEntry.IsGitLinkMode(conflict.OurEntry.Mode)
            || GitIndexEntry.IsGitLinkMode(conflict.TheirEntry.Mode))
        {
            return false;
        }

        // Reject link/file conflicts
        bool ancestorIsLink = GitIndexEntry.IsLinkMode(conflict.AncestorEntry.Mode);

        if ((ancestorIsLink ^ GitIndexEntry.IsLinkMode(conflict.OurEntry.Mode))
            || (ancestorIsLink ^ GitIndexEntry.IsLinkMode(conflict.TheirEntry.Mode)))
        {
            return false;
        }

        // Reject name conflicts
        if (conflict.Type is GitMergeDiffType.BothRenamed2To1 or GitMergeDiffType.RenamedAdded)
        {
            return false;
        }

        // Checks the Renamed flag of each side's status.
        if (((int)conflict.OurStatus & (int)GitDeltaType.Renamed) == (int)GitDeltaType.Renamed
            && ((int)conflict.TheirStatus & (int)GitDeltaType.Renamed) == (int)GitDeltaType.Renamed
            && !string.Equals(conflict.AncestorEntry.Path, conflict.TheirEntry.Path, StringComparison.Ordinal))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Invokes a merge driver on a conflict: the merged entry, or <see langword="null"/> when the driver left a conflict
    /// or deferred.
    /// </summary>
    private static GitIndexEntry? InvokeDriver(
        string name,
        GitMergeDriver driver,
        GitMergeDriverSource source,
        out GitMergeDriverStatus status)
    {
        var result = driver.Apply(name, source);

        status = result.Status;

        if (result.Status != GitMergeDriverStatus.Merged)
        {
            return null;
        }

        var id = source.Repository.ObjectDatabase.Write(result.Content.Span, GitObjectType.Blob);

        return new GitIndexEntry
        {
            Id = id,
            Mode = (uint)result.Mode,
            FileSize = (uint)result.Content.Length,
            Path = result.Path!
        };
    }

    // Resolves a conflict by merging the contents of both sides with a merge driver.
    private static bool ResolveContents(
        GitMergeDiffList diffList,
        GitMergeDiff conflict,
        GitMergeOptions mergeOptions,
        GitMergeFileOptions fileOptions)
    {
        if (!CanResolveContents(conflict))
        {
            return false;
        }

        var source = new GitMergeDriverSource(
            diffList.Repository,
            mergeOptions.DefaultDriver,
            fileOptions,
            GitMergeDiff.OrNull(in conflict.AncestorEntry),
            GitMergeDiff.OrNull(in conflict.OurEntry),
            GitMergeDiff.OrNull(in conflict.TheirEntry));

        string name;
        GitMergeDriver? driver;
        bool fallback = false;

        if (fileOptions.Favor != GitMergeFileFavor.Normal)
        {
            // If a resolution was requested with the favor flag, it overrides gitattributes and uses the built-in driver.
            name = GitMergeDriverRegistry.Text;
            driver = new GitBuiltinMergeDriver(fileOptions.Favor);
        }
        else
        {
            // Find the merge driver for this file
            driver = GitMergeDriverRegistry.ForSource(source, out name);

            if (driver == null)
            {
                fallback = true;
            }
        }

        GitIndexEntry? mergeResult = null;
        var status = GitMergeDriverStatus.Merged;

        if (driver != null)
        {
            mergeResult = InvokeDriver(name, driver, source, out status);

            if (status == GitMergeDriverStatus.Passthrough)
            {
                fallback = true;
            }
        }

        if (fallback)
        {
            mergeResult = InvokeDriver(GitMergeDriverRegistry.Text, GitMergeDriverRegistry.TextDriver, source, out status);
        }

        // A conflict leaves the file unresolved (a null merge result).
        if (mergeResult is not { } merged)
        {
            return false;
        }

        diffList.Staged.Add(merged);
        diffList.Resolved.Add(conflict);

        return true;
    }

    // Resolves a conflict with whichever resolution step applies to it.
    private static bool Resolve(
        GitMergeDiffList diffList,
        GitMergeDiff conflict,
        GitMergeOptions mergeOptions,
        GitMergeFileOptions fileOptions)
    {
        return ResolveTrivial(diffList, conflict)
            || ResolveOneRemoved(diffList, conflict)
            || ResolveOneRenamed(diffList, conflict)
            || ResolveContents(diffList, conflict, mergeOptions, fileOptions);
    }

    #endregion

    /// <summary>
    /// Returns a copy of <paramref name="given"/> (or the defaults) with the defaults filled in from the configuration.
    /// </summary>
    internal static GitMergeOptions NormalizeOptions(GitRepository repository, GitMergeOptions? given)
    {
        var config = repository.Config;
        var options = given?.Clone() ?? new GitMergeOptions();

        if ((options.Flags & GitMergeFlags.FindRenames) != 0 && options.RenameThreshold == 0)
        {
            options.RenameThreshold = GitMergeOptions.DefaultRenameThreshold;
        }

        if (given?.DefaultDriver == null && config.TryGetEntry("merge.default", out var entry))
        {
            options.DefaultDriver = entry.Value;
        }

        if (options.TargetLimit == 0)
        {
            int limit = GetIntForce(config, "merge.renamelimit");

            if (limit == 0)
            {
                limit = GetIntForce(config, "diff.renamelimit");
            }

            options.TargetLimit = limit <= 0 ? GitMergeOptions.DefaultTargetLimit : (uint)limit;
        }

        // Assign the internal metric with the whitespace flag
        options.Metric ??= new GitMergeHashSignatureMetric();

        return options;

        // Reads an int config value, or 0 when it is missing or not an int.
        static int GetIntForce(GitConfig config, string key)
        {
            return config.TryGetEntry(key, out var e) && GitConfig.TryParseInt32(e.Value, out int value) ? value : 0;
        }
    }

    #region Building the index

    // Inserts an entry into the REUC (resolve undo) data.
    private static void InsertReuc(GitIndex index, int position, in GitIndexEntry entry)
    {
        if (!GitMergeDiff.Exists(in entry))
        {
            return;
        }

        Span<uint> mode = stackalloc uint[3];
        var id = new GitObjectID[3];

        if (index.GetReucEntry(entry.Path) is { } reuc)
        {
            for (int i = 0; i < 3; i++)
            {
                mode[i] = reuc.GetMode(i);
                id[i] = reuc.GetId(i);
            }
        }

        mode[position] = entry.Mode;
        id[position] = entry.Id;

        index.AddReuc(entry.Path, mode[0], in id[0], mode[1], in id[1], mode[2], in id[2]);
    }

    // Records the resolved conflicts in the REUC data.
    private static void UpdateReuc(GitIndex index, GitMergeDiffList diffList)
    {
        // Adds each resolved entry to the REUC on its own, since the paths can differ because of renames.
        foreach (var conflict in diffList.Resolved)
        {
            InsertReuc(index, TreeIndexAncestor, in conflict.AncestorEntry);
            InsertReuc(index, TreeIndexOurs, in conflict.OurEntry);
            InsertReuc(index, TreeIndexTheirs, in conflict.TheirEntry);
        }
    }

    // Builds the index from the diff list.
    private static GitIndex IndexFromDiffList(GitMergeDiffList diffList, GitObjectIDType objectIdType, bool skipReuc)
    {
        var index = new GitIndex(objectIdType);

        index.Fill(diffList.Staged);

        foreach (var conflict in diffList.Conflicts)
        {
            index.AddConflict(
                GitMergeDiff.OrNull(in conflict.AncestorEntry),
                GitMergeDiff.OrNull(in conflict.OurEntry),
                GitMergeDiff.OrNull(in conflict.TheirEntry));
        }

        // Adds each conflicted rename entry to the rename part of the index.
        foreach (var conflict in diffList.Conflicts)
        {
            if (!GitMergeDiff.Exists(in conflict.AncestorEntry))
            {
                continue;
            }

            string ancestorPath = conflict.AncestorEntry.Path;
            string? ourPath = GitMergeDiff.Exists(in conflict.OurEntry) ? conflict.OurEntry.Path : null;
            string? theirPath = GitMergeDiff.Exists(in conflict.TheirEntry) ? conflict.TheirEntry.Path : null;

            if ((ourPath != null && !string.Equals(ancestorPath, ourPath, StringComparison.Ordinal))
                || (theirPath != null && !string.Equals(ancestorPath, theirPath, StringComparison.Ordinal)))
            {
                index.AddName(ancestorPath, ourPath, theirPath);
            }
        }

        if (!skipReuc)
        {
            UpdateReuc(index, diffList);
        }

        return index;
    }

    #endregion

    // Returns the given iterator, or an empty one when none was given.
    private static GitIterator GivenOrEmpty(GitIterator? given)
    {
        return given ?? GitIterator.ForNothing(new GitIteratorOptions { Flags = GitIteratorFlags.DontIgnoreCase });
    }

    /// <summary>
    /// Merges the entries of <paramref name="ourIterator"/> and <paramref name="theirIterator"/>, from
    /// <paramref name="ancestorIterator"/>, into a new index (with conflicts).
    /// </summary>
    /// <exception cref="GitMergeConflictException">There are conflicts, with
    /// <see cref="GitMergeFlags.FailOnConflict"/>.</exception>
    internal static GitIndex MergeIterators(
        GitRepository repository,
        GitIterator? ancestorIterator,
        GitIterator? ourIterator,
        GitIterator? theirIterator,
        GitMergeOptions? givenOptions)
    {
        var options = NormalizeOptions(repository, givenOptions);

        var fileOptions = new GitMergeFileOptions
        {
            Favor = options.FileFavor,
            Flags = options.FileFlags
        };

        // Use git's labels for the temporary merge branches when building a virtual base.
        if ((options.Flags & GitMergeFlags.VirtualBase) != 0)
        {
            fileOptions.AncestorLabel = "merged common ancestors";
            fileOptions.OurLabel = "Temporary merge branch 1";
            fileOptions.TheirLabel = "Temporary merge branch 2";
            fileOptions.Flags |= GitMergeFileFlags.AcceptConflicts;
            fileOptions.MarkerSize = GitMergeFileOptions.DefaultMarkerSize + 2;
        }

        var diffList = new GitMergeDiffList(repository);

        diffList.FindDifferences(GivenOrEmpty(ancestorIterator), GivenOrEmpty(ourIterator), GivenOrEmpty(theirIterator));
        diffList.FindRenames(options);

        var changes = diffList.Conflicts;
        diffList.Conflicts = [];

        foreach (var conflict in changes)
        {
            if (!Resolve(diffList, conflict, options, fileOptions))
            {
                if ((options.Flags & GitMergeFlags.FailOnConflict) != 0)
                {
                    throw new GitMergeConflictException("merge conflicts exist");
                }

                diffList.Conflicts.Add(conflict);
            }
        }

        return IndexFromDiffList(diffList, repository.ObjectIdType, (options.Flags & GitMergeFlags.SkipReuc) != 0);
    }

    /// <summary>
    /// Merges three trees (ancestor, ours and theirs) into a new index.
    /// </summary>
    internal static GitIndex MergeTrees(
        GitRepository repository,
        GitTree? ancestorTree,
        GitTree? ourTree,
        GitTree? theirTree,
        GitMergeOptions? options)
    {
        // If one side is the same as the ancestor, take the other side.
        if (ancestorTree != null && options != null && (options.Flags & GitMergeFlags.SkipReuc) != 0)
        {
            GitTree? result = null;

            if (ourTree != null && GitObjectID.Equals(ancestorTree.Oid, ourTree.Oid))
            {
                result = theirTree;
            }
            else if (theirTree != null && GitObjectID.Equals(ancestorTree.Oid, theirTree.Oid))
            {
                result = ourTree;
            }

            if (result != null)
            {
                var index = new GitIndex(repository.ObjectIdType);
                index.ReadTree(result);

                return index;
            }
        }

        var iteratorOptions = new GitIteratorOptions { Flags = GitIteratorFlags.DontIgnoreCase };

        var ancestorIterator = GitIterator.ForTree(ancestorTree, in iteratorOptions);
        var ourIterator = GitIterator.ForTree(ourTree, in iteratorOptions);
        var theirIterator = GitIterator.ForTree(theirTree, in iteratorOptions);

        return MergeIterators(repository, ancestorIterator, ourIterator, theirIterator, options);
    }

    #region Merging commits

    // Adds the commit's id, or for a virtual commit, the ids of its parents.
    private static void InsertHeadIds(List<GitObjectID> ids, GitAnnotatedCommit annotatedCommit)
    {
        if (annotatedCommit.Type == GitAnnotatedCommitType.Real)
        {
            ids.Add(annotatedCommit.Commit!.Oid);
        }
        else
        {
            ids.AddRange(annotatedCommit.Parents);
        }
    }

    // Creates a virtual merge base by merging two bases, used when there are several.
    private static GitAnnotatedCommit CreateVirtualBase(
        GitRepository repository,
        GitAnnotatedCommit one,
        GitAnnotatedCommit two,
        GitMergeOptions? options,
        int recursionLevel)
    {
        // Conflicts while building the base are not conflicts of the result: the conflicted base is the common ancestor.
        var virtualOptions = options?.Clone() ?? new GitMergeOptions();

        virtualOptions.Flags &= ~GitMergeFlags.FailOnConflict;
        virtualOptions.Flags |= GitMergeFlags.VirtualBase;

        var index = MergeAnnotatedCommits(repository, one, two, recursionLevel + 1, virtualOptions, out _);

        var parents = new List<GitObjectID>();

        InsertHeadIds(parents, one);
        InsertHeadIds(parents, two);

        return GitAnnotatedCommit.CreateVirtual(index, parents.ToArray());
    }

    /// <summary>
    /// Computes the merge base of <paramref name="one"/> and <paramref name="two"/>; with several merge bases, a virtual
    /// commit made by merging them (recursively), unless <see cref="GitMergeFlags.NoRecursive"/>.
    /// </summary>
    /// <returns>The base; <see langword="null"/> when there is none.</returns>
    private static GitAnnotatedCommit? ComputeBase(
        GitRepository repository,
        GitAnnotatedCommit one,
        GitAnnotatedCommit two,
        GitMergeOptions? givenOptions,
        int recursionLevel)
    {
        var options = givenOptions ?? new GitMergeOptions();
        var headIds = new List<GitObjectID>();

        // With more than two commits, the search finds the merge base of the first commit against a virtual merge of the
        // rest. "one" may stand for several ancestors (a virtual commit), so it is inserted after "two", which is always
        // one real commit.
        InsertHeadIds(headIds, two);
        InsertHeadIds(headIds, one);

        var bases = repository.FindMergeBases(CollectionsMarshal.AsSpan(headIds));

        if (bases.Length == 0)
        {
            return null;
        }

        return BaseFromMergeBases(repository, bases, options, recursionLevel);
    }

    /// <summary>
    /// Computes the base for <paramref name="bases"/>: a virtual commit when there are several (unless
    /// <see cref="GitMergeFlags.NoRecursive"/>). <paramref name="bases"/> is reversed in place.
    /// </summary>
    private static GitAnnotatedCommit BaseFromMergeBases(
        GitRepository repository,
        GitObjectID[] bases,
        GitMergeOptions options,
        int recursionLevel)
    {
        int baseCount = (options.Flags & GitMergeFlags.NoRecursive) != 0 ? 0 : bases.Length;

        if (baseCount != 0)
        {
            Array.Reverse(bases);
        }

        var @base = GitAnnotatedCommit.InitFromId(repository, in bases[0], null);

        for (int i = 1; i < baseCount; i++)
        {
            recursionLevel++;

            if (options.RecursionLimit != 0 && recursionLevel > options.RecursionLimit)
            {
                break;
            }

            var other = GitAnnotatedCommit.InitFromId(repository, in bases[i], null);

            @base = CreateVirtualBase(repository, @base, other, options, recursionLevel);
        }

        return @base;
    }

    // Returns the tree of an annotated commit, caching it on the commit.
    private static GitTree AnnotatedCommitTree(GitAnnotatedCommit commit)
    {
        return commit.Tree ??= commit.Commit!.GetTree();
    }

    // Returns an iterator over the tree of an annotated commit, or an empty one when there is no commit.
    private static GitIterator IteratorForAnnotatedCommit(GitAnnotatedCommit? commit)
    {
        var options = new GitIteratorOptions { Flags = GitIteratorFlags.DontIgnoreCase };

        if (commit == null)
        {
            return GitIterator.ForNothing(in options);
        }

        if (commit.Type == GitAnnotatedCommitType.Virtual)
        {
            // The index of a virtual base is held in memory, so its owning repository is used.
            return GitIterator.ForIndex(commit.Index!.Owner, commit.Index, in options);
        }

        return GitIterator.ForTree(AnnotatedCommitTree(commit), in options);
    }

    /// <summary>
    /// Merges <paramref name="theirs"/> into <paramref name="ours"/>, from their (possibly virtual) merge base.
    /// </summary>
    /// <param name="base">The merge base that was used, or <see langword="null"/> for none.</param>
    /// <exception cref="GitMergeConflictException">There are conflicts, with
    /// <see cref="GitMergeFlags.FailOnConflict"/>.</exception>
    /// <param name="repository">The repository.</param>
    /// <param name="ours">Our side.</param>
    /// <param name="theirs">Their side.</param>
    /// <param name="recursionLevel">How deep in the recursive merge of merge bases this merge is; 0 for the outer merge.</param>
    /// <param name="options">The merge options, or <see langword="null"/> for the defaults.</param>
    internal static GitIndex MergeAnnotatedCommits(
        GitRepository repository,
        GitAnnotatedCommit ours,
        GitAnnotatedCommit theirs,
        int recursionLevel,
        GitMergeOptions? options,
        out GitAnnotatedCommit? @base)
    {
        @base = ComputeBase(repository, ours, theirs, options, recursionLevel);

        var baseIterator = IteratorForAnnotatedCommit(@base);
        var ourIterator = IteratorForAnnotatedCommit(ours);
        var theirIterator = IteratorForAnnotatedCommit(theirs);

        return MergeIterators(repository, baseIterator, ourIterator, theirIterator, options);
    }

    // Collects the heads to merge into the list.
    private static void SetupHeads(
        List<GitObjectID> headIds,
        GitAnnotatedCommit ours,
        IReadOnlyList<GitAnnotatedCommit> theirHeads,
        int theirHeadIndex)
    {
        headIds.Clear();

        InsertHeadIds(headIds, theirHeads[theirHeadIndex]);
        InsertHeadIds(headIds, ours);

        for (int i = 0; i < theirHeadIndex; i++)
        {
            InsertHeadIds(headIds, theirHeads[i]);
        }
    }

    /// <summary>
    /// Merges each of <paramref name="theirs"/> in turn into the result of merging the ones before it, from the merge base
    /// of it and (a hypothetical merge of) <paramref name="ours"/> and the ones before it. A head that is already merged is
    /// skipped, and heads are fast-forwarded to until the first real merge. Only the last merge may leave conflicts.
    /// A head with several merge bases is merged from a virtual base of them. Fast-forwarding applies to any head until the
    /// first real merge, not only to the first head.
    /// </summary>
    /// <exception cref="GitMergeException">A head has no merge base with the others.</exception>
    /// <exception cref="GitMergeConflictException">A merge before the last one has conflicts (or any merge does, with
    /// <see cref="GitMergeFlags.FailOnConflict"/>).</exception>
    internal static GitIndex MergeAnnotatedCommitsOctopus(
        GitRepository repository,
        GitAnnotatedCommit ours,
        IReadOnlyList<GitAnnotatedCommit> theirs,
        GitMergeOptions? options)
    {
        var currentTree = ours.Commit!.GetTree();

        // The commit a fast-forward moves to, while no real merge has happened yet.
        var fastForwardId = ours.Commit.Oid;
        bool merged = false;

        GitIndex? result = null;
        var headIds = new List<GitObjectID>();

        for (int i = 0; i < theirs.Count; i++)
        {
            SetupHeads(headIds, ours, theirs, i);

            var bases = repository.FindMergeBases(CollectionsMarshal.AsSpan(headIds));

            // Heads with no merge base at all can't be merged.
            if (bases.Length == 0)
            {
                throw new GitMergeException("no merge bases in octopus merge");
            }

            var theirCommitId = theirs[i].Commit!.Oid;
            bool upToDate = Array.IndexOf(bases, theirCommitId) >= 0;
            var @base = bases[0];

            if (upToDate)
            {
                continue;
            }

            // Fast-forwards while no real merge has happened, so a chain of heads (with already merged ones between) fast-forwards
            // from one to the next. Merging such a head instead would give the same files, but would also record the files it
            // deleted or renamed in the resolve-undo data.
            if (!merged && bases.Length == 1 && GitObjectID.Equals(in @base, in fastForwardId))
            {
                fastForwardId = theirCommitId;
                currentTree = AnnotatedCommitTree(theirs[i]);
                continue;
            }

            merged = true;

            var theirTree = theirs[i].Commit!.GetTree();

            if (bases.Length == 1)
            {
                var baseTree = repository.Objects.LookupCommit(in @base).GetTree();

                result = MergeTrees(repository, baseTree, currentTree, theirTree, options);
            }
            else
            {
                // With several merge bases (criss-cross histories), the merge is done from a virtual base of all of them.
                // Taking only the first one would depend on the order of the heads, and the wrong base can bring back a file that
                // one side deleted or cause a spurious conflict.
                var virtualBase = BaseFromMergeBases(repository, bases, options ?? new GitMergeOptions(), 0);
                var iteratorOptions = new GitIteratorOptions { Flags = GitIteratorFlags.DontIgnoreCase };

                result = MergeIterators(
                    repository,
                    IteratorForAnnotatedCommit(virtualBase),
                    GitIterator.ForTree(currentTree, in iteratorOptions),
                    GitIterator.ForTree(theirTree, in iteratorOptions),
                    options);
            }

            // Unless this is the last head, write the result to an intermediate tree so the next iteration can use it.
            if (i == theirs.Count - 1)
            {
                break;
            }

            if (result.HasConflicts())
            {
                throw new GitMergeConflictException("conflicts exist during octopus merge");
            }

            var resultId = GitTree.WriteIndex(result, repository);

            currentTree = repository.Objects.LookupTree(in resultId);
        }

        // Every head was a no-op.
        if (result == null)
        {
            result = new GitIndex(repository.ObjectIdType);
            result.ReadTree(currentTree);
        }

        return result;
    }

    /// <summary>
    /// Merges two commits into a new index, using their merge base.
    /// </summary>
    internal static GitIndex MergeCommits(GitRepository repository, GitCommit ourCommit, GitCommit theirCommit, GitMergeOptions? options)
    {
        var ours = GitAnnotatedCommit.FromCommit(ourCommit);
        var theirs = GitAnnotatedCommit.FromCommit(theirCommit);

        return MergeAnnotatedCommits(repository, ours, theirs, 0, options, out _);
    }

    #endregion
}

/// <summary>
/// The default rename metric of merges: hash signatures that ignore whitespace changes. Files too small to get a
/// signature are left out.
/// </summary>
internal sealed class GitMergeHashSignatureMetric : GitDiffSimilarityMetric
{
    private const GitHashSignatureOptions Options = GitHashSignatureOptions.SmartWhitespace;

    public override object? FileSignature(in GitDiffFile file, string fullPath)
        => GitHashSignature.TryCreateFromFile(fullPath, Options, out var signature) ? signature : null;

    public override object? BufferSignature(in GitDiffFile file, ReadOnlySpan<byte> buffer)
        => GitHashSignature.TryCreate(buffer, Options, out var signature) ? signature : null;

    public override int Similarity(object signatureA, object signatureB)
        => GitHashSignature.Compare((GitHashSignature)signatureA, (GitHashSignature)signatureB);
}
