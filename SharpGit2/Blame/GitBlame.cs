using SharpGit2.Managed.Diff;

namespace SharpGit2.Managed.Blame;

/// <summary>
/// Which commit last changed each line of a file (an "annotated history"), as hunks of consecutive lines. The history
/// walk is <see cref="LikeGit"/>.
/// </summary>
public sealed partial class GitBlame
{
    private readonly GitRepository repository;
    private readonly string path;
    private readonly GitBlameOptions options;
    private readonly GitMailmap? mailmap;

    // The hunks, sorted by their final start line
    private readonly List<GitBlameHunk> hunks = [];

    // The lines of the blamed file, as (offset, length) in finalBuffer; empty for a buffer blame
    private readonly List<(int Start, int Length)> lines = [];

    // All the paths the file had
    private readonly SortedSet<string> paths = new(StringComparer.Ordinal);

    private GitBlob? finalBlob;
    private byte[] finalBuffer = [];

    // The scoreboard
    private GitCommit? final;
    private Entry? ent;
    private int numLines;

    // Buffer blaming
    private int currentDiffLine;
    private GitBlameHunk? currentHunk;

    private GitBlame(GitRepository repository, GitBlameOptions options, string path)
    {
        this.repository = repository;
        this.options = options;
        this.path = path;
        this.paths.Add(path);

        if ((options.Flags & GitBlameFlags.UseMailmap) != 0)
        {
            this.mailmap = repository.GetMailmap();
        }
    }

    /// <summary>A blame of the given hunks, without a repository (for tests).</summary>
    internal static GitBlame FromHunks(string path, IEnumerable<GitBlameHunk> hunks)
    {
        var blame = new GitBlame(null!, new GitBlameOptions(), path);
        blame.hunks.AddRange(hunks);
        return blame;
    }

    /// <summary>The path of the blamed file.</summary>
    public string Path => this.path;

    /// <summary>The hunks, in the order of their lines.</summary>
    public IReadOnlyList<GitBlameHunk> Hunks => this.hunks;

    /// <summary>The number of lines of the blamed file (0 for a buffer blame).</summary>
    public int LineCount => this.lines.Count;

    /// <summary>The hunk at <paramref name="index"/>, or null.</summary>
    public GitBlameHunk? GetHunk(int index) => (uint)index < (uint)this.hunks.Count ? this.hunks[index] : null;

    /// <summary>
    /// The hunk with the given (1-based) line of the final file, or null.
    /// </summary>
    public GitBlameHunk? GetHunkByLine(int lineNumber)
    {
        int index = this.FindHunkByLine(lineNumber);
        return index >= 0 ? this.hunks[index] : null;
    }

    // Binary search for the hunk that holds a final line number
    private int FindHunkByLine(int lineNumber)
    {
        int lo = 0, hi = this.hunks.Count;

        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            var hunk = this.hunks[mid];

            if (lineNumber < hunk.FinalStartLineNumber)
            {
                hi = mid;
            }
            else if (lineNumber >= hunk.FinalStartLineNumber + hunk.LinesInHunk)
            {
                lo = mid + 1;
            }
            else
            {
                return mid;
            }
        }

