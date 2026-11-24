using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Blame;

/// <summary>
/// The history walk, from git's blame. The origins aren't reference counted; the garbage collector frees them.
/// </summary>
public sealed partial class GitBlame
{
    // The largest blob size the diff accepts
    private const long XDiffMaxSize = 1024L * 1024 * 1023;

    /// <summary>One blob in a commit that is being suspected.</summary>
    private sealed class Origin(GitCommit commit, GitBlob blob, string path)
    {
        public GitCommit Commit { get; } = commit;

        public GitBlob Blob { get; } = blob;

        public string Path { get; } = path;

        // Fills the origin's blob: the content, read once
        public byte[] Data => field ??= ReadAll(this.Blob);
    }

    /// <summary>
    /// A group of lines; it can be split as blame passes to the parents. The entries form a list sorted by the line
    /// number in the final file. All line numbers are 0-based.
    /// </summary>
    private sealed class Entry
    {
        public Entry? Prev;
        public Entry? Next;

        /// <summary>Where this group starts in the final image.</summary>
        public int Lno;

        /// <summary>How many lines this group has.</summary>
        public int NumLines;

        /// <summary>The commit that brought this group into the final image (null when a split has none).</summary>
        public Origin Suspect = null!;

        /// <summary>Whether the suspect is truly guilty (false while it's not known if the group came from a parent).</summary>
        public bool Guilty;

        /// <summary>Where this group starts in the suspect's file.</summary>
        public int SLno;

        /// <summary>Whether this entry was tracked to a boundary commit.</summary>
        public bool IsBoundary;

        public Entry Clone() => (Entry)this.MemberwiseClone();
    }

