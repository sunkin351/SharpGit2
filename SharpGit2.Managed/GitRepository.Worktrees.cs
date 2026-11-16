using SharpGit2.Managed.Internal;
using SharpGit2.Managed.ReferenceDB;
using SharpGit2.Managed.Worktree;

namespace SharpGit2.Managed;

public partial class GitRepository
{
    /// <summary>
    /// A worktree name is the name of its directory in ".git/worktrees/": it is joined to the path as it is, so a
    /// name with separators or "." components would point elsewhere. Like the names git derives (from the last
    /// component of the path), it must be a single component that's valid in a reference name.
    /// </summary>
    private static void ThrowIfInvalidWorktreeName(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);

        if (name.Contains('/') || name.Contains('\\') || name.StartsWith('.'))
        {
            throw new ArgumentException($"Invalid worktree name '{name}': it must be a single path component.", nameof(name));
        }

        try
        {
            GitReference.ThrowIfInvalidReferenceName($"refs/worktree/{name}", GitReferenceFormat.Normal);
        }
        catch (GitInvalidReferenceNameException e)
        {
            throw new ArgumentException($"Invalid worktree name '{name}'.", nameof(name), e);
        }
    }

    internal GitWorktree? WorktreeLookup(string name)
    {
        ThrowIfInvalidWorktreeName(name);

        // No common directory (a repository wrapping a bare object database) means no linked worktrees
        if (this.CommonDirectory == null)
        {
            return null;
        }

        string path = Path.Combine(this.CommonDirectory, Constants.WorktreesDir, name);

        if (!Directory.Exists(path))
        {
            return null;
        }

        return new GitWorktree(this.WorkingDirectory!, path, name);
    }

    internal GitWorktree WorktreeAdd(string name, string path, GitWorktreeAddOptions? options)
    {
        ThrowIfInvalidWorktreeName(name);
        ArgumentException.ThrowIfNullOrEmpty(path);

        options ??= new GitWorktreeAddOptions();

        if (this.CommonDirectory == null)
        {
            throw new GitWorktreeException("Cannot add a worktree to a repository without a common directory!");
        }

        var reference = options.Reference;
        if (reference != null)
        {
            if (!reference.IsBranch)
            {
                throw new GitWorktreeException("Reference is not a branch!");
            }
        }
        else if (!options.CheckoutExisting
                 || (reference = this.BranchLookup(name, GitBranchType.Local)) == null)
        {
            var headRef = this.GetHead()
                          ?? throw new GitWorktreeException("Head does not point to a commit!");
            var commit = this.Objects.LookupCommit(in headRef.DirectTarget);
            // Like git, this branch is kept if the add fails below; only the directories are cleaned up
            reference = this.BranchCreate(name, commit, false);
        }

        if (reference.BranchIsCheckedOut())
        {
            throw new GitWorktreeException($"Reference '{reference.ReferenceName}' is already checked out!");
        }

        const UnixFileMode _755 = (UnixFileMode)0x1ED;

        string gitdir = Path.Combine(this.CommonDirectory, Constants.WorktreesDir);
        if (!Path.Exists(gitdir))
        {
            FileSystemHelpers.CreateDirectory(gitdir, _755, DirectoryCreateOptions.None);
        }

        gitdir = Path.Combine(gitdir, name);
        FileSystemHelpers.CreateDirectory(gitdir, _755, DirectoryCreateOptions.Exclusive);

        // Like git, on any failure remove the directories created so far (git's "junk" directories). A leftover
        // ".git/worktrees/<name>" would make every retry with the same name fail, whatever its path.
        string? createdWorkingDirectory = null;
        try
        {
            gitdir = PrettifyPath_Directory(gitdir, null);

            FileSystemHelpers.CreateDirectory(path, _755, DirectoryCreateOptions.Exclusive);
            createdWorkingDirectory = path;

            string worktreeDirectory = PrettifyPath_Directory(path, null);

            if (options.Lock)
            {
                const UnixFileMode _644 = UnixFileMode.OtherRead | UnixFileMode.GroupRead | UnixFileMode.UserWrite | UnixFileMode.UserRead;

                FileSystemHelpers.CreateEmptyFile(Path.Combine(gitdir, Constants.WorktreeLockFile), _644);
            }

            // These files are created exclusively: an existing file is an error
            WriteWorktreeFile(worktreeDirectory, Constants.DotGit, $"gitdir: {gitdir}\n");

            WriteWorktreeFile(gitdir, Constants.CommonDirFile, PrettifyPath_Directory(this.CommonDirectory, null) + "\n");

            WriteWorktreeFile(gitdir, Constants.GitDirFile, GitPath.PosixJoin(worktreeDirectory, Constants.DotGit) + "\n");

            // The ref skeleton that makes the directory look like a git directory, whatever the ref format
            CreateInvalidHead(gitdir);
            FileSystemHelpers.CreateDirectory(Path.Combine(gitdir, Constants.RefsDir), _755, DirectoryCreateOptions.Exclusive);

            using (var wt = Open(worktreeDirectory))
            {
                // The worktree's reference database sets up HEAD (a reftable worktree gets its own stack)
                wt.ReferenceDatabase.Initialize(reference.ReferenceName, Constants.FileModeAllPermissions,
                    ReferenceDatabaseBackendInitFlags.IsWorktree | ReferenceDatabaseBackendInitFlags.ForceHead);

                // A canceled checkout throws, and the catch below removes what was created so far
                if (!wt.CheckoutHead(options.CheckoutOptions))
                {
                    throw new OperationCanceledException("the checkout was canceled by the notify callback");
                }
            }
        }
        catch
        {
            RemoveFailedWorktreeDirectory(createdWorkingDirectory);
            RemoveFailedWorktreeDirectory(gitdir);
            throw;
        }

        return this.WorktreeLookup(name)!;
    }

    // Best effort, like git's cleanup of its junk directories: the original error is the one reported
    private static void RemoveFailedWorktreeDirectory(string? directory)
    {
        if (directory == null)
        {
            return;
        }

        try
        {
            FileSystemHelpers.RemoveDirectoryRecursive(directory, null, DirectoryRemoveOptions.RemoveFiles);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or GitOSException)
        {
        }
    }

    private static readonly FileStreamOptions _worktreeFileOptions = new()
    {
        Mode = FileMode.CreateNew,
        Access = FileAccess.Write,
        Share = FileShare.None
    };

    // Creates a file in a worktree directory, failing if it already exists
    private static void WriteWorktreeFile(string directory, string file, string content)
    {
        using var writer = new StreamWriter(Path.Combine(directory, file), Constants.UTF8NoBOM, _worktreeFileOptions);
        writer.Write(content);
    }

    internal IEnumerable<string> WorktreeEnumerateNames()
    {
        string? worktreesDir = this.CommonDirectory;
        if (worktreesDir == null)
        {
            return [];
        }

        worktreesDir = Path.Combine(worktreesDir, Constants.WorktreesDir);

        if (!Directory.Exists(worktreesDir))
        {
            return [];
        }

        // Directories that aren't a worktree (missing commondir, gitdir or HEAD) are skipped
        return Directory.EnumerateDirectories(worktreesDir)
            .Where(GitWorktree.IsWorktreeDirectory)
            .Select(path => Path.GetFileName(path));
    }
}