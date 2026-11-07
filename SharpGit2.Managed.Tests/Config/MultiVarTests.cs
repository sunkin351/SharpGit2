using System.Text.RegularExpressions;

using SharpGit2.Managed.Config;

namespace SharpGit2.Managed.Tests.Config;

/// <summary>
/// Tests multi-valued configuration keys.
/// </summary>
public class MultiVarTests : ConfigTestBase
{
    private const string Name = "remote.ab.url";

    private string Config(string name) => Path.Combine(this.CopyConfigFixtureDirectory(), name);

    private static int CountMultiVar(GitConfig cfg, string name = Name, string? regex = null)
    {
        return cfg.EnumerateMultiVar(name, regex).Count();
    }

    private static void CheckGetMultiVar(GitConfig cfg, int expected, int expectedPatterned)
    {
        Assert.Equal(expected, CountMultiVar(cfg));
        Assert.Equal(expectedPatterned, CountMultiVar(cfg, Name, "example"));
    }

    [Fact]
    public void Foreach()
    {
        using var cfg = GitConfig.OpenOnDisk(this.Config("config11"));

        Assert.Equal(2, cfg.Count(x => x.Name == Name));
    }

    [Fact]
    public void Get()
    {
        string dir = this.CopyConfigFixtureDirectory();

        using var cfg = GitConfig.OpenOnDisk(Path.Combine(dir, "config11"));

        CheckGetMultiVar(cfg, 2, 1);

        // add another that has the _name entry
        cfg.AddFileOnDisk(Path.Combine(dir, "config9"), GitConfigLevel.System, null, true);
        CheckGetMultiVar(cfg, 3, 2);

        // Add another file that has no entry with the name
        cfg.AddFileOnDisk(Path.Combine(dir, "config0"), GitConfigLevel.Global, null, true);
        CheckGetMultiVar(cfg, 3, 2);

        // Add another file that has no entry with the name, at the end
        cfg.AddFileOnDisk(Path.Combine(dir, "config1"), GitConfigLevel.App, null, true);
        CheckGetMultiVar(cfg, 3, 2);

        // drop original file
        cfg.AddFileOnDisk(Path.Combine(dir, "config2"), GitConfigLevel.Local, null, true);
        CheckGetMultiVar(cfg, 1, 1);

        // drop other file with match
        cfg.AddFileOnDisk(Path.Combine(dir, "config3"), GitConfigLevel.System, null, true);
        CheckGetMultiVar(cfg, 0, 0);

        // Reload the original file, adding it at a different place in the order
        cfg.AddFileOnDisk(Path.Combine(dir, "config11"), GitConfigLevel.System, null, true);
        CheckGetMultiVar(cfg, 2, 1);

        Assert.Equal(2, cfg.EnumerateMultiVar(Name).Count());
    }

    [Fact]
    public void Add()
    {
        string path = this.Config("config11");

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            cfg.SetMultiVar(Name, "non-existent", "git://git.otherplace.org/libgit2");

            Assert.Equal(3, CountMultiVar(cfg));
            Assert.Equal(1, CountMultiVar(cfg, Name, "otherplace"));
        }

