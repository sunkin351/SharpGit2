using JetBrains.Annotations;

using SharpGit2.Managed.Diff;

namespace SharpGit2.Managed.Merge;

/// <summary>
/// Flags that control how a merge runs.
/// </summary>
[Flags, PublicAPI]
public enum GitMergeFlags : uint
{
    /// <summary>No options.</summary>
    None = 0,

    /// <summary>
    /// Detects renames between the common ancestor and either side, so that a file modified on one side and renamed
    /// on the other can still be merged.
    /// </summary>
    FindRenames = 1u << 0,

    /// <summary>
    /// Stops at the first conflict instead of trying to resolve the rest. The merge throws a
    /// <see cref="GitMergeConflictException"/> and returns no index.
    /// </summary>
    FailOnConflict = 1u << 1,

    /// <summary>
    /// Do not write the resolve-undo (REUC) extension to the generated index.
    /// </summary>
    SkipReuc = 1u << 2,

    /// <summary>
    /// If the commits being merged have several merge bases, don't build a recursive merge base by merging them;
    /// use the first base instead. This gives a merge base similar to <c>git-merge-resolve</c>.
    /// </summary>
    NoRecursive = 1u << 3,

    /// <summary>
    /// Treat this merge as the one that produces a virtual base for a recursive merge. No conflicts are reported;
    /// conflicting regions keep their conflict markers in the result.
    /// </summary>
    VirtualBase = 1u << 4
}

/// <summary>Options for merging trees and commits.</summary>
[PublicAPI]
public sealed class GitMergeOptions
{
    /// <summary>The default <see cref="RenameThreshold"/> (50).</summary>
    public const uint DefaultRenameThreshold = 50;

    /// <summary>The default <see cref="TargetLimit"/> (1000).</summary>
    public const uint DefaultTargetLimit = 1000;

    /// <summary>
    /// How the merge runs; <see cref="GitMergeFlags.FindRenames"/> by default.
    /// </summary>
    public GitMergeFlags Flags { get; set; } = GitMergeFlags.FindRenames;

    /// <summary>
    /// Similarity needed to consider a file renamed; 0 for the default (50). With <see cref="GitMergeFlags.FindRenames"/>,
    /// added files are compared with deleted files to measure their similarity. A pair more similar than the threshold
    /// (percentage-wise) is treated as a rename.
    /// </summary>
    public uint RenameThreshold { get; set; }

    /// <summary>
    /// Maximum number of rename sources to examine; 0 for the <c>merge.renameLimit</c> (or <c>diff.renameLimit</c>)
    /// configuration, which is 1000 by default. When there are more rename candidates (add / delete pairs) than this,
    /// inexact rename detection is aborted.
    /// </summary>
    public uint TargetLimit { get; set; }

    /// <summary>
    /// How to measure the similarity of files; <see langword="null"/> for the default (a
    /// <see cref="GitHashSignature"/> ignoring whitespace changes, which leaves files that are too small out).
    /// </summary>
    public GitDiffSimilarityMetric? Metric { get; set; }

    /// <summary>
    /// Maximum number of common ancestors merged to build a virtual merge base for a criss-cross merge. Past this
    /// limit, the next ancestor is used as it is instead of being merged. The default (0) is unlimited.
    /// </summary>
    public uint RecursionLimit { get; set; }

    /// <summary>
    /// The merge driver used when both sides of a merge have changed. <see langword="null"/> uses the
    /// <c>merge.default</c> configuration, which defaults to the <see cref="GitMergeDriverRegistry.Text"/> driver.
    /// </summary>
    public string? DefaultDriver { get; set; }

    /// <summary>
    /// Flags for handling conflicting content, for use with the standard (<c>text</c>) merge driver.
    /// </summary>
    public GitMergeFileFavor FileFavor { get; set; }

    /// <summary>
    /// File-level merge flags.
    /// </summary>
    public GitMergeFileFlags FileFlags { get; set; }

    internal GitMergeOptions Clone() => (GitMergeOptions)this.MemberwiseClone();
}

/// <summary>The kinds of merge that are possible.</summary>
[Flags]
public enum GitMergeAnalysis
{
    /// <summary>No merge is possible (unused).</summary>
    None = 0,

    /// <summary>A regular merge: HEAD and the given input each have commits the other lacks, so the
    /// divergent commits must be merged.</summary>
    Normal = 1 << 0,

    /// <summary>All the given merge inputs are reachable from HEAD, so the repository is up to date and no merge
    /// is needed.</summary>
    UpToDate = 1 << 1,

    /// <summary>The given input is a fast-forward of HEAD, so no merge is needed. The caller can instead
    /// check out the given input.</summary>
    FastForward = 1 << 2,

    /// <summary>HEAD refers to a branch that has no commit yet, so no merge can happen. The caller may
    /// want to point HEAD at the target commit(s).</summary>
    Unborn = 1 << 3
}

/// <summary>The user's preference for fast-forward merges, from the <c>merge.ff</c> configuration.</summary>
[Flags]
public enum GitMergePreference
{
    /// <summary>No configuration setting expresses a preference for how merges should be done.</summary>
    None = 0,

    /// <summary>The <c>merge.ff=false</c> setting is present, so the user doesn't want a fast-forward merge.</summary>
    NoFastForward = 1 << 0,

    /// <summary>The <c>merge.ff=only</c> setting is present, so the user only wants fast-forward merges.</summary>
    FastForwardOnly = 1 << 1
}
