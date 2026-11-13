using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Merge;

/// <summary>
/// Classifies the changes a merge applies to each file, between the two branches.
/// </summary>
[Flags]
internal enum GitMergeDiffType
{
    /// <summary>No conflict: the change occurs in only one branch.</summary>
    None = 0,

    /// <summary>The file was modified in both branches.</summary>
    BothModified = 1 << 0,

    /// <summary>The file was added in both branches.</summary>
    BothAdded = 1 << 1,

    /// <summary>The file was deleted in both branches.</summary>
    BothDeleted = 1 << 2,

    /// <summary>The file was modified in one branch and deleted in the other.</summary>
    ModifiedDeleted = 1 << 3,

    /// <summary>The file was renamed in one branch and modified in the other.</summary>
    RenamedModified = 1 << 4,

    /// <summary>The file was renamed in one branch and deleted in the other.</summary>
    RenamedDeleted = 1 << 5,

    /// <summary>
    /// The file was renamed in one branch, and a different file was added with its old name in the other. For example,
    /// A->B and a new file B. Core git calls this a "rename/delete".
    /// </summary>
    RenamedAdded = 1 << 6,

    /// <summary>
    /// The file was renamed to the same name in both branches. For example, A->B in both. Automergeable.
    /// </summary>
    BothRenamed = 1 << 7,

    /// <summary>The file was renamed to different names in the ours and theirs branches. For example, A->B and A->C.</summary>
    BothRenamed1To2 = 1 << 8,

    /// <summary>
    /// Two files were renamed to the same name, one in each branch. For example, A->C in one and B->C in the other.
    /// </summary>
    BothRenamed2To1 = 1 << 9,

    /// <summary>
    /// One side has a directory at a path where the other side has a file.
    /// </summary>
    DirectoryFile = 1 << 10,

    /// <summary>An entry inside a folder that is in a directory/file conflict.</summary>
    DirectoryFileChild = 1 << 11
}

/// <summary>
/// Description of changes to one file across three trees. An entry with a mode of 0 doesn't exist.
/// </summary>
internal sealed class GitMergeDiff
{
    public GitMergeDiffType Type;

    public GitIndexEntry AncestorEntry;

    public GitIndexEntry OurEntry;
    public GitDeltaType OurStatus;

    public GitIndexEntry TheirEntry;
    public GitDeltaType TheirStatus;

    /// <summary>Whether the entry exists (it has a nonzero mode).</summary>
    public static bool Exists(in GitIndexEntry entry) => entry.Mode != 0;

    /// <summary>The entry, or <see langword="null"/> when it doesn't exist.</summary>
    public static GitIndexEntry? OrNull(in GitIndexEntry entry) => Exists(in entry) ? entry : null;
}

/// <summary>
/// The three-way differences of trees, and how they were merged.
/// </summary>
internal sealed class GitMergeDiffList(GitRepository repository)
{
    private const int TreeIndexAncestor = 0;
    private const int TreeIndexOurs = 1;
    private const int TreeIndexTheirs = 2;

    public readonly GitRepository Repository = repository;

    /// <summary>
    /// The merged items staged for the index: either only one side changed, or both changes merged without conflict.
    /// They are written as staged entries of the main index.
    /// </summary>
    public readonly List<GitIndexEntry> Staged = [];

    /// <summary>
    /// The conflicts that were not automerged. They are written to the high-stage entries of the main index.
    /// </summary>
    public List<GitMergeDiff> Conflicts = [];

    /// <summary>
    /// The conflicts that were automerged. They are written to the REUC data when the index is produced.
    /// </summary>
    public readonly List<GitMergeDiff> Resolved = [];

    #region Three-way tree differencing

    /// <summary>Tracks directory/file conflicts while the trees are walked.</summary>
    private struct DirectoryFileData
    {
        public string? DirectoryFilePath;
        public string? PreviousPath;
        public GitMergeDiff? PreviousConflict;
    }

