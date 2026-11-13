using SharpGit2.Managed.Index;
using SharpGit2.Managed.Status;

namespace SharpGit2.Managed.Tests.Status;

/// <summary>
/// Shared helpers of the status tests.
/// </summary>
public abstract class StatusTestBase : SharpGit2RepositoryTestBase
{
    protected GitRepository Sandbox(string fixture)
    {
        this.InitSandbox(this.GetType().Name, null, fixture);
        return this.Repository;
    }

    /// <summary>A path in the sandbox (the working directory of the sandbox repository).</summary>
    protected string P(string path) => Path.Combine(this.SandboxPath, path);

    /// <summary>Writes a file in the sandbox, creating or replacing it.</summary>
    protected void MakeFile(string path, string content) => File.WriteAllText(this.P(path), content);

    /// <summary>Appends to a file in the sandbox.</summary>
    protected void AppendFile(string path, string content) => File.AppendAllText(this.P(path), content);

    /// <summary>
    /// Checks the paths (as the status enumeration reports them) and their statuses, in order.
    /// </summary>
    protected static void AssertStatuses(IEnumerable<GitStatusEntry> statuses, params (string Path, GitStatusFlags Status)[] expected)
    {
        Assert.Equal(expected, statuses.Select(static e => (e.Path, e.Status)).ToArray());
    }

    protected static void AssertStatuses(GitRepository repo, GitStatusOptions? options, params (string Path, GitStatusFlags Status)[] expected)
    {
        AssertStatuses(repo.GetStatus(options), expected);
    }

    /// <summary>Checks the number of entries and the status of the last one.</summary>
    protected static (int Count, GitStatusFlags Status) Single(GitRepository repo, GitStatusOptions? options = null)
    {
        var list = repo.GetStatus(options);

        return (list.Count, list.Count > 0 ? list[^1].Status : GitStatusFlags.Current);
    }

    /// <summary>
    /// Writes the index and commits it to HEAD (with HEAD as parent, if born). A time of 0 is now.
    /// </summary>
    protected static void CommitFromIndex(GitRepository repo, long time, string message)
    {
        var tree = repo.Index.WriteTree();
        repo.Index.Write();

        var when = time == 0 ? DateTimeOffset.UtcNow : DateTimeOffset.FromUnixTimeSeconds(time);
        var sig = new GitSignature("Libgit2 Tester", "libgit2-test@github.com", when);

        GitObjectID[] parents = repo.GetHead() is { } head ? [head.DirectTarget] : [];

        repo.CreateCommitInternal(Constants.GitHeadFile, sig, sig, message, null, in tree, parents, true);
    }

    /// <summary>Stages the given paths and commits them.</summary>
    protected static void StageAndCommit(GitRepository repo, string path)
    {
        repo.Index.AddByPath(path);
        CommitFromIndex(repo, 1323847743, "Initial commit\n");
    }

    /// <summary>Moves the index file's modification time 5 seconds ahead, so its entries are not racy.</summary>
    protected static void TickIndex(GitIndex index)
    {
        Assert.True(index.IsOnDisk);
        Assert.NotNull(index.Path);

        index.Read(true);

        var mtime = File.GetLastWriteTimeUtc(index.Path);
        File.SetLastWriteTimeUtc(index.Path, mtime.AddSeconds(5));

        index.Read(true);
    }

    protected static bool IgnoreCase(GitRepository repo) => (repo.Index.Capabilities & GitIndexCapabilities.IgnoreCase) != 0;

    /// <summary>A UTF-8 string of 83 characters but 249 bytes (<c>longname</c>).</summary>
    protected static readonly string LongName = string.Concat(Enumerable.Repeat("受", 83));

    // Entries for a plain copy of the status fixture
    protected static readonly (string, GitStatusFlags)[] Entries0 =
    [
        ("file_deleted", GitStatusFlags.WorkTreeDeleted),
        ("ignored_file", GitStatusFlags.Ignored),
        ("modified_file", GitStatusFlags.WorkTreeModified),
        ("new_file", GitStatusFlags.WorkTreeNew),
        ("staged_changes", GitStatusFlags.IndexModified),
        ("staged_changes_file_deleted", GitStatusFlags.IndexModified | GitStatusFlags.WorkTreeDeleted),
        ("staged_changes_modified_file", GitStatusFlags.IndexModified | GitStatusFlags.WorkTreeModified),
        ("staged_delete_file_deleted", GitStatusFlags.IndexDeleted),
        ("staged_delete_modified_file", GitStatusFlags.IndexDeleted | GitStatusFlags.WorkTreeNew),
        ("staged_new_file", GitStatusFlags.IndexNew),
        ("staged_new_file_deleted_file", GitStatusFlags.IndexNew | GitStatusFlags.WorkTreeDeleted),
        ("staged_new_file_modified_file", GitStatusFlags.IndexNew | GitStatusFlags.WorkTreeModified),
        ("subdir/deleted_file", GitStatusFlags.WorkTreeDeleted),
        ("subdir/modified_file", GitStatusFlags.WorkTreeModified),
        ("subdir/new_file", GitStatusFlags.WorkTreeNew),
        ("这", GitStatusFlags.WorkTreeNew),
    ];

