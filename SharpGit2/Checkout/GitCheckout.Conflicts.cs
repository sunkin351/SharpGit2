using System.Globalization;

using SharpGit2.Managed.Filter;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Merge;

namespace SharpGit2.Managed.Checkout;

/// <summary>
/// Writes the conflicts of a target index to the working directory.
/// </summary>
internal sealed partial class GitCheckout
{
    /// <summary>
    /// The sides of a conflict, after renames are coalesced.
    /// </summary>
    private sealed class ConflictData
    {
        public GitIndexEntry? Ancestor;
        public GitIndexEntry? Ours;
        public GitIndexEntry? Theirs;

        /// <summary>A side of a rename 2->1 conflict: the file is written with the side's name appended.</summary>
        public bool NameCollision;

        /// <summary>A directory/file conflict: the file is written with the side's name appended.</summary>
        public bool DirectoryFile;

        /// <summary>A rename 1->2 conflict.</summary>
        public bool OneToTwo;

        public bool Binary;

        public bool Submodule;

        public bool IsEmpty => this.Ancestor == null && this.Ours == null && this.Theirs == null;
    }

    /// <summary>
    /// The conflicts of the target to write.
    /// </summary>
    private readonly List<ConflictData> updateConflicts = [];

    /// <summary>
    /// Whether <see cref="updateConflicts"/> is sorted.
    /// </summary>
    private bool updateConflictsSorted;

    private static bool IsGitlinkMode(uint mode) => (mode & 0xF000) == CommitMode;

    /// <summary>
    /// Compares two index entries for conflicts: a missing entry sorts first.
    /// </summary>
    private static int CompareEntries(in GitIndexEntry? a, in GitIndexEntry? b)
    {
        return (a, b) switch
        {
            (null, null) => 0,
            (null, _) => -1,
            (_, null) => 1,
            ({ } x, { } y) => string.CompareOrdinal(x.Path, y.Path)
        };
    }

    /// <summary>
    /// Compares two conflicts, including the comparison of our side to their side.
    /// </summary>
    private static int CompareConflicts(ConflictData a, ConflictData b)
    {
        int diff = CompareEntries(a.Ancestor, b.Ancestor);

        if (diff == 0 && (diff = CompareEntries(a.Ours, b.Theirs)) == 0)
        {
            diff = CompareEntries(a.Theirs, b.Theirs);
        }

        return diff;
    }

