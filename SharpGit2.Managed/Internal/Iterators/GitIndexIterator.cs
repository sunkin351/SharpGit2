using SharpGit2.Managed.Index;

namespace SharpGit2.Managed.Internal;

/// <summary>
/// A snapshot of the entries, in the iterator's case order.
/// </summary>
/// <remarks>
/// The index has no directories; when trees are included, a "pseudotree" entry is returned before the first entry of
/// each directory.
/// </remarks>
internal sealed class GitIndexIterator : GitIterator
{
    private readonly GitIndexSnapshot entries;
    private int nextIndex;

    // The pseudotree entry
    private GitIndexEntry treeEntry;
    private bool skipTree;

    private GitIndexEntry? current;

    public GitIndexIterator(GitRepository? repository, GitIndex index, in GitIteratorOptions options)
        : base(GitIteratorType.Index)
    {
        this.InitCommon(repository, index, in options);

        this.entries = index.GetSnapshot(this.IgnoreCase);
        this.Init();
    }

    public override bool TryGetCurrent(out GitIndexEntry entry)
    {
        if (!this.HasBeenAccessed)
        {
            return this.Advance(out entry);
        }

        if (this.current is not { } value)
        {
            entry = default;
            return false;
        }

        entry = value;
        return true;
    }

    /// <summary>
    /// The length of the common directory of two paths, with its '/'.
    /// </summary>
    internal static int CommonDirectoryLength(string one, string two)
    {
        int separator = -1;

        for (int i = 0; i < one.Length && i < two.Length; i++)
        {
            if (one[i] == '/' && two[i] == '/')
            {
                separator = i;
            }
            else if (one[i] != two[i])
            {
                break;
            }
        }

        return separator + 1;
    }

    // Creates a pseudotree entry when the new path starts a different directory
    private bool TryCreatePseudoTree(string path)
    {
        string previousPath = this.current?.Path ?? "";

        // Is the new path in a different directory from the old one?
        int common = CommonDirectoryLength(previousPath, path);
        int separator = path.IndexOf('/', common);

        if (separator < 0)
        {
            return false;
        }

        this.treeEntry = new GitIndexEntry
        {
            Mode = (uint)GitFileMode.Tree,
            Path = path[..(separator + 1)]
        };

        return true;
    }

    // Skips the entries of the current pseudotree
    private void SkipPseudoTree()
    {
        string treePath = this.treeEntry.Path;

        while (true)
        {
            if (++this.nextIndex >= this.entries.Count)
            {
                return;
            }

            if (this.StrNCompare(treePath, this.entries[this.nextIndex].Path, treePath.Length) != 0)
            {
                break;
            }
        }

        this.skipTree = false;
    }

    public override bool Advance(out GitIndexEntry entry)
    {
        this.Flags |= GitIteratorFlags.FirstAccess;

        GitIndexEntry? found = null;

        while (true)
        {
            if (this.nextIndex >= this.entries.Count)
            {
                break;
            }

            // The pseudotree isn't expanded, so step over its entries
            if (this.skipTree)
            {
                this.SkipPseudoTree();
                continue;
            }

            ref readonly var candidate = ref this.entries[this.nextIndex];
            bool isSubmodule = GitIndexEntry.IsGitLinkMode(candidate.Mode);

            if (!this.HasStarted(candidate.Path, isSubmodule))
            {
                this.nextIndex++;
                continue;
            }

            if (this.HasEnded(candidate.Path))
            {
                break;
            }

            // Not in the path list
            if (!this.PathListNextIs(candidate.Path))
            {
                this.nextIndex++;
                continue;
            }

            // A conflict, unless conflicts are included
            if (candidate.IsConflict && (this.Flags & GitIteratorFlags.IncludeConflicts) == 0)
            {
                this.nextIndex++;
                continue;
            }

            // The next file entry; but when returning trees, its pseudotree may come first. The entry isn't passed,
            // it's returned on the next advance.
            if (this.IncludeTrees && this.TryCreatePseudoTree(candidate.Path))
            {
                // Whether to expand this pseudotree
                this.skipTree = !this.AutoExpand;
                found = this.treeEntry;
                break;
            }

            this.nextIndex++;
            found = candidate;
            break;
        }

        this.current = found;
        entry = found ?? default;
        return found != null;
    }

    public override GitIteratorResult AdvanceInto(out GitIndexEntry entry)
    {
        // The last pseudotree is checked, not the current entry
        if (!GitIndexEntry.IsDirectoryMode(this.treeEntry.Mode))
        {
            entry = default;
            return GitIteratorResult.NotADirectory;
        }

        this.skipTree = false;
        return this.Advance(out entry) ? GitIteratorResult.Entry : GitIteratorResult.Over;
    }

    public override bool AdvanceOver(out GitIndexEntry entry, out GitIteratorStatus status)
    {
        if (!this.TryGetCurrent(out var currentEntry))
        {
            entry = default;
            status = GitIteratorStatus.Normal;
            return false;
        }

        if (GitIndexEntry.IsDirectoryMode(currentEntry.Mode))
        {
            this.SkipPseudoTree();
        }

        status = GitIteratorStatus.Normal;
        return this.Advance(out entry);
    }

    public override void Reset()
    {
        this.ClearCommon();
        this.Init();
    }

    private void Init()
    {
        this.Flags &= ~GitIteratorFlags.FirstAccess;
        this.nextIndex = 0;
        this.skipTree = false;
    }
}
