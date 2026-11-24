using Mono.Unix.Native;

using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Submodule;

namespace SharpGit2.Managed.Index;

// Adding and removing entries.
public sealed partial class GitIndex
{
    /// <summary>
    /// Adds or replaces an entry.
    /// </summary>
    /// <remarks>
    /// The entry is used as given: its path isn't matched to the case of existing directories, and its mode is only
    /// made canonical. When the index belongs to a repository and <see cref="GitOptions.StrictInputValidation"/> is
    /// on, the object must exist with the type the mode implies.
    /// Entries that are files where the new entry needs a directory (or the other way around) are removed.
    /// </remarks>
    /// <exception cref="GitIndexException">The mode or path is invalid.</exception>
    public void Add(in GitIndexEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry.Path, nameof(entry));

        if (!GitIndexEntry.IsValidMode(entry.Mode))
        {
            throw new GitIndexException("invalid entry mode");
        }

        var copy = this.CopyEntry(in entry);

        int slot = this.Insert(ref copy, true, trustPath: true, trustMode: true, trustId: false);

        this.Tree?.InvalidatePath(this.slots[slot].Path);
    }

    /// <summary>
    /// Writes <paramref name="buffer"/> to the object database as a blob, and adds or replaces <paramref name="entry"/>
    /// with it. Any conflict on the path is moved to the resolve-undo data.
    /// </summary>
    /// <remarks>
    /// The entry is copied as given (times, sizes and so on), only its id and file size are set from the buffer.
    /// </remarks>
    public void AddFromBuffer(in GitIndexEntry entry, ReadOnlySpan<byte> buffer)
    {
        ArgumentNullException.ThrowIfNull(entry.Path, nameof(entry));

        var repo = this.Owner ?? throw NoRepositoryError();

        if (!GitIndexEntry.IsFileOrLinkMode(entry.Mode))
        {
            throw new GitIndexException("invalid filemode");
        }

        var copy = this.CopyEntry(in entry);

        copy.Id = repo.CreateBlob(buffer);
        copy.FileSize = (uint)buffer.Length;

        int slot = this.Insert(ref copy, true, trustPath: true, trustMode: true, trustId: true);
        string path = this.slots[slot].Path;

        // Adding implies the conflict was resolved
        this.ConflictToReuc(path);

        this.Tree?.InvalidatePath(path);
    }

    /// <summary>
    /// Adds or updates the file at <paramref name="path"/> in the working directory. The file is written to the object
    /// database (through the filters, like CRLF conversion), and any conflict on the path is moved to the resolve-undo
    /// data.
    /// </summary>
    /// <remarks>
    /// <para>
    /// When the index ignores case, the path takes the case of existing entries and directories. When the index
    /// doesn't trust file modes or symlinks, the mode of the existing entry is kept.
    /// </para>
    /// <para>
    /// A directory that is a submodule is added like <see cref="GitSubmodule.AddToIndex"/>, without writing the
    /// repository's index, even when this is another index. Any other repository is added as a link to its <c>HEAD</c>
    /// commit, without registering it as a submodule.
    /// </para>
    /// </remarks>
    /// <exception cref="GitIndexException">The index has no repository, or the path is invalid.</exception>
    /// <exception cref="GitBareRepositoryException">The repository has no working directory.</exception>
    /// <exception cref="GitDirectoryException">The path is a directory, and not a repository.</exception>
    /// <exception cref="GitSubmoduleInvalidNameException">The path is a directory with an invalid submodule name.</exception>
    public void AddByPath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        var repo = this.Owner ?? throw NoRepositoryError();

        if (repo.IsBare)
        {
            throw new GitBareRepositoryException(
                "cannot create blob from file. This operation is not allowed against bare repositories.");
        }

        string fullPath = repo.GetWorkingDirectoryPath(path);

        FileSystemHelpers.p_lstat(fullPath, out var stat, throwOnError: true);

        // The path is validated before the blob is written.
        this.ValidatePath(path, (uint)stat.st_mode, fromWorkingDirectory: true);

        GitIndexEntry entry;

        if (stat.st_mode.IsDirectory)
        {
            // A directory can only be added as a submodule, so look it up.
            var error = GitSubmodules.TryLookup(repo, path, repo.SubmoduleCache, out var submodule);

            switch (error)
            {
                case GitSubmoduleLookupError.NotFound:
                    throw new GitDirectoryException($"cannot create blob from '{fullPath}': it is a directory");

                case GitSubmoduleLookupError.None:
                    GitSubmodules.AddToIndex(submodule!, writeIndex: false);
                    return;

                case GitSubmoduleLookupError.Exists:
                    // A repository at that path isn't registered as a submodule: add its HEAD as the entry, without registering it.
                    entry = this.AddRepositoryAsSubmodule(path, fullPath);
                    break;

                default:
                    throw GitSubmodules.LookupException(error, path);
            }
        }
        else
        {
            entry = new GitIndexEntry
            {
                Path = path,
                Id = repo.CreateBlobFromPaths(out stat, fullPath, path, 0, tryLoadFilters: true)
            };

            InitFromStat(ref entry, in stat, !this.DistrustFileMode);
        }

        int slot = this.Insert(ref entry, true, trustPath: false, trustMode: false, trustId: true);

        // Adding implies the conflict was resolved
        this.ConflictToReuc(path);

        this.Tree?.InvalidatePath(this.slots[slot].Path);
    }

    /// <summary>
    /// Adds an entry for the <c>HEAD</c> of the repository at <paramref name="path"/>, with the times from <c>stat</c>.
    /// </summary>
    private GitIndexEntry AddRepositoryAsSubmodule(string path, string fullPath)
    {
        if (!FileSystemHelpers.p_stat(fullPath, out var stat))
        {
            throw new GitOSException("failed to stat repository dir");
        }

        var entry = new GitIndexEntry { Path = path };
        InitFromStat(ref entry, in stat, !this.DistrustFileMode);

        using var subRepository = GitRepository.Open(fullPath);

        var head = subRepository.GetHead()
            ?? throw new GitReferenceException($"cannot add the repository at '{path}': its HEAD is unborn");

        entry.Id = head.DirectTarget;
        entry.Mode = (uint)GitFileMode.Commit;

        return entry;
    }

    /// <summary>
    /// Removes the entry for <paramref name="path"/> at <paramref name="stage"/>.
    /// </summary>
    /// <returns><see langword="false"/> if there was no such entry.</returns>
    public bool Remove(string path, int stage = 0)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (!this.TryFindPosition(path, stage, out int position))
        {
            return false;
        }

        this.RemoveAtUnchecked(position);
        return true;
    }

    /// <inheritdoc cref="Remove(string, int)"/>
    public bool Remove(string path, GitIndexStage stage) => this.Remove(path, (int)stage);

    /// <summary>
    /// Removes the stage 0 entry for <paramref name="path"/>, and moves any conflict on it to the resolve-undo data.
    /// The working directory isn't touched.
    /// </summary>
    public void RemoveByPath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        this.Remove(path, 0);
        this.ConflictToReuc(path);
    }

    /// <summary>
    /// Removes the entries at <paramref name="stage"/> below <paramref name="directory"/>.
    /// </summary>
    public void RemoveDirectory(string directory, int stage = 0)
    {
        ArgumentNullException.ThrowIfNull(directory);

        // The path with a trailing separator
        string prefix = directory.Length > 0 && directory[^1] != '/' ? directory + "/" : directory;

        this.TryFindPosition(prefix, (int)GitIndexStage.Any, out int position);

        while (position < this.count)
        {
            ref readonly var entry = ref this.slots[this.order[position]];

            if (!GitIndexPath.StartsWith(entry.Path, entry.RawPath, prefix))
            {
                break;
            }

            if (entry.Stage != stage)
            {
                position++;
                continue;
            }

            // The next entry moves into this position.
            this.RemoveAtUnchecked(position);
        }
    }

    /// <inheritdoc cref="RemoveDirectory(string, int)"/>
    public void RemoveDirectory(string directory, GitIndexStage stage) => this.RemoveDirectory(directory, (int)stage);

    /// <summary>
    /// Fills in the stat data of an entry from the file's stat information.
    /// </summary>
    internal static void InitFromStat(ref GitIndexEntry entry, in Stat stat, bool trustMode)
    {
        entry.ChangeTime = new GitIndexTime((int)stat.st_ctime, (uint)stat.st_ctime_nsec);
        entry.ModifiedTime = new GitIndexTime((int)stat.st_mtime, (uint)stat.st_mtime_nsec);
        entry.Device = (uint)stat.st_rdev;
        entry.INode = (uint)stat.st_ino;

        uint mode = (uint)stat.st_mode;
        entry.Mode = !trustMode && GitIndexEntry.IsRegularMode(mode)
            ? GitIndexEntry.CreateMode(0x1B6) // 0666
            : GitIndexEntry.CreateMode(mode);

        entry.UserId = stat.st_uid;
        entry.GroupId = stat.st_gid;
        entry.FileSize = (uint)stat.st_size;
    }

    private static GitIndexException NoRepositoryError()
    {
        return new GitIndexException(
            "could not initialize index entry. Index is not backed up by an existing repository.");
    }

    /// <summary>
    /// Adds <paramref name="sourceEntries"/> as they are (no replacing, no object checks), then sorts the index.
    /// </summary>
    internal void Fill(List<GitIndexEntry> sourceEntries)
    {
        if (sourceEntries.Count == 0)
        {
            return;
        }

        this.ReserveEntries(this.count + sourceEntries.Count);

        foreach (var sourceEntry in sourceEntries)
        {
            var entry = this.CopyEntry(in sourceEntry);

            AdjustNameMask(ref entry);
            entry.ExtendedFlags |= GitIndexEntryExtendedFlags.UpToDate;
            entry.Mode = GitIndexEntry.CreateMode(entry.Mode);

            this.InsertUnchecked(in entry);

            this.IsDirty = true;
        }

        this.EnsureSorted();
    }

    /// <summary>
    /// Validates the path of an entry and copies it.
    /// </summary>
    private GitIndexEntry CopyEntry(in GitIndexEntry entry)
    {
        this.ValidatePath(entry.Path, 0, fromWorkingDirectory: false);

        return entry;
    }

    /// <summary>
    /// The path check for new entries: <c>.git</c> and <c>..</c> are always refused, and paths from the working directory
    /// are also checked for names that are invalid on this platform (<c>AUX</c>, <c>GIT~1</c>, ...).
    /// </summary>
    private void ValidatePath(string path, uint mode, bool fromWorkingDirectory)
    {
        var flags = GitPath.DefaultIndexPathValidation;

        if (fromWorkingDirectory)
        {
            flags |= GitPath.DefaultWorkDirectoryPathValidation;
        }

        if (path.Contains('\0') || !GitPath.PathStringIsValid(this.Owner, path, (FilePermissions)mode, flags))
        {
            throw new GitIndexException($"invalid path: '{path}'");
        }
    }

    /// <summary>
    /// Adds <paramref name="entry"/>, or overwrites the existing entry for its path and stage when
    /// <paramref name="replace"/> is set.
    /// </summary>
    /// <param name="trustPath">Use the path as given; otherwise (when ignoring case) take the case of existing entries.</param>
    /// <param name="trustMode">Use the mode as given; otherwise merge it with the existing entry (core.filemode,
    /// core.symlinks).</param>
    /// <param name="trustId">Don't check that the object exists.</param>
    /// <returns>The slot of the entry in the index.</returns>
    /// <param name="entry">The entry to add; its flags are updated.</param>
    /// <param name="replace">Whether to overwrite the existing entry for the same path and stage.</param>
    private int Insert(ref GitIndexEntry entry, bool replace, bool trustPath, bool trustMode, bool trustId)
    {
        AdjustNameMask(ref entry);

        // This entry is up to date now, and doesn't need a racy-git check
        entry.ExtendedFlags |= GitIndexEntryExtendedFlags.UpToDate;

        this.EnsureSorted();

        // Look if the path already exists, either staged, or (for a stage 0 entry) as the "ours" side of a conflict.
        this.FindExistingAndBest(in entry, out int existing, out int position, out int best);

        entry.Mode = trustMode
            ? GitIndexEntry.CreateMode(entry.Mode)
            : this.MergeMode(best, entry.Mode);

        if (!trustPath)
        {
            this.CanonicalizeDirectoryPath(ref entry, best);
        }

        // Ensure that the object exists (unless it's a submodule)
        if (!trustId && this.Owner != null && (entry.Mode & GitIndexEntry.ModeGitLink) != GitIndexEntry.ModeGitLink)
        {
            this.ValidateObject(this.Owner, in entry);
        }

        // Look for tree / blob name collisions, removing them if requested. This can move the existing entry to a
        // different position, but not to a different slot.
        if (!this.HasFileName(in entry, position, replace) || !this.HasDirectoryName(in entry, replace))
        {
            throw new GitIndexException($"'{entry.Path}' appears as both a file and a directory");
        }

        int slot;

        if (existing >= 0)
        {
            slot = existing;

            if (replace)
            {
                if (!trustPath)
                {
                    // Keep the path (and case) of the existing entry
                    ref readonly var current = ref this.slots[slot];

                    string path = current.Path;
                    byte[]? rawPath = current.RawPath;

                    entry.Path = path;
                    entry.RawPath = rawPath;
                }

                this.ReplaceUnchecked(slot, in entry);
            }
        }
        else
        {
            // The collision checks may have removed entries before the insertion point.
            this.TryFindPosition(entry.Path, entry.Stage, out position);

            slot = this.InsertAtUnchecked(position, in entry);
        }

        this.IsDirty = true;

        return slot;
    }

    /// <summary>
    /// Adjusts the path length bits of an entry's flags.
    /// </summary>
    private static void AdjustNameMask(ref GitIndexEntry entry)
    {
        int length = GitIndexPath.GetByteCount(entry.Path, entry.RawPath);

        entry.Flags = (entry.Flags & ~GitIndexEntryFlags.NameMask)
            | (GitIndexEntryFlags)Math.Min(length, (int)GitIndexEntryFlags.NameMask);
    }

    /// <summary>
    /// Finds the existing entry of the same path and stage, and the entry whose mode and case to follow.
    /// </summary>
    /// <param name="existing">The slot of the entry with the same path and stage, or -1.</param>
    /// <param name="position">The position of that entry, or where the new entry would go.</param>
    /// <param name="best">The slot of the entry whose mode and case to follow, or -1.</param>
    /// <param name="entry">The entry being added.</param>
    private void FindExistingAndBest(in GitIndexEntry entry, out int existing, out int position, out int best)
    {
        int stage = entry.Stage;

        if (this.TryFindPosition(entry.Path, stage, out position))
        {
            existing = best = this.order[position];
            return;
        }

        existing = best = -1;

        if (stage != 0)
        {
            return;
        }

        // A conflict on the path: prefer "ours" (stage 2), and fall back to the ancestor (stage 1).
        for (int i = position; i < this.count; i++)
        {
            int slot = this.order[i];
            ref readonly var other = ref this.slots[slot];

            if (GitIndexPath.Compare(entry.Path, entry.RawPath, other.Path, other.RawPath, this.IgnoreCase) != 0)
            {
                break;
            }

            best = slot;

            if (other.Stage != (int)GitIndexStage.Ancestor)
            {
                break;
            }
        }
    }

    /// <summary>
    /// Merges the mode of a new entry with the mode of an existing entry, depending on core.filemode and core.symlinks.
    /// </summary>
    private uint MergeMode(int bestSlot, uint mode)
    {
        uint? existingMode = bestSlot >= 0 ? this.slots[bestSlot].Mode : null;

        if (this.NoSymlinks && GitIndexEntry.IsRegularMode(mode)
            && existingMode is uint linkMode && GitIndexEntry.IsLinkMode(linkMode))
        {
            return linkMode;
        }

        if (this.DistrustFileMode && GitIndexEntry.IsRegularMode(mode))
        {
            return existingMode is uint fileMode && GitIndexEntry.IsRegularMode(fileMode)
                ? fileMode
                : GitIndexEntry.CreateMode(0x1B6); // 0666
        }

        return GitIndexEntry.CreateMode(mode);
    }

    /// <summary>
    /// Canonicalizes the case of a directory path: when ignoring case, gives the path the case of an existing entry, or
    /// the directories the case of the deepest existing directory.
    /// </summary>
    private void CanonicalizeDirectoryPath(ref GitIndexEntry entry, int existingSlot)
    {
        if (!this.IgnoreCase)
        {
            return;
        }

        // The path is already in the index, so its existing case is used.
        if (existingSlot >= 0)
        {
            ref readonly var existing = ref this.slots[existingSlot];

            string path = existing.Path;
            byte[]? rawPath = existing.RawPath;

            entry.Path = path;
            entry.RawPath = rawPath;
            return;
        }

        string entryPath = entry.Path;
        int separator = entryPath.LastIndexOf('/');

        if (separator < 0)
        {
            return;
        }

        int bestSlot = -1, bestLength = 0;

        // Starting at the parent directory and going up to the root, find the deepest existing directory.
        for (; bestSlot < 0 && separator >= 0; separator = entryPath.LastIndexOf('/', separator - 1))
        {
            var search = entryPath.AsSpan(0, separator + 1);

            FindInOrder(this.slots, this.order.AsSpan(0, this.count), search, (int)GitIndexStage.Any, true, out int position);

            for (; position < this.count; position++)
            {
                int slot = this.order[position];
                ref readonly var match = ref this.slots[slot];

                if (match.Stage != 0)
                {
                    // Conflicts don't contribute to canonical paths
                    continue;
                }

                if (match.Path.AsSpan().StartsWith(search, StringComparison.Ordinal))
                {
                    // Prefer an exact match
                    bestSlot = slot;
                    bestLength = search.Length;
                    break;
                }

                if (GitIndexPath.Compare(search, match.Path.AsSpan(0, Math.Min(search.Length, match.Path.Length)), true) == 0)
                {
                    // There may be an exact match further on; use this one until then.
                    if (bestSlot < 0)
                    {
                        bestSlot = slot;
                        bestLength = search.Length;
                    }
                }
                else
                {
                    break;
                }
            }

            if (separator == 0)
            {
                break;
            }
        }

        if (bestSlot >= 0)
        {
            entry.Path = string.Concat(this.slots[bestSlot].Path.AsSpan(0, bestLength), entryPath.AsSpan(bestLength));
        }
    }

    /// <summary>
    /// Checks the object of an entry: it must exist, with the type its mode implies.
    /// </summary>
    private void ValidateObject(GitRepository repo, in GitIndexEntry entry)
    {
        if (!GitOptions.StrictInputValidation)
        {
            return;
        }

        // The object type that the mode implies.
        var expectedType = entry.Mode switch
        {
            (uint)GitFileMode.Tree => GitObjectType.Tree,
            (uint)GitFileMode.Commit => GitObjectType.Commit,
            (uint)GitFileMode.Blob or (uint)GitFileMode.BlobExecutable or (uint)GitFileMode.Link => GitObjectType.Blob,
            _ => GitObjectType.Invalid
        };

        if (!repo.ObjectDatabase.TryReadHeader(in entry.Id, out _, out var actualType))
        {
            throw new GitObjectNotFoundException($"object not found - no match for id ({entry.Id})");
        }

        if (expectedType != actualType)
        {
            throw new GitInvalidObjectException("the requested type does not match the type in the ODB");
        }
    }

    /// <summary>
    /// Checks whether there are entries below the path of <paramref name="entry"/>, so that it's a directory. Removes
    /// them when <paramref name="replace"/> is set.
    /// </summary>
    /// <returns><see langword="false"/> if there are such entries and they can't be replaced.</returns>
    private bool HasFileName(in GitIndexEntry entry, int position, bool replace)
    {
        string name = entry.Path;
        int stage = entry.Stage;

        while (position < this.count)
        {
            ref readonly var other = ref this.slots[this.order[position++]];

            if (name.Length >= other.Path.Length || !other.Path.StartsWith(name, StringComparison.Ordinal))
            {
                break;
            }

            if (other.Stage != stage || other.Path[name.Length] != '/')
            {
                continue;
            }

            if (!replace)
            {
                return false;
            }

            this.RemoveAtUnchecked(--position);
        }

        return true;
    }

    /// <summary>
    /// Checks whether there are entries for the directories of the path of <paramref name="entry"/>, so that they're
    /// files. Removes them when <paramref name="replace"/> is set.
    /// </summary>
    /// <returns><see langword="false"/> if there are such entries and they can't be replaced.</returns>
    private bool HasDirectoryName(in GitIndexEntry entry, bool replace)
    {
        string name = entry.Path;
        int stage = entry.Stage;

        for (int slash = name.Length; ;)
        {
            // A leading slash isn't a directory
            slash = slash > 1 ? name.LastIndexOf('/', slash - 1) : -1;

            if (slash <= 0)
            {
                return true;
            }

            var directory = name.AsSpan(0, slash);

            if (this.TryFindPosition(directory, stage, out int position))
            {
                if (!replace)
                {
                    return false;
                }

                this.RemoveAtUnchecked(position);
                continue;
            }

            // If an entry is already in this directory, its parents can't be files either.
            for (; position < this.count; position++)
            {
                ref readonly var other = ref this.slots[this.order[position]];

                if (other.Path.Length <= slash || other.Path[slash] != '/'
                    || !other.Path.AsSpan().StartsWith(directory, StringComparison.Ordinal))
                {
                    break;
                }

                if (other.Stage == stage)
                {
                    return true;
                }
            }
        }
    }

    /// <summary>
    /// Whether the file could have changed in the same second (or nanosecond) the index was written, without its
    /// timestamp showing it.
    /// </summary>
    private bool IsRacy(in GitIndexEntry entry)
    {
        // Git special-cases submodules in the check
        if (GitIndexEntry.IsGitLinkMode(entry.Mode))
        {
            return false;
        }

        return this.IsEntryNewerThanIndex(in entry);
    }

    /// <summary>
    /// Whether the entry's file was modified in the same second (or nanosecond) as the index file, or after it.
    /// </summary>
    internal bool IsEntryNewerThanIndex(in GitIndexEntry entry)
    {
        // Without a stamp from a read index, there's no race to check for.
        if (this.Stamp.ModifiedSeconds == 0)
        {
            return false;
        }

        int indexSeconds = (int)this.Stamp.ModifiedSeconds;

        if (indexSeconds != entry.ModifiedTime.Seconds)
        {
            return indexSeconds < entry.ModifiedTime.Seconds;
        }

        return (uint)this.Stamp.ModifiedNanoseconds <= entry.ModifiedTime.Nanoseconds;
    }

    /// <summary>
    /// Sets the file size of racy entries that changed in the working directory to 0, so the next diff looks at their
    /// contents (the timestamp alone can't tell).
    /// </summary>
    private void TruncateRacilyClean()
    {
        var repo = this.Owner;

        // Without a working directory, there's nowhere to check
        if (repo?.WorkingDirectory == null)
        {
            return;
        }

        this.EnsureSorted();

        var paths = new List<string>();

        for (int position = 0; position < this.count; position++)
        {
            ref readonly var entry = ref this.slots[this.order[position]];

            if ((entry.ExtendedFlags & GitIndexEntryExtendedFlags.UpToDate) == 0 && this.IsRacy(in entry))
            {
                paths.Add(entry.Path);
            }
        }

        if (paths.Count == 0)
        {
            return;
        }

        var options = new GitDiffOptions
        {
            Flags = GitDiffOptionFlags.IncludeTypeChange
                | GitDiffOptionFlags.IgnoreSubmodules
                | GitDiffOptionFlags.DisablePathSpecMatch,
            Pathspec = paths
        };

        var diff = GitDiff.IndexToWorkDir(repo, this, options);

        foreach (var delta in diff)
        {
            // Only a stage 0 entry is smudged: there's no point in smudging a conflict
            if (this.TryFindPosition(delta.OldFile.Path, 0, out int position))
            {
                this.GetEntryForUpdate(position).FileSize = 0;
                this.IsDirty = true;
            }
        }
    }
}
