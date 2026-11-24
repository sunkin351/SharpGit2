using System.Diagnostics.CodeAnalysis;

using CommunityToolkit.HighPerformance.Buffers;

using JetBrains.Annotations;

using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Worktree;

/// <summary>
/// What <see cref="GitWorktree.Prune"/> and <see cref="GitWorktree.IsPrunable"/> allow.
/// </summary>
/// <remarks>
/// Pruning always needs the worktree's git directory (<c>.git/worktrees/&lt;name&gt;</c>) to still exist in the parent
/// repository; these flags only lift the other checks. The worktree's branch is never deleted.
/// </remarks>
[Flags]
[PublicAPI]
public enum GitWorktreePruneFlags
{
    /// <summary>
    /// No overrides: only a worktree that isn't valid (see <see cref="GitWorktree.Validate"/>), such as one whose
    /// working directory was deleted, and isn't locked (see <see cref="GitWorktree.Lock"/>) is pruned. Only its git
    /// directory is deleted.
    /// </summary>
    None = 0,

    /// <summary>
    /// Prune the worktree even if it's valid. Without <see cref="WorkingTree"/>,
    /// its working directory is left behind, no longer a worktree.
    /// </summary>
    Valid = 1,

    /// <summary>
    /// Prune the worktree even if it's locked; the lock is deleted with the git
    /// directory.
    /// </summary>
    Locked = 2,

    /// <summary>
    /// Also delete the worktree's working directory, with everything in it, including uncommitted changes and
    /// untracked files. The directory is only deleted if its ".git" file still exists, so a directory that is no longer
    /// the worktree's isn't touched.
    /// </summary>
    WorkingTree = 4
}

/// <summary>
/// A linked worktree of a repository: a working directory with its own HEAD, index and per-worktree references, whose
/// git directory is <c>.git/worktrees/&lt;name&gt;</c> of the parent repository.
/// </summary>
/// <remarks>
/// Look one up with <see cref="GitRepository.WorktreeCollection.Lookup"/>, create one with
/// <see cref="GitRepository.WorktreeCollection.Add"/>, get the one of a worktree repository with
/// <see cref="OpenFromRepository"/>, and open its repository with <see cref="GitRepository.OpenFromWorktree"/>.
/// The instance reads the worktree's files when it's created: it doesn't hold the worktree open.
/// </remarks>
[PublicAPI]
public sealed class GitWorktree
{
    /// <summary>
    /// The name of the worktree: the name of its directory in <c>.git/worktrees/</c>.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// The working directory of the worktree, without a trailing separator.
    /// </summary>
    public string WorktreePath { get; }

    /// <summary>The ".git" file in the working directory, as the worktree's "gitdir" file says.</summary>
    internal string GitLinkPath { get; }

    // These are settable for the tests, which point them at invalid paths

    /// <summary>The worktree's git directory, <c>.git/worktrees/&lt;name&gt;/</c>.</summary>
    internal string GitDirectoryPath { get; set; }

    /// <summary>The git directory of the parent repository, as the worktree's "commondir" file says.</summary>
    internal string CommonDirectoryPath { get; set; }

    /// <summary>The working directory of the repository the worktree was looked up from, if it has one.</summary>
    internal string? ParentPath { get; set; }

    /// <summary>Whether the worktree was locked when last checked.</summary>
    internal bool Locked;

    private static readonly FileStreamOptions _lockStreamOptions = new()
    {
        Mode = FileMode.CreateNew,
        Access = FileAccess.Write,
        Share = FileShare.None
    };

    internal GitWorktree(string? parent, string directory, string name)
    {
        if (!IsWorktreeDirectory(directory))
        {
            throw new GitWorktreeException($"Given directory '{directory}' was not a worktree directory!");
        }

        GitPath.ValidatePathLength(null, directory);

        string common = ReadLink(directory, Constants.CommonDirFile)
                        ?? throw new GitWorktreeException($"Worktree directory '{directory}' has no commondir file!");
        string linkPath = ReadLink(directory, Constants.GitDirFile)
                          ?? throw new GitWorktreeException($"Worktree directory '{directory}' has no gitdir file!");

        this.Name = name;
        this.CommonDirectoryPath = common;
        this.GitLinkPath = linkPath;
        this.ParentPath = parent;
        this.WorktreePath = Path.GetDirectoryName(linkPath)!;
        this.GitDirectoryPath = GitRepository.PrettifyPath_Directory(directory, null);
        this.Locked = this.IsLocked();
    }

