using JetBrains.Annotations;

using SharpGit2.Managed.Submodule;

namespace SharpGit2.Managed.Diff;

/// <summary>
/// Called just before a delta is added to a diff being generated. Throw to stop
/// generating the diff; the exception comes out of the call that makes the diff.
/// </summary>
/// <param name="diffSoFar">The diff, with the deltas added so far.</param>
/// <param name="deltaToAdd">The delta about to be added.</param>
/// <param name="matchedPathspec">The pathspec pattern that matched, or <see langword="null"/> without a pathspec.</param>
/// <returns><see langword="true"/> to add the delta, <see langword="false"/> to leave it out.</returns>
[PublicAPI]
public delegate bool GitDiffNotifyCallback(GitDiff diffSoFar, GitDiffDelta deltaToAdd, string? matchedPathspec);

/// <summary>
/// Called before each comparison of a diff being generated. Throw to stop
/// generating the diff; the exception comes out of the call that makes the diff.
/// </summary>
/// <param name="diffSoFar">The diff, with the deltas added so far.</param>
/// <param name="oldPath">The path on the old side, or <see langword="null"/>.</param>
/// <param name="newPath">The path on the new side, or <see langword="null"/>.</param>
[PublicAPI]
public delegate void GitDiffProgressCallback(GitDiff diffSoFar, string? oldPath, string? newPath);

/// <summary>
/// How to generate a diff. A new instance has the default options.
/// </summary>
[PublicAPI]
public sealed class GitDiffOptions
{
    /// <summary>What the diff includes and how it compares files.</summary>
    public GitDiffOptionFlags Flags { get; set; }

    /// <summary>
    /// Overrides the ignore setting of every submodule in the diff. <see cref="GitSubmoduleIgnoreType.Unspecified"/>
    /// uses <c>diff.ignoreSubmodules</c>.
    /// </summary>
    public GitSubmoduleIgnoreType IgnoreSubmodules { get; set; } = GitSubmoduleIgnoreType.Unspecified;

    /// <summary>
    /// Paths or patterns that limit the diff (like <see cref="GitPathspec"/>); empty for every path. With
    /// <see cref="GitDiffOptionFlags.DisablePathSpecMatch"/>, they are literal paths.
    /// </summary>
    public IReadOnlyList<string>? Pathspec { get; set; }

    /// <summary>Called before each delta is added, to leave it out or stop.</summary>
    public GitDiffNotifyCallback? Notify { get; set; }

    /// <summary>Called before each comparison.</summary>
    public GitDiffProgressCallback? Progress { get; set; }

    /// <summary>The number of unchanged lines around a change in a hunk.</summary>
    public int ContextLines { get; set; } = 3;

    /// <summary>The largest number of unchanged lines between two hunks before they are merged into one.</summary>
    public int InterhunkLines { get; set; }

    /// <summary>
    /// The object id type of the diff. Without a repository (diffs of buffers) it defaults to SHA-1; with one, it must
    /// be the repository's (or unset).
    /// </summary>
    public GitObjectIDType ObjectIdType { get; set; }

    /// <summary>The number of hex digits to show of object ids; 0 for <c>core.abbrev</c> (or 7).</summary>
    public ushort IdAbbreviation { get; set; }

    /// <summary>
    /// The size, in bytes, above which a blob is treated as binary; 0 for the default (512MB), negative for no limit.
    /// </summary>
    public long MaxSize { get; set; }

    /// <summary>The virtual directory of old file names in patches; <see langword="null"/> for <c>a/</c>.</summary>
    public string? OldPrefix { get; set; }

    /// <summary>The virtual directory of new file names in patches; <see langword="null"/> for <c>b/</c>.</summary>
    public string? NewPrefix { get; set; }

    /// <summary>
    /// Stops generating the diff after the step that made a delta this returns <see langword="true"/> for.
    /// </summary>
    internal Predicate<GitDiffDelta>? StopAfter { get; set; }

    internal GitDiffOptions Clone() => (GitDiffOptions)this.MemberwiseClone();
}