    /// <summary>
    /// Compares two index entries by mode, then by id, then by path.
    /// </summary>
    internal static int IndexEntryCompare(in GitIndexEntry a, in GitIndexEntry b)
    {
        if (a.Path == null)
        {
            return b.Path == null ? 0 : 1;
        }

        int value = a.Mode.CompareTo(b.Mode);

        if (value == 0 && (value = GitObjectID.CompareTo(in a.Id, in b.Id)) == 0)
        {
            value = string.CompareOrdinal(a.Path, b.Path);
        }

        return value;
    }

    /// <summary>
    /// Walks the three trees together and queues each path as either a staged entry or a conflict.
    /// </summary>
    public void FindDifferences(GitIterator ancestorIterator, GitIterator ourIterator, GitIterator theirIterator)
    {
        var directoryFileData = new DirectoryFileData();

        foreach (var entries in GitIterator.Walk([ancestorIterator, ourIterator, theirIterator]))
        {
            this.QueueDifference(entries, ref directoryFileData);
        }
    }

    // Queues one path from the three trees: a conflict if any side differs from the ancestor, otherwise a staged entry.
    private void QueueDifference(GitIndexEntry?[] entries, ref DirectoryFileData directoryFileData)
    {
        bool itemModified = false;

        if (entries[0] is not { } ancestor || entries[1] == null || entries[2] == null)
        {
            itemModified = true;
        }
        else
        {
            for (int i = 1; i < 3; i++)
            {
                var entry = entries[i]!.Value;

                if (IndexEntryCompare(in ancestor, in entry) != 0)
                {
                    itemModified = true;
                    break;
                }
            }
        }

        if (itemModified)
        {
            this.InsertConflict(ref directoryFileData, entries);
        }
        else
        {
            // Unchanged on every side: stage the ancestor entry.
            this.Staged.Add(entries[0]!.Value);
        }
    }

    // Records a conflict, classifying its type and any directory/file relation.
    private void InsertConflict(ref DirectoryFileData directoryFileData, GitIndexEntry?[] treeItems)
    {
        var conflict = FromIndexEntries(treeItems);

        DetectType(conflict);
        DetectDirectoryFileConflict(ref directoryFileData, conflict);

        this.Conflicts.Add(conflict);
    }

    // Builds a conflict from the entries of the three trees.
    private static GitMergeDiff FromIndexEntries(GitIndexEntry?[] entries)
    {
        return new GitMergeDiff
        {
            AncestorEntry = entries[TreeIndexAncestor] ?? default,
            OurEntry = entries[TreeIndexOurs] ?? default,
            TheirEntry = entries[TreeIndexTheirs] ?? default,
            OurStatus = DeltaTypeFromIndexEntries(entries[TreeIndexAncestor], entries[TreeIndexOurs]),
            TheirStatus = DeltaTypeFromIndexEntries(entries[TreeIndexAncestor], entries[TreeIndexTheirs])
        };
    }

    // How one side changed relative to the ancestor.
    private static GitDeltaType DeltaTypeFromIndexEntries(GitIndexEntry? ancestor, GitIndexEntry? other)
    {
        if (ancestor is not { } a)
        {
            return other == null ? GitDeltaType.Unmodified : GitDeltaType.Added;
        }

        if (other is not { } o)
        {
            return GitDeltaType.Deleted;
        }

        if (IsDirectory(a.Mode) ^ IsDirectory(o.Mode))
        {
            return GitDeltaType.TypeChange;
        }

        if (GitIndexEntry.IsLinkMode(a.Mode) ^ GitIndexEntry.IsLinkMode(o.Mode))
        {
            return GitDeltaType.TypeChange;
        }

        if (!GitObjectID.Equals(in a.Id, in o.Id) || a.Mode != o.Mode)
        {
            return GitDeltaType.Modified;
        }

        return GitDeltaType.Unmodified;

        static bool IsDirectory(uint mode) => (mode & GitIndexEntry.ModeTypeMask) == GitIndexEntry.ModeDirectory;
    }