    /// <summary>
    /// Checks that the worktree is usable: its git directory has its files, and the parent repository's working
    /// directory, the parent repository's git directory and the worktree's working directory exist.
    /// </summary>
    /// <exception cref="GitWorktreeException">The worktree isn't valid; the message says why.</exception>
    public void Validate()
    {
        if (!IsWorktreeDirectory(this.GitDirectoryPath))
        {
            throw new GitWorktreeException($"Worktree git directory '{this.GitDirectoryPath}' is not valid!");
        }

        if (this.ParentPath != null && !Directory.Exists(this.ParentPath))
        {
            throw new GitWorktreeException($"Worktree parent directory '{this.ParentPath}' does not exist!");
        }

        if (!Directory.Exists(this.CommonDirectoryPath))
        {
            throw new GitWorktreeException($"Worktree common directory '{this.CommonDirectoryPath}' does not exist!");
        }

        if (!Directory.Exists(this.WorktreePath))
        {
            throw new GitWorktreeException($"Worktree directory '{this.WorktreePath}' does not exist!");
        }
    }

    /// <summary>
    /// Locks the worktree, which keeps it from being pruned (unless <see cref="GitWorktreePruneFlags.Locked"/> is
    /// given): writes the "locked" file, with <paramref name="reason"/>, to its git directory.
    /// </summary>
    /// <param name="reason">Why the worktree is locked; <see langword="null"/> or empty for no reason.</param>
    /// <returns>
    /// <see langword="true"/> if the worktree was locked, <see langword="false"/> if it already was; the existing lock
    /// and its reason are kept.
    /// </returns>
    public bool Lock(string? reason = null)
    {
        string lockFilePath = Path.Combine(this.GitDirectoryPath, Constants.WorktreeLockFile);
        StreamWriter writer;
        try
        {
            writer = new StreamWriter(lockFilePath, _lockStreamOptions);
        }
        catch (IOException e) when (e.FileAlreadyExists)
        {
            this.Locked = true; // Already locked, update locked field
            return false;
        }

        try
        {
            using (writer)
            {
                writer.Write(reason);
            }

            this.Locked = true;
            return true;
        }
        catch
        {
            File.Delete(lockFilePath);
            throw;
        }
    }

    /// <summary>
    /// Unlocks the worktree: deletes its "locked" file.
    /// </summary>
    /// <returns>
    /// <see langword="true"/> if the worktree was unlocked, <see langword="false"/> if it wasn't locked.
    /// </returns>
    public bool Unlock()
    {
        string path = Path.Combine(this.GitDirectoryPath, Constants.WorktreeLockFile);

        // File.Delete doesn't fail for a missing file
        if (!File.Exists(path))
        {
            this.Locked = false;
            return false;
        }

        File.Delete(path);
        this.Locked = false;
        return true;
    }

    /// <summary>
    /// Whether the worktree is locked, and why.
    /// </summary>
    /// <param name="reason">The reason it was locked with; empty for none, <see langword="null"/> if it isn't locked.</param>
    public bool IsLocked([NotNullWhen(true)] out string? reason)
    {
        reason = null;

        string path = Path.Combine(this.GitDirectoryPath, Constants.WorktreeLockFile);

        bool locked = Path.Exists(path);

        if (locked)
        {
            reason = File.ReadAllText(path);
        }

        return locked;
    }

    /// <summary>
    /// Whether the worktree is locked, without the reason.
    /// </summary>
    public bool IsLocked()
    {
        string path = Path.Combine(this.GitDirectoryPath, Constants.WorktreeLockFile);

        return Path.Exists(path);
    }

    private bool EnsurePrunable(GitWorktreePruneFlags flags, bool throwIfNotPrunable)
    {
        if ((flags & GitWorktreePruneFlags.Locked) == 0)
        {
            if (throwIfNotPrunable)
            {
                if (this.IsLocked(out string? reason))
                {
                    throw new GitWorktreeException(
                        string.IsNullOrEmpty(reason)
                            ? "Locked working tree is not prunable."
                            : "Locked working tree is not prunable. Lock reason: " + reason);
                }
            }
            else
            {
                if (this.IsLocked())
                {
                    return false;
                }
            }
        }

        if ((flags & GitWorktreePruneFlags.Valid) == 0)
        {
            bool valid = false;
            try
            {
                this.Validate();
                valid = true;
            }
            catch (GitWorktreeException)
            {
            }

            if (valid)
            {
                if (throwIfNotPrunable)
                {
                    throw new GitWorktreeException("Not pruning valid working tree!");
                }

                return false;
            }
        }

        string path = this.ParentGitDirectoryPath;

        if (!Path.Exists(path))
        {
            if (throwIfNotPrunable)
            {
                throw new GitWorktreeException($"Worktree git directory '{path}' does not exist!");
            }

            return false;
        }

        return true;
    }