    // Entries for a copy of the status fixture with all content deleted from the working directory
    protected static readonly (string, GitStatusFlags)[] Entries2 =
    [
        ("current_file", GitStatusFlags.WorkTreeDeleted),
        ("file_deleted", GitStatusFlags.WorkTreeDeleted),
        ("modified_file", GitStatusFlags.WorkTreeDeleted),
        ("staged_changes", GitStatusFlags.WorkTreeDeleted | GitStatusFlags.IndexModified),
        ("staged_changes_file_deleted", GitStatusFlags.WorkTreeDeleted | GitStatusFlags.IndexModified),
        ("staged_changes_modified_file", GitStatusFlags.WorkTreeDeleted | GitStatusFlags.IndexModified),
        ("staged_delete_file_deleted", GitStatusFlags.IndexDeleted),
        ("staged_delete_modified_file", GitStatusFlags.IndexDeleted),
        ("staged_new_file", GitStatusFlags.WorkTreeDeleted | GitStatusFlags.IndexNew),
        ("staged_new_file_deleted_file", GitStatusFlags.WorkTreeDeleted | GitStatusFlags.IndexNew),
        ("staged_new_file_modified_file", GitStatusFlags.WorkTreeDeleted | GitStatusFlags.IndexNew),
        ("subdir.txt", GitStatusFlags.WorkTreeDeleted),
        ("subdir/current_file", GitStatusFlags.WorkTreeDeleted),
        ("subdir/deleted_file", GitStatusFlags.WorkTreeDeleted),
        ("subdir/modified_file", GitStatusFlags.WorkTreeDeleted),
    ];

    // Entries for a copy of the status fixture with some changes (case-insensitive order)
    protected static readonly (string, GitStatusFlags)[] Entries3ICase =
    [
        (".HEADER", GitStatusFlags.WorkTreeNew),
        ("42-is-not-prime.sigh", GitStatusFlags.WorkTreeNew),
        ("current_file", GitStatusFlags.WorkTreeDeleted),
        ("current_file/", GitStatusFlags.WorkTreeNew),
        ("file_deleted", GitStatusFlags.WorkTreeDeleted),
        ("ignored_file", GitStatusFlags.Ignored),
        ("modified_file", GitStatusFlags.WorkTreeModified),
        ("new_file", GitStatusFlags.WorkTreeNew),
        ("README.md", GitStatusFlags.WorkTreeNew),
        ("staged_changes", GitStatusFlags.IndexModified),
        ("staged_changes_file_deleted", GitStatusFlags.WorkTreeDeleted | GitStatusFlags.IndexModified),
        ("staged_changes_modified_file", GitStatusFlags.WorkTreeModified | GitStatusFlags.IndexModified),
        ("staged_delete_file_deleted", GitStatusFlags.IndexDeleted),
        ("staged_delete_modified_file", GitStatusFlags.WorkTreeNew | GitStatusFlags.IndexDeleted),
        ("staged_new_file", GitStatusFlags.IndexNew),
        ("staged_new_file_deleted_file", GitStatusFlags.WorkTreeDeleted | GitStatusFlags.IndexNew),
        ("staged_new_file_modified_file", GitStatusFlags.WorkTreeModified | GitStatusFlags.IndexNew),
        ("subdir", GitStatusFlags.WorkTreeNew),
        ("subdir/current_file", GitStatusFlags.WorkTreeDeleted),
        ("subdir/deleted_file", GitStatusFlags.WorkTreeDeleted),
        ("subdir/modified_file", GitStatusFlags.WorkTreeDeleted),
        ("这", GitStatusFlags.WorkTreeNew),
    ];

    protected static readonly (string, GitStatusFlags)[] Entries3 =
    [
        (".HEADER", GitStatusFlags.WorkTreeNew),
        ("42-is-not-prime.sigh", GitStatusFlags.WorkTreeNew),
        ("README.md", GitStatusFlags.WorkTreeNew),
        ("current_file", GitStatusFlags.WorkTreeDeleted),
        ("current_file/", GitStatusFlags.WorkTreeNew),
        ("file_deleted", GitStatusFlags.WorkTreeDeleted),
        ("ignored_file", GitStatusFlags.Ignored),
        ("modified_file", GitStatusFlags.WorkTreeModified),
        ("new_file", GitStatusFlags.WorkTreeNew),
        ("staged_changes", GitStatusFlags.IndexModified),
        ("staged_changes_file_deleted", GitStatusFlags.WorkTreeDeleted | GitStatusFlags.IndexModified),
        ("staged_changes_modified_file", GitStatusFlags.WorkTreeModified | GitStatusFlags.IndexModified),
        ("staged_delete_file_deleted", GitStatusFlags.IndexDeleted),
        ("staged_delete_modified_file", GitStatusFlags.WorkTreeNew | GitStatusFlags.IndexDeleted),
        ("staged_new_file", GitStatusFlags.IndexNew),
        ("staged_new_file_deleted_file", GitStatusFlags.WorkTreeDeleted | GitStatusFlags.IndexNew),
        ("staged_new_file_modified_file", GitStatusFlags.WorkTreeModified | GitStatusFlags.IndexNew),
        ("subdir", GitStatusFlags.WorkTreeNew),
        ("subdir/current_file", GitStatusFlags.WorkTreeDeleted),
        ("subdir/deleted_file", GitStatusFlags.WorkTreeDeleted),
        ("subdir/modified_file", GitStatusFlags.WorkTreeDeleted),
        ("这", GitStatusFlags.WorkTreeNew),
    ];

