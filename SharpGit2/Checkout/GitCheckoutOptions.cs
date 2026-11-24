using JetBrains.Annotations;

using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Checkout;

/// <summary>
/// A tree or an index; the baseline of a checkout (see <see cref="GitCheckoutOptions.Baseline"/>).
/// </summary>
public union GitTreeOrIndex(GitTree, GitIndex);

/// <summary>
/// Called for the paths selected by <see cref="GitCheckoutOptions.NotifyFlags"/>, while a checkout works out what to
/// do and before it changes any file.
/// </summary>
/// <param name="why">Why the path is reported (a single flag).</param>
/// <param name="path">The path, relative to the working directory.</param>
/// <param name="baseline">The path in the baseline, or <see langword="null"/> when it isn't there.</param>
/// <param name="target">The path in the checkout target, or <see langword="null"/> when it isn't there.</param>
/// <param name="workDir">The path in the working directory, or <see langword="null"/> when it isn't there.</param>
/// <returns>
/// <see langword="true"/> to go on; <see langword="false"/> to cancel the checkout, which then returns
/// <see langword="false"/> without having changed any file. Exceptions also cancel it and come out of the call.
/// </returns>
[PublicAPI]
public delegate bool GitCheckoutNotifyCallback(
    GitCheckoutNotifyFlags why,
    string path,
    GitDiffFile? baseline,
    GitDiffFile? target,
    GitDiffFile? workDir);

/// <summary>
/// Called as a checkout makes progress.
/// </summary>
/// <param name="path">The path just handled, or <see langword="null"/> for the first call (before any step).</param>
/// <param name="completedSteps">The number of steps done so far.</param>
/// <param name="totalSteps">The number of steps in the checkout.</param>
[PublicAPI]
public delegate void GitCheckoutProgressCallback(string? path, int completedSteps, int totalSteps);

/// <summary>
/// Options for checking out files (see <see cref="GitRepository.CheckoutHead"/>,
/// <see cref="GitRepository.CheckoutIndex"/> and <see cref="GitRepository.CheckoutTree"/>).
/// </summary>
/// <remarks>
/// Performance data isn't reported through a callback: the file system calls are counted by the
/// <c>sharpgit2.directory_creation_calls</c>, <c>sharpgit2.stat_calls</c> and <c>sharpgit2.chmod_calls</c>
/// counters of the "SharpGit2" <see cref="System.Diagnostics.Metrics.Meter"/>, for every operation.
/// </remarks>
[PublicAPI]
public sealed class GitCheckoutOptions
{
    /// <summary>
    /// How to check out; the default is <see cref="GitCheckoutStrategy.Safe"/>.
    /// </summary>
    public GitCheckoutStrategy Strategy { get; set; }

    /// <summary>
    /// Whether to write the blobs as they are, without filters like the CRLF conversion.
    /// </summary>
    public bool DisableFilters { get; set; }

    /// <summary>
    /// The mode of the directories the checkout creates (the umask applies); 0 for 0755.
    /// </summary>
    public UnixFileMode DirectoryMode { get; set; }

    /// <summary>
    /// The mode of the files the checkout writes; 0 for 0644 or 0755, as the blob's entry says.
    /// </summary>
    public UnixFileMode FileMode { get; set; }

    /// <summary>
    /// How files are opened for writing. The default, <see cref="System.IO.FileMode.Create"/>, creates the file or
    /// truncates it. <see cref="System.IO.FileMode.Append"/> appends to an existing file, and
    /// <see cref="System.IO.FileMode.CreateNew"/> fails if it exists.
    /// </summary>
    public FileMode FileOpenMode { get; set; } = System.IO.FileMode.Create;

    /// <summary>
    /// The cases that <see cref="Notify"/> is called for.
    /// </summary>
    public GitCheckoutNotifyFlags NotifyFlags { get; set; }

    /// <summary>
    /// Called for the cases in <see cref="NotifyFlags"/>; can cancel the checkout.
    /// </summary>
    public GitCheckoutNotifyCallback? Notify { get; set; }

    /// <summary>
    /// Called as the checkout makes progress.
    /// </summary>
    public GitCheckoutProgressCallback? Progress { get; set; }

    /// <summary>
    /// Paths or patterns (like <see cref="GitPathspec"/>) of the files to check out; empty or <see langword="null"/>
    /// for all of them. With <see cref="GitCheckoutStrategy.DisablePathspecMatch"/>, they are literal paths.
    /// </summary>
    public IReadOnlyList<string>? Paths { get; set; }

    /// <summary>
    /// What the working directory is expected to hold; <see langword="null"/> for HEAD's tree (or nothing when the
    /// repository has no index file yet). A working directory that differs from it produces conflicts.
    /// </summary>
    public GitTreeOrIndex? Baseline { get; set; }

    /// <summary>
    /// The directory to check out into instead of the working directory; created if needed. This allows checking out
    /// from a bare repository.
    /// </summary>
    public string? TargetDirectory { get; set; }

    /// <summary>
    /// The name of the ancestor side in conflict markers.
    /// </summary>
    public string? AncestorLabel { get; set; }

    /// <summary>
    /// The name of our side in conflict markers.
    /// </summary>
    public string? OurLabel { get; set; }

