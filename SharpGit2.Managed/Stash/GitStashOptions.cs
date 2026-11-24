using JetBrains.Annotations;

using SharpGit2.Managed.Checkout;

namespace SharpGit2.Managed.Stash;

/// <summary>
/// Flags that change what a stash saves.
/// </summary>
[Flags, PublicAPI]
public enum GitStashFlags : uint
{
    /// <summary>The default: the staged and unstaged changes are stashed, and then reset to HEAD.</summary>
    None = 0,

    /// <summary>The changes that are staged stay in the index and the working directory.</summary>
    KeepIndex = 1 << 0,

    /// <summary>The untracked files are stashed too, and then removed from the working directory.</summary>
    IncludeUntracked = 1 << 1,

    /// <summary>The ignored files are stashed too, and then removed from the working directory.</summary>
    IncludeIgnored = 1 << 2,

    /// <summary>The index and the working directory are left as they are.</summary>
    KeepAll = 1 << 3,
}

/// <summary>
/// Options for saving a stash.
/// </summary>
[PublicAPI]
public sealed class GitStashSaveOptions
{
    /// <summary>How to stash.</summary>
    public GitStashFlags Flags { get; set; }

    /// <summary>The author and committer of the stash commits. Required.</summary>
    public GitSignature? Stasher { get; set; }

    /// <summary>The description of the stash; <see langword="null"/> for the default "WIP on &lt;branch&gt;: ...".</summary>
    public string? Message { get; set; }

    /// <summary>
    /// Literal paths (not patterns) of the files to stash; empty or <see langword="null"/> for every changed file.
    /// The stash then holds HEAD's version of every other file.
    /// </summary>
    public IReadOnlyList<string>? Paths { get; set; }
}

/// <summary>
/// Flags that change how a stash is applied.
/// </summary>
[Flags, PublicAPI]
public enum GitStashApplyFlags : uint
{
    /// <summary>The default: the stashed changes are restored in the working directory only.</summary>
    None = 0,

    /// <summary>The stashed changes to the index are restored in the index too.</summary>
    ReinstateIndex = 1 << 0,
}

/// <summary>
/// The steps of applying a stash.
/// </summary>
[PublicAPI]
public enum GitStashApplyProgress
{
    /// <summary>Nothing is happening yet.</summary>
    None = 0,

    /// <summary>The stashed data is being read from the object database.</summary>
    LoadingStash,

    /// <summary>The stored index is being analyzed.</summary>
    AnalyzeIndex,

    /// <summary>The modified files are being analyzed.</summary>
    AnalyzeModified,

    /// <summary>Untracked and ignored files are being examined.</summary>
    AnalyzeUntracked,

    /// <summary>Untracked files are being written to the working directory.</summary>
    CheckoutUntracked,

    /// <summary>Modified files are being written to the working directory.</summary>
    CheckoutModified,

    /// <summary>The stash was applied successfully.</summary>
    Done,
}

/// <summary>
/// Called as a stash is applied.
/// </summary>
/// <returns><see langword="false"/> to stop applying the stash.</returns>
public delegate bool GitStashApplyProgressCallback(GitStashApplyProgress progress);

/// <summary>
/// How to apply a stash.
/// </summary>
[PublicAPI]
public sealed class GitStashApplyOptions
{
    /// <summary>How to apply the stash.</summary>
    public GitStashApplyFlags Flags { get; set; }

    /// <summary>
    /// How to write the files to the working directory; <see langword="null"/> for the defaults. They aren't changed:
    /// the stash works on a copy that adds <see cref="GitCheckoutStrategy.NoRefresh"/>, labels the conflict sides
    /// "Updated upstream" and "Stashed changes" unless labels are set, and uses the index as the baseline of the
    /// modified files.
    /// </summary>
    public GitCheckoutOptions? CheckoutOptions { get; set; }

    /// <summary>Called as the stash is applied; can stop it.</summary>
    public GitStashApplyProgressCallback? Progress { get; set; }
}