    /// <summary>
    /// Whether any side of a conflict (other than a submodule) is binary.
    /// </summary>
    private bool IsConflictBinary(ConflictData conflict)
    {
        if (conflict.Submodule)
        {
            return false;
        }

        foreach (var side in (ReadOnlySpan<GitIndexEntry?>)[conflict.Ancestor, conflict.Ours, conflict.Theirs])
        {
            if (side is { } entry && this.repository.Objects.LookupBlob(in entry.Id).IsBinary)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Gets the conflicts of the target to write, when it is an index.
    /// </summary>
    private void GetUpdateConflicts(GitIterator workDir, GitPathspec pathspec)
    {
        if (this.IsSet(GitCheckoutStrategy.SkipUnmerged))
        {
            return;
        }

        // Only indexes have conflicts, so they are loaded only from an index
        if (this.target.Index is not { } targetIndex)
        {
            return;
        }

        foreach (var conflict in targetIndex.EnumerateConflicts())
        {
            if (!this.ConflictPathspecMatch(workDir, pathspec, in conflict))
            {
                continue;
            }

            // Appends a conflict for the update
            var data = new ConflictData
            {
                Ancestor = conflict.Ancestor,
                Ours = conflict.Ours,
                Theirs = conflict.Theirs
            };

            data.Submodule = (data.Ancestor is { } a && IsGitlinkMode(a.Mode))
                             || (data.Ours is { } o && IsGitlinkMode(o.Mode))
                             || (data.Theirs is { } t && IsGitlinkMode(t.Mode));

            data.Binary = this.IsConflictBinary(data);

            this.updateConflicts.Add(data);
        }

        // Collect the REUC and NAME entries
        this.extensionsSource = targetIndex;

        this.CoalesceRenames(targetIndex);
        this.MarkDirectoryFile(targetIndex);
    }

    /// <summary>
    /// Sorts the conflicts (a stable sort).
    /// </summary>
    private void SortUpdateConflicts()
    {
        if (this.updateConflictsSorted)
        {
            return;
        }

        var sorted = this.updateConflicts.Order(Comparer<ConflictData>.Create(CompareConflicts)).ToList();

        this.updateConflicts.Clear();
        this.updateConflicts.AddRange(sorted);
        this.updateConflictsSorted = true;
    }

    /// <summary>
    /// Searches the conflicts for the one with the given ancestor.
    /// </summary>
    private ConflictData? SearchAncestor(string path)
    {
        this.SortUpdateConflicts();

        // Binary search by ancestor path; a conflict without an ancestor sorts before those with one
        int low = 0, high = this.updateConflicts.Count;

        while (low < high)
        {
            int mid = low + ((high - low) >> 1);
            var conflict = this.updateConflicts[mid];
            int cmp = conflict.Ancestor is { } ancestor ? string.CompareOrdinal(path, ancestor.Path) : 1;

            if (cmp == 0)
            {
                return conflict;
            }

            if (cmp < 0)
            {
                high = mid;
            }
            else
            {
                low = mid + 1;
            }
        }

        return null;
    }

    /// <summary>
    /// Searches for the conflict without an ancestor whose first side is <paramref name="path"/>.
    /// </summary>
    private ConflictData? SearchBranch(string path)
    {
        foreach (var conflict in this.updateConflicts)
        {
            if (conflict.Ancestor != null)
            {
                break;
            }

            string? sidePath = conflict.Ours?.Path ?? conflict.Theirs?.Path;

            if (sidePath != null && string.Equals(path, sidePath, StringComparison.Ordinal))
            {
                return conflict;
            }
        }

        return null;
    }

    /// <summary>
    /// Loads the conflict named by an entry of the NAME extension.
    /// </summary>
    /// <exception cref="GitIndexException">The NAME entry doesn't match the conflicts of the index.</exception>
    private (ConflictData Ancestor, ConflictData? Ours, ConflictData? Theirs) LoadByNameEntry(GitIndexNameEntry name)
    {
        if (name.Ancestor == null)
        {
            throw new GitIndexException("a NAME entry exists without an ancestor");
        }

        if (name.Ours == null && name.Theirs == null)
        {
            throw new GitIndexException("a NAME entry exists without an ours or theirs");
        }

        var ancestor = this.SearchAncestor(name.Ancestor)
                       ?? throw new GitIndexException(
                           $"a NAME entry referenced ancestor entry '{name.Ancestor}' which does not exist in the main index");

        ConflictData? ours = null, theirs = null;

        if (name.Ours != null)
        {
            if (string.Equals(name.Ancestor, name.Ours, StringComparison.Ordinal))
            {
                ours = ancestor;
            }
            else if ((ours = this.SearchBranch(name.Ours)) == null || ours.Ours == null)
            {
                throw new GitIndexException(
                    $"a NAME entry referenced our entry '{name.Ours}' which does not exist in the main index");
            }
        }

        if (name.Theirs != null)
        {
            if (string.Equals(name.Ancestor, name.Theirs, StringComparison.Ordinal))
            {
                theirs = ancestor;
            }
            else if (name.Ours != null && string.Equals(name.Ours, name.Theirs, StringComparison.Ordinal))
            {
                theirs = ours;
            }
            else if ((theirs = this.SearchBranch(name.Theirs)) == null || theirs.Theirs == null)
            {
                throw new GitIndexException(
                    $"a NAME entry referenced their entry '{name.Theirs}' which does not exist in the main index");
            }
        }

        return (ancestor, ours, theirs);
    }

    /// <summary>
    /// Moves the sides of renamed files (from the NAME entries) to the conflict of the ancestor.
    /// </summary>
    private void CoalesceRenames(GitIndex targetIndex)
    {
        for (int i = 0; i < targetIndex.NameEntryCount; i++)
        {
            var (ancestorConflict, ourConflict, theirConflict) = this.LoadByNameEntry(targetIndex.GetNameEntry(i));

            if (ourConflict != null && ourConflict != ancestorConflict)
            {
                ancestorConflict.Ours = ourConflict.Ours;
                ourConflict.Ours = null;

                if (ourConflict.Theirs != null)
                {
                    ourConflict.NameCollision = true;
                }

                if (ourConflict.NameCollision)
                {
                    ancestorConflict.NameCollision = true;
                }
            }

            if (theirConflict != null && theirConflict != ancestorConflict)
            {
                ancestorConflict.Theirs = theirConflict.Theirs;
                theirConflict.Theirs = null;

                if (theirConflict.Ours != null)
                {
                    theirConflict.NameCollision = true;
                }

                if (theirConflict.NameCollision)
                {
                    ancestorConflict.NameCollision = true;
                }
            }

            if (ourConflict != null && ourConflict != ancestorConflict
                && theirConflict != null && theirConflict != ancestorConflict)
            {
                ancestorConflict.OneToTwo = true;
            }
        }

        // Whether a conflict has no sides
        this.updateConflicts.RemoveAll(static conflict => conflict.IsEmpty);
    }

    /// <summary>
    /// Compares two paths: 0 when not equal, 1 when equal, 2 when <paramref name="parent"/> is a directory of
    /// <paramref name="child"/>.
    /// </summary>
    private static int EqualOrPrefixed(string parent, string child)
    {
        if (!child.StartsWith(parent, StringComparison.Ordinal))
        {
            return 0;
        }

        if (child.Length == parent.Length)
        {
            return 1;
        }

        return child[parent.Length] == '/' || (parent.Length > 0 && parent[^1] == '/') ? 2 : 0;
    }

    /// <summary>
    /// Finds the one-sided conflicts whose path is a directory in the index.
    /// </summary>
    /// <exception cref="GitIndexException">The index has no entry for a conflict.</exception>
    private void MarkDirectoryFile(GitIndex targetIndex)
    {
        int count = targetIndex.EntryCount;

        foreach (var conflict in this.updateConflicts)
        {
            if ((conflict.Ours != null) == (conflict.Theirs != null))
            {
                continue;
            }

            string path = (conflict.Ours ?? conflict.Theirs)!.Value.Path;

            if (!targetIndex.TryFind(path, out int j))
            {
                throw new GitIndexException(
                    $"index inconsistency, could not find entry for expected conflict '{path}'");
            }

            for (; j < count; j++)
            {
                int prefixed = EqualOrPrefixed(path, targetIndex[j].Path);

                if (prefixed == 1)
                {
                    continue;
                }

                if (prefixed == 2)
                {
                    conflict.DirectoryFile = true;
                }

                break;
            }
        }
    }

    /// <summary>
    /// Appends <c>~suffix</c> to <paramref name="path"/>, then <c>_0</c>, <c>_1</c>... until nothing exists there.
    /// </summary>
    /// <exception cref="GitFileSystemException">Every name exists.</exception>
    private static string PathSuffixed(string path, string suffix)
    {
        string basePath = path + "~" + suffix;
        string candidate = basePath;
        int i = 0;

        while (Path.Exists(candidate) && i < int.MaxValue)
        {
            candidate = basePath + "_" + i.ToString(CultureInfo.InvariantCulture);
            i++;
        }

        if (i == int.MaxValue)
        {
            throw new GitFileSystemException($"could not write '{basePath}': working directory file exists");
        }

        return candidate;
    }

    /// <summary>
    /// Writes one side of a conflict, with the side's name appended for name collisions and directory/file conflicts.
    /// </summary>
    private void WriteEntry(ConflictData conflict, bool ours)
    {
        var side = (ours ? conflict.Ours : conflict.Theirs)!.Value;

        string fullPath = this.TargetFullPath(side.Path);

        if ((conflict.NameCollision || conflict.DirectoryFile)
            && !this.IsSet(GitCheckoutStrategy.UseOurs)
            && !this.IsSet(GitCheckoutStrategy.UseTheirs))
        {
            string suffix = ours ? this.options.OurLabel ?? "ours" : this.options.TheirLabel ?? "theirs";

            fullPath = PathSuffixed(fullPath, suffix);
        }

        if (this.IsSet(GitCheckoutStrategy.UpdateOnly) && !IsSafeForUpdateOnly(fullPath, side.Mode))
        {
            return;
        }

        if (!IsGitlinkMode(side.Mode))
        {
            this.WriteContent(in side.Id, fullPath, side.Path, side.Mode);
        }
    }

    /// <summary>
    /// Writes both sides of a conflict.
    /// </summary>
    private void WriteEntries(ConflictData conflict)
    {
        this.WriteEntry(conflict, ours: true);
        this.WriteEntry(conflict, ours: false);
    }

    /// <summary>
    /// The path of the merged file, with the side's name appended for rename 2->1 conflicts.
    /// </summary>
    private string MergePath(ConflictData conflict, string resultPath)
    {
        string path = this.TargetFullPath(resultPath);

        // Most conflicts use the file name in the index as it is
        if (!conflict.NameCollision)
        {
            return path;
        }

        // For rename 2->1 conflicts, the branch name is appended
        string suffix = string.Equals(resultPath, conflict.Ours!.Value.Path, StringComparison.Ordinal)
            ? this.options.OurLabel ?? "ours"
            : this.options.TheirLabel ?? "theirs";

        return PathSuffixed(path, suffix);
    }

    /// <summary>
    /// Writes the merge of the sides, with conflict markers.
    /// </summary>
    /// <exception cref="GitCheckoutConflictException">The merge has no path or mode (the sides differ).</exception>
    private void WriteMerge(ConflictData conflict)
    {
        var mergeOptions = new GitMergeFileOptions
        {
            AncestorLabel = this.options.AncestorLabel ?? "ancestor",
            OurLabel = this.options.OurLabel ?? "ours",
            TheirLabel = this.options.TheirLabel ?? "theirs"
        };

        if ((this.options.Strategy & GitCheckoutStrategy.ConflictStyleDiff3) != 0)
        {
            mergeOptions.Flags |= GitMergeFileFlags.StyleDiff3;
        }

        if ((this.options.Strategy & GitCheckoutStrategy.ConflictStyleZDiff3) != 0)
        {
            mergeOptions.Flags |= GitMergeFileFlags.StyleZDiff3;
        }

        // If all the paths are identical, the diff3 markers carry the branch names; otherwise each is written as branch:path
        if (conflict.Ours is { } ours && conflict.Theirs is { } theirs
            && !string.Equals(ours.Path, theirs.Path, StringComparison.Ordinal))
        {
            mergeOptions.OurLabel = mergeOptions.OurLabel + ":" + ours.Path;
            mergeOptions.TheirLabel = mergeOptions.TheirLabel + ":" + theirs.Path;
        }

        var result = GitMergeFile.FromIndex(
            this.repository,
            in conflict.Ancestor,
            in conflict.Ours,
            in conflict.Theirs,
            mergeOptions);

        if (result.Path == null || result.Mode == 0)
        {
            throw new GitCheckoutConflictException("could not merge contents of file");
        }

        string path = this.MergePath(conflict, result.Path);
        uint mode = (uint)result.Mode;

        if (this.IsSet(GitCheckoutStrategy.UpdateOnly) && !IsSafeForUpdateOnly(path, mode))
        {
            return;
        }

        GitFilterList? filters = null;

        if (!this.options.DisableFilters)
        {
            var session = new GitFilterSession { AttributeSession = this.attributeSession };

            filters = GitFilterList.Load(this.repository, null, result.Path, GitFilterMode.ToWorktree, session);
        }

        this.MakePathToFile(path, this.options.DirectoryMode);

        // Written to a lock file (created with the mode), which then replaces the file
        using var output = new GitFileBuffer(path, GitFileBuffer.Flags.DoNotBuffer, (UnixFileMode)(mode & 0xFFF));

        if (filters != null)
        {
            // The filters write straight to the file, without converting to a buffer first
            filters.StreamFromBuffer(result.Content.Span, output.GetWriteStream());
        }
        else
        {
            output.Write(result.Content.Span);
        }

        output.Commit();
    }

    /// <summary>
    /// Replaces the stage 0 entry with the conflict side.
    /// </summary>
    private void ConflictAdd(in GitIndexEntry entry)
    {
        this.index.Remove(entry.Path, 0);
        this.index.Add(in entry);
    }

    /// <summary>
    /// Updates the index for a conflict.
    /// </summary>
    private void ConflictUpdateIndex(ConflictData conflict)
    {
        if (conflict.Ancestor is { } ancestor)
        {
            this.ConflictAdd(in ancestor);
        }

        if (conflict.Ours is { } ours)
        {
            this.ConflictAdd(in ours);
        }

        if (conflict.Theirs is { } theirs)
        {
            this.ConflictAdd(in theirs);
        }
    }

    /// <summary>
    /// Creates the files of the conflicts.
    /// </summary>
    private void CreateConflicts()
    {
        bool useOurs = this.IsSet(GitCheckoutStrategy.UseOurs);
        bool useTheirs = this.IsSet(GitCheckoutStrategy.UseTheirs);

        foreach (var conflict in this.updateConflicts)
        {
            var ours = conflict.Ours;
            var theirs = conflict.Theirs;

            if (ours == null && theirs == null)
            {
                // Both deleted: nothing to do
            }
            else if (useOurs && ours != null)
            {
                this.WriteEntry(conflict, ours: true);
            }
            else if (useTheirs && theirs != null)
            {
                this.WriteEntry(conflict, ours: false);
            }
            else if ((useOurs && ours == null && conflict.NameCollision)
                     || (useTheirs && theirs == null && conflict.NameCollision))
            {
                // Ignore the other side of name collisions
            }
            else if (ours != null && theirs == null)
            {
                // For modify/delete, name collisions and directory/file conflicts: write the file, with its name possibly changed
                this.WriteEntry(conflict, ours: true);
            }
            else if (ours == null && theirs != null)
            {
                this.WriteEntry(conflict, ours: false);
            }
            else if (conflict.OneToTwo)
            {
                // For add/add and rename 1->2 conflicts, write the ours and theirs sides, possibly with changed names
                this.WriteEntries(conflict);
            }
            else if (GitIndexEntry.IsLinkMode(ours!.Value.Mode) && GitIndexEntry.IsLinkMode(theirs!.Value.Mode))
            {
                // When every side is a link, write the ours side
                this.WriteEntry(conflict, ours: true);
            }
            else if (GitIndexEntry.IsLinkMode(ours.Value.Mode))
            {
                // Link/file conflicts: write the file side
                this.WriteEntry(conflict, ours: false);
            }
            else if (GitIndexEntry.IsLinkMode(theirs!.Value.Mode))
            {
                this.WriteEntry(conflict, ours: true);
            }
            else if (conflict.Submodule)
            {
                // When any side is a gitlink, nothing is written
            }
            else if (conflict.Binary)
            {
                // When any side is binary, write the ours side
                this.WriteEntry(conflict, ours: true);
            }
            else
            {
                this.WriteMerge(conflict);
            }

            // Update the index extensions (REUC and NAME) when checking out a different index. Otherwise they're left alone.
            if (!this.IsSet(GitCheckoutStrategy.DontUpdateIndex))
            {
                this.ConflictUpdateIndex(conflict);
            }

            this.completedSteps++;
            this.ReportProgress((ours ?? theirs ?? conflict.Ancestor)!.Value.Path);
        }
    }
}
