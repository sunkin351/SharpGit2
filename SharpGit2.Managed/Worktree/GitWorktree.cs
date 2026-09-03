using System.Diagnostics.CodeAnalysis;

using CommunityToolkit.HighPerformance.Buffers;

using JetBrains.Annotations;

using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Worktree;

[Flags]
public enum GitWorktreePruneFlags
{
    Valid = 1,
    Locked = 2,
    WorkingTree = 4
}

[PublicAPI]
public sealed class GitWorktree
{
    public string Name { get; }

    public string WorktreePath { get; }

    internal string GitLinkPath { get; }
    internal string GitDirectoryPath { get; }
    internal string CommonDirectoryPath { get; }
    internal string? ParentPath { get; }

    internal bool Locked;

    private WeakReference<GitRepository>? _worktreeRepository;

    internal GitWorktree(string? parent, string directory, string name)
    {
        if (!IsWorktreeDirectory(directory))
        {
            throw new ArgumentException($"Given directory '{directory}' was not a worktree directory!");
        }

        GitPath.ValidatePathLength(null, directory);

        string common = ReadLink(directory, Constants.CommonDirFile) ?? throw new FileNotFoundException();
        string linkPath = ReadLink(directory, Constants.GitDirFile) ?? throw new FileNotFoundException();

        this.Name = name;
        this.CommonDirectoryPath = common;
        this.GitLinkPath = linkPath;
        this.ParentPath = parent;
        this.WorktreePath = Path.GetDirectoryName(linkPath)!;
        this.GitDirectoryPath = GitRepository.PrettifyPath_Directory(directory, null);
        this.Locked = this.IsLocked();
    }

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

    private static FileStreamOptions _lockStreamOptions = new()
    {
        Mode = FileMode.CreateNew,
        Access = FileAccess.Write,
        Share = FileShare.None
    };

    /// <summary>
    /// Attempt to lock this worktree.
    /// </summary>
    /// <param name="reason">The given reason for locking this tree.</param>
    /// <returns>true if the worktree was successfully locked, false is it was already locked.</returns>
    public bool Lock(string reason)
    {
        string lockFilePath = Path.Combine(this.GitDirectoryPath, "locked");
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
    /// Unlocks this worktree if locked.
    /// </summary>
    /// <returns>
    /// true if unlocked, false if it wasn't locked.
    /// </returns>
    public bool Unlock()
    {
        try
        {
            File.Delete(Path.Combine(this.GitDirectoryPath, "locked"));
            this.Locked = false;
            return true;
        }
        catch (FileNotFoundException)
        {
            this.Locked = false;
            return false;
        }
    }

    public bool IsLocked([NotNullWhen(true)] out string? reason)
    {
        reason = null;

        string path = Path.Combine(this.GitDirectoryPath, "locked");

        bool locked = Path.Exists(path);

        if (locked)
        {
            reason = File.ReadAllText(path);
        }

        return locked;
    }

    public bool IsLocked()
    {
        string path = Path.Combine(this.GitDirectoryPath, "locked");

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
            catch (GitException e)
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

        string path = Path.Combine(this.CommonDirectoryPath, "worktrees", this.Name);

        if (!Path.Exists(path))
        {
            if (throwIfNotPrunable)
            {
                throw new DirectoryNotFoundException($"Worktree git directory '{path}' does not exist!");
            }

            return false;
        }

        return true;
    }

    public bool IsPrunable(GitWorktreePruneFlags flags)
    {
        return this.EnsurePrunable(flags, false);
    }

    public void Prune(GitWorktreePruneFlags flags)
    {
        this.EnsurePrunable(flags, true);

        Directory.Delete(Path.Combine(this.CommonDirectoryPath, "worktrees", this.Name), true);

        if ((flags & GitWorktreePruneFlags.WorkingTree) == 0 || !Path.Exists(this.GitLinkPath))
        {
            return;
        }

        string? wtPath = Path.GetDirectoryName(this.GitLinkPath);

        Directory.Delete(wtPath!, true);
    }

    public static GitWorktree OpenFromRepository(GitRepository repository)
    {
        if (!repository.IsWorktree)
        {
            throw new ArgumentException("Cannot open worktree of a non-worktree repository!");
        }

        string gitdir = repository.RepositoryPath;
        string? commondir = repository.CommonDirectory;

        string parent = GitRepository.PrettifyPath_Directory(Path.GetDirectoryName(commondir)!, null);

        string name = Path.GetFileName(gitdir);

        return new GitWorktree(parent, gitdir, name);
    }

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
            result = Path.GetFullPath(result, @base);
            if (OperatingSystem.IsWindows())
            {
                result = result.Replace('\\', '/');
            }
        }

        return result;
    }

    private static bool IsWorktreeDirectory(string directory)
    {
        if (string.IsNullOrEmpty(directory))
            return false;

        return File.Exists(Path.Combine(directory, Constants.CommonDirFile))
            && File.Exists(Path.Combine(directory, Constants.GitDirFile))
            && File.Exists(Path.Combine(directory, Constants.GitHeadFile));
    }

    private static void WriteWorktreeFile(string baseDir, string file, ReadOnlySpan<byte> buffer)
    {
        File.WriteAllBytes(Path.Combine(baseDir, file), buffer);
    }
}