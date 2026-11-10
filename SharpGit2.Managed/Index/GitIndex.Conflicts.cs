using JetBrains.Annotations;

namespace SharpGit2.Managed.Index;

/// <summary>
/// The conflicting sides of a path: the entries at stages 1 (ancestor), 2 (ours) and 3 (theirs). A side that
/// doesn't exist is <see langword="null"/>.
/// </summary>
[PublicAPI]
public readonly record struct GitIndexConflict(GitIndexEntry? Ancestor, GitIndexEntry? Ours, GitIndexEntry? Theirs)
{
    /// <summary>The path of the conflict (of the first side that exists).</summary>
    public string Path => (this.Ancestor ?? this.Ours ?? this.Theirs)?.Path ?? "";
}

// Conflicts: adding, looking up, removing and enumerating the sides of a conflict.
public sealed partial class GitIndex
{
    /// <summary>
    /// Adds the sides of a conflict, replacing the stage 0 entry of their paths. The stages of the entries are set from
    /// their position (1, 2 and 3).
    /// </summary>
    /// <remarks>
    /// The entries are added like <see cref="Add"/>: when the index belongs to a repository, their objects must exist.
    /// </remarks>
    /// <exception cref="GitIndexException">An entry has an invalid mode or path.</exception>
    public void AddConflict(GitIndexEntry? ancestor, GitIndexEntry? ours, GitIndexEntry? theirs)
    {
        Span<GitIndexEntry> entries = new GitIndexEntry[3];
        Span<bool> present = [ancestor.HasValue, ours.HasValue, theirs.HasValue];

        for (int i = 0; i < 3; i++)
        {
            var source = i switch { 0 => ancestor, 1 => ours, _ => theirs };

            if (source is GitIndexEntry entry)
            {
                ArgumentNullException.ThrowIfNull(entry.Path, i switch { 0 => nameof(ancestor), 1 => nameof(ours), _ => nameof(theirs) });

                entries[i] = this.CopyEntry(in entry);
            }
        }

        // Validate the entries
        for (int i = 0; i < 3; i++)
        {
            if (present[i] && !GitIndexEntry.IsValidMode(entries[i].Mode))
            {
                throw new GitIndexException($"invalid filemode for stage {i + 1} entry");
            }
        }

        // Remove the existing index entries for each path
        for (int i = 0; i < 3; i++)
        {
            if (present[i])
            {
                this.Remove(entries[i].Path, 0);
            }
        }

        // Add the conflict entries
        for (int i = 0; i < 3; i++)
        {
            if (!present[i])
            {
                continue;
            }

            // Make sure the stage is correct
            entries[i].Stage = i + 1;

            this.Insert(ref entries[i], true, trustPath: true, trustMode: true, trustId: false);
        }
    }

    /// <summary>
    /// Gets the sides of the conflict on <paramref name="path"/>.
    /// </summary>
    /// <returns><see langword="false"/> if the path isn't conflicted.</returns>
    public bool TryGetConflict(string path, out GitIndexConflict conflict)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (!this.TryFind(path, out int position))
        {
            conflict = default;
            return false;
        }

        // Read right away, so the arrays don't need to be shared like a snapshot's.
        var view = new GitIndexSnapshot(this.slots, this.order, this.count, this.IgnoreCase);

        return GetConflictAt(view, position, out conflict) > 0;
    }

    /// <summary>
    /// Removes the conflict entries (stages 1 to 3) of <paramref name="path"/>. A stage 0 entry is kept.
    /// </summary>
    /// <returns><see langword="false"/> if the path isn't in the index.</returns>
    public bool RemoveConflict(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return this.RemoveConflicts(path);
    }

    /// <summary>
    /// Removes all conflict entries.
    /// </summary>
    public void CleanupConflicts()
    {
        this.RemoveConflicts(null);
    }

    /// <summary>
    /// Enumerates the conflicts. Like enumerating the entries, this works on a snapshot: changes made while enumerating
    /// aren't seen.
    /// </summary>
    public IEnumerable<GitIndexConflict> EnumerateConflicts()
    {
        return EnumerateConflicts(this.GetSnapshot());

        static IEnumerable<GitIndexConflict> EnumerateConflicts(GitIndexSnapshot snapshot)
        {
            int position = 0;

            while (position < snapshot.Count)
            {
                if (snapshot[position].IsConflict)
                {
                    position += GetConflictAt(snapshot, position, out var conflict);

                    yield return conflict;
                }
                else
                {
                    position++;
                }
            }
        }
    }

    /// <summary>
    /// Collects the conflict entries of the path at <paramref name="position"/>.
    /// </summary>
    /// <returns>The number of conflict entries found.</returns>
    private static int GetConflictAt(GitIndexSnapshot snapshot, int position, out GitIndexConflict conflict)
    {
        GitIndexEntry? ancestor = null, ours = null, theirs = null;
        int found = 0;

        for (int i = position; i < snapshot.Count; i++)
        {
            ref readonly var entry = ref snapshot[i];

            if (i > position)
            {
                ref readonly var previous = ref snapshot[i - 1];

                if (GitIndexPath.Compare(entry.Path, entry.RawPath, previous.Path, previous.RawPath, snapshot.IgnoreCase) != 0)
                {
                    break;
                }
            }

            switch (entry.Stage)
            {
                case (int)GitIndexStage.Theirs:
                    theirs = entry;
                    found++;
                    break;
                case (int)GitIndexStage.Ours:
                    ours = entry;
                    found++;
                    break;
                case (int)GitIndexStage.Ancestor:
                    ancestor = entry;
                    found++;
                    break;
            }
        }

        conflict = new GitIndexConflict(ancestor, ours, theirs);
        return found;
    }

    /// <summary>
    /// Removes the conflict entries of <paramref name="path"/>, or of every path.
    /// </summary>
    private bool RemoveConflicts(string? path)
    {
        int position = 0;

        if (path != null && !this.TryFind(path, out position))
        {
            return false;
        }

        while (position < this.count)
        {
            ref readonly var entry = ref this.slots[this.order[position]];

            if (path != null && GitIndexPath.Compare(path, entry.Path, entry.RawPath, this.IgnoreCase) != 0)
            {
                break;
            }

            if (entry.Stage == 0)
            {
                position++;
                continue;
            }

            this.RemoveAtUnchecked(position);
        }

        return true;
    }

    /// <summary>
    /// Records the conflict on <paramref name="path"/> as resolve-undo data, and removes it. Does nothing if the path
    /// isn't conflicted.
    /// </summary>
    internal void ConflictToReuc(string path)
    {
        if (!this.TryGetConflict(path, out var conflict))
        {
            return;
        }

        this.AddReuc(
            path,
            conflict.Ancestor?.Mode ?? 0, conflict.Ancestor?.Id ?? default,
            conflict.Ours?.Mode ?? 0, conflict.Ours?.Id ?? default,
            conflict.Theirs?.Mode ?? 0, conflict.Theirs?.Id ?? default);

        this.RemoveConflict(path);
    }
}
