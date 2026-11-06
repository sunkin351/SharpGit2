using SharpGit2.Managed.Config;

namespace SharpGit2.Managed.Tests.Config;

/// <summary>
/// Tests included configuration files.
/// </summary>
[Collection(SearchPathCollection.Name)]
public class IncludeTests : ConfigTestBase
{
    [Fact]
    public void Relative()
    {
        using var cfg = GitConfig.OpenOnDisk(Fixture("config/config-include"));

        Assert.Equal("huzzah", cfg.GetString("foo.bar.baz"));
    }

    [Fact]
    public void Absolute()
    {
        string path = this.MakeFile(
            "config-include-absolute",
            $"[include]\npath = {Fixture("config")}/config-included");

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.Equal("huzzah", cfg.GetString("foo.bar.baz"));
    }

    [Fact]
    public void HomeDir()
    {
        using var home = new FakeSearchPaths(this.Dir);

        this.MakeFile("config-included", "[foo \"bar\"]\n\tbaz = huzzah\n");
        string path = this.MakeFile("config-include-homedir", "[include]\npath = ~/config-included");

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.Equal("huzzah", cfg.GetString("foo.bar.baz"));
    }

    /// <summary>
    /// The variables must look as if they were defined where the file was included.
    /// </summary>
    [Fact]
    public void Ordering()
    {
        this.MakeFile("included", "[foo \"bar\"]\nbaz = hurrah\nfrotz = hiya");
        string path = this.MakeFile(
            "including",
            "[foo \"bar\"]\nfrotz = hello\n"
            + "[include]\npath = included\n"
            + "[foo \"bar\"]\nbaz = huzzah\n");

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.Equal("hiya", cfg.GetString("foo.bar.frotz"));
        Assert.Equal("huzzah", cfg.GetString("foo.bar.baz"));
    }

    [Fact]
    public void Depth()
    {
        string a = this.MakeFile("a", "[include]\npath = b");
        this.MakeFile("b", "[include]\npath = a");

        Assert.ThrowsAny<GitConfigException>(() => GitConfig.OpenOnDisk(a).Dispose());
    }

    [Fact]
    public void EmptyPathSanelyHandled()
    {
        string path = this.MakeFile("a", "[include]\npath");

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.Equal("", cfg.GetString("include.path"));
    }

    [Fact]
    public void Missing()
    {
        string path = this.MakeFile("including", "[include]\npath = nonexistentfile\n[foo]\nbar = baz");

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.Equal("baz", cfg.GetString("foo.bar"));
    }

    [Fact]
    public void MissingHomeDir()
    {
        using var home = new FakeSearchPaths(this.Dir);

        string path = this.MakeFile("including", "[include]\npath = ~/.nonexistentfile\n[foo]\nbar = baz");

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.Equal("baz", cfg.GetString("foo.bar"));
    }

    [Fact]
    public void Depth2()
    {
        string content = "[include]\n" + string.Concat(Enumerable.Repeat("path=bottom\n", 100));

        string top = this.MakeFile("top-level", "[include]\npath = middle\n[foo]\nbar = baz");
        this.MakeFile("middle", content);
        this.MakeFile("bottom", "[foo]\nbar2 = baz2");

        using var cfg = GitConfig.OpenOnDisk(top);

        Assert.Equal("baz", cfg.GetString("foo.bar"));
        Assert.Equal("baz2", cfg.GetString("foo.bar2"));
    }

    [Fact]
    public void RemovingIncludeRemovesValues()
    {
        string top = this.MakeFile("top-level", "[include]\npath = included");
        this.MakeFile("included", "[foo]\nbar = value");

        using var cfg = GitConfig.OpenOnDisk(top);

        Assert.Equal("value", cfg.GetString("foo.bar"));

        this.MakeFile("top-level", "");

        Assert.Null(cfg.GetString("foo.bar"));
    }

    [Fact]
    public void RewritingIncludeRefreshesValues()
    {
        string top = this.MakeFile("top-level", "[include]\npath = first\n[include]\npath = second");
        this.MakeFile("first", "[first]\nfoo = bar");
        this.MakeFile("second", "[second]\nfoo = bar");

        using var cfg = GitConfig.OpenOnDisk(top);

        this.MakeFile("first", "[first]\nother = value");

        Assert.Null(cfg.GetString("foo.bar"));
        Assert.Equal("value", cfg.GetString("first.other"));
        Assert.Null(cfg.GetString("first.foo"));
        Assert.Equal("bar", cfg.GetString("second.foo"));
    }

