using System.Collections;

using JetBrains.Annotations;

using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Diff;

internal enum GitDiffOrigin
{
    Unknown = 0,
    Generated,
    Parsed
}

/// <summary>
/// For a binary diff, the stored binary data is whichever is smaller: the compressed full contents of the file,
/// or the compressed binary delta between the two sides.
/// </summary>
[PublicAPI]
public enum GitDiffBinaryType
{
    /// <summary>
    /// There is no binary delta
    /// </summary>
    None,

    /// <summary>
    /// The binary data is the full contents of the file.
    /// </summary>
    Literal,

    /// <summary>
    /// The binary data is a delta that turns one side into the other.
    /// </summary>
    Delta
}

/// <summary>
/// What <see cref="GitDiff.FindSimilar"/> looks for, and how it measures similarity.
/// </summary>
/// <remarks>
/// The low byte selects what to find (<see cref="FindAll"/> turns all of it on); the whitespace flags choose how file
/// contents are compared, with <see cref="IgnoreLeadingWhitespace"/> as the default.
/// </remarks>
[Flags, PublicAPI]
public enum GitDiffFindFlags
{
    /// <summary>Look for renames, and copies, as the <c>diff.renames</c> configuration says.</summary>
    FindByConfig = 0,
    /// <summary>Look for renames (like <c>git diff --find-renames</c>).</summary>
    FindRenames = 1 << 0,
    /// <summary>Also use the old side of heavily modified files as rename sources (like <c>git diff --break-rewrites=N</c>).</summary>
    FindRenamesFromRewrites = 1 << 1,
    /// <summary>Look for copies of modified files (like <c>git diff --find-copies</c>).</summary>
    FindCopies = 1 << 2,
    /// <summary>
    /// Also use unmodified files as copy sources (like <c>git diff --find-copies-harder</c>). The diff must include
    /// unmodified files (<see cref="GitDiffOptionFlags.IncludeUnmodified"/>).
    /// </summary>
    FindCopiesFromUnmodified = 1 << 3,
    /// <summary>Mark heavily modified files as rewrites (like <c>git diff --break-rewrites=/M</c>).</summary>
    FindRewrites = 1 << 4,
    /// <summary>Split rewrites into a deleted and an added delta.</summary>
    BreakRewrites = 1 << 5,
    /// <summary>Find rewrites and split them (<see cref="FindRewrites"/> and <see cref="BreakRewrites"/>).</summary>
    FindAndBreakRewrites = FindRewrites | BreakRewrites,
    /// <summary>Also look for renames and copies among untracked files of the working directory.</summary>
    FindForUntracked = 1 << 6,
    /// <summary>Turn on everything that can be found.</summary>
    FindAll = 0xff,

    /// <summary>Ignore leading whitespace when measuring similarity (the default).</summary>
    IgnoreLeadingWhitespace = 0,
    /// <summary>Ignore all whitespace when measuring similarity.</summary>
    IgnoreWhitespace = 1 << 12,
    /// <summary>Take all whitespace into account when measuring similarity.</summary>
    DontIgnoreWhitespace = 1 << 13,
    /// <summary>Only pair files whose contents are identical (same object id), without measuring similarity.</summary>
    ExactMatchOnly = 1 << 14,
    /// <summary>Only split rewrites whose old side ends up as the source of a rename; keep the others as modifications.</summary>
    BreakRewritesForRenamesOnly = 1 << 15,
    /// <summary>Remove the unmodified deltas once done, for diffs that included them to find copies from unmodified files.</summary>
    RemoveUnmodified = 1 << 16
}

/// <summary>
/// Flags of a delta, and of the file on each of its sides.
/// </summary>
/// <remarks>
/// The same flags are used for the delta and for the old and new files of the delta. Values outside the public
/// range (the named members) are reserved for internal or future use.
/// </remarks>
[Flags, PublicAPI]
public enum GitDiffFlags : uint
{
    /// <summary>
    /// file(s) treated as binary data
    /// </summary>
    Binary = 1,

    /// <summary>
    /// file(s) treated as text data
    /// </summary>
    NotBinary = 1 << 1,

