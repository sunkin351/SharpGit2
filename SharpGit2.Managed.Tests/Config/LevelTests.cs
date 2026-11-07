using System.Collections;
using System.Text.RegularExpressions;

using SharpGit2.Managed.Config;
using SharpGit2.Managed.Config.Backend;

namespace SharpGit2.Managed.Tests.Config;

/// <summary>
/// Tests the configuration levels, read-only backends, and the order that writes use.
/// </summary>
public class LevelTests : ConfigTestBase
{
    /// <summary>
    /// Wraps a backend and reports it as read-only.
    /// </summary>
    private sealed class ReadOnlyBackend(IGitConfigBackend inner) : IGitConfigBackend
    {
        public bool IsReadOnly => true;

        public GitConfig Config
        {
            get => inner.Config;
            set => inner.Config = value;
        }

        public void Open(GitConfigLevel level, GitRepository? repo) => inner.Open(level, repo);

        public GitConfigEntry? Get(string key) => inner.Get(key);

        public void Set(string key, string value) => inner.Set(key, value);

        public void SetMultiVar(string key, Regex regex, string value) => inner.SetMultiVar(key, regex, value);

        public bool Delete(string key) => inner.Delete(key);

        public bool DeleteMultiVar(string key, Regex regex) => inner.DeleteMultiVar(key, regex);

        public IGitConfigBackend Snapshot() => inner.Snapshot();

        public void Lock() => inner.Lock();

        public void Unlock(bool success) => inner.Unlock(success);

        public void Dispose() => inner.Dispose();

        public IEnumerator<GitConfigEntry> GetEnumerator() => inner.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
    }

    private static IGitConfigBackend ReadOnlyFile(string path) => new ReadOnlyBackend(GitConfig.GetBackendFromFile(path));

    #region configlevel.c

    [Fact]
    public void AddingTheSameLevelTwiceFails()
    {
        using var cfg = WithFiles(
            (Fixture("config/config9"), GitConfigLevel.Local),
            (Fixture("config/config15"), GitConfigLevel.Global));

        Assert.Throws<InvalidOperationException>(
            () => cfg.AddFileOnDisk(Fixture("config/config16"), GitConfigLevel.Global, null, false));
    }

    [Fact]
    public void CanReplaceAConfigFileAtAnExistingLevel()
    {
        using var cfg = new GitConfig();

        cfg.AddFileOnDisk(Fixture("config/config18"), GitConfigLevel.Local, null, true);
        cfg.AddFileOnDisk(Fixture("config/config19"), GitConfigLevel.Local, null, true);

        Assert.Equal("don't find me!", cfg.GetString("core.stringglobal"));
    }

    [Fact]
    public void CanReadFromASingleLevelFocusedFileAfterParentConfigHasBeenDisposed()
    {
        GitConfig singleLevel;

        using (var cfg = WithFiles(
                   (Fixture("config/config18"), GitConfigLevel.Global),
                   (Fixture("config/config19"), GitConfigLevel.Local)))
        {
            singleLevel = cfg.OpenLevel(GitConfigLevel.Local);
        }

        using (singleLevel)
        {
            Assert.Equal("don't find me!", singleLevel.GetString("core.stringglobal"));
        }
    }

    [Fact]
    public void FetchingALevelFromAnEmptyCompoundConfigFails()
    {
        using var cfg = new GitConfig();

        Assert.Throws<GitConfigException>(() => cfg.OpenLevel(GitConfigLevel.Local));
        Assert.False(cfg.TryOpenLevel(GitConfigLevel.Local, out var local));
        Assert.Null(local);
    }

    [Fact]
    public void CanFetchHighestLevel()
    {
        GitConfig singleLevel;

        using (var cfg = WithFiles(
                   (Fixture("config/config18"), GitConfigLevel.Global),
                   (Fixture("config/config19"), GitConfigLevel.Local)))
        {
            singleLevel = cfg.OpenLevel(GitConfigLevel.HighestLevel);
        }

        using (singleLevel)
        {
            Assert.Equal("don't find me!", singleLevel.GetString("core.stringglobal"));
        }
    }

    [Fact]
    public void CanOverrideLocalWithWorktree()
    {
        using var cfg = new GitConfig();

        cfg.AddFileOnDisk(Fixture("config/config19"), GitConfigLevel.Worktree, null, true);
        cfg.AddFileOnDisk(Fixture("config/config18"), GitConfigLevel.Local, null, true);

        Assert.Equal("don't find me!", cfg.GetString("core.stringglobal"));
    }

    #endregion

    #region readonly.c

    [Fact]
    public void WritingToReadonlyFails()
    {
        string global = this.P("global");

        using var cfg = new GitConfig();
        cfg.AddBackend(ReadOnlyFile(global), GitConfigLevel.Global, null, false);

        Assert.Throws<InvalidOperationException>(() => cfg.Set("foo.bar", "baz"));
        Assert.False(File.Exists(global));
    }