        return -1;
    }

    /// <summary>
    /// The content of the given (1-based) line of the blamed file, without its newline.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">There's no such line.</exception>
    public ReadOnlyMemory<byte> GetLine(int lineNumber)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(lineNumber, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(lineNumber, this.lines.Count);

        var (start, length) = this.lines[lineNumber - 1];
        return this.finalBuffer.AsMemory(start, length);
    }

    private static GitBlameOptions NormalizeOptions(GitBlameOptions? input, GitRepository repository)
    {
        var options = input?.Copy() ?? new GitBlameOptions();

        // No newest commit => HEAD
        if (options.NewestCommit is not { IsZero: false })
        {
            options.NewestCommit = repository.References.NameToId("HEAD");
        }

        // A MinLine of 0 means 1; a MaxLine of 0 means the last line, which isn't known yet
        if (options.MinLine == 0)
        {
            options.MinLine = 1;
        }

        ArgumentOutOfRangeException.ThrowIfNegative(options.MinLine);
        ArgumentOutOfRangeException.ThrowIfNegative(options.MaxLine);

        // Fix up option implications
        if ((options.Flags & GitBlameFlags.TrackCopiesAnyCommitCopies) != 0)
        {
            options.Flags |= GitBlameFlags.TrackCopiesSameCommitCopies;
        }

        if ((options.Flags & GitBlameFlags.TrackCopiesSameCommitCopies) != 0)
        {
            options.Flags |= GitBlameFlags.TrackCopiesSameCommitMoves;
        }

        if ((options.Flags & GitBlameFlags.TrackCopiesSameCommitMoves) != 0)
        {
            options.Flags |= GitBlameFlags.TrackCopiesSameFile;
        }

        return options;
    }

    /// <summary>Blames the file at the given path, as of the newest commit in the options (HEAD by default).</summary>
    internal static GitBlame File(GitRepository repository, string path, GitBlameOptions? options)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentException.ThrowIfNullOrEmpty(path);

        var blame = new GitBlame(repository, NormalizeOptions(options, repository), path);

        blame.LoadBlob();
        blame.BlameInternal();

        return blame;
    }

    // Finds the blob of the file in the newest commit
    private void LoadBlob()
    {
        if (this.finalBlob != null)
        {
            return;
        }

        var newest = this.options.NewestCommit!.Value;
        this.final = this.repository.Objects.LookupCommit(in newest);
        this.finalBlob = (GitBlob)this.final.LookupByPath(this.path, GitObjectType.Blob);
    }

    // Indexes where each line starts and how many there are; a last line without a newline counts too
    private int IndexBlobLines()
    {
        var buffer = this.finalBuffer.AsSpan();
        int num = 0, lineStart = -1;
        bool incomplete = buffer.Length > 0 && buffer[^1] != (byte)'\n';

        for (int i = 0; i < buffer.Length; i++)
        {
            if (lineStart < 0)
            {
                lineStart = i;
            }

            if (buffer[i] == (byte)'\n')
            {
                this.lines.Add((lineStart, i - lineStart));
                lineStart = -1;
                num++;
            }
        }

        if (lineStart >= 0)
        {
            this.lines.Add((lineStart, buffer.Length - lineStart));
        }

        this.numLines = num + (incomplete ? 1 : 0);
        return this.numLines;
    }

    // Builds a hunk from a scoreboard entry
    private GitBlameHunk HunkFromEntry(Entry e)
    {
        var commit = e.Suspect.Commit;
        var hunk = new GitBlameHunk(e.Lno + 1, e.NumLines, e.SLno + 1, e.Suspect.Path, this.repository.ObjectIdType)
        {
            FinalCommitId = commit.Oid,
            OrigCommitId = commit.Oid,
            FinalSignature = commit.GetAuthor(this.mailmap),
            FinalCommitter = commit.GetCommitter(this.mailmap),
            Summary = commit.Summary,
            IsBoundary = e.IsBoundary
        };

        hunk.OrigSignature = hunk.FinalSignature;
        hunk.OrigCommitter = hunk.FinalCommitter;

        return hunk;
    }

    // Blames the whole line range, then copies the resulting entries to hunks
    private void BlameInternal()
    {
        var origin = this.GetOrigin(this.final!, this.path) ?? throw new GitObjectNotFoundException($"the path '{this.path}' does not exist in the given tree");

        this.finalBuffer = origin.Data;

        int lineCount = this.IndexBlobLines();

        // Like git ("file has only N lines"): a line range past the end of the file is refused
        if (this.options.MinLine > Math.Max(lineCount, 1) || this.options.MaxLine > lineCount || (this.options.MaxLine > 0 && this.options.MaxLine < this.options.MinLine))
        {
            throw new ArgumentOutOfRangeException(nameof(GitBlameOptions), $"file {this.path} has only {lineCount} lines");
        }

        var entry = new Entry
        {
            Lno = this.options.MinLine - 1,
            NumLines = this.options.MaxLine > 0 ? this.options.MaxLine - this.options.MinLine + 1 : lineCount - this.options.MinLine + 1,
            Suspect = origin
        };

        entry.SLno = entry.Lno;
        this.ent = entry;

        this.LikeGit(this.options.Flags);

        for (var e = this.ent; e != null; e = e.Next)
        {
            this.hunks.Add(this.HunkFromEntry(e));
        }

        // The scoreboard isn't needed anymore
        this.ent = null;
    }

    #region Buffer blaming

    /// <summary>
    /// Blames a modified version of the file, from this blame of its committed history: the lines that differ from
    /// the committed file get a zero <see cref="GitBlameHunk.FinalCommitId"/>. This is fast, as the history isn't
    /// walked again.
    /// </summary>
    /// <param name="buffer">The (possibly) modified content of the file.</param>
    /// <exception cref="ArgumentException"><paramref name="buffer"/> is empty.</exception>
    public GitBlame BlameBuffer(ReadOnlyMemory<byte> buffer)
    {
        if (buffer.IsEmpty)
        {
            throw new ArgumentException("the buffer is empty", nameof(buffer));
        }

        var blame = new GitBlame(this.repository, this.options, this.path);

        // Duplicate all of the hunks of the reference blame
        foreach (var hunk in this.hunks)
        {
            blame.hunks.Add(hunk.Copy());
        }

        // Diff against the reference blob; a buffer blame has none, so its diff is against nothing
        var patch = GitPatch.FromBlobAndBuffer(this.finalBlob, this.path, buffer, this.path, new GitDiffOptions { ContextLines = 0 });

        foreach (var hunk in patch.Hunks)
        {
            blame.BufferHunk(hunk);

            foreach (var line in hunk.Lines)
            {
                blame.BufferLine(line);
            }
        }

        return blame;
    }

    private static bool IsBufferBlame(GitBlameHunk? hunk) => hunk != null && hunk.FinalCommitId.IsZero;

    private static bool EndsAtOrBeforeLine(GitBlameHunk hunk, int line) => line >= hunk.FinalStartLineNumber + hunk.LinesInHunk - 1;

    private static bool StartsAtOrAfterLine(GitBlameHunk hunk, int line) => line <= hunk.FinalStartLineNumber;

    // Shifts the start line of every hunk from startLine on by shiftBy
    private void ShiftHunksBy(int startLine, int shiftBy)
    {
        foreach (var hunk in this.hunks)
        {
            if (hunk.FinalStartLineNumber >= startLine)
            {
                hunk.FinalStartLineNumber += shiftBy;
            }
        }
    }

    // Inserts the hunk in order of start line, before any hunk with the same start line
    private void InsertSorted(GitBlameHunk hunk)
    {
        int lo = 0, count = this.hunks.Count;

        while (count != 0)
        {
            int part = lo + (count >> 1);
            int cmp = hunk.FinalStartLineNumber.CompareTo(this.hunks[part].FinalStartLineNumber);

            if (cmp == 0)
            {
                lo = part;
                break;
            }

            if (cmp > 0)
            {
                lo = part + 1;
                count--;
            }

            count >>= 1;
        }

        this.hunks.Insert(lo, hunk);
    }

    // Splits a hunk at a line offset; returns the part that starts at it if returnNew
    private GitBlameHunk SplitHunk(GitBlameHunk hunk, int relLine, bool returnNew)
    {
        // Nothing to split when the offset is at the hunk's edge
        if (relLine <= 0 || relLine >= hunk.LinesInHunk)
        {
            return hunk;
        }

        int newLineCount = hunk.LinesInHunk - relLine;

        // The second part keeps the signatures, summary and boundary flag: it's still the same commit's lines
        var newHunk = hunk.Copy();
        newHunk.FinalStartLineNumber = hunk.FinalStartLineNumber + relLine;
        newHunk.LinesInHunk = newLineCount;
        newHunk.OrigStartLineNumber = hunk.OrigStartLineNumber + relLine;

        // Adjust the hunk that was split
        hunk.LinesInHunk -= newLineCount;
        this.InsertSorted(newHunk);

        return returnNew ? newHunk : hunk;
    }

    // Positions the current hunk for a hunk of the buffer diff, splitting an existing hunk if needed
    private void BufferHunk(GitDiffHunk diffHunk)
    {
        int wedgeLine = diffHunk.NewStart >= diffHunk.OldStart || diffHunk.OldLines == 0 ? diffHunk.NewStart : diffHunk.OldStart;

        this.currentDiffLine = wedgeLine;
        this.currentHunk = this.GetHunkByLine(wedgeLine);

        if (this.currentHunk == null)
        {
            // No hunk covers this line, so it is past the last hunk: add a buffer-blame hunk for it
            this.currentHunk = new GitBlameHunk(wedgeLine, 0, wedgeLine, this.path, this.repository.ObjectIdType);
            this.currentDiffLine++;
            this.hunks.Add(this.currentHunk);
        }
        else if (!StartsAtOrAfterLine(this.currentHunk, wedgeLine))
        {
            // The line doesn't start at a hunk boundary, so split the hunk there
            this.currentHunk = this.SplitHunk(this.currentHunk, wedgeLine - this.currentHunk.FinalStartLineNumber, true);
        }
    }

    // Applies one added or deleted line of the buffer diff to the hunks
    private void BufferLine(in GitDiffLine line)
    {
        if (line.Origin == GitDiffLineType.Addition)
        {
            if (IsBufferBlame(this.currentHunk) && EndsAtOrBeforeLine(this.currentHunk!, this.currentDiffLine))
            {
                // Append to the current buffer-blame hunk
                this.currentHunk!.LinesInHunk++;
                this.ShiftHunksBy(this.currentDiffLine, 1);
            }
            else
            {
                // Start a new buffer-blame hunk for this line
                this.ShiftHunksBy(this.currentDiffLine, 1);
                this.currentHunk = new GitBlameHunk(this.currentDiffLine, 1, 0, this.path, this.repository.ObjectIdType);
                this.InsertSorted(this.currentHunk);
            }

            this.currentDiffLine++;
        }

        if (line.Origin == GitDiffLineType.Deletion && this.currentHunk is { } current)
        {
            // Drop the deleted line from the current hunk, and remove the hunk when nothing is left
            int shiftBase = this.currentDiffLine + current.LinesInHunk;

            if (--current.LinesInHunk == 0)
            {
                int i = this.hunks.IndexOf(current);

                if (i >= 0)
                {
                    this.hunks.RemoveAt(i);
                    this.currentHunk = this.GetHunk(Math.Min(i, this.hunks.Count - 1));
                }
            }

            this.ShiftHunksBy(shiftBase, -1);
        }
    }

    #endregion
}