    /// <summary>
    /// <see cref="GitDiffFile.Id"/> is known correct
    /// </summary>
    ValidID = 1 << 2,

    /// <summary>
    /// The file exists on this side of the delta.
    /// </summary>
    Exists = 1 << 3,

    /// <summary>
    /// file size value is known correct
    /// </summary>
    ValidSize = 1 << 4
}

[Flags, PublicAPI]
public enum GitDiffFormatEmailFlags
{
    None = 0,
    ExcludeSubjectPatchMarker = 1
}

[PublicAPI]
public enum GitDiffFormatType : uint
{
    Patch = 1,
    PatchHeader = 2,
    Raw = 3,
    NameOnly = 4,
    NameStatus = 5,
    PatchID = 6
}

/// <summary>
/// The kind of a line of a diff, which is also the character that starts it in a patch.
/// </summary>
/// <remarks>
/// <see cref="FileHDR"/>, <see cref="HunkHDR"/> and <see cref="Binary"/> only appear in printed output.
/// </remarks>
[PublicAPI]
public enum GitDiffLineType : byte
{
    /// <summary>A line found in both files.</summary>
    Context = (byte)' ',
    /// <summary>A line added in the new file.</summary>
    Addition = (byte)'+',
    /// <summary>A line deleted from the old file.</summary>
    Deletion = (byte)'-',
    /// <summary>Neither file ends with a newline.</summary>
    ContextEOFNL = (byte)'=',
    /// <summary>The old file doesn't end with a newline, the new one does.</summary>
    AddEOFNL = (byte)'>',
    /// <summary>The old file ends with a newline, the new one doesn't.</summary>
    DeleteEOFNL = (byte)'<',
    /// <summary>The file header of a delta (the "diff --git" line and what follows it, up to the first hunk).</summary>
    FileHDR = (byte)'F',
    /// <summary>The header of a hunk (the "@@ ... @@" line).</summary>
    HunkHDR = (byte)'H',
    /// <summary>The "Binary files ... differ" line, or the binary patch data, of a binary file.</summary>
    Binary = (byte)'B'
}

/// <summary>
/// Flags for diff options, combined into the flags of the options.
/// </summary>
[Flags, PublicAPI]
public enum GitDiffOptionFlags : uint
{
    /// <summary>
    /// Normal diff, the default
    /// </summary>
    Normal = 0,

    /// <summary>
    /// Reverse the sides of the diff
    /// </summary>
    Reverse = 1 << 0,

    /// <summary>
    /// Include ignored files in the diff
    /// </summary>
    IncludeIgnored = 1 << 1,

    /// <summary>
    /// Even with <see cref="IncludeIgnored"/>, an ignored directory is marked with a single entry in the diff.
    /// This flag adds every file under the directory as an IGNORED entry instead.
    /// </summary>
    RecurseIgnoredDirectories = 1 << 2,

    /// <summary>
    /// Include untracked files in the diff
    /// </summary>
    IncludeUntracked = 1 << 3,

    /// <summary>
    /// Even with <see cref="IncludeUntracked"/>, an untracked directory gets a single entry in the diff, as it does
    /// in <c>git status</c>. This flag adds every file under untracked directories as an UNTRACKED entry instead.
    /// </summary>
    RecurseUntrackedDirectories = 1 << 4,

    /// <summary>
    /// Include unmodified files in the diff
    /// </summary>
    IncludeUnmodified = 1 << 5,

    /// <summary>
    /// Normally, a change of type between files is reported as a DELETED record for the old side and an ADDED
    /// record for the new side. This option makes it report a TYPECHANGE record instead.
    /// </summary>
    IncludeTypeChange = 1 << 6,

    /// <summary>
    /// Even with <see cref="IncludeTypeChange"/>, a change from a blob to a tree usually shows as a DELETED blob.
    /// This flag reports those as TYPECHANGE records, with the new file's mode set to a tree. The id of the tree
    /// isn't available.
    /// </summary>
    IncludeTypeChangeTrees = 1 << 7,

