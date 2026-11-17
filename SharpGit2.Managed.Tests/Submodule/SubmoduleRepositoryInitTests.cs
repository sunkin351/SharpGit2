namespace SharpGit2.Managed.Tests.Submodule;

/// <summary>
/// Repository init of a submodule, on the "submod2" fixture.
/// </summary>
public class SubmoduleRepositoryInitTests : SubmoduleTestBase
{
    [Fact]
    public void Basic()
    {
        this.SetupFixtureSubmod2();

        var sm = this.Repo.Submodules.Lookup("sm_gitmodules_only");
        sm.Init(false);

        using var repo = sm.RepositoryInit(true);

        // Verify worktree
        Assert.Equal("../../../sm_gitmodules_only/", repo.Config.CreateSnapshot().GetString("core.worktree"));

        // Verify gitlink
        Assert.Equal("gitdir: ../.git/modules/sm_gitmodules_only/\n", File.ReadAllText(this.R("submod2/sm_gitmodules_only/.git")));

        Assert.True(File.Exists(this.R("submod2/sm_gitmodules_only/.git")));

        Assert.True(Directory.Exists(this.R("submod2/.git/modules")));
        Assert.True(Directory.Exists(this.R("submod2/.git/modules/sm_gitmodules_only")));
        Assert.True(File.Exists(this.R("submod2/.git/modules/sm_gitmodules_only/HEAD")));
    }

    [Fact]
    public void WithoutInitFails()
    {
        // Without a submodule init, there is no URL in the repository's configuration
        this.SetupFixtureSubmod2();

        var sm = this.Repo.Submodules.Lookup("sm_gitmodules_only");

        Assert.Throws<GitConfigNotFoundException>(() => sm.RepositoryInit(true));
    }
}
