using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Worktree;

namespace SharpGit2.Managed;

public partial class GitRepository
{
    internal GitWorktree? WorktreeLookup(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);

        string path = Path.Combine(this.CommonDirectory!, Constants.WorktreesDir, name);

        if (!Directory.Exists(path))
        {
            return null;
        }

        return new GitWorktree(this.WorkingDirectory!, path, name);
    }

    internal GitWorktree WorktreeAdd(string name, string path, in GitWorktreeAddOptions options)
    {
        var worktreeOptions = options;

        var reference = options.Reference;
        if (reference != null)
        {
            if (!reference.IsBranch)
            {
                throw new GitWorktreeException("Reference is not a branch!");
            }
        }
        else if (!worktreeOptions.CheckoutExisting
                 || (reference = this.BranchLookup(name, GitBranchType.Local)) == null)
        {
            var headRef = this.GetHead()
                          ?? throw new GitWorktreeException("Head does not point to a commit!");
            var commit = this.Objects.LookupCommit(in headRef.DirectTarget);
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

        gitdir = PrettifyPath_Directory(gitdir, null);

        FileSystemHelpers.CreateDirectory(path, _755, DirectoryCreateOptions.Exclusive);

        string worktreeDirectory = PrettifyPath_Directory(path, null);

        if (options.Lock)
        {
            const UnixFileMode _644 = UnixFileMode.OtherRead | UnixFileMode.GroupRead | UnixFileMode.UserWrite | UnixFileMode.UserRead;

            FileSystemHelpers.CreateEmptyFile(Path.Combine(gitdir, Constants.WorktreeLockFile), _644);
        }

        File.WriteAllText(Path.Combine(worktreeDirectory, ".git"), $"gitdir: {gitdir}\n");

        File.WriteAllText(Path.Combine(gitdir, "commondir"), PrettifyPath_Directory(this.CommonDirectory, null) + "\n");

        File.WriteAllText(Path.Combine(gitdir, "gitdir"), GitPath.PosixJoin(worktreeDirectory, ".git") + "\n");

        CreateHEAD(gitdir, reference.ReferenceName);

        using (var wt = Open(worktreeDirectory))
        {
            // A canceled checkout throws, so the catch below removes the directories created so far
            if (!wt.CheckoutHead(options.CheckoutOptions))
            {
                throw new OperationCanceledException("the checkout was canceled by the notify callback");
            }
        }

        return this.WorktreeLookup(name)!;
    }

    internal IEnumerable<string> WorktreeEnumerateNames()
    {
        string? worktreesDir = this.CommonDirectory;
        if (worktreesDir == null)
        {
            return [];
        }

        worktreesDir = Path.Combine(worktreesDir, "worktrees");

        if (!Directory.Exists(worktreesDir))
        {
            return [];
        }

        return Directory.EnumerateDirectories(worktreesDir).Select(path => Path.GetFileName(path));
    }
}