    /// <summary>
    /// Ignore file mode changes
    /// </summary>
    IgnoreFileMode = 1 << 8,

    /// <summary>
    /// Treat all submodules as unmodified
    /// </summary>
    IgnoreSubmodules = 1 << 9,

    /// <summary>
    /// Use case insensitive filename comparisons
    /// </summary>
    IgnoreCase = 1 << 10,

    /// <summary>
    /// Can be combined with <see cref="IgnoreCase"/>, so that a file whose case changed is reported as an add
    /// and a delete pair.
    /// </summary>
    IncludeCaseChange = 1 << 11,

    /// <summary>
    /// If the diff options have a pathspec, its paths are matched literally instead of as glob patterns. Each path
    /// must be the full path of a file or a directory; a trailing slash means that the path only matches a
    /// directory. A directory includes all of its children.
    /// </summary>
    DisablePathSpecMatch = 1 << 12,

    /// <summary>
    /// Skips updating the binary flag of delta records. Useful when iterating over a diff without the hunk and data
    /// callbacks, since no file needs to be loaded in full.
    /// </summary>
    SkipBinaryCheck = 1 << 13,

    /// <summary>
    /// When a diff meets an untracked directory, its contents are scanned for IGNORED and UNTRACKED entries, as
    /// <c>git status</c> does. A directory whose contents are all IGNORED is IGNORED; otherwise it is UNTRACKED.
    /// That scan is often unnecessary extra work. This flag skips it and marks an untracked directory UNTRACKED
    /// immediately, which differs from git.
    /// </summary>
    EnableFastUntrackedDirectories = 1 << 14,

    /// <summary>
    /// When a diff finds a file in the working directory whose stat information differs from the index, but whose id
    /// is the same, it writes the correct stat information into the index. Without this flag, a diff never changes
    /// the index.
    /// </summary>
    UpdateIndex = 1 << 15,

    /// <summary>
    /// Include unreadable files in the diff
    /// </summary>
    IncludeUnreadable = 1 << 16,

    /// <summary>
    /// Include unreadable files in the diff
    /// </summary>
    IncludeUnreadableAsUntracked = 1 << 17,

    /// <summary>
    /// Enables a heuristic that weighs indentation and whitespace. It often gives better output for ambiguous hunks.
    /// </summary>
    IndentHeuristic = 1 << 18,

    /// <summary>
    /// Ignore blank lines
    /// </summary>
    IgnoreBlankLines = 1 << 19,

    /// <summary>
    /// Treat all files as text: binary attributes and detection are disabled.
    /// </summary>
    ForceText = 1 << 20,

    /// <summary>
    /// Treat all files as binary, so no text diffs are made.
    /// </summary>
    ForceBinary = 1 << 21,

    /// <summary>
    /// Ignore all whitespace
    /// </summary>
    IgnoreWhitespace = 1 << 22,

    /// <summary>
    /// Ignore changes in amount of whitespace
    /// </summary>
    IgnoreWhitespaceChange = 1 << 23,

    /// <summary>
    /// Ignore whitespace at end of line
    /// </summary>
    IgnoreWhitespaceEOL = 1 << 24,

    /// <summary>
    /// When generating patch text, the content of untracked files is included. This turns on
    /// <see cref="IncludeUntracked"/> automatically, but not <see cref="RecurseUntrackedDirectories"/>; set that
    /// flag too to get the content of every untracked file.
    /// </summary>
    ShowUntrackedContent = 1 << 25,

    /// <summary>
    /// When generating output, include the names of unmodified files that are in the diff. Normally they are
    /// skipped by the formats that list files (such as name-only, name-status and raw). Even with this flag, they
    /// aren't included in the patch format.
    /// </summary>
    ShowUnmodified = 1 << 26,

    /// <summary>
    /// Use the "patience diff" algorithm
    /// </summary>
    Patience = 1 << 28,

    /// <summary>
    /// Take extra time to find minimal diff
    /// </summary>
    Minimal = 1 << 29,

    /// <summary>
    /// Include the deflate and delta information that <c>git apply</c> needs to apply the diff to binary files.
    /// </summary>
    ShowBinary = 1 << 30
}

