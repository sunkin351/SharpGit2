namespace SharpGit2.Managed.Tests.Worktree;

/// <summary>
/// Submodules of linked worktrees: "submodules-worktree-parent" is a worktree of the "submodules" repository,
/// "submodules-worktree-child" one of its "testrepo" submodule.
/// </summary>
public class WorktreeSubmoduleTests : WorktreeTestBase
{
    private const string WorktreeParent = "submodules-worktree-parent";
    private const string WorktreeChild = "submodules-worktree-child";

    private readonly GitRepository child;

    public WorktreeSubmoduleTests()
    {
        this.SetupFixtureWorktree(nameof(WorktreeSubmoduleTests), "submodules", WorktreeParent);

        FileSystemRename(this.P("submodules", "testrepo", ".gitted"), this.P("submodules", "testrepo", ".git"));

        this.child = this.SetupAdditionalSandbox(WorktreeChild);
    }

    [Fact]
    public void SubmoduleWorktreeParent()
    {
        Assert.NotNull(this.Worktree!.RepositoryPath);
        Assert.NotNull(this.Worktree.WorkingDirectory);

        Assert.False(this.Repository!.IsWorktree);
        Assert.True(this.Worktree.IsWorktree);
    }

    [Fact]
    public void SubmoduleWorktreeChild()
    {
        Assert.False(this.Repository!.IsWorktree);
        Assert.True(this.Worktree!.IsWorktree);
        Assert.True(this.child.IsWorktree);
    }

    [Fact]
    public void OpenDiscoveredSubmoduleWorktree()
    {
        string path = GitRepository.Discover(this.child.WorkingDirectory!, false)!;

        using var repo = GitRepository.Open(path);
        Assert.Equal(this.child.WorkingDirectory, repo.WorkingDirectory);
    }

    [Fact]
    public void ResolveRelativeUrl()
    {
        Directory.CreateDirectory(this.P("subdir"));
        string wtPath = Path.Combine(this.P("subdir"), "wt");

        // Open child repository, which is a submodule
        using var childRepo = GitRepository.Open(this.P(WorktreeChild));

        // Create worktree of submodule repository
        var wt = childRepo.Worktrees.Add("subdir", wtPath);
        using var repo = GitRepository.OpenFromWorktree(wt);

        string smRelativePath = repo.SubmoduleResolveUrl("../" + WorktreeChild);
        string wtRelativePath = childRepo.SubmoduleResolveUrl("../" + WorktreeChild);

        Assert.Equal(smRelativePath, wtRelativePath);

        // Without a remote, both are relative to the parent of the worktrees, the submodule ("submodules/testrepo/"),
        // not to the working directory of either worktree
        Assert.Equal(this.P("submodules", WorktreeChild), smRelativePath);
    }

    [Fact]
    public void ResolveRelativeUrlUsesTheDefaultRemote()
    {
        // With an "origin" remote, a relative URL is relative to the remote's URL
        this.child.Remotes.Create("origin", "https://example.com/group/testrepo.git");

        Assert.Equal("https://example.com/group/other.git", this.child.SubmoduleResolveUrl("../other.git"));
        Assert.Equal("https://example.com/group/testrepo.git/sub", this.child.SubmoduleResolveUrl("./sub"));
        Assert.Equal("/absolute/path", this.child.SubmoduleResolveUrl("/absolute/path"));
        Assert.Throws<GitSubmoduleException>(() => this.child.SubmoduleResolveUrl("no-scheme-or-slash"));
    }
}
