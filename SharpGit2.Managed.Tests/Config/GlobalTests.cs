using SharpGit2.Managed.Config;

namespace SharpGit2.Managed.Tests.Config;

/// <summary>
/// Tests the global configuration, and finding the configuration files.
/// </summary>
[Collection(SearchPathCollection.Name)]
public class GlobalTests : ConfigTestBase
{
    private FakeSearchPaths? _paths;

    private string Home => this.P("home");
    private string Xdg => this.P("xdg/git");
    private string Etc => this.P("etc");

    public GlobalTests()
    {
        Directory.CreateDirectory(this.Home);
        Directory.CreateDirectory(this.Xdg);
        Directory.CreateDirectory(this.Etc);

        this._paths = new FakeSearchPaths(this.Home, this.Xdg, this.Etc);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            this._paths?.Dispose();
            this._paths = null;
        }

        base.Dispose(disposing);
    }

    #region find.c

    [Fact]
    public void FindOne()
    {
        Assert.Null(GitConfig.FindGlobal());
        Assert.Null(GitConfig.FindXDG());
        Assert.Null(GitConfig.FindSystem());
    }

    [Fact]
    public void FindReturnsExistingFiles()
    {
        this.MakeFile("home/.gitconfig", "[a]\nk = global\n");
        this.MakeFile("xdg/git/config", "[a]\nk = xdg\n");
        this.MakeFile("etc/gitconfig", "[a]\nk = system\n");

        Assert.Equal(Path.GetFullPath(this.P("home/.gitconfig")), Path.GetFullPath(GitConfig.FindGlobal()!));
        Assert.Equal(Path.GetFullPath(this.P("xdg/git/config")), Path.GetFullPath(GitConfig.FindXDG()!));
        Assert.Equal(Path.GetFullPath(this.P("etc/gitconfig")), Path.GetFullPath(GitConfig.FindSystem()!));
    }

    #endregion

    #region global.c

    [Fact]
    public void OpenGlobal()
    {
        this.MakeFile("home/.gitconfig", "[global]\n  test = 4567\n");

        using var cfg = GitConfig.OpenDefault();

        Assert.Equal(4567, cfg.GetInt32("global.test"));

        using (var global = cfg.OpenLevel(GitConfigLevel.Global))
        {
            Assert.Equal(4567, global.GetInt32("global.test"));
        }

        Assert.Throws<GitConfigException>(() => cfg.OpenLevel(GitConfigLevel.XDG));

        using var selected = cfg.OpenGlobal();

        Assert.Equal(4567, selected.GetInt32("global.test"));
    }

    [FactOnUnix]
    public void OpenSymlinkedGlobal()
    {
        this.MakeFile("home/.gitconfig.linked", "[global]\n  test = 4567\n");
        File.CreateSymbolicLink(this.P("home/.gitconfig"), ".gitconfig.linked");

        using var cfg = GitConfig.OpenDefault();

        Assert.Equal(4567, cfg.GetInt32("global.test"));
    }

    [Fact]
    public void LockMissingGlobalConfig()
    {
        File.Delete(this.P("home/.gitconfig")); // No global config

        using (var cfg = GitConfig.OpenDefault())
        {
            using (var transaction = cfg.Lock())
            {
                cfg.Set("assertion.fail", "boom");

                transaction.Commit();
            }

            // cfg is updated
            Assert.Equal("boom", cfg.GetEntry("assertion.fail").Value);
        }

        // The new value can be read back from the global config
        using (var cfg = GitConfig.OpenDefault())
        {
            Assert.Equal("boom", cfg.GetEntry("assertion.fail").Value);
        }
    }

    [Fact]
    public void OpenXdg()
    {
        const string key = "this.variable";
        const string str = "teststring";

        this.MakeFile("xdg/git/config", "# XDG config\n[core]\n  test = 1\n");

        using var cfg = GitConfig.OpenDefault();
        using var xdg = cfg.OpenLevel(GitConfigLevel.XDG);
        using var selected = cfg.OpenGlobal();

        xdg.Set(key, str);

        Assert.Equal(str, selected.GetString(key));
    }

    #endregion

    #region Additional coverage

    [Fact]
    public void DefaultConfigStacksSystemXdgAndGlobal()
    {
        this.MakeFile("home/.gitconfig", "[a]\nk = global\nonly-global = 1\n");
        this.MakeFile("xdg/git/config", "[a]\nk = xdg\nonly-xdg = 1\n");
        this.MakeFile("etc/gitconfig", "[a]\nk = system\nonly-system = 1\n");

        using var cfg = GitConfig.OpenDefault();

        // Global is a higher priority than XDG, which is higher than system
        Assert.Equal("global", cfg.GetString("a.k"));
        Assert.Equal(1, cfg.GetInt32("a.only-global"));
        Assert.Equal(1, cfg.GetInt32("a.only-xdg"));
        Assert.Equal(1, cfg.GetInt32("a.only-system"));

        Assert.Equal(GitConfigLevel.Global, cfg.GetEntry("a.k").Level);
        Assert.Equal(GitConfigLevel.XDG, cfg.GetEntry("a.only-xdg").Level);
        Assert.Equal(GitConfigLevel.System, cfg.GetEntry("a.only-system").Level);
    }

    [Fact]
    public void OpenGlobalPrefersXdgOverGlobal()
    {
        this.MakeFile("home/.gitconfig", "[a]\nk = global\n");
        this.MakeFile("xdg/git/config", "[a]\nk = xdg\n");

        using var cfg = GitConfig.OpenDefault();
        using var selected = cfg.OpenGlobal();

        Assert.Equal("xdg", selected.GetString("a.k"));
    }

    [Fact]
    public void OpenGlobalFallsBackToGlobal()
    {
        this.MakeFile("home/.gitconfig", "[a]\nk = global\n");

        using var cfg = GitConfig.OpenDefault();

        Assert.True(cfg.TryOpenGlobal(out var selected));

        using (selected)
        {
            Assert.Equal("global", selected.GetString("a.k"));
        }
    }

    [Fact]
    public void TryOpenGlobalFailsWithoutAnyGlobalConfig()
    {
        using var cfg = new GitConfig();

        Assert.False(cfg.TryOpenGlobal(out var selected));
        Assert.Null(selected);
        Assert.Throws<GitConfigException>(() => cfg.OpenGlobal());
    }

    [FactOnUnix]
    public void RepositoryConfigSkipsAnUnreadableGlobalConfig()
    {
        string global = Path.Combine(this.Home, ".gitconfig");
        File.WriteAllText(global, "[some]\n\tvar = global\n");
        File.SetUnixFileMode(global, UnixFileMode.None);

        try
        {
            // A file that is not found is ignored for each level
            using var repo = GitRepository.InitRepository(this.P("repo"), false);

            Assert.False(repo.Config.TryOpenLevel(GitConfigLevel.Global, out _));
            Assert.Null(repo.Config.GetString("some.var"));
            Assert.True(repo.Config.TryOpenLevel(GitConfigLevel.Local, out var local));
            local.Dispose();
        }
        finally
        {
            File.SetUnixFileMode(global, GitConfig.FileMode);
        }
    }

    [Fact]
    public void DefaultConfigWithoutAnyFilesIsEmpty()
    {
        using var cfg = GitConfig.OpenDefault();

        Assert.Empty(cfg);
    }

    #endregion
}