/// <summary>
/// What type of change a delta describes.
/// </summary>
/// <remarks>
/// <see cref="GitDeltaType.Renamed"/> and <see cref="GitDeltaType.Copied"/> only show up after
/// <see cref="GitDiff.FindSimilar"/> is run on the diff.
/// <br/><br/>
/// <see cref="GitDeltaType.TypeChange"/> only shows up with <see cref="GitDiffOptionFlags.IncludeTypeChange"/>
/// in the option flags (otherwise type changes are split into ADDED / DELETED pairs).
/// </remarks>
[PublicAPI]
public enum GitDeltaType
{
    /// <summary>
    /// No Changes
    /// </summary>
    Unmodified,

    /// <summary>
    /// entry does not exist in old version
    /// </summary>
    Added,

    /// <summary>
    /// entry does not exist in new version
    /// </summary>
    Deleted,

    /// <summary>
    /// entry content changed between old and new
    /// </summary>
    Modified,

    /// <summary>
    /// entry was renamed between old and new
    /// </summary>
    Renamed,

    /// <summary>
    /// entry was copied from another old entry
    /// </summary>
    Copied,

    /// <summary>
    /// entry is ignored item in workdir
    /// </summary>
    Ignored,

    /// <summary>
    /// entry is untracked item in workdir
    /// </summary>
    Untracked,

    /// <summary>
    /// The kind of change between the old and the new entry.
    /// </summary>
    TypeChange,

    /// <summary>
    /// entry is unreadable
    /// </summary>
    Unreadable,

    /// <summary>
    /// entry in the index is conflicted
    /// </summary>
    Conflicted
}

/// <summary>
/// One side of a <see cref="GitDiffDelta"/>.
/// </summary>
/// <remarks>
/// Despite its name, this can be a regular file, a symbolic link, a submodule commit or a tree (when type changes
/// or ignored and untracked directories are tracked).
/// </remarks>
[PublicAPI]
public struct GitDiffFile
{
    /// <summary>
    /// The id of the item, or zeros for the absent side of a delta (like the old side of an added file) or when it
    /// isn't known yet (see <see cref="GitDiffFlags.ValidID"/>).
    /// </summary>
    public GitObjectID Id;

    /// <summary>The path of the item, relative to the working directory.</summary>
    public string Path;

    /// <summary>The size of the item in bytes (see <see cref="GitDiffFlags.ValidSize"/>).</summary>
    public long Size;

    /// <summary>Flags of this side of the delta.</summary>
    public GitDiffFlags Flags;

    /// <summary>Roughly the <c>stat</c> mode of the item, restricted to the <see cref="GitFileMode"/> values.</summary>
    public GitFileMode Mode;

    /// <summary>
    /// The number of hex digits of <see cref="Id"/> that are known: the full length, unless the delta was read from a
    /// patch with abbreviated ids.
    /// </summary>
    public ushort IdAbbreviation;
}

/// <summary>
/// A change to one entry: a pair of an old and a new <see cref="GitDiffFile"/>.
/// </summary>
/// <remarks>
/// The old side is absent for an added file and the new side for a deleted one. What "old" and "new" are depends on
/// what was compared; <see cref="GitDiffOptionFlags.Reverse"/> swaps them.
/// </remarks>
[PublicAPI]
public sealed class GitDiffDelta
{
    // Clears the internal flags: the public flags are the low 16 bits
    private const uint PublicFlagsMask = 0x00FFFF;

    internal GitDiffFile oldFile;
    internal GitDiffFile newFile;

    internal GitDiffDelta()
    {
    }

    /// <summary>The type of change.</summary>
    public GitDeltaType Status { get; internal set; }

    /// <summary>Flags of the delta.</summary>
    public GitDiffFlags Flags { get; internal set; }

    /// <summary>
    /// For <see cref="GitDeltaType.Renamed"/> and <see cref="GitDeltaType.Copied"/>, how similar the two sides are
    /// (0 to 100). Zero unless similar files were looked for.
    /// </summary>
    public ushort Similarity { get; internal set; }