    // Classifies a conflict from how each side changed.
    private static void DetectType(GitMergeDiff conflict)
    {
        conflict.Type = (conflict.OurStatus, conflict.TheirStatus) switch
        {
            (GitDeltaType.Added, GitDeltaType.Added) => GitMergeDiffType.BothAdded,
            (GitDeltaType.Modified, GitDeltaType.Modified) => GitMergeDiffType.BothModified,
            (GitDeltaType.Deleted, GitDeltaType.Deleted) => GitMergeDiffType.BothDeleted,
            (GitDeltaType.Modified, GitDeltaType.Deleted) => GitMergeDiffType.ModifiedDeleted,
            (GitDeltaType.Deleted, GitDeltaType.Modified) => GitMergeDiffType.ModifiedDeleted,
            _ => GitMergeDiffType.None
        };
    }

    // The path of a conflict: the first side that has the entry.
    private static string? DiffPath(GitMergeDiff conflict)
    {
        if (GitMergeDiff.Exists(in conflict.AncestorEntry))
        {
            return conflict.AncestorEntry.Path;
        }

        if (GitMergeDiff.Exists(in conflict.OurEntry))
        {
            return conflict.OurEntry.Path;
        }

        if (GitMergeDiff.Exists(in conflict.TheirEntry))
        {
            return conflict.TheirEntry.Path;
        }

        return null;
    }

    // Whether either side added or modified the file.
    private static bool AnySideAddedOrModified(GitMergeDiff conflict)
    {
        return conflict.OurStatus is GitDeltaType.Added or GitDeltaType.Modified
            || conflict.TheirStatus is GitDeltaType.Added or GitDeltaType.Modified;
    }

    // Whether child is inside the directory parent.
    private static bool PathIsPrefixed(string parent, string child)
    {
        return child.Length > parent.Length
            && child.StartsWith(parent, StringComparison.Ordinal)
            && child[parent.Length] == '/';
    }

    // Detects a directory/file conflict, and marks the entries inside one.
    private static void DetectDirectoryFileConflict(ref DirectoryFileData data, GitMergeDiff conflict)
    {
        string currentPath = DiffPath(conflict)!;

        // Tells whether this entry is a directory/file conflict or is inside one.
        if (data.DirectoryFilePath != null && PathIsPrefixed(data.DirectoryFilePath, currentPath))
        {
            conflict.Type = GitMergeDiffType.DirectoryFileChild;
        }
        else if (data.DirectoryFilePath != null)
        {
            data.DirectoryFilePath = null;
        }
        else if (data.PreviousPath != null
                 && AnySideAddedOrModified(data.PreviousConflict!)
                 && AnySideAddedOrModified(conflict)
                 && PathIsPrefixed(data.PreviousPath, currentPath))
        {
            conflict.Type = GitMergeDiffType.DirectoryFileChild;

            data.PreviousConflict!.Type = GitMergeDiffType.DirectoryFile;
            data.DirectoryFilePath = data.PreviousPath;
        }

        data.PreviousPath = currentPath;
        data.PreviousConflict = conflict;
    }

    #endregion

    #region Rename detection and coalescing

    /// <summary>The best rename match found for an entry, and the index of its partner.</summary>
    private struct Similarity
    {
        public byte Value;
        public int OtherIndex;
    }

    /// <summary>
    /// The negative cache entry marker: the metric made no signature for an entry (too small, ...), so it isn't computed
    /// again.
    /// </summary>
    private static readonly object CacheInvalidMarker = new();

    /// <summary>
    /// Returned when a signature was just found to be invalid.
    /// </summary>
    private const int SimilarityInvalid = -1;

