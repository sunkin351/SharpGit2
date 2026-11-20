using SharpGit2.Managed.Config;

namespace SharpGit2.Managed.Tests.Worktree;

/// <summary>
/// The configuration of worktrees: the common config file and <c>config.worktree</c>.
/// </summary>
public class WorktreeConfigTests : WorktreeTestBase
{
    private readonly GitRepository submoduleRepo;

    public WorktreeConfigTests()
    {
        this.SetupFixtureWorktree(nameof(WorktreeConfigTests));

        // The second fixture: "submodules" with its "submodules-worktree-parent" worktree
        this.submoduleRepo = this.SetupAdditionalSandbox("submodules");
        this.SetupAdditionalSandbox("submodules-worktree-parent");
    }

    [Fact]
    public void Open()
    {
        Assert.NotNull(this.Worktree!.Config);
    }

    [Fact]
    public void SetLevelLocal()
    {
        this.Worktree!.Config.Set("core.dummy", 5);

        // Reopen to check that the setting is in the common directory's config
        using var repo = GitRepository.Open(this.Repository!.WorkingDirectory!);
        Assert.Equal(5, repo.Config.GetInt32("core.dummy"));

        // Written to the common config file, not to config.worktree
        Assert.Equal(5, this.Repository.Config.OpenLevel(GitConfigLevel.Local).GetInt32("core.dummy"));
    }

    [Fact]
    public void RequiresExtension()
    {
        // The "submodules" repo doesn't set extensions.worktreeconfig, so its worktree configuration isn't available.
        var cfg = this.submoduleRepo.Config;
        Assert.Null(cfg.GetBoolean("extensions.worktreeconfig"));
        Assert.False(cfg.TryOpenLevel(GitConfigLevel.Worktree, out _));

        // The "testrepo" repo sets extensions.worktreeconfig, so its worktree configuration is available.
        cfg = this.Repository!.Config;
        Assert.True(cfg.GetBoolean("extensions.worktreeconfig"));
        Assert.True(cfg.TryOpenLevel(GitConfigLevel.Worktree, out var wtcfg));
        wtcfg.Dispose();
    }

    [Fact]
    public void Exists()
    {
        using (var snap = this.Repository!.Config.CreateSnapshot())
        {
            Assert.Equal("mainrepo", snap.GetString("worktreetest.config"));
        }

        using (var snap = this.Worktree!.Config.CreateSnapshot())
        {
            Assert.Equal("worktreerepo", snap.GetString("worktreetest.config"));
        }
    }

    [Fact]
    public void SetLevelWorktree()
    {
        var cfg = this.Repository!.Config;
        using var wtcfg = cfg.OpenLevel(GitConfigLevel.Worktree);
        wtcfg.Set("worktree.specific", 42);

        Assert.Equal(42, cfg.GetInt32("worktree.specific"));

        // reopen to verify config has been set
        using (var repo = GitRepository.Open(this.Repository.WorkingDirectory!))
        {
            cfg = repo.Config;
            Assert.Equal(42, cfg.GetInt32("worktree.specific"));

            // Deleting through the repository config targets the local level, where it isn't
            Assert.False(cfg.DeleteEntry("worktree.specific"));

            Assert.True(wtcfg.DeleteEntry("worktree.specific"));
            Assert.Null(cfg.GetInt32("worktree.specific"));
        }
    }

    [Fact]
    public void WorktreeLevelIsPerWorktree()
    {
        // A linked worktree's worktree level is its own config.worktree, not the parent's
        using (var wtcfg = this.Worktree!.Config.OpenLevel(GitConfigLevel.Worktree))
        {
            wtcfg.Set("worktree.only", "linked");
        }

        Assert.True(File.Exists(Path.Combine(this.Worktree.RepositoryPath!, "config.worktree")));
        Assert.Equal("linked", this.Worktree.Config.GetString("worktree.only"));
        Assert.Null(this.Repository!.Config.GetString("worktree.only"));
    }
}
