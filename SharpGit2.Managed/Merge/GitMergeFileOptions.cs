namespace SharpGit2.Managed.Merge;

/// <summary>
/// Which side resolves conflicting regions of a file.
/// </summary>
public enum GitMergeFileFavor
{
    /// <summary>
    /// Conflicting regions are written with conflict markers. This is the default.
    /// </summary>
    Normal = 0,

    /// <summary>
    /// Conflicting regions take our side, and the merge has no conflicts.
    /// </summary>
    Ours = 1,

    /// <summary>
    /// Conflicting regions take their side, and the merge has no conflicts.
    /// </summary>
    Theirs = 2,

    /// <summary>
    /// Conflicting regions take the lines of both sides, and the merge has no conflicts.
    /// </summary>
    Union = 3
}

/// <summary>
/// File merging flags.
/// </summary>
[Flags]
public enum GitMergeFileFlags : uint
{
    /// <summary>
    /// The defaults.
    /// </summary>
    Default = 0,

    /// <summary>
    /// Standard conflict markers.
    /// </summary>
    StyleMerge = 1u << 0,

    /// <summary>
    /// diff3-style conflicts, with the ancestor's lines.
    /// </summary>
    StyleDiff3 = 1u << 1,

    /// <summary>
    /// Condenses regions without letters or digits into the conflicts around them.
    /// </summary>
    SimplifyAlnum = 1u << 2,

    /// <summary>
    /// Ignores all whitespace.
    /// </summary>
    IgnoreWhitespace = 1u << 3,

    /// <summary>
    /// Ignores changes in the amount of whitespace.
    /// </summary>
    IgnoreWhitespaceChange = 1u << 4,

    /// <summary>
    /// Ignores whitespace at the end of lines.
    /// </summary>
    IgnoreWhitespaceEol = 1u << 5,

    /// <summary>
    /// Uses the "patience diff" algorithm.
    /// </summary>
    DiffPatience = 1u << 6,

    /// <summary>
    /// Takes extra time to find the minimal diff.
    /// </summary>
    DiffMinimal = 1u << 7,

    /// <summary>
    /// zdiff3 ("zealous diff3")-style conflicts.
    /// </summary>
    StyleZDiff3 = 1u << 8,

    /// <summary>
    /// When common regions have changed, keeps the conflict markers in the file and accepts that as the result
    /// (used by merges; files merged by <see cref="GitMergeFile"/> report their conflicts either way).
    /// </summary>
    AcceptConflicts = 1u << 9
}

/// <summary>
/// Options for merging a file.
/// </summary>
public sealed class GitMergeFileOptions
{
    /// <summary>
    /// The default size of conflict markers.
    /// </summary>
    public const int DefaultMarkerSize = 7;

    /// <summary>
    /// The label of the ancestor in diff3-style conflicts; <see langword="null"/> for the ancestor's path.
    /// </summary>
    public string? AncestorLabel { get; set; }

    /// <summary>
    /// The label of our side in conflicts; <see langword="null"/> for our path.
    /// </summary>
    public string? OurLabel { get; set; }

    /// <summary>
    /// The label of their side in conflicts; <see langword="null"/> for their path.
    /// </summary>
    public string? TheirLabel { get; set; }

    /// <summary>
    /// The side that resolves conflicting regions.
    /// </summary>
    public GitMergeFileFavor Favor { get; set; }

    /// <summary>
    /// How to merge: the conflict style, whitespace handling and diff algorithm.
    /// </summary>
    public GitMergeFileFlags Flags { get; set; }

    /// <summary>
    /// The size of conflict markers (like <c>&lt;&lt;&lt;&lt;&lt;&lt;&lt;</c>); 0 for
    /// <see cref="DefaultMarkerSize"/>.
    /// </summary>
    public ushort MarkerSize { get; set; }

    internal GitMergeFileOptions Clone() => (GitMergeFileOptions)this.MemberwiseClone();
}

/// <summary>
/// A side of a file merge.
/// </summary>
public sealed class GitMergeFileInput
{
    /// <summary>
    /// The contents of the file.
    /// </summary>
    public ReadOnlyMemory<byte> Content { get; init; }

    /// <summary>
    /// The path of the file, or <see langword="null"/> to not merge the path.
    /// </summary>
    public string? Path { get; init; }

    /// <summary>
    /// The mode of the file, or <see cref="GitFileMode.Unreadable"/> (0) to not merge the mode.
    /// </summary>
    public GitFileMode Mode { get; init; }
}

/// <summary>
/// The result of a file merge.
/// </summary>
public sealed class GitMergeFileResult
{
    internal GitMergeFileResult(bool automergeable, string? path, GitFileMode mode, ReadOnlyMemory<byte> content)
    {
        this.Automergeable = automergeable;
        this.Path = path;
        this.Mode = mode;
        this.Content = content;
    }

    /// <summary>
    /// Whether the merge was clean; when not, <see cref="Content"/> has conflict markers.
    /// </summary>
    public bool Automergeable { get; }

    /// <summary>
    /// The path the merged file should use, or <see langword="null"/> when the sides were renamed differently.
    /// </summary>
    public string? Path { get; }

    /// <summary>
    /// The mode the merged file should use.
    /// </summary>
    public GitFileMode Mode { get; }

    /// <summary>
    /// The contents of the merged file.
    /// </summary>
    public ReadOnlyMemory<byte> Content { get; }
}