    /// <summary>The number of sides that exist (1 or 2).</summary>
    public ushort FileCount { get; internal set; }

    /// <summary>The old side of the delta; see <see cref="GitDiffFlags.Exists"/> for whether it exists.</summary>
    public GitDiffFile OldFile => this.oldFile;

    /// <summary>The new side of the delta; see <see cref="GitDiffFlags.Exists"/> for whether it exists.</summary>
    public GitDiffFile NewFile => this.newFile;

    /// <summary>
    /// The path that the deltas are sorted by.
    /// </summary>
    internal string Path
    {
        get
        {
            string? path = this.oldFile.Path;

            if (path is null || this.Status is GitDeltaType.Added or GitDeltaType.Renamed or GitDeltaType.Copied)
            {
                path = this.newFile.Path;
            }

            return path;
        }
    }

    /// <summary>
    /// A copy of a delta, without the internal flags.
    /// </summary>
    internal GitDiffDelta Duplicate()
    {
        var copy = (GitDiffDelta)this.MemberwiseClone();
        copy.Flags = (GitDiffFlags)((uint)copy.Flags & PublicFlagsMask);
        return copy;
    }

    /// <summary>Returns the status and path of the delta, for debugging.</summary>
    public override string ToString() => $"{this.Status} {this.Path}";

    /// <summary>
    /// Compares deltas by path, then by status, with or without case sensitivity.
    /// </summary>
    internal sealed class Comparer : IComparer<GitDiffDelta>
    {
        public static readonly Comparer CaseSensitive = new(false);
        public static readonly Comparer CaseInsensitive = new(true);

        private readonly bool ignoreCase;

        private Comparer(bool ignoreCase)
        {
            this.ignoreCase = ignoreCase;
        }

        public int Compare(GitDiffDelta? x, GitDiffDelta? y)
        {
            int cmp = GitIndexPath.Compare(x!.Path, y!.Path, this.ignoreCase);

            return cmp != 0 ? cmp : (int)x.Status - (int)y.Status;
        }
    }

    /// <summary>
    /// Compares deltas of an index-to-workdir diff by the old path (the index side), then by status, with or without
    /// case sensitivity.
    /// </summary>
    internal sealed class IndexToWorkDirComparer : IComparer<GitDiffDelta>
    {
        public static readonly IndexToWorkDirComparer CaseSensitive = new(false);
        public static readonly IndexToWorkDirComparer CaseInsensitive = new(true);

        private readonly bool ignoreCase;

        private IndexToWorkDirComparer(bool ignoreCase)
        {
            this.ignoreCase = ignoreCase;
        }

        public int Compare(GitDiffDelta? x, GitDiffDelta? y)
        {
            int cmp = GitIndexPath.Compare(x!.oldFile.Path ?? x.newFile.Path, y!.oldFile.Path ?? y.newFile.Path, this.ignoreCase);

            return cmp != 0 ? cmp : (int)x.Status - (int)y.Status;
        }
    }
}

/// <summary>
/// Counters of the work done to generate a diff.
/// </summary>
/// <param name="StatCalls">The number of <c>stat</c> calls.</param>
/// <param name="OidCalculations">The number of files that were hashed.</param>
[PublicAPI]
public readonly record struct GitDiffPerformanceData(int StatCalls, int OidCalculations);

/// <summary>
/// A list of changes between two trees, indexes or a working directory.
/// </summary>
/// <remarks>
/// The deltas are sorted by path. Make one with <see cref="TreeToTree"/>, <see cref="TreeToIndex"/>,
/// <see cref="IndexToWorkDir"/>, <see cref="TreeToWorkDir"/>, <see cref="TreeToWorkDirWithIndex"/> or
/// <see cref="IndexToIndex"/>.
/// </remarks>
[PublicAPI]
public sealed partial class GitDiff : IReadOnlyList<GitDiffDelta>
{
    private List<GitDiffDelta> deltas = [];
    private GitDiffOptions options;
    private int statCalls;
    private int oidCalculations;