    /// <summary>
    /// Finds renames among the conflicts, and merges each renamed entry into its source.
    /// </summary>
    public void FindRenames(GitMergeOptions options)
    {
        if ((options.Flags & GitMergeFlags.FindRenames) == 0 || this.Conflicts.Count == 0)
        {
            return;
        }

        var similarityOurs = new Similarity[this.Conflicts.Count];
        var similarityTheirs = new Similarity[this.Conflicts.Count];
        object?[]? cache = null;

        try
        {
            // Pair up exact matches: an ancestor entry deleted on one side, and an entry added on the other side with the same id.
            this.MarkSimilarityExact(similarityOurs, similarityTheirs);

            if (options.RenameThreshold < 100 && (uint)this.Conflicts.Count <= options.TargetLimit)
            {
                cache = new object?[checked(this.Conflicts.Count * 3)];

                this.CountCandidates(out int sourceCount, out int targetCount);

                if ((uint)sourceCount > options.TargetLimit || (uint)targetCount > options.TargetLimit)
                {
                    // TODO: report that rename detection was skipped because there are too many candidates.
                }
                else
                {
                    this.MarkSimilarityInexact(similarityOurs, similarityTheirs, cache, options);
                }
            }

            // Merge the entries of similar pairs, moving the new name's entry into the source's entry.
            this.CoalesceRenames(similarityOurs, similarityTheirs, options);

            // Remove the conflicts whose entries were all merged away.
            this.Conflicts.RemoveAll(static conflict =>
                !GitMergeDiff.Exists(in conflict.AncestorEntry)
                && !GitMergeDiff.Exists(in conflict.OurEntry)
                && !GitMergeDiff.Exists(in conflict.TheirEntry));
        }
        finally
        {
            if (cache != null)
            {
                foreach (object? signature in cache)
                {
                    if (signature is IDisposable disposable && signature != CacheInvalidMarker)
                    {
                        disposable.Dispose();
                    }
                }
            }
        }
    }

    // Computes and caches an entry's signature. Returns SimilarityInvalid when the metric rejects it as invalid.
    private int SimilarityCalculate(object?[] cache, int index, in GitIndexEntry entry, GitMergeOptions options)
    {
        if (cache[index] != null)
        {
            return 0;
        }

        var blob = this.Repository.Objects.LookupBlob(in entry.Id);

        var diffFile = new GitDiffFile
        {
            Id = entry.Id,
            Path = entry.Path,
            Size = entry.FileSize,
            Mode = (GitFileMode)entry.Mode
        };

        object? signature = options.Metric!.BufferSignature(in diffFile, blob.GetRawContent().Span);

        if (signature == null)
        {
            cache[index] = CacheInvalidMarker;
            return SimilarityInvalid;
        }

        cache[index] = signature;
        return 0;
    }

    // Similarity of two entries by their content signatures, from 0 to 100.
    private int SimilarityInexact(
        in GitIndexEntry a,
        int aIndex,
        in GitIndexEntry b,
        int bIndex,
        object?[] cache,
        GitMergeOptions options)
    {
        if (!IsBlobMode(a.Mode) || !IsBlobMode(b.Mode))
        {
            return 0;
        }

        // Update signature cache if needed
        if (this.SimilarityCalculate(cache, aIndex, in a, options) < 0
            || this.SimilarityCalculate(cache, bIndex, in b, options) < 0)
        {
            return SimilarityInvalid;
        }

        // The metric may skip a file that is too big or too small.
        if (cache[aIndex] == CacheInvalidMarker || cache[bIndex] == CacheInvalidMarker)
        {
            return 0;
        }

        // Compare signatures, and clip the score
        return Math.Clamp(options.Metric!.Similarity(cache[aIndex]!, cache[bIndex]!), 0, 100);

        // Only regular file modes take part in the comparison.
        static bool IsBlobMode(uint mode) => (mode & GitIndexEntry.ModeTypeMask) == GitIndexEntry.ModeRegular;
    }

