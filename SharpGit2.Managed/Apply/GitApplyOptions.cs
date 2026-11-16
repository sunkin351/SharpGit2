using JetBrains.Annotations;

using SharpGit2.Managed.Diff;

namespace SharpGit2.Managed.Apply;

/// <summary>
/// Where <see cref="GitRepository.Apply"/> applies a diff.
/// </summary>
[PublicAPI]
public enum GitApplyLocation
{
    /// <summary>The working directory, leaving the index alone (<c>git apply</c>).</summary>
    WorkDir = 0,

    /// <summary>The index, leaving the working directory alone (<c>git apply --cached</c>).</summary>
    Index = 1,

    /// <summary>Both the working directory and the index (<c>git apply --index</c>).</summary>
    Both = 2
}

/// <summary>
/// Flags for applying a diff.
/// </summary>
[Flags, PublicAPI]
public enum GitApplyFlags : uint
{
    /// <summary>The default: the diff is applied.</summary>
    None = 0,

    /// <summary>Only check that the diff applies; nothing is changed (<c>git apply --check</c>).</summary>
    Check = 1 << 0
}

/// <summary>
/// What to do with a delta or a hunk that is about to be applied: the return value of the delta and hunk callbacks.
/// </summary>
[PublicAPI]
public enum GitApplyCallbackResult
{
    /// <summary>Apply it.</summary>
    Apply = 0,

    /// <summary>Leave it out, and go on with the rest.</summary>
    Skip,

    /// <summary>Stop applying; nothing is changed.</summary>
    Abort
}

/// <summary>
/// Called for each delta (file) before it's applied.
/// </summary>
public delegate GitApplyCallbackResult GitApplyDeltaCallback(GitDiffDelta delta);

/// <summary>
/// Called for each hunk before it's applied.
/// </summary>
/// <remarks>
/// The hunks after a skipped one are looked for where they would be without the skipped hunk.
/// </remarks>
public delegate GitApplyCallbackResult GitApplyHunkCallback(GitDiffHunk hunk);

/// <summary>
/// How to apply a diff. The options can be reused.
/// </summary>
[PublicAPI]
public sealed class GitApplyOptions
{
    /// <summary>Called for each delta (file) before it's applied; can skip it or stop applying.</summary>
    public GitApplyDeltaCallback? DeltaCallback { get; set; }

    /// <summary>Called for each hunk before it's applied; can skip it or stop applying.</summary>
    public GitApplyHunkCallback? HunkCallback { get; set; }

    /// <summary>How to apply the diff.</summary>
    public GitApplyFlags Flags { get; set; }
}
