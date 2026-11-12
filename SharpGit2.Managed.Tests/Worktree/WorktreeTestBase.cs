namespace SharpGit2.Managed.Tests.Worktree;

/// <summary>
/// A parent repository sandbox (<see cref="SharpGit2RepositoryTestBase.Repository"/>) with a linked worktree sandbox
/// (<see cref="Worktree"/>) next to it. Paths relative to the parent's working directory, such as "../worktree-new",
/// land in <see cref="SandboxRoot"/>, which is deleted with the sandbox.
/// </summary>
public abstract class WorktreeTestBase : SharpGit2RepositoryTestBase
{
    protected const string CommonRepo = "testrepo";
    protected const string WorktreeRepo = "testrepo-worktree";

    /// <summary>The directory holding the sandboxes.</summary>
    protected string SandboxRoot { get; private set; } = null!;

    /// <summary>The linked worktree repository (<c>fixture.worktree</c>); null without one.</summary>
    protected GitRepository? Worktree { get; private set; }

    // Sets up the worktree fixture
    protected void SetupFixtureWorktree(string suiteName, string repoName = CommonRepo, string? worktreeName = WorktreeRepo)
    {
        this.CreateSandbox(suiteName, null);

        if (worktreeName == null)
        {
            this.InitSandbox(repoName);
        }
        else
        {
            this.InitSandbox(repoName, worktreeName);
        }

        this.SandboxRoot = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(this.SandboxPath))!;

        if (worktreeName != null)
        {
            // Initializes the worktree's sandbox; its ".gitted" is a gitlink file
            FileSystemRename(this.P(worktreeName, ".gitted"), this.P(worktreeName, ".git"));
            this.Worktree = GitRepository.Open(this.P(worktreeName));
        }
    }

    private readonly List<GitRepository> _additionalWorktrees = [];

    /// <summary>
    /// Initializes the sandbox of another fixture next to the first ones, such as the second fixture of the worktree
    /// config tests, or the child of the submodule worktree test: a worktree without a parent fixture. It copies the
    /// fixture <paramref name="name"/> into <see cref="SandboxRoot"/>, renames its ".gitted" (a git directory, or a
    /// worktree's gitlink file) and opens it. The repository is disposed with the sandbox.
    /// </summary>
    protected GitRepository SetupAdditionalSandbox(string name)
    {
        FileSystemCopy(Fixture(name), this.P(name));
        FileSystemRename(this.P(name, ".gitted"), this.P(name, ".git"));

        var repo = GitRepository.Open(this.P(name));
        this._additionalWorktrees.Add(repo);
        return repo;
    }

    private void DisposeWorktrees()
    {
        this.Worktree?.Dispose();
        this.Worktree = null;

        foreach (var repo in this._additionalWorktrees)
        {
            repo.Dispose();
        }

        this._additionalWorktrees.Clear();
    }

    // Cleans up the worktree fixture
    protected void CleanupFixtureWorktree()
    {
        this.DisposeWorktrees();

        string root = this.SandboxRoot;

        this.CleanupSandbox();

        if (root != null && Directory.Exists(root))
        {
            Directory.Delete(root, true);
        }
    }

    /// <summary>A path in <see cref="SandboxRoot"/>, without the trailing separator.</summary>
    protected string P(params string[] parts) => Path.Combine([this.SandboxRoot, .. parts]);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            this.DisposeWorktrees();
        }

        string? root = this.SandboxRoot;

        base.Dispose(disposing);

        if (root != null && Directory.Exists(root))
        {
            Directory.Delete(root, true);
        }
    }
}