    // Marks exact renames first: an ancestor entry deleted on one side, and added with the same id on the other.
    private void MarkSimilarityExact(Similarity[] similarityOurs, Similarity[] similarityTheirs)
    {
        // Queues of deleted conflicts per object id; they are dequeued in order.
        var oursDeletesById = new Dictionary<GitObjectID, Queue<int>>();
        var theirsDeletesById = new Dictionary<GitObjectID, Queue<int>>();

        // Map each object id to the conflicts that deleted it, in order.
        for (int i = 0; i < this.Conflicts.Count; i++)
        {
            var source = this.Conflicts[i];

            // An entry can be a rename source only if it has an ancestor entry and lacks an ours or theirs entry.
            if (!GitMergeDiff.Exists(in source.AncestorEntry))
            {
                continue;
            }

            // Empty files all share one blob id, so matching them would pair unrelated entries. Skip them.
            if (GitObjectID.Equals(in source.AncestorEntry.Id, in Constants.EmptyBlobSHA1))
            {
                continue;
            }

            if (!GitMergeDiff.Exists(in source.OurEntry))
            {
                Enqueue(oursDeletesById, in source.AncestorEntry.Id, i);
            }

            if (!GitMergeDiff.Exists(in source.TheirEntry))
            {
                Enqueue(theirsDeletesById, in source.AncestorEntry.Id, i);
            }
        }

        for (int j = 0; j < this.Conflicts.Count; j++)
        {
            var target = this.Conflicts[j];

            if (GitMergeDiff.Exists(in target.AncestorEntry))
            {
                continue;
            }

            if (GitMergeDiff.Exists(in target.OurEntry)
                && oursDeletesById.TryGetValue(target.OurEntry.Id, out var oursQueue)
                && oursQueue.TryDequeue(out int i))
            {
                similarityOurs[i] = new Similarity { Value = 100, OtherIndex = j };
                similarityOurs[j] = new Similarity { Value = 100, OtherIndex = i };
            }

            if (GitMergeDiff.Exists(in target.TheirEntry)
                && theirsDeletesById.TryGetValue(target.TheirEntry.Id, out var theirsQueue)
                && theirsQueue.TryDequeue(out i))
            {
                similarityTheirs[i] = new Similarity { Value = 100, OtherIndex = j };
                similarityTheirs[j] = new Similarity { Value = 100, OtherIndex = i };
            }
        }

        static void Enqueue(Dictionary<GitObjectID, Queue<int>> map, in GitObjectID id, int index)
        {
            if (!map.TryGetValue(id, out var queue))
            {
                map.Add(id, queue = new Queue<int>());
            }

            queue.Enqueue(index);
        }
    }

    // Marks inexact renames: sources and targets whose content signatures are similar enough.
    private void MarkSimilarityInexact(
        Similarity[] similarityOurs,
        Similarity[] similarityTheirs,
        object?[] cache,
        GitMergeOptions options)
    {
        int length = this.Conflicts.Count;

        for (int i = 0; i < length; i++)
        {
            var source = this.Conflicts[i];

            // An entry can be a rename source only if it has an ancestor entry and lacks an ours or theirs entry.
            if (!GitMergeDiff.Exists(in source.AncestorEntry)
                || (GitMergeDiff.Exists(in source.OurEntry) && GitMergeDiff.Exists(in source.TheirEntry)))
            {
                continue;
            }

            for (int j = 0; j < length; j++)
            {
                var target = this.Conflicts[j];
                int ourIndex = length + j;
                int theirIndex = (length * 2) + j;

                if (GitMergeDiff.Exists(in target.AncestorEntry))
                {
                    continue;
                }

                if (GitMergeDiff.Exists(in target.OurEntry) && !GitMergeDiff.Exists(in source.OurEntry))
                {
                    int similarity = this.SimilarityInexact(
                        in source.AncestorEntry, i, in target.OurEntry, ourIndex, cache, options);

                    // An invalid signature also skips the theirs side of the target.
                    if (similarity == SimilarityInvalid)
                    {
                        continue;
                    }

                    Update(similarityOurs, i, j, similarity);
                }

                if (GitMergeDiff.Exists(in target.TheirEntry) && !GitMergeDiff.Exists(in source.TheirEntry))
                {
                    int similarity = this.SimilarityInexact(
                        in source.AncestorEntry, i, in target.TheirEntry, theirIndex, cache, options);

                    // A negative score (invalid signature) never wins, so no check is needed here.
                    Update(similarityTheirs, i, j, similarity);
                }
            }
        }

        static void Update(Similarity[] similarities, int i, int j, int similarity)
        {
            if (similarity > similarities[i].Value && similarity > similarities[j].Value)
            {
                // Clear previous best similarity
                if (similarities[i].Value > 0)
                {
                    similarities[similarities[i].OtherIndex].Value = 0;
                }

                if (similarities[j].Value > 0)
                {
                    similarities[similarities[j].OtherIndex].Value = 0;
                }

                similarities[i] = new Similarity { Value = (byte)similarity, OtherIndex = j };
                similarities[j] = new Similarity { Value = (byte)similarity, OtherIndex = i };
            }
        }
    }

