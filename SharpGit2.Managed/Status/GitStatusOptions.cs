using JetBrains.Annotations;

using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Status;

/// <summary>
/// The status of a file. The <c>Index*</c> flags compare the index with HEAD (or the baseline tree), the
/// <c>WorkTree*</c> flags compare the working directory with the index.
/// </summary>
/// <remarks>
/// <see cref="NotFound"/> and <see cref="Ambiguous"/> aren't flags of a file's status in a list: they are only
/// returned (alone) by <see cref="GitRepository.GetFileStatus"/>, instead of an exception.
/// </remarks>
[Flags, PublicAPI]
public enum GitStatusFlags : uint
{
    /// <summary>The file is unchanged.</summary>
    Current = 0,

    /// <summary>The file is new in the index.</summary>
    IndexNew = 1 << 0,

    /// <summary>The file is modified in the index.</summary>
    IndexModified = 1 << 1,

    /// <summary>The file is deleted from the index.</summary>
    IndexDeleted = 1 << 2,

    /// <summary>The file is renamed in the index (with <see cref="GitStatusOptionFlags.RenamesHeadToIndex"/>).</summary>
    IndexRenamed = 1 << 3,

    /// <summary>The file changed type (like file to symbolic link) in the index.</summary>
    IndexTypeChange = 1 << 4,

    /// <summary>The file is untracked (or added) in the working directory.</summary>
    WorkTreeNew = 1 << 7,

    /// <summary>The file is modified in the working directory.</summary>
    WorkTreeModified = 1 << 8,

    /// <summary>The file is deleted from the working directory.</summary>
    WorkTreeDeleted = 1 << 9,

    /// <summary>The file changed type in the working directory.</summary>
    WorkTreeTypeChange = 1 << 10,

    /// <summary>
    /// The file is renamed in the working directory (with <see cref="GitStatusOptionFlags.RenamesIndexToWorkDir"/>).
    /// </summary>
    WorkTreeRenamed = 1 << 11,

    /// <summary>The file can't be read (with <see cref="GitStatusOptionFlags.IncludeUnreadable"/>).</summary>
    WorkTreeUnreadable = 1 << 12,

    /// <summary>The file is ignored.</summary>
    Ignored = 1 << 14,

    /// <summary>The file has conflicts in the index.</summary>
    Conflicted = 1 << 15,

    /// <summary>
    /// <see cref="GitRepository.GetFileStatus"/> only: the path matched no file.
    /// </summary>
    NotFound = 1u << 30,

    /// <summary>
    /// <see cref="GitRepository.GetFileStatus"/> only: the path matched more than one file, like a directory or a
    /// pattern.
    /// </summary>
    Ambiguous = 1u << 31
}

/// <summary>
/// Which comparisons a status makes.
/// </summary>
[PublicAPI]
public enum GitStatusShow
{
    /// <summary>HEAD to index, and index to working directory (like <c>git status</c>).</summary>
    IndexAndWorkDir = 0,

    /// <summary>HEAD to index only.</summary>
    IndexOnly = 1,

    /// <summary>Index to working directory only.</summary>
    WorkDirOnly = 2
}

/// <summary>
/// Flags that control a status.
/// </summary>
[Flags, PublicAPI]
public enum GitStatusOptionFlags : uint
{
    /// <summary>Only tracked files are included.</summary>
    None = 0,

    /// <summary>Include untracked files.</summary>
    IncludeUntracked = 1 << 0,

    /// <summary>Include ignored files.</summary>
    IncludeIgnored = 1 << 1,

    /// <summary>Include unmodified files.</summary>
    IncludeUnmodified = 1 << 2,

    /// <summary>Leave out submodules (files that are a submodule in every compared side).</summary>
    ExcludeSubmodules = 1 << 3,

    /// <summary>Include the files of untracked directories (instead of only the directory).</summary>
    RecurseUntrackedDirectories = 1 << 4,

    /// <summary>The pathspec entries are literal paths, not patterns.</summary>
    DisablePathSpecMatch = 1 << 5,

    /// <summary>Include the files of ignored directories (instead of only the directory).</summary>
    RecurseIgnoredDirectories = 1 << 6,

    /// <summary>Look for renames between HEAD and the index.</summary>
    RenamesHeadToIndex = 1 << 7,

    /// <summary>Look for renames between the index and the working directory.</summary>
    RenamesIndexToWorkDir = 1 << 8,

    /// <summary>Sort the entries by path, case-sensitively.</summary>
    SortCaseSensitively = 1 << 9,

    /// <summary>Sort the entries by path, case-insensitively.</summary>
    SortCaseInsensitively = 1 << 10,

    /// <summary>Look for renames among rewritten files too.</summary>
    RenamesFromRewrites = 1 << 11,

    /// <summary>Don't read the index from disk again first.</summary>
    NoRefresh = 1 << 12,

    /// <summary>
    /// Write the stat data of files whose contents didn't change to the index (and the index to disk); not with
    /// <see cref="NoRefresh"/>.
    /// </summary>
    UpdateIndex = 1 << 13,

    /// <summary>Include unreadable files.</summary>
    IncludeUnreadable = 1 << 14,

    /// <summary>Include unreadable files as untracked ones.</summary>
    IncludeUnreadableAsUntracked = 1 << 15,

    /// <summary>The defaults of <c>git status</c>: untracked and ignored files, untracked directories recursed.</summary>
    Defaults = IncludeIgnored | IncludeUntracked | RecurseUntrackedDirectories
}

/// <summary>
/// How to compute a status.
/// </summary>
[PublicAPI]
public sealed class GitStatusOptions
{
    /// <summary>Which comparisons to make.</summary>
    public GitStatusShow Show { get; set; } = GitStatusShow.IndexAndWorkDir;

    /// <summary>
    /// What to include, and how. None by default; passing no options at all uses
    /// <see cref="GitStatusOptionFlags.Defaults"/>.
    /// </summary>
    public GitStatusOptionFlags Flags { get; set; }

    /// <summary>
    /// Paths or patterns that limit the status (like <see cref="GitPathspec"/>); empty for every path. With
    /// <see cref="GitStatusOptionFlags.DisablePathSpecMatch"/>, they are literal paths.
    /// </summary>
    public IReadOnlyList<string>? Pathspec { get; set; }

    /// <summary>The tree to compare the index with; <see langword="null"/> for HEAD's.</summary>
    public GitTree? Baseline { get; set; }

    /// <summary>The similarity for a file to be a rename; 0 for the default (50).</summary>
    public ushort RenameThreshold { get; set; }
}