    [Fact]
    public void WritingToCfgWithRwPrecedenceSucceeds()
    {
        string global = this.P("global");
        string local = this.P("local");

        using var cfg = new GitConfig();
        cfg.AddBackend(ReadOnlyFile(global), GitConfigLevel.Global, null, false);
        cfg.AddBackend(GitConfig.GetBackendFromFile(local), GitConfigLevel.Local, null, false);

        cfg.Set("foo.bar", "baz");

        Assert.True(File.Exists(local));
        Assert.False(File.Exists(global));
    }

    [Fact]
    public void WritingToCfgWithRoPrecedenceSucceeds()
    {
        string global = this.P("global");
        string local = this.P("local");

        using var cfg = new GitConfig();
        cfg.AddBackend(ReadOnlyFile(local), GitConfigLevel.Local, null, false);
        cfg.AddBackend(GitConfig.GetBackendFromFile(global), GitConfigLevel.Global, null, false);

        cfg.Set("foo.bar", "baz");

        Assert.False(File.Exists(local));
        Assert.True(File.Exists(global));
    }

    [Fact]
    public void DeletingFromReadonlyFails()
    {
        using var cfg = new GitConfig();
        cfg.AddBackend(ReadOnlyFile(Fixture("config/config9")), GitConfigLevel.Global, null, false);

        Assert.Throws<InvalidOperationException>(() => cfg.DeleteEntry("core.dummy"));
        Assert.False(cfg.DeleteEntry("core.dummy", false));
        Assert.Throws<InvalidOperationException>(() => cfg.DeleteMultiVar("core.dummy", ".*"));
        Assert.Equal(1, cfg.GetInt32("core.dummy"));
    }

    #endregion

    #region backend.c

    [Fact]
    public void AddingANullBackendFails()
    {
        using var cfg = new GitConfig();

        Assert.Throws<ArgumentNullException>(() => cfg.AddBackend(null!, GitConfigLevel.Local, null, false));
    }

    [Theory]
    [InlineData((GitConfigLevel)0)]
    [InlineData((GitConfigLevel)8)]
    [InlineData((GitConfigLevel)(-2))]
    [InlineData(GitConfigLevel.HighestLevel)]
    public void AddingABackendAtAnInvalidLevelFails(GitConfigLevel level)
    {
        using var cfg = new GitConfig();

        Assert.Throws<ArgumentOutOfRangeException>(
            () => cfg.AddBackend(GitConfig.GetBackendFromFile(this.P("config")), level, null, false));
    }

    #endregion

    #region Additional coverage

    [Fact]
    public void EveryLevelCanHoldABackend()
    {
        using var cfg = new GitConfig();

        foreach (var level in Enum.GetValues<GitConfigLevel>().Where(x => x != GitConfigLevel.HighestLevel))
        {
            cfg.AddBackend(
                GitConfig.GetBackendFromValues([new KeyValuePair<string, string>("level.name", level.ToString())], "test", null),
                level,
                null,
                false);
        }

        // The highest level wins
        Assert.Equal("App", cfg.GetString("level.name"));

        foreach (var level in Enum.GetValues<GitConfigLevel>().Where(x => x != GitConfigLevel.HighestLevel))
        {
            using var single = cfg.OpenLevel(level);

            Assert.Equal(level.ToString(), single.GetString("level.name"));
        }
    }

    [Fact]
    public void ReadersAreOrderedByLevelRegardlessOfInsertionOrder()
    {
        using var cfg = new GitConfig();

        cfg.AddBackend(GitConfig.GetBackendFromString("[a]\nk = global\n", "test", null), GitConfigLevel.Global, null, false);
        cfg.AddBackend(GitConfig.GetBackendFromString("[a]\nk = app\n", "test", null), GitConfigLevel.App, null, false);
        cfg.AddBackend(GitConfig.GetBackendFromString("[a]\nk = system\n", "test", null), GitConfigLevel.System, null, false);

        Assert.Equal("app", cfg.GetString("a.k"));
        Assert.Equal(GitConfigLevel.App, cfg.GetEntry("a.k").Level);
    }

    [Fact]
    public void ReplacingABackendKeepsASingleEntryPerLevel()
    {
        string first = this.MakeFile("first", "[a]\nk = 1\n");
        string second = this.MakeFile("second", "[a]\nk = 2\n");

        using var cfg = new GitConfig();
        cfg.AddFileOnDisk(first, GitConfigLevel.Local, null, false);
        cfg.AddFileOnDisk(second, GitConfigLevel.Local, null, true);

        Assert.Equal(2, cfg.GetInt32("a.k"));
        Assert.Single(cfg);
    }

    [Fact]
    public void DefaultWriteOrderPrefersTheHighestWritableLevel()
    {
        string global = this.P("global");
        string local = this.P("local");

        using var cfg = WithFiles((global, GitConfigLevel.Global), (local, GitConfigLevel.Local));

        cfg.Set("foo.bar", "baz");

        Assert.True(File.Exists(local));
        Assert.False(File.Exists(global));
    }