    // Rename conflict shapes. The ancestor path is A, B and C are new paths, "A*" is a rewritten file, and "B[A]" is a
    // rename of A to B. Entries not listed are absent on that side.
    //
    //   ours A,     theirs A        no rename
    //   ours A*,    theirs A        no rename (ours was rewritten)
    //   ours A,     theirs A*       no rename (theirs was rewritten)
    //   ours A,     theirs B[A]     rename, or rename/edit
    //   ours B[A],  theirs A        the same, mirrored (automergeable)
    //   ours B[A],  theirs B[A]     both renamed to one name (automergeable)
    //   ours B[A],  theirs (none)   rename/delete
    //   ours (none), theirs B[A]    the same, mirrored
    //   ours B[A],  theirs B        rename/add
    //   ours B,     theirs B[A]     the same, mirrored
    //   ours B[A],  theirs C[A]     both renamed, 1 -> 2
    //   ours C[A],  theirs (none)   both renamed, 2 -> 1 (with the entry below)
    //   ancestor B, ours (none), theirs C[B]   both renamed to C (automergeable)
    // Marks the type of rename conflict a target takes part in.
    private void MarkRenameConflict(
        Similarity[] similarityOurs,
        bool oursRenamed,
        int oursSourceIndex,
        Similarity[] similarityTheirs,
        bool theirsRenamed,
        int theirsSourceIndex,
        GitMergeDiff target,
        GitMergeOptions options)
    {
        var oursSource = oursRenamed ? this.Conflicts[oursSourceIndex] : null;
        var theirsSource = theirsRenamed ? this.Conflicts[theirsSourceIndex] : null;

        // Detect 2->1 conflicts
        if (oursRenamed && theirsRenamed)
        {
            // Both renamed to the same target name
            if (oursSourceIndex == theirsSourceIndex)
            {
                oursSource!.Type = GitMergeDiffType.BothRenamed;
            }
            else
            {
                oursSource!.Type = GitMergeDiffType.BothRenamed2To1;
                theirsSource!.Type = GitMergeDiffType.BothRenamed2To1;
            }
        }
        else if (oursRenamed)
        {
            // Our source was renamed in theirs too, so this is a one-to-two rename.
            if (similarityTheirs[oursSourceIndex].Value >= options.RenameThreshold)
            {
                oursSource!.Type = GitMergeDiffType.BothRenamed1To2;
            }
            else if (GitMergeDiff.Exists(in target.TheirEntry))
            {
                oursSource!.Type = GitMergeDiffType.RenamedAdded;
                target.Type = GitMergeDiffType.RenamedAdded;
            }
            else if (!GitMergeDiff.Exists(in oursSource!.TheirEntry))
            {
                oursSource.Type = GitMergeDiffType.RenamedDeleted;
            }
            else if (oursSource.Type == GitMergeDiffType.ModifiedDeleted)
            {
                oursSource.Type = GitMergeDiffType.RenamedModified;
            }
        }
        else if (theirsRenamed)
        {
            // Their source was renamed in ours too, so this is a one-to-two rename.
            if (similarityOurs[theirsSourceIndex].Value >= options.RenameThreshold)
            {
                theirsSource!.Type = GitMergeDiffType.BothRenamed1To2;
            }
            else if (GitMergeDiff.Exists(in target.OurEntry))
            {
                theirsSource!.Type = GitMergeDiffType.RenamedAdded;
                target.Type = GitMergeDiffType.RenamedAdded;
            }
            else if (!GitMergeDiff.Exists(in theirsSource!.OurEntry))
            {
                theirsSource.Type = GitMergeDiffType.RenamedDeleted;
            }
            else if (theirsSource.Type == GitMergeDiffType.ModifiedDeleted)
            {
                theirsSource.Type = GitMergeDiffType.RenamedModified;
            }
        }
    }