    /// <summary>
    /// The name of their side in conflict markers.
    /// </summary>
    public string? TheirLabel { get; set; }

    internal GitCheckoutOptions Clone() => (GitCheckoutOptions)this.MemberwiseClone();
}

/// <summary>
/// How a checkout treats the working directory.
/// </summary>
[Flags]
public enum GitCheckoutStrategy : uint
{
    /// <summary>
    /// Permits updates that could overwrite uncommitted data, as long as the uncommitted changes do not touch the
    /// files being checked out. Such changes are left in place. This is the default.
    /// </summary>
    Safe = 0,

    /// <summary>
    /// Allow all updates to force the working directory to look like the index, possibly losing data.
    /// </summary>
    Force = 1u << 1,

    /// <summary>
    /// Allow checkout to recreate missing files.
    /// </summary>
    RecreateMissing = 1u << 2,

    /// <summary>
    /// Allow safe updates even when conflicts are found.
    /// </summary>
    AllowConflicts = 1u << 4,

    /// <summary>
    /// Remove untracked files not in the index (that are not ignored).
    /// </summary>
    RemoveUntracked = 1u << 5,

    /// <summary>
    /// Remove ignored files not in the index.
    /// </summary>
    RemoveIgnored = 1u << 6,

    /// <summary>
    /// Only update files that exist; don't create new ones.
    /// </summary>
    UpdateOnly = 1u << 7,

    /// <summary>
    /// Don't update the index entries as the checkout goes. Implies
    /// <see cref="DontWriteIndex"/>.
    /// </summary>
    DontUpdateIndex = 1u << 8,

    /// <summary>
    /// Don't refresh the index and configuration from disk before checking out.
    /// </summary>
    NoRefresh = 1u << 9,

    /// <summary>
    /// Allow checkout to skip unmerged files.
    /// </summary>
    SkipUnmerged = 1u << 10,

    /// <summary>
    /// For unmerged files, check out stage 2 ("ours") from the index.
    /// </summary>
    UseOurs = 1u << 11,

    /// <summary>
    /// For unmerged files, check out stage 3 ("theirs") from the index.
    /// </summary>
    UseTheirs = 1u << 12,

    /// <summary>
    /// Treat <see cref="GitCheckoutOptions.Paths"/> as a list of exact paths, not patterns.
    /// </summary>
    DisablePathspecMatch = 1u << 13,

    /// <summary>
    /// Recursively check out submodules with the same options. Not implemented yet.
    /// </summary>
    UpdateSubmodules = 1u << 16,

    /// <summary>
    /// Recursively check out submodules if HEAD moved in the super repository. Not implemented yet.
    /// </summary>
    UpdateSubmodulesIfChanged = 1u << 17,

    /// <summary>
    /// Skip directories that are in use, leaving them empty.
    /// </summary>
    SkipLockedDirectories = 1u << 18,

    /// <summary>
    /// Keep ignored files that exist in the checkout target, instead of overwriting them.
    /// </summary>
    DontOverwriteIgnored = 1u << 19,

    /// <summary>
    /// Write normal merge files for conflicts.
    /// </summary>
    ConflictStyleMerge = 1u << 20,

    /// <summary>
    /// Include the common ancestor in diff3 style conflict files.
    /// </summary>
    ConflictStyleDiff3 = 1u << 21,

    /// <summary>
    /// Don't remove existing files or folders (for example ones that only differ in case on a case-insensitive file
    /// system); files keep their existing names and are written through existing symbolic links.
    /// </summary>
    DontRemoveExisting = 1u << 22,

    /// <summary>
    /// Normally checkout writes the index when it is done; this stops that.
    /// </summary>
    DontWriteIndex = 1u << 23,

    /// <summary>
    /// Work out and report (through <see cref="GitCheckoutOptions.Notify"/>) what would be done, without changing
    /// the working directory or the index.
    /// </summary>
    DryRun = 1u << 24,

    /// <summary>
    /// Include the common ancestor in zdiff3 style conflict files.
    /// </summary>
    ConflictStyleZDiff3 = 1u << 25,

    /// <summary>
    /// Do not check out anything, and do not call the callbacks. Mostly useful to pass checkout options to an
    /// operation that does its own checkout, like <see cref="GitRepository.CloneAsync"/>.
    /// </summary>
    None = 1u << 30
}

/// <summary>
/// The cases that <see cref="GitCheckoutOptions.Notify"/> is called for.
/// </summary>
[Flags]
public enum GitCheckoutNotifyFlags : uint
{
    /// <summary>Don't notify about any path.</summary>
    None = 0,

    /// <summary>
    /// Paths that conflict.
    /// </summary>
    Conflict = 1u << 0,

    /// <summary>
    /// "Dirty" files: files that need no update but no longer match the baseline. Core git reports these too, but they
    /// don't stop the checkout.
    /// </summary>
    Dirty = 1u << 1,

    /// <summary>
    /// Every file that is changed.
    /// </summary>
    Updated = 1u << 2,

    /// <summary>
    /// Untracked files.
    /// </summary>
    Untracked = 1u << 3,

    /// <summary>
    /// Ignored files.
    /// </summary>
    Ignored = 1u << 4,

    /// <summary>
    /// All of the above.
    /// </summary>
    All = 0x0FFFFu
}