    private GitDiff(GitRepository? repository, GitDiffOrigin origin)
    {
        this.Repository = repository;
        this.Origin = origin;
        this.options = new GitDiffOptions();
    }

    /// <summary>The repository the diff belongs to, if any.</summary>
    public GitRepository? Repository { get; }

    internal GitDiffOrigin Origin { get; }

    /// <summary>The options the diff was made with, after the defaults and the configuration were applied.</summary>
    internal GitDiffOptions Options => this.options;

    internal GitIteratorType OldSource { get; private set; }

    internal GitIteratorType NewSource { get; private set; }

    /// <summary>The number of deltas.</summary>
    public int Count => this.deltas.Count;

    /// <summary>Gets a delta by its index.</summary>
    public GitDiffDelta this[int index] => this.deltas[index];

    /// <summary>
    /// Whether the deltas are sorted case-insensitively.
    /// </summary>
    public bool IsSortedIgnoreCase => (this.options.Flags & GitDiffOptionFlags.IgnoreCase) != 0;

    /// <summary>Gets the counters of the work done to generate the diff.</summary>
    public GitDiffPerformanceData PerformanceData => new(this.statCalls, this.oidCalculations);

    /// <summary>
    /// The number of deltas with <paramref name="status"/>.
    /// </summary>
    public int CountOf(GitDeltaType status)
    {
        int count = 0;

        foreach (var delta in this.deltas)
        {
            if (delta.Status == status)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>Enumerates the deltas of the diff, in order.</summary>
    /// <returns>An enumerator over the deltas.</returns>
    public IEnumerator<GitDiffDelta> GetEnumerator() => this.deltas.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();

    /// <summary>
    /// Sets the case setting of the diff, and the order its deltas are matched in.
    /// </summary>
    private void SetIgnoreCase(bool ignoreCase)
    {
        if (ignoreCase)
        {
            this.options.Flags |= GitDiffOptionFlags.IgnoreCase;
        }
        else
        {
            this.options.Flags &= ~GitDiffOptionFlags.IgnoreCase;
        }

        this.SortDeltas(ignoreCase ? GitDiffDelta.Comparer.CaseInsensitive : GitDiffDelta.Comparer.CaseSensitive);
    }

    /// <summary>
    /// Sorts with a stable sort, unlike <see cref="List{T}.Sort()"/>.
    /// </summary>
    private void SortDeltas(IComparer<GitDiffDelta> comparer)
    {
        if (this.deltas.Count > 1)
        {
            this.deltas = [.. this.deltas.OrderBy(static d => d, comparer)];
        }
    }

    /// <summary>
    /// Whether the options leave out deltas with this status.
    /// </summary>
    internal static bool ShouldSkip(GitDiffOptions? options, GitDiffDelta delta)
    {
        var flags = options?.Flags ?? GitDiffOptionFlags.Normal;

        return delta.Status switch
        {
            GitDeltaType.Unmodified => (flags & GitDiffOptionFlags.IncludeUnmodified) == 0,
            GitDeltaType.Ignored => (flags & GitDiffOptionFlags.IncludeIgnored) == 0,
            GitDeltaType.Untracked => (flags & GitDiffOptionFlags.IncludeUntracked) == 0,
            GitDeltaType.Unreadable => (flags & GitDiffOptionFlags.IncludeUnreadable) == 0,
            _ => false
        };
    }

    /// <summary>
    /// Merges the deltas of <paramref name="from"/> into this diff, the way <c>git diff &lt;tree&gt;</c> combines
    /// a tree-to-index and an index-to-workdir diff.
    /// </summary>
    /// <remarks>
    /// A path in both diffs gets one delta, from the old side of this diff to the new side of <paramref name="from"/>.
    /// Deltas that this diff's options leave out (like unmodified files) are dropped.
    /// </remarks>
    /// <exception cref="ArgumentException">The diffs differ in case sensitivity or direction.</exception>
    public void Merge(GitDiff from)
    {
        ArgumentNullException.ThrowIfNull(from);

        this.Merge(from, MergeLikeCGit);
    }

    /// <summary>
    /// Merges the deltas of a diff into this one.
    /// </summary>
    internal void Merge(GitDiff from, Func<GitDiffDelta, GitDiffDelta, GitDiffDelta> merge)
    {
        if (from.deltas.Count == 0)
        {
            return;
        }

        bool ignoreCase = (this.options.Flags & GitDiffOptionFlags.IgnoreCase) != 0;
        bool reversed = (this.options.Flags & GitDiffOptionFlags.Reverse) != 0;

        if (ignoreCase != ((from.options.Flags & GitDiffOptionFlags.IgnoreCase) != 0)
            || reversed != ((from.options.Flags & GitDiffOptionFlags.Reverse) != 0))
        {
            throw new ArgumentException("attempt to merge diffs created with conflicting options", nameof(from));
        }

        var merged = new List<GitDiffDelta>(this.deltas.Count);

        for (int i = 0, j = 0; i < this.deltas.Count || j < from.deltas.Count;)
        {
            var o = i < this.deltas.Count ? this.deltas[i] : null;
            var f = j < from.deltas.Count ? from.deltas[j] : null;

            // The old paths are compared, and they are never null for generated deltas
            int cmp = f == null ? -1 : o == null ? 1 : GitIndexPath.Compare(o.oldFile.Path, f.oldFile.Path, ignoreCase);

            GitDiffDelta delta;

            if (cmp < 0)
            {
                delta = o!.Duplicate();
                i++;
            }
            else if (cmp > 0)
            {
                delta = f!.Duplicate();
                j++;
            }
            else
            {
                delta = reversed ? merge(f!, o!) : merge(o!, f!);
                i++;
                j++;
            }

            // The ignore rules of the target may differ from the source's, or the merged delta may be skippable
            if (ShouldSkip(this.options, delta))
            {
                continue;
            }

            merged.Add(delta);
        }

        this.deltas = merged;

        if (reversed)
        {
            this.OldSource = from.OldSource;
        }
        else
        {
            this.NewSource = from.NewSource;
        }
    }

    /// <summary>
    /// Merges two diffs the way git does for a working directory compared with a tree.
    /// </summary>
    /// <remarks>
    /// Git diffs a working directory against a tree by diffing against the index, but reads the working directory
    /// contents. With f1 = <c>a.OldFile</c>, f2 = <c>a.NewFile</c> = <c>b.OldFile</c> and
    /// f3 = <c>b.NewFile</c>, this is the delta from f1 to f3.
    /// </remarks>
    internal static GitDiffDelta MergeLikeCGit(GitDiffDelta a, GitDiffDelta b)
    {
        // A conflict in either diff is copied as it is
        if (b.Status == GitDeltaType.Conflicted)
        {
            return b.Duplicate();
        }

        if (a.Status == GitDeltaType.Conflicted)
        {
            return a.Duplicate();
        }

        // If f2 equals f3, or f2 is deleted, copy the 'a' diff
        if (b.Status == GitDeltaType.Unmodified || a.Status == GitDeltaType.Deleted)
        {
            return a.Duplicate();
        }

        // Otherwise, base the result on the 'b' diff
        var dup = b.Duplicate();

        // If the 'a' status is uninteresting, then that's it
        if (a.Status is GitDeltaType.Unmodified or GitDeltaType.Untracked or GitDeltaType.Unreadable)
        {
            return dup;
        }

        // A cgit exception: a file only in the index (not in HEAD nor the workdir) is given as empty
        if (dup.Status == GitDeltaType.Deleted)
        {
            if (a.Status == GitDeltaType.Added)
            {
                dup.Status = GitDeltaType.Unmodified;
                dup.FileCount = 2;
            }

            // Otherwise, don't overwrite the delete
        }
        else
        {
            dup.Status = a.Status;
            dup.FileCount = a.FileCount;
        }

        dup.oldFile.Id = a.oldFile.Id;
        dup.oldFile.Mode = a.oldFile.Mode;
        dup.oldFile.Size = a.oldFile.Size;
        dup.oldFile.Flags = a.oldFile.Flags;

        return dup;
    }
}
