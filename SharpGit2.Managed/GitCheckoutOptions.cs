namespace SharpGit2.Managed;

/// <summary>
/// Options for checking out files.
/// </summary>
/// <remarks>Checkout itself is not implemented yet; only the strategy is used (e.g. to skip it when cloning).</remarks>
public struct GitCheckoutOptions
{
    /// <summary>
    /// How to check out; the default is <see cref="GitCheckoutStrategy.Safe"/>.
    /// </summary>
    public GitCheckoutStrategy Strategy;
}

/// <summary>
/// How a checkout treats the working directory.
/// </summary>
[Flags]
public enum GitCheckoutStrategy : uint
{
    /// <summary>
    /// Updates only what cannot overwrite uncommitted data. This is the default.
    /// </summary>
    Safe = 0,

    /// <summary>
    /// Allow all updates to force the working directory to look like the index.
    /// </summary>
    Force = 1 << 1,

    /// <summary>
    /// Allow checkout to recreate missing files.
    /// </summary>
    RecreateMissing = 1 << 2,

    /// <summary>
    /// Allow safe updates even when conflicts are found.
    /// </summary>
    AllowConflicts = 1 << 4,

    /// <summary>
    /// Remove untracked files not in the index (that are not ignored).
    /// </summary>
    RemoveUntracked = 1 << 5,

    /// <summary>
    /// Remove ignored files not in the index.
    /// </summary>
    RemoveIgnored = 1 << 6,

    /// <summary>
    /// Only update files that exist; don't create new ones.
    /// </summary>
    UpdateOnly = 1 << 7,

    /// <summary>
    /// Keeps the index entries from being updated as files are checked out.
    /// </summary>
    DontUpdateIndex = 1 << 8,

    /// <summary>
    /// Don't refresh the index from disk before operations.
    /// </summary>
    NoRefresh = 1 << 9,

    /// <summary>
    /// Show what would be done without changing anything.
    /// </summary>
    DryRun = 1 << 24,

    /// <summary>
    /// Do not check out anything.
    /// </summary>
    None = 1 << 30
}
