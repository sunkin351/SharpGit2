using JetBrains.Annotations;

namespace SharpGit2.Managed.Index;

/// <summary>
/// What to do with a path that a bulk index operation matched.
/// </summary>
[PublicAPI]
public enum GitIndexMatchResult
{
    /// <summary>Apply the operation to the path.</summary>
    Apply = 0,

    /// <summary>Leave the path alone, and go on with the next one.</summary>
    Skip = 1,

    /// <summary>Stop the operation; the paths done so far stay done.</summary>
    Stop = -1
}

/// <summary>
/// Called for each path a bulk index operation is about to change.
/// </summary>
/// <param name="path">The path in the index (or the working directory).</param>
/// <param name="matchedPathspec">The pattern of the pathspec that matched, or <see langword="null"/> without a
/// pathspec.</param>
[PublicAPI]
public delegate GitIndexMatchResult GitIndexMatchedPathCallback(string path, string? matchedPathspec);

// Bulk operations: removing entries, and reading another index into this one.
public sealed partial class GitIndex
{
    /// <summary>
    /// Removes the entries matching <paramref name="pathspec"/>, like <c>git rm --cached</c>. Their conflicts move to the
    /// resolve-undo data. The working directory isn't touched.
    /// </summary>
    /// <param name="pathspec">The paths to remove, or an empty pathspec for all of them.</param>
    /// <param name="callback">Called before each removal, to skip paths or stop.</param>
    /// <returns><see langword="false"/> if the callback stopped the operation.</returns>
    public bool RemoveAll(GitPathspec? pathspec = null, GitIndexMatchedPathCallback? callback = null)
    {
        return this.ApplyToAll(pathspec ?? new GitPathspec(), callback);
    }

    /// <summary>
    /// Removes each entry the pathspec matches, asking the callback about each one first.
    /// </summary>
    private bool ApplyToAll(GitPathspec pathspec, GitIndexMatchedPathCallback? callback)
    {
        this.EnsureSorted();

        for (int i = 0; i < this.count; ++i)
        {
            string path = this.slots[this.order[i]].Path;

            // Check whether the path matches
            if (!pathspec.Match(path, false, this.IgnoreCase, out string? match, out _))
            {
                continue;
            }

            // Notify, if requested
            switch (callback?.Invoke(path, match) ?? GitIndexMatchResult.Apply)
            {
                case GitIndexMatchResult.Skip:
                    continue;
                case GitIndexMatchResult.Stop:
                    return false;
            }

            this.RemoveByPath(path);

            // Back up, as the next entry moved into this position. Removing the stage 0 entry and the conflict of the path always
            // removes this entry, but don't loop forever if it somehow stayed.
            if (i >= this.count || this.slots[this.order[i]].Path != path)
            {
                i--;
            }
        }

        return true;
    }

    /// <summary>
    /// Makes this index contain the entries of <paramref name="source"/>.
    /// </summary>
    /// <remarks>
    /// An entry whose path, stage, mode and id didn't change keeps its stat data, so it isn't seen as modified; other
    /// entries come over without stat data (only the id, mode and flags), so racy entries are looked at again. The tree
    /// cache is kept where the entries didn't change. The resolve-undo and conflict name data is cleared.
    /// </remarks>
    public void ReadIndex(GitIndex source)
    {
        ArgumentNullException.ThrowIfNull(source);

        // Both sides in case-sensitive order, conflicts included.
        var oldEntries = this.GetCaseSensitiveView();
        var newEntries = source.GetCaseSensitiveView();

        var result = new List<GitIndexEntry>(newEntries.Count);
        var removed = new List<string>();

        int oldPosition = 0, newPosition = 0;

        while (oldPosition < oldEntries.Count || newPosition < newEntries.Count)
        {
            int diff;

            if (oldPosition < oldEntries.Count && newPosition < newEntries.Count)
            {
                diff = GitIndexEntryComparer.Compare(in oldEntries[oldPosition], in newEntries[newPosition], false);
            }
            else
            {
                diff = oldPosition < oldEntries.Count ? -1 : 1;
            }

            bool hasDuplicate = false, hasRemoval = false;

            if (diff < 0)
            {
                removed.Add(oldEntries[oldPosition].Path);
                hasRemoval = true;
            }
            else if (diff > 0)
            {
                hasDuplicate = true;
            }
            else
            {
                ref readonly var oldEntry = ref oldEntries[oldPosition];
                ref readonly var newEntry = ref newEntries[newPosition];

                // Same path and stage: keep the old entry (and its stat data) when the id and mode are the same.
                if (GitObjectID.Equals(in oldEntry.Id, in newEntry.Id) && oldEntry.Mode == newEntry.Mode)
                {
                    result.Add(oldEntry);
                }
                else
                {
                    hasDuplicate = true;
                    hasRemoval = true;
                    removed.Add(oldEntry.Path);
                }
            }

            if (hasDuplicate)
            {
                ref readonly var newEntry = ref newEntries[newPosition];

                result.Add(this.CopyEntryWithoutCache(in newEntry));

                // Invalidate the new path in the tree cache (for its parent trees)
                if (!hasRemoval)
                {
                    this.Tree?.InvalidatePath(newEntry.Path);
                }
            }

            if (diff <= 0)
            {
                oldPosition++;
            }

            if (diff >= 0)
            {
                newPosition++;
            }
        }

        this.ClearNames();
        this.ClearReuc();

        this.ClearEntries();
        this.ReserveEntries(result.Count);

        foreach (var entry in result)
        {
            this.InsertUnchecked(in entry);
        }

        this.EnsureSorted();

        if (this.Tree != null)
        {
            foreach (string path in removed)
            {
                this.Tree.InvalidatePath(path);
            }
        }

        // The entries are no longer known to be up to date, so they're checked again.
        for (int i = 0; i < this.count; i++)
        {
            this.slots[this.order[i]].ExtendedFlags &= ~GitIndexEntryExtendedFlags.UpToDate;
        }

        this.IsDirty = true;
    }

    /// <summary>
    /// Copies an entry without its stat data, after validating its path. Only the id, mode and flags are copied, and
    /// only the extended flags that are stored.
    /// </summary>
    private GitIndexEntry CopyEntryWithoutCache(in GitIndexEntry source)
    {
        this.ValidatePath(source.Path, 0, fromWorkingDirectory: false);

        var entry = new GitIndexEntry
        {
            Path = source.Path,
            Id = source.Id,
            Mode = source.Mode,
            Flags = source.Flags,
            ExtendedFlags = source.ExtendedFlags & GitIndexEntryExtendedFlags.OnDiskFlags
        };

        entry.RawPath = source.RawPath;

        AdjustNameMask(ref entry);
        return entry;
    }
}