    [Fact]
    public void RewritingIncludeTwiceRefreshesValues()
    {
        string top = this.MakeFile("top-level", "[include]\npath = included");
        this.MakeFile("included", "[foo]\nbar = first-value");

        using var cfg = GitConfig.OpenOnDisk(top);

        Assert.Equal("first-value", cfg.GetString("foo.bar"));

        this.MakeFile("included", "[foo]\nother = value2");

        Assert.Null(cfg.GetString("foo.bar"));
        Assert.Equal("value2", cfg.GetString("foo.other"));

        this.MakeFile("included", "[foo]\nanother = bar");

        Assert.Null(cfg.GetString("foo.other"));
        Assert.Equal("bar", cfg.GetString("foo.another"));
    }

    [Fact]
    public void IncludedVariablesCannotBeDeleted()
    {
        string top = this.MakeFile("top-level", "[include]\npath = included\n");
        this.MakeFile("included", "[foo]\nbar = value");

        using var cfg = GitConfig.OpenOnDisk(top);

        Assert.ThrowsAny<GitConfigException>(() => cfg.DeleteEntry("foo.bar"));
    }

    [Fact]
    public void IncludedVariablesCannotBeModified()
    {
        string top = this.MakeFile("top-level", "[include]\npath = included\n");
        this.MakeFile("included", "[foo]\nbar = value");

        using var cfg = GitConfig.OpenOnDisk(top);

        Assert.ThrowsAny<GitConfigException>(() => cfg.Set("foo.bar", "other-value"));
    }

    [Fact]
    public void VariablesInIncludedOverrideIncluding()
    {
        string top = this.MakeFile("top-level", "[foo]\nbar = 1\n[include]\npath = included");
        this.MakeFile("included", "[foo]\nbar = 2");

        using var cfg = GitConfig.OpenOnDisk(top);

        Assert.Equal(2, cfg.GetInt32("foo.bar"));
    }

    [Fact]
    public void VariablesInIncludingOverrideIncluded()
    {
        string top = this.MakeFile("top-level", "[include]\npath = included\n[foo]\nbar = 1");
        this.MakeFile("included", "[foo]\nbar = 2");

        using var cfg = GitConfig.OpenOnDisk(top);

        Assert.Equal(1, cfg.GetInt32("foo.bar"));
    }

    #region Additional coverage

    [Fact]
    public void IncludedEntriesRecordTheirOriginAndDepth()
    {
        string top = this.MakeFile("top-level", "[include]\npath = included\n[foo]\nown = 1\n");
        string included = this.MakeFile("included", "[foo]\nbar = value");

        using var cfg = GitConfig.OpenOnDisk(top);

        var entry = cfg.GetEntry("foo.bar");

        Assert.Equal("file", entry.BackendType);
        Assert.Equal(included, Path.GetFullPath(entry.OriginPath));
        Assert.Equal(1u, entry.IncludeDepth);

        var own = cfg.GetEntry("foo.own");

        Assert.Equal(top, Path.GetFullPath(own.OriginPath));
        Assert.Equal(0u, own.IncludeDepth);
    }

    [Fact]
    public void IncludePathItselfIsAnEntry()
    {
        string top = this.MakeFile("top-level", "[include]\npath = included\n");
        this.MakeFile("included", "[foo]\nbar = value");

        using var cfg = GitConfig.OpenOnDisk(top);

        Assert.Equal("included", cfg.GetString("include.path"));
    }

    [Fact]
    public void IncludesAreRelativeToTheIncludingFile()
    {
        Directory.CreateDirectory(this.P("sub"));

        string top = this.MakeFile("sub/top-level", "[include]\npath = included\n");
        this.MakeFile("sub/included", "[foo]\nbar = from-sub");
        this.MakeFile("included", "[foo]\nbar = from-parent");

        using var cfg = GitConfig.OpenOnDisk(top);

        Assert.Equal("from-sub", cfg.GetString("foo.bar"));
    }

    [Fact]
    public void NestedIncludes()
    {
        string top = this.MakeFile("top-level", "[include]\npath = middle\n");
        this.MakeFile("middle", "[include]\npath = bottom\n[mid]\nk = 1\n");
        this.MakeFile("bottom", "[bot]\nk = 2\n");

        using var cfg = GitConfig.OpenOnDisk(top);

        Assert.Equal(1, cfg.GetInt32("mid.k"));
        Assert.Equal(2, cfg.GetInt32("bot.k"));
        Assert.Equal(2u, cfg.GetEntry("bot.k").IncludeDepth);
    }

    [Fact]
    public void SelfIncludeIsRejected()
    {
        string top = this.MakeFile("top-level", "[include]\npath = top-level\n");

        Assert.ThrowsAny<GitConfigException>(() => GitConfig.OpenOnDisk(top).Dispose());
    }

    [Fact]
    public void IncludeLevelIsInheritedFromTheIncludingFile()
    {
        string top = this.MakeFile("top-level", "[include]\npath = included\n");
        this.MakeFile("included", "[foo]\nbar = value");

        using var cfg = WithFiles((top, GitConfigLevel.Global));

        Assert.Equal(GitConfigLevel.Global, cfg.GetEntry("foo.bar").Level);
    }

    #endregion
}
