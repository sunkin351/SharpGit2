using System.Diagnostics;

using Mono.Unix.Native;

using SharpGit2.Managed.Index;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Internal;

/// <summary>
/// Iterates the entries of a tree, recursively, in index order.
/// </summary>
/// <remarks>
/// Names that aren't valid UTF-8 are decoded lossily in the paths (<see cref="GitTreeEntry.FileName"/>).
/// </remarks>
internal sealed class GitTreeIterator : GitIterator
{
    // A tree entry, with the path of its parent directory.
    private sealed class Entry(GitTreeEntry treeEntry, string parentPath)
    {
        public GitTreeEntry TreeEntry { get; } = treeEntry;

        /// <summary>The path of the directory, with a trailing '/' (empty for the root).</summary>
        public string ParentPath { get; } = parentPath;

        public bool IsTree => this.TreeEntry.FileModeRaw == (FilePermissions)GitFileMode.Tree;
    }

    // A directory being walked: its entries, and the position in them.
    private sealed class Frame(GitTree tree, string path)
    {
        public GitTree Tree { get; } = tree;

        public string Path { get; } = path;

        public List<Entry> Entries { get; } = [];

        public bool Sorted;

        public Entry? Current;

        public int NextIndex;
    }

    private readonly GitTree root;
    private readonly List<Frame> frames = [];
    private GitIndexEntry entry;

    public GitTreeIterator(GitTree tree, in GitIteratorOptions options)
        : base(GitIteratorType.Tree)
    {
        this.InitCommon(tree.Repository, null, in options);
        this.root = tree;
        this.Init();
    }

    private Frame? CurrentFrame => this.frames.Count > 0 ? this.frames[^1] : null;

    private Frame? ParentFrame => this.frames.Count > 1 ? this.frames[^2] : null;

    // Compares two entries by name, with a directory counting as if it had a trailing '/'.
    private static int CompareEntries(Entry a, Entry b, bool ignoreCase)
    {
        string nameA = a.TreeEntry.FileName, nameB = b.TreeEntry.FileName;
        int length = Math.Min(nameA.Length, nameB.Length);

        int cmp = StrNCompare(nameA, nameB, length, ignoreCase);

        if (cmp != 0)
        {
            return cmp;
        }

        char c1 = length < nameA.Length ? nameA[length] : a.IsTree ? '/' : '\0';
        char c2 = length < nameB.Length ? nameB[length] : b.IsTree ? '/' : '\0';

        return c1.CompareTo(c2);
    }

    // Sort order for case-insensitive walks.
    private static int SortIgnoreCase(Entry a, Entry b)
    {
        int c = CompareEntries(a, b, true);

        // Stabilize the order of names that are (case-insensitively) the same: the parent path (case-sensitively),
        // then the name case-sensitively.
        if (c == 0 && !ReferenceEquals(a.ParentPath, b.ParentPath))
        {
            c = string.CompareOrdinal(a.ParentPath, b.ParentPath);
        }

        if (c == 0)
        {
            c = CompareEntries(a, b, false);
        }

        return c;
    }

    // The path of an entry: its parent path and file name.
    private static string ComputePath(Entry entry)
    {
        string path = entry.ParentPath + entry.TreeEntry.FileName;

        return entry.IsTree ? path + "/" : path;
    }

    // Sets up a frame for a tree, given the entry it came from.
    private Frame InitFrame(GitTree tree, Entry? frameEntry)
    {
        var frame = new Frame(tree, frameEntry != null ? ComputePath(frameEntry) : "");

        for (int i = 0; i < tree.EntryCount; i++)
        {
            frame.Entries.Add(new Entry(tree[i], frame.Path));
        }

        // Trees are sorted case-sensitively; a case-insensitive walk sorts them again
        frame.Sorted = !this.IgnoreCase;

        this.frames.Add(frame);
        return frame;
    }

    // Merges the entries of case-insensitively equal directories into this frame.
    private void PushNeighbors(Frame parentFrame, Frame frame, string fileName)
    {
        while (parentFrame.NextIndex < parentFrame.Entries.Count)
        {
            var neighbor = parentFrame.Entries[parentFrame.NextIndex];

            if (GitIndexPath.Compare(fileName, neighbor.TreeEntry.FileName, true) != 0)
            {
                break;
            }

            // Only directories are merged; a blob with the same name is not treated as a directory.
            if (!neighbor.IsTree)
            {
                break;
            }

            var tree = this.Repository!.Objects.LookupTree(in neighbor.TreeEntry.ObjectId);
            string path = ComputePath(neighbor);

            for (int i = 0; i < tree.EntryCount; i++)
            {
                frame.Entries.Add(new Entry(tree[i], path));
            }

            parentFrame.NextIndex++;
        }
    }