    // "<commondir>/worktrees/<name>": the worktree's git directory, as the parent repository has it
    private string ParentGitDirectoryPath => Path.Combine(this.CommonDirectoryPath, Constants.WorktreesDir, this.Name);

    /// <summary>
    /// Whether <see cref="Prune"/> would prune the worktree with <paramref name="flags"/>: it isn't locked (unless
    /// <see cref="GitWorktreePruneFlags.Locked"/>), isn't valid (unless <see cref="GitWorktreePruneFlags.Valid"/>),
    /// and its git directory still exists in the parent repository.
    /// </summary>
    public bool IsPrunable(GitWorktreePruneFlags flags)
    {
        return this.EnsurePrunable(flags, false);
    }

    /// <summary>
    /// Prunes the worktree: deletes its git directory from the parent repository, and its working directory too with
    /// <see cref="GitWorktreePruneFlags.WorkingTree"/>.
    /// </summary>
    /// <remarks>The worktree's branch is kept.</remarks>
    /// <exception cref="GitWorktreeException">
    /// The worktree isn't prunable with <paramref name="flags"/> (see <see cref="IsPrunable"/>).
    /// </exception>
    public void Prune(GitWorktreePruneFlags flags)
    {
        this.EnsurePrunable(flags, true);

        // Delete the worktree's git directory, read-only files included
        FileSystemHelpers.RemoveDirectoryRecursive(this.ParentGitDirectoryPath, null, DirectoryRemoveOptions.RemoveFiles);

        // The working directory is only deleted when requested, and only if it still exists
        if ((flags & GitWorktreePruneFlags.WorkingTree) == 0 || !Path.Exists(this.GitLinkPath))
        {
            return;
        }

        FileSystemHelpers.RemoveDirectoryRecursive(this.WorktreePath, null, DirectoryRemoveOptions.RemoveFiles);
    }

    /// <summary>
    /// The worktree of <paramref name="repository"/>, which must be a linked worktree.
    /// </summary>
    /// <exception cref="GitWorktreeException">
    /// <paramref name="repository"/> isn't a linked worktree, or its files aren't valid.
    /// </exception>
    public static GitWorktree OpenFromRepository(GitRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);

        if (!repository.IsWorktree)
        {
            throw new GitWorktreeException("Cannot open worktree of a non-worktree repository!");
        }

        string gitdir = repository.RepositoryPath!;
        string commondir = repository.CommonDirectory!;

        // Both directories end with a separator: the parent is "<commondir>/.." and the name is the last component of
        // ".git/worktrees/<name>/"
        string parent = GitRepository.PrettifyPath_Directory("..", commondir);

        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(gitdir));

        return new GitWorktree(parent, gitdir, name);
    }

    /// <summary>
    /// The path in the file <paramref name="file"/> of <paramref name="base"/>,
    /// resolved against <paramref name="base"/> if it's relative; <see langword="null"/> if the file doesn't exist.
    /// </summary>
    internal static string? ReadLink(string @base, string file)
    {
        string result;

        using (var buffer = new ArrayPoolBufferWriter<char>())
        {
            try
            {
                File.ReadAllText(Path.Combine(@base, file), buffer);
            }
            catch (FileNotFoundException)
            {
                return null;
            }

            result = buffer.WrittenSpan.TrimEnd().ToString();
        }

        if (result.StartsWith("./") || result.StartsWith("../"))
        {
            // Keep the separator before a trailing "." or ".." component (commondir is "../..", which resolves to
            // ".git/"); GetFullPath drops it
            bool trailingSeparator = result.EndsWith('/') || result.EndsWith("/.") || result.EndsWith("/..");

            result = Path.GetFullPath(result, @base);

            if (trailingSeparator && !Path.EndsInDirectorySeparator(result))
            {
                result += "/";
            }

            if (OperatingSystem.IsWindows())
            {
                result = result.Replace('\\', '/');
            }
        }

        return result;
    }

    internal static bool IsWorktreeDirectory(string directory)
    {
        if (string.IsNullOrEmpty(directory))
            return false;

        return File.Exists(Path.Combine(directory, Constants.CommonDirFile))
            && File.Exists(Path.Combine(directory, Constants.GitDirFile))
            && File.Exists(Path.Combine(directory, Constants.GitHeadFile));
    }
}