    // Moves a rename target's entry into its source, and marks the target as empty.
    private static void CoalesceRename(
        ref GitIndexEntry sourceEntry,
        ref GitDeltaType sourceStatus,
        ref GitIndexEntry targetEntry,
        ref GitDeltaType targetStatus)
    {
        sourceEntry = targetEntry;
        sourceStatus = GitDeltaType.Renamed;

        targetEntry = default;
        targetStatus = GitDeltaType.Unmodified;
    }

    // Coalesces each rename found in the similarity tables into its source.
    private void CoalesceRenames(Similarity[] similarityOurs, Similarity[] similarityTheirs, GitMergeOptions options)
    {
        int oursSourceIndex = 0, theirsSourceIndex = 0;

        for (int i = 0; i < this.Conflicts.Count; i++)
        {
            var target = this.Conflicts[i];

            bool oursRenamed = false;
            bool theirsRenamed = false;

            if (GitMergeDiff.Exists(in target.OurEntry) && similarityOurs[i].Value >= options.RenameThreshold)
            {
                oursSourceIndex = similarityOurs[i].OtherIndex;

                var oursSource = this.Conflicts[oursSourceIndex];

                CoalesceRename(ref oursSource.OurEntry, ref oursSource.OurStatus, ref target.OurEntry, ref target.OurStatus);

                similarityOurs[oursSourceIndex].Value = 0;
                similarityOurs[i].Value = 0;

                oursRenamed = true;
            }

            // Insufficient to determine direction
            if (GitMergeDiff.Exists(in target.TheirEntry) && similarityTheirs[i].Value >= options.RenameThreshold)
            {
                theirsSourceIndex = similarityTheirs[i].OtherIndex;

                var theirsSource = this.Conflicts[theirsSourceIndex];

                CoalesceRename(
                    ref theirsSource.TheirEntry, ref theirsSource.TheirStatus, ref target.TheirEntry, ref target.TheirStatus);

                similarityTheirs[theirsSourceIndex].Value = 0;
                similarityTheirs[i].Value = 0;

                theirsRenamed = true;
            }

            this.MarkRenameConflict(
                similarityOurs, oursRenamed, oursSourceIndex,
                similarityTheirs, theirsRenamed, theirsSourceIndex,
                target, options);
        }
    }

    // Counts the rename sources and targets, to see whether detection is within the target limit.
    private void CountCandidates(out int sourceCount, out int targetCount)
    {
        sourceCount = 0;
        targetCount = 0;

        foreach (var entry in this.Conflicts)
        {
            if (GitMergeDiff.Exists(in entry.AncestorEntry)
                && (!GitMergeDiff.Exists(in entry.OurEntry) || !GitMergeDiff.Exists(in entry.TheirEntry)))
            {
                sourceCount++;
            }
            else if (!GitMergeDiff.Exists(in entry.AncestorEntry))
            {
                targetCount++;
            }
        }
    }

    #endregion
}