    // Pushes a frame for a directory entry.
    private void PushFrame(Entry entry)
    {
        var tree = this.Repository!.Objects.LookupTree(in entry.TreeEntry.ObjectId);
        var frame = this.InitFrame(tree, entry);

        if (this.IgnoreCase)
        {
            this.PushNeighbors(this.ParentFrame!, frame, entry.TreeEntry.FileName);
        }
    }

    public override bool TryGetCurrent(out GitIndexEntry entry)
    {
        if (!this.HasBeenAccessed)
        {
            return this.Advance(out entry);
        }

        if (this.frames.Count == 0)
        {
            entry = default;
            return false;
        }

        entry = this.entry;
        return true;
    }

    // Makes the entry the current one of the frame.
    private void SetCurrent(Frame frame, Entry treeEntry, string path)
    {
        frame.Current = treeEntry;

        this.entry = new GitIndexEntry
        {
            Mode = (uint)treeEntry.TreeEntry.FileModeRaw,
            Path = path,
            Id = treeEntry.TreeEntry.ObjectId
        };
    }

    public override bool Advance(out GitIndexEntry entry)
    {
        this.Flags |= GitIteratorFlags.FirstAccess;

        // Examine the tree entries until finding the next one to return
        while (true)
        {
            var frame = this.CurrentFrame;

            if (frame == null)
            {
                entry = default;
                return false;
            }

            // No more entries in this frame: pop it
            if (frame.NextIndex == frame.Entries.Count)
            {
                this.frames.RemoveAt(this.frames.Count - 1);
                continue;
            }

            // The contents of case-insensitively equal directories may have been merged: sort now.
            if (frame.NextIndex == 0 && !frame.Sorted)
            {
                // Sorting is stable, so equal names keep their order.
                var sorted = frame.Entries.OrderBy(static e => e, Comparer<Entry>.Create(SortIgnoreCase)).ToList();
                frame.Entries.Clear();
                frame.Entries.AddRange(sorted);
                frame.Sorted = true;
            }

            var previous = frame.Current;
            var treeEntry = frame.Entries[frame.NextIndex];
            frame.NextIndex++;

            // There can be collisions when ignoring case ("A/a" and "a/A"): squash one seen already
            if (this.IgnoreCase && previous != null && CompareEntries(previous, treeEntry, true) == 0)
            {
                continue;
            }

            string path = ComputePath(treeEntry);

            // Before the start: skip
            if (!this.HasStarted(path, false))
            {
                continue;
            }

            // After the end: stop
            if (this.HasEnded(path))
            {
                entry = default;
                return false;
            }

            // Not in the path list: skip
            if (!this.PathListNextIs(path))
            {
                continue;
            }

            bool isTree = treeEntry.IsTree;

            // A tree that isn't returned: when expanding, push it and return its first child
            if (isTree && !this.IncludeTrees)
            {
                if (this.AutoExpand)
                {
                    this.PushFrame(treeEntry);
                }

                continue;
            }

            this.SetCurrent(frame, treeEntry, path);

            // When expanding, push the tree so the next advance goes into it
            if (isTree && this.AutoExpand)
            {
                this.PushFrame(treeEntry);
            }

            entry = this.entry;
            return true;
        }
    }

    public override GitIteratorResult AdvanceInto(out GitIndexEntry entry)
    {
        entry = default;

        var frame = this.CurrentFrame;

        if (frame == null)
        {
            return GitIteratorResult.Over;
        }

        var previous = frame.Current;

        // With auto-expansion, the directory's frame was pushed already (and has no current entry yet)
        Debug.Assert(this.AutoExpand ^ (previous != null));

        if (previous != null)
        {
            if (!previous.IsTree)
            {
                return GitIteratorResult.NotADirectory;
            }

            this.PushFrame(previous);
        }

        // Inside the directory, advance finds the first entry
        return this.Advance(out entry) ? GitIteratorResult.Entry : GitIteratorResult.Over;
    }

    public override bool AdvanceOver(out GitIndexEntry entry, out GitIteratorStatus status)
    {
        status = GitIteratorStatus.Normal;
        return this.Advance(out entry);
    }

    public override void Reset()
    {
        this.frames.Clear();
        this.ClearCommon();
        this.Init();
    }

    private void Init()
    {
        this.InitFrame(this.root, null);
        this.Flags &= ~GitIteratorFlags.FirstAccess;
    }

    /// <summary>
    /// The tree entry of the current item.
    /// </summary>
    public GitTreeEntry CurrentTreeEntry => this.CurrentFrame!.Current!.TreeEntry;

    /// <summary>
    /// The tree <paramref name="depth"/> levels up from the current frame (0 for the current one).
    /// </summary>
    public GitTree GetCurrentParentTree(int depth)
    {
        Debug.Assert(depth < this.frames.Count);

        return this.frames[this.frames.Count - depth - 1].Tree;
    }
}
