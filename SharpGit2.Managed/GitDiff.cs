using System.Collections;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

using JetBrains.Annotations;

namespace SharpGit2.Managed;

[PublicAPI]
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

[Flags, PublicAPI]
public enum GitDiffFindFlags
{
    FindByConfig = 0,
    FindRenames = 1 << 0,
    FindRenamesFromRewrites = 1 << 1,
    FindCopies = 1 << 2,
    FindCopiesFromUnmodified = 1 << 3,
    FindRewrites = 1 << 4,
    BreakRewrites = 1 << 5,
    FindAndBreakRewrites = FindRewrites | BreakRewrites,
    FindForUntracked = 1 << 6,
    FindAll = 0xff,

    IgnoreLeadingWhitespace = 0,
    IgnoreWhitespace = 1 << 12,
    DontIgnoreWhitespace = 1 << 13,
    ExactMatchOnly = 1 << 14,
    BreakRewritesForRenamesOnly = 1 << 15,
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

[PublicAPI]
public enum GitDiffLineType : byte
{
    Context = (byte)' ',
    Addition = (byte)'+',
    Deletion = (byte)'-',
    ContextEOFNL = (byte)'=',
    AddEOFNL = (byte)'>',
    DeleteEOFNL = (byte)'<',
    FileHDR = (byte)'F',
    HunkHDR = (byte)'H',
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

[PublicAPI]
public enum GitDiffStatsFormat
{
    None = 0,
    Full = 1 << 0,
    Short = 1 << 1,
    Number = 1 << 2,
    IncludeSummary = 1 << 3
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

[PublicAPI]
public struct GitDiffFile
{
    public GitObjectID Id;
    public string? Path;
    public long Size;
    public GitDiffFlags Flags;
    public GitFileMode Mode;
    public ushort IdAbbreviation;
}

[PublicAPI]
public sealed class GitDiffDelta
{
    public GitDeltaType Status { get; }

    public GitDiffFlags Flags { get; }

    public ushort Similarity { get; }

    public ushort FileCount { get; }

    public readonly GitDiffFile OldFile, NewFile;

    private string? GetPath()
    {
        string? path = this.OldFile.Path;

        if (path is null || this.Status is GitDeltaType.Added or GitDeltaType.Renamed or GitDeltaType.Copied)
        {
            path = this.NewFile.Path;
        }

        return path;
    }

    internal sealed class Comparer : IComparer<GitDiffDelta>
    {
        public static readonly Comparer CaseSensitive = new(StringComparison.Ordinal);
        public static readonly Comparer CaseInsensitive = new(StringComparison.OrdinalIgnoreCase);

        private readonly StringComparison comparison;

        private Comparer(StringComparison comparison)
        {
            this.comparison = comparison;
        }

        public int Compare(GitDiffDelta? x, GitDiffDelta? y)
        {
            if (x is null)
            {
                return y is null ? 0 : 1;
            }
            else if (y is null)
            {
                return -1;
            }

            int cmp = string.Compare(x.GetPath(), y.GetPath(), this.comparison);

            return cmp != 0 ? cmp : (int)x.Status - (int)y.Status;
        }
    }
}

[PublicAPI]
public sealed class GitDiff : IEnumerable<GitDiffDelta>
{
    private readonly GitDiffOrigin Type;
    private readonly ImmutableArray<GitDiffDelta> _deltas;

    public IEnumerator<GitDiffDelta> GetEnumerator()
    {
        if (this._deltas.IsDefault || this._deltas.Length == 0)
        {
            return Enumerable.Empty<GitDiffDelta>().GetEnumerator();
        }

        return ((IEnumerable<GitDiffDelta>)ImmutableCollectionsMarshal.AsArray(this._deltas)!).GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return this.GetEnumerator();
    }

    private struct PatchIDArgs
    {
        public GitDiff diff;
        public HashAlgorithm HashContext;
        public GitObjectID Result;
        public GitObjectIDType ObjectIDType;
        public int FirstFile;
    }
}