        // The in-memory result is known to be right; check that the file is written correctly
        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.Equal(3, CountMultiVar(cfg));
            Assert.Equal(1, CountMultiVar(cfg, Name, "otherplace"));
        }
    }

    [Fact]
    public void AddNew()
    {
        const string variable = "a.brand.new";

        using var cfg = GitConfig.OpenOnDisk(this.Config("config11"));

        cfg.SetMultiVar(variable, "$^", "variable");

        Assert.Equal(1, CountMultiVar(cfg, variable));
    }

    [Fact]
    public void Replace()
    {
        string path = this.Config("config11");

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.Equal(2, CountMultiVar(cfg));

            cfg.SetMultiVar(Name, "github", "git://git.otherplace.org/libgit2");

            Assert.Equal(2, CountMultiVar(cfg));
            Assert.Equal(1, CountMultiVar(cfg, Name, "otherplace"));
        }

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.Equal(2, CountMultiVar(cfg));
            Assert.Equal(1, CountMultiVar(cfg, Name, "otherplace"));
        }
    }

    [Fact]
    public void ReplaceMultiple()
    {
        string path = this.Config("config11");

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            cfg.SetMultiVar(Name, "git://", "git://git.otherplace.org/libgit2");

            Assert.Equal(2, CountMultiVar(cfg, Name, "otherplace"));
        }

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.Equal(2, CountMultiVar(cfg, Name, "otherplace"));
        }
    }

    [Fact]
    public void Delete()
    {
        string path = this.Config("config11");

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.Equal(2, CountMultiVar(cfg));

            Assert.True(cfg.DeleteMultiVar(Name, "github"));

            Assert.Equal(1, CountMultiVar(cfg));
        }

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.Equal(1, CountMultiVar(cfg));
        }
    }

    [Fact]
    public void DeleteMultiple()
    {
        string path = this.Config("config11");

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.Equal(2, CountMultiVar(cfg));

            Assert.True(cfg.DeleteMultiVar(Name, "git"));

            Assert.Equal(0, CountMultiVar(cfg));
        }

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.Equal(0, CountMultiVar(cfg));
        }
    }

    [Fact]
    public void DeleteNotFound()
    {
        using var cfg = GitConfig.OpenOnDisk(this.Config("config11"));

        Assert.False(cfg.DeleteMultiVar("remote.ab.noturl", "git"));
    }

    [Fact]
    public void RenameSection()
    {
        var repo = this.InitRepo("testrepo");
        var cfg = repo.Config;

        cfg.SetMultiVar("branch.foo.name", "^$", "bar");
        cfg.SetMultiVar("branch.foo.name", "^$", "xyzzy");

        Assert.Equal(2, CountMultiVar(cfg, "branch.foo.name"));

        GitConfig.RenameSection(repo, "branch.foo", "branch.foobar");

        Assert.False(cfg.TryGetEntry("branch.foo.name", out _));
        Assert.Equal(2, CountMultiVar(cfg, "branch.foobar.name"));
    }

    #region Additional coverage

    [Fact]
    public void RegexFiltersByValue()
    {
        using var cfg = GitConfig.OpenOnDisk(this.Config("config11"));

        Assert.Equal(["git://github.com/libgit2/libgit2"], cfg.EnumerateMultiVar(Name, "github").Select(x => x.Value));
        Assert.Equal(["git://git.example.com/libgit2"], cfg.EnumerateMultiVar(Name, "example").Select(x => x.Value));
        Assert.Empty(cfg.EnumerateMultiVar(Name, "nomatch"));
    }

    [Fact]
    public void MultiVarEntriesKeepFileOrder()
    {
        using var cfg = GitConfig.OpenOnDisk(this.Config("config11"));

        Assert.Equal(
            ["git://github.com/libgit2/libgit2", "git://git.example.com/libgit2"],
            cfg.EnumerateMultiVar(Name).Select(x => x.Value));
    }

    [Fact]
    public void MultiVarAcrossLevelsStartsWithTheLowestLevel()
    {
        string system = this.MakeFile("system", "[a]\nk = system1\nk = system2\n");
        string global = this.MakeFile("global", "[a]\nk = global\n");
        string local = this.MakeFile("local", "[a]\nk = local\n");

        // Added out of order on purpose; the enumeration walks from the lowest level up
        using var cfg = WithFiles(
            (local, GitConfigLevel.Local),
            (system, GitConfigLevel.System),
            (global, GitConfigLevel.Global));

        Assert.Equal(["system1", "system2", "global", "local"], cfg.EnumerateMultiVar("a.k").Select(x => x.Value));
    }

    [Fact]
    public void GetStringReturnsTheLastValueOfAMultiVar()
    {
        using var cfg = GitConfig.OpenOnDisk(this.Config("config11"));

        Assert.Equal("git://git.example.com/libgit2", cfg.GetString(Name));
    }

    [Fact]
    public void MultiVarNameIsNormalized()
    {
        using var cfg = GitConfig.OpenOnDisk(this.Config("config11"));

        Assert.Equal(2, CountMultiVar(cfg, "REMOTE.ab.URL"));
    }

    [Fact]
    public void MultiVarOfMissingKeyIsEmpty()
    {
        using var cfg = GitConfig.OpenOnDisk(this.Config("config11"));

        Assert.Empty(cfg.EnumerateMultiVar("no.such.key"));
    }

    [Fact]
    public void SetOnAMultiVarFails()
    {
        using var cfg = GitConfig.OpenOnDisk(this.Config("config11"));

        // A plain Set cannot decide which value to overwrite
        Assert.Throws<GitConfigException>(() => cfg.Set(Name, "git://elsewhere"));
        Assert.Throws<GitConfigException>(() => cfg.DeleteEntry(Name));
    }

    [Fact]
    public void MultiVarUsesCompiledRegex()
    {
        using var cfg = GitConfig.OpenOnDisk(this.Config("config11"));

        Assert.Single(cfg.EnumerateMultiVar(Name, new Regex("^git://github")));
    }

    #endregion
}