    // Entries for a copy of the status fixture with some changes and other status options
    protected static readonly (string, GitStatusFlags)[] Entries4 =
    [
        (".new_file", GitStatusFlags.WorkTreeNew),
        ("current_file", GitStatusFlags.WorkTreeDeleted),
        ("current_file/current_file", GitStatusFlags.WorkTreeNew),
        ("current_file/modified_file", GitStatusFlags.WorkTreeNew),
        ("current_file/new_file", GitStatusFlags.WorkTreeNew),
        ("file_deleted", GitStatusFlags.WorkTreeDeleted),
        ("modified_file", GitStatusFlags.WorkTreeModified),
        ("new_file", GitStatusFlags.WorkTreeNew),
        ("staged_changes", GitStatusFlags.IndexModified),
        ("staged_changes_file_deleted", GitStatusFlags.WorkTreeDeleted | GitStatusFlags.IndexModified),
        ("staged_changes_modified_file", GitStatusFlags.WorkTreeModified | GitStatusFlags.IndexModified),
        ("staged_delete_file_deleted", GitStatusFlags.IndexDeleted),
        ("staged_delete_modified_file", GitStatusFlags.WorkTreeNew | GitStatusFlags.IndexDeleted),
        ("staged_new_file", GitStatusFlags.IndexNew),
        ("staged_new_file_deleted_file", GitStatusFlags.WorkTreeDeleted | GitStatusFlags.IndexNew),
        ("staged_new_file_modified_file", GitStatusFlags.WorkTreeModified | GitStatusFlags.IndexNew),
        ("subdir", GitStatusFlags.WorkTreeNew),
        ("subdir/current_file", GitStatusFlags.WorkTreeDeleted),
        ("subdir/deleted_file", GitStatusFlags.WorkTreeDeleted),
        ("subdir/modified_file", GitStatusFlags.WorkTreeDeleted),
        ("zzz_new_dir/new_file", GitStatusFlags.WorkTreeNew),
        ("zzz_new_file", GitStatusFlags.WorkTreeNew),
        ("这", GitStatusFlags.WorkTreeNew),
    ];

    // Only the differences between HEAD and the index (staged changes)
    protected static readonly (string, GitStatusFlags)[] Entries5 =
    [
        ("staged_changes", GitStatusFlags.IndexModified),
        ("staged_changes_file_deleted", GitStatusFlags.IndexModified),
        ("staged_changes_modified_file", GitStatusFlags.IndexModified),
        ("staged_delete_file_deleted", GitStatusFlags.IndexDeleted),
        ("staged_delete_modified_file", GitStatusFlags.IndexDeleted),
        ("staged_new_file", GitStatusFlags.IndexNew),
        ("staged_new_file_deleted_file", GitStatusFlags.IndexNew),
        ("staged_new_file_modified_file", GitStatusFlags.IndexNew),
    ];

    // Only the index-to-worktree differences, i.e. unstaged changes and untracked files
    protected static readonly (string, GitStatusFlags)[] Entries6 =
    [
        ("file_deleted", GitStatusFlags.WorkTreeDeleted),
        ("ignored_file", GitStatusFlags.Ignored),
        ("modified_file", GitStatusFlags.WorkTreeModified),
        ("new_file", GitStatusFlags.WorkTreeNew),
        ("staged_changes_file_deleted", GitStatusFlags.WorkTreeDeleted),
        ("staged_changes_modified_file", GitStatusFlags.WorkTreeModified),
        ("staged_delete_modified_file", GitStatusFlags.WorkTreeNew),
        ("staged_new_file_deleted_file", GitStatusFlags.WorkTreeDeleted),
        ("staged_new_file_modified_file", GitStatusFlags.WorkTreeModified),
        ("subdir/deleted_file", GitStatusFlags.WorkTreeDeleted),
        ("subdir/modified_file", GitStatusFlags.WorkTreeModified),
        ("subdir/new_file", GitStatusFlags.WorkTreeNew),
        ("这", GitStatusFlags.WorkTreeNew),
    ];
}