    [Fact]
    public void WriteOrderCanBeChanged()
    {
        string global = this.P("global");
        string local = this.P("local");

        using var cfg = WithFiles((global, GitConfigLevel.Global), (local, GitConfigLevel.Local));

        // Only the Global level may be written to
        cfg.SetWriteOrder([GitConfigLevel.Global]);

        cfg.Set("foo.bar", "baz");

        Assert.True(File.Exists(global));
        Assert.False(File.Exists(local));

        // The read order is unaffected
        using (var l = cfg.OpenLevel(GitConfigLevel.Global))
        {
            Assert.Equal("baz", l.GetString("foo.bar"));
        }
    }

    [Fact]
    public void WriteOrderCanSelectTheWorktreeLevel()
    {
        string worktree = this.P("worktree");
        string local = this.P("local");

        using var cfg = WithFiles((local, GitConfigLevel.Local), (worktree, GitConfigLevel.Worktree));

        // Worktree is the highest priority for reading, but it can be explicitly chosen for writing
        cfg.SetWriteOrder([GitConfigLevel.Worktree]);
        cfg.Set("foo.bar", "baz");

        Assert.True(File.Exists(worktree));
        Assert.False(File.Exists(local));
    }

    [Fact]
    public void EmptyWriteOrderMakesTheConfigReadOnly()
    {
        string local = this.P("local");

        using var cfg = WithFiles((local, GitConfigLevel.Local));

        cfg.SetWriteOrder([]);

        Assert.Throws<InvalidOperationException>(() => cfg.Set("foo.bar", "baz"));
        Assert.False(File.Exists(local));
    }

    [Fact]
    public void WriteOrderRejectsInvalidLevels()
    {
        using var cfg = WithFiles((this.P("local"), GitConfigLevel.Local));

        Assert.Throws<ArgumentOutOfRangeException>(() => cfg.SetWriteOrder([GitConfigLevel.HighestLevel]));
        Assert.Throws<ArgumentOutOfRangeException>(() => cfg.SetWriteOrder([(GitConfigLevel)42]));
    }

    [Fact]
    public void LevelsNotInTheWriteOrderAreNeverWritten()
    {
        string global = this.P("global");
        string local = this.P("local");

        using var cfg = WithFiles((global, GitConfigLevel.Global), (local, GitConfigLevel.Local));

        cfg.SetWriteOrder([GitConfigLevel.System]);

        Assert.Throws<InvalidOperationException>(() => cfg.Set("foo.bar", "baz"));
    }

    [Fact]
    public void OpenLevelRejectsInvalidLevels()
    {
        using var cfg = new GitConfig();

        Assert.Throws<ArgumentOutOfRangeException>(() => cfg.OpenLevel((GitConfigLevel)0));
        Assert.Throws<ArgumentOutOfRangeException>(() => cfg.TryOpenLevel((GitConfigLevel)99, out _));
    }

    [Fact]
    public void SingleLevelConfigWritesToItsBackend()
    {
        string global = this.MakeFile("global", "[a]\nk = 1\n");
        string local = this.MakeFile("local", "[a]\nk = 2\n");

        using var cfg = WithFiles((global, GitConfigLevel.Global), (local, GitConfigLevel.Local));
        using var specific = cfg.OpenLevel(GitConfigLevel.Global);

        specific.Set("a.k", "changed");

        Assert.Contains("changed", this.ReadFile("global"));
        Assert.Equal("[a]\nk = 2\n", this.ReadFile("local"));
    }

    [Fact]
    public void ReplacingALevelInAViewKeepsTheParentsBackend()
    {
        string local = this.MakeFile("local", "[a]\nk = 1\n");
        string other = this.MakeFile("other", "[a]\nk = 2\n");

        using var cfg = WithFiles((local, GitConfigLevel.Local));
        using var view = cfg.OpenLevel(GitConfigLevel.Local);

        // Releases the view's reference to the shared backend, which the parent still holds
        view.AddFileOnDisk(other, GitConfigLevel.Local, null, true);

        Assert.Equal("2", view.GetString("a.k"));
        Assert.Equal("1", cfg.GetString("a.k"));
    }

    [Fact]
    public void HighestLevelViewIsReadOnly()
    {
        string global = this.MakeFile("global", "[a]\nk = 1\n");
        string local = this.MakeFile("local", "[a]\nk = 2\n");

        using var cfg = WithFiles((global, GitConfigLevel.Global), (local, GitConfigLevel.Local));
        using var highest = cfg.OpenLevel(GitConfigLevel.HighestLevel);
        using var byLevel = cfg.OpenLevel(GitConfigLevel.Local);

        // An entry with a write order of -1 is never picked as the writer
        Assert.Equal("2", highest.GetString("a.k"));
        Assert.Throws<InvalidOperationException>(() => highest.Set("a.k", "changed"));

        // The same backend opened by its own level stays writable
        byLevel.Set("a.k", "changed");
        Assert.Equal("changed", highest.GetString("a.k"));
    }

    #endregion
}