    private static byte[] ReadAll(GitBlob blob)
    {
        if (blob.TryGetSpan(out var span))
        {
            return span.ToArray();
        }

        using var stream = blob.GetContentStream();
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    // The origin of a path in a commit, or null when the commit has no blob there
    private static Origin? MakeOrigin(GitCommit commit, string path)
    {
        if (!commit.GetTree().TryGetEntryByPath(path, out GitTreeEntry? entry) || entry.Type != GitObjectType.Blob)
        {
            return null;
        }

        var blob = commit.Repository.Objects.LookupBlob(in entry.Oid);
        return new Origin(commit, blob, path);
    }

    // Returns the origin of a path in a commit. A new origin is made each time, which is the same as reusing one:
    // suspects are compared by commit and path
    private Origin? GetOrigin(GitCommit commit, string path) => MakeOrigin(commit, path);

    private static bool SameSuspect(Origin a, Origin b) =>
        ReferenceEquals(a, b) || (a.Commit.Oid.Equals(b.Commit.Oid) && string.Equals(a.Path, b.Path, StringComparison.Ordinal));

    // The line after the last one the target is suspected for
    private bool FindLastInTarget(Origin target, out int lastInTarget)
    {
        bool found = false;
        lastInTarget = 0;

        for (var e = this.ent; e != null; e = e.Next)
        {
            if (e.Guilty || !SameSuspect(e.Suspect, target))
            {
                continue;
            }

            if (lastInTarget < e.SLno + e.NumLines)
            {
                found = true;
                lastInTarget = e.SLno + e.NumLines;
            }
        }

        return found;
    }

    /// <summary>
    /// Splits an entry where it overlaps a range of lines that came from the parent. The entry is split into up to
    /// three parts: before the chunk, the chunk to be blamed on the parent, and after it. A part that isn't there has a
    /// null suspect.
    /// </summary>
    private static void SplitOverlap(Span<Entry?> split, Entry e, int tlno, int plno, int same, Origin parent)
    {
        int chunkEndLno;
        var middle = new Entry();

        if (e.SLno < tlno)
        {
            // A part before the chunk isn't blamed on the parent
            split[0] = new Entry { Suspect = e.Suspect, Lno = e.Lno, SLno = e.SLno, NumLines = tlno - e.SLno };
            middle.Lno = e.Lno + tlno - e.SLno;
            middle.SLno = plno;
        }
        else
        {
            middle.Lno = e.Lno;
            middle.SLno = plno + (e.SLno - tlno);
        }

        if (same < e.SLno + e.NumLines)
        {
            // A part after the chunk isn't blamed on the parent
            var post = new Entry
            {
                Suspect = e.Suspect,
                Lno = e.Lno + (same - e.SLno),
                SLno = e.SLno + (same - e.SLno),
                NumLines = e.SLno + e.NumLines - same
            };

            split[2] = post;
            chunkEndLno = post.Lno;
        }
        else
        {
            chunkEndLno = e.Lno + e.NumLines;
        }

        middle.NumLines = chunkEndLno - middle.Lno;

        // If nothing is left to blame on the parent, don't split
        if (middle.NumLines < 1)
        {
            return;
        }

        middle.Suspect = parent;
        split[1] = middle;
    }

    // Link a new entry into the scoreboard
    private void AddBlameEntry(Entry e)
    {
        Entry? prev = null;

        for (var current = this.ent; current != null && current.Lno < e.Lno; current = current.Next)
        {
            prev = current;
        }

        // prev, when not null, is the last entry below e
        e.Prev = prev;

        if (prev != null)
        {
            e.Next = prev.Next;
            prev.Next = e;
        }
        else
        {
            e.Next = this.ent;
            this.ent = e;
        }

        if (e.Next != null)
        {
            e.Next.Prev = e;
        }
    }

    // Copy src into dst, which stays where it is in the list
    private static void DupEntry(Entry dst, Entry src)
    {
        dst.Lno = src.Lno;
        dst.NumLines = src.NumLines;
        dst.Suspect = src.Suspect;
        dst.Guilty = src.Guilty;
        dst.SLno = src.SLno;
        dst.IsBoundary = src.IsBoundary;
    }

    // Adjust the scoreboard to the parts that splitting e made
    private void SplitBlame(ReadOnlySpan<Entry?> split, Entry e)
    {
        if (split[0] != null && split[2] != null)
        {
            // The first part reuses the storage of e, then the last part and the middle part (the parent's)
            DupEntry(e, split[0]!);
            this.AddBlameEntry(split[2]!.Clone());
            this.AddBlameEntry(split[1]!.Clone());
        }
        else if (split[0] == null && split[2] == null)
        {
            // The parent covers the whole area: e's storage is reused for the parent's entry
            DupEntry(e, split[1]!);
        }
        else if (split[0] != null)
        {
            // me and then parent
            DupEntry(e, split[0]!);
            this.AddBlameEntry(split[1]!.Clone());
        }
        else
        {
            // parent and then me
            DupEntry(e, split[1]!);
            this.AddBlameEntry(split[2]!.Clone());
        }
    }

    // e is known to overlap the patch hunk; split it and pass its blame to the parent
    private void BlameOverlap(Entry e, int tlno, int plno, int same, Origin parent)
    {
        Span<Entry?> split = new Entry?[3];

        SplitOverlap(split, e, tlno, plno, same, parent);

        if (split[1] != null)
        {
            this.SplitBlame(split, e);
        }
    }

    // One hunk of the patch between the target and its parent; passes the overlapping part to the parent
    private void BlameChunk(int tlno, int plno, int same, Origin target, Origin parent)
    {
        for (var e = this.ent; e != null; e = e.Next)
        {
            if (e.Guilty || !SameSuspect(e.Suspect, target))
            {
                continue;
            }

            if (same <= e.SLno)
            {
                continue;
            }

            if (tlno < e.SLno + e.NumLines)
            {
                this.BlameOverlap(e, tlno, plno, same, parent);
            }
        }
    }

    // Don't diff the common tail (in 1 KB blocks), but keep the line it ends in
    private static void TrimCommonTail(ref ReadOnlySpan<byte> a, ref ReadOnlySpan<byte> b)
    {
        const int Block = 1024;
        int trimmed = 0, recovered = 0;
        int smaller = Math.Min(a.Length, b.Length);

        while (Block + trimmed <= smaller
               && a.Slice(a.Length - trimmed - Block, Block).SequenceEqual(b.Slice(b.Length - trimmed - Block, Block)))
        {
            trimmed += Block;
        }

        var tail = a[(a.Length - trimmed)..];

        while (recovered < trimmed)
        {
            if (tail[recovered++] == (byte)'\n')
            {
                break;
            }
        }

        a = a[..(a.Length - (trimmed - recovered))];
        b = b[..(b.Length - (trimmed - recovered))];
    }

    private sealed class NoEmitCallbacks : XDiff.IEmitCallbacks<byte>
    {
        public static readonly NoEmitCallbacks Instance = new();

        public void EmitLine(XDiff.EmitLineType lineType, ReadOnlySpan<byte> line)
        {
        }
    }

    // Passes the blame to the parent, using the diff's hunks
    private bool PassBlameToParent(Origin target, Origin parent)
    {
        if (!this.FindLastInTarget(target, out int lastInTarget))
        {
            // nothing remains for this target
            return false;
        }

        ReadOnlySpan<byte> fileP = parent.Data, fileO = target.Data;

        TrimCommonTail(ref fileP, ref fileO);

        if (fileP.Length > XDiffMaxSize || fileO.Length > XDiffMaxSize)
        {
            throw new GitException("file too large to blame");
        }

        int tlno = 0, plno = 0;

        var config = new XDiff.EmitConfiguration<byte>
        {
            HunkFunc = (startA, countA, startB, countB, _) =>
            {
                this.BlameChunk(tlno, plno, startB, target, parent);
                plno = startA + countA;
                tlno = startB + countB;
            }
        };

        var flags = (this.options.Flags & GitBlameFlags.IgnoreWhitespace) != 0 ? XDiffFlags.IgnoreWhitespace : 0;

        XDiff.RunDiff(fileP, fileO, flags, config, NoEmitCallbacks.Instance);

        // The rest (anything after tlno) is the same as the parent
        this.BlameChunk(tlno, plno, lastInTarget, target, parent);

        return true;
    }

    // The parent's origin of the file, following a rename
    private Origin? FindOrigin(GitCommit parent, Origin origin)
    {
        Origin? porigin = null;

        // Get the trees of this commit and its parent
        var otree = origin.Commit.GetTree();
        var ptree = parent.GetTree();

        // Check to see if the files we're interested in have changed
        var diffOptions = new GitDiffOptions
        {
            ContextLines = 0,
            Flags = GitDiffOptionFlags.SkipBinaryCheck,
            Pathspec = [.. this.paths]
        };

        var diff = GitDiff.TreeToTree(this.repository, ptree, otree, diffOptions);

        if (diff.Count == 0)
        {
            // No changes; copy data
            return this.GetOrigin(parent, origin.Path);
        }

        // Diff the two trees in full, letting the diff find renames
        diffOptions.Pathspec = null;
        diff = GitDiff.TreeToTree(this.repository, ptree, otree, diffOptions);
        diff.FindSimilar(new GitDiffFindOptions { Flags = GitDiffFindFlags.FindRenames });

        // Find one that matches
        foreach (var delta in diff)
        {
            if (!this.paths.Contains(delta.NewFile.Path))
            {
                continue;
            }

            this.paths.Add(delta.OldFile.Path);

            // A parent without the file (it was added here) leaves the last origin found
            if (MakeOrigin(parent, delta.OldFile.Path) is { } found)
            {
                porigin = found;
            }
        }

        return porigin;
    }

    // Identical blobs: every line the origin is suspected for is attributed to the parent
    private void PassWholeBlame(Origin origin, Origin porigin)
    {
        for (var e = this.ent; e != null; e = e.Next)
        {
            if (SameSuspect(e.Suspect, origin))
            {
                e.Suspect = porigin;
            }
        }
    }

    // Passes the blame of the suspects to the parent
    private void PassBlame(Origin origin, GitBlameFlags flags)
    {
        var commit = origin.Commit;
        int numParents = commit.Parents.Length;

        if (this.options.OldestCommit is { } oldest && commit.Oid.Equals(oldest))
        {
            // Stop at the oldest specified commit
            numParents = 0;
        }
        else if ((flags & GitBlameFlags.FirstParent) != 0 && numParents > 1)
        {
            // Limit the search to the first parent
            numParents = 1;
        }

        if (numParents == 0)
        {
            this.options.OldestCommit = commit.Oid;
            return;
        }

        var sgOrigin = new Origin?[numParents];

        for (int i = 0; i < numParents; i++)
        {
            var porigin = this.FindOrigin(commit.GetParent(i), origin);

            if (porigin == null)
            {
                continue;
            }

            if (porigin.Blob.Oid.Equals(origin.Blob.Oid))
            {
                this.PassWholeBlame(origin, porigin);
                return;
            }

            bool same = false;

            for (int j = 0; j < i; j++)
            {
                if (sgOrigin[j] is { } other && other.Blob.Oid.Equals(porigin.Blob.Oid))
                {
                    same = true;
                    break;
                }
            }

            if (!same)
            {
                sgOrigin[i] = porigin;
            }
        }

        // Standard blame
        foreach (var porigin in sgOrigin)
        {
            if (porigin == null)
            {
                continue;
            }

            if (!this.PassBlameToParent(origin, porigin))
            {
                return;
            }
        }

        // TODO: find moves and copies in the parents' files
    }

    // coalesce: merge neighbouring entries from contiguous lines of the same origin
    private void Coalesce()
    {
        Entry? next;

        for (var e = this.ent; e != null && (next = e.Next) != null; e = next)
        {
            if (SameSuspect(e.Suspect, next.Suspect) && e.Guilty == next.Guilty && e.SLno + e.NumLines == next.SLno)
            {
                e.NumLines += next.NumLines;
                e.Next = next.Next;

                if (e.Next != null)
                {
                    e.Next.Prev = e;
                }

                // again
                next = e;
            }
        }
    }

    // Blame behaves like git's blame here
    private void LikeGit(GitBlameFlags flags)
    {
        while (true)
        {
            // Find a suspect to break down
            Origin? suspect = null;

            for (var e = this.ent; suspect == null && e != null; e = e.Next)
            {
                if (!e.Guilty)
                {
                    suspect = e.Suspect;
                }
            }

            if (suspect == null)
            {
                break;
            }

            this.PassBlame(suspect, flags);

            // Take responsibility for the remaining entries
            for (var e = this.ent; e != null; e = e.Next)
            {
                if (SameSuspect(e.Suspect, suspect))
                {
                    e.Guilty = true;
                    e.IsBoundary = this.options.OldestCommit is { } oldest && suspect.Commit.Oid.Equals(oldest);
                }
            }
        }

        this.Coalesce();
    }
}
