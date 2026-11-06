using SharpGit2.Managed.Config;

namespace SharpGit2.Managed.Tests.Config;

/// <summary>
/// Tests for config snapshots.
/// </summary>
public class SnapshotTests : ConfigTestBase
{
    [Fact]
    public void CreateSnapshot()
    {
        string path = this.MakeFile("config", "[old]\nvalue = 5\n");

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.Equal(5, cfg.GetInt32("old.value"));

        var snapshot = cfg.CreateSnapshot();

        try
        {
            // Change the value in the file itself, as an external process would
            this.MakeFile("config", "[old]\nvalue = 56\n");

            Assert.Equal(56, cfg.GetInt32("old.value"));
            Assert.Equal(5, snapshot.GetInt32("old.value"));

            // Change the value in the file itself, as an external process would
            this.MakeFile("config", "[old]\nvalue = 999\n");

            // The old snapshot still has the old value
            Assert.Equal(5, snapshot.GetInt32("old.value"));
        }
        finally
        {
            snapshot.Dispose();
        }

        // New snapshot should see new value
        using var newSnapshot = cfg.CreateSnapshot();

        Assert.Equal(999, newSnapshot.GetInt32("old.value"));
    }

    [Fact]
    public void MultiVar()
    {
        string path = this.MakeFile("config", "[old]\nvalue = 5\nvalue = 6\n");

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.Equal(2, cfg.EnumerateMultiVar("old.value").Count());

        using var snapshot = cfg.CreateSnapshot();

        Assert.Equal(2, snapshot.EnumerateMultiVar("old.value").Count());
    }

    [Fact]
    public void Includes()
    {
        string including = this.MakeFile("including", "[include]\npath = included");
        string included = this.MakeFile("included", "[section]\nkey = 1\n");

        using var cfg = GitConfig.OpenOnDisk(including);
        using var snapshot = cfg.CreateSnapshot();

        Assert.Equal(1, snapshot.GetInt32("section.key"));

        // Rewrite "included" config
        this.MakeFile("included", "[section]\nkey = 11\n");

        // The live config reflects the change, but the snapshot does not
        Assert.Equal(11, cfg.GetInt32("section.key"));
        Assert.Equal(1, snapshot.GetInt32("section.key"));

        // The config entry has its origin filled in
        var entry = snapshot.GetEntry("section.key");

        Assert.Equal("section.key", entry.Name);
        Assert.Equal("1", entry.Value);
        Assert.Equal("file", entry.BackendType);
        Assert.Equal(included, Path.GetFullPath(entry.OriginPath));
    }

    [Fact]
    public void SnapshotOfASnapshot()
    {
        string path = this.MakeFile("configfile", "[section]\nkey = 1\n");

        using var cfg = GitConfig.OpenOnDisk(path);
        using var snapshot = cfg.CreateSnapshot();
        using var snapshotSnapshot = snapshot.CreateSnapshot();

        Assert.Equal(1, snapshotSnapshot.GetInt32("section.key"));

        // The config entry has its origin filled in
        var entry = snapshotSnapshot.GetEntry("section.key");

        Assert.Equal("section.key", entry.Name);
        Assert.Equal("1", entry.Value);
        Assert.Equal("file", entry.BackendType);
        Assert.Equal(path, entry.OriginPath);
    }

    [Fact]
    public void SnapshotFromInMemory()
    {
        const string configuration = "[section]\nkey = 1\n";

        using var cfg = new GitConfig();

        cfg.AddBackend(GitConfig.GetBackendFromString(configuration, "test", "hello"), GitConfigLevel.App, null, false);

        using var snapshot = cfg.CreateSnapshot();

        Assert.Equal(1, snapshot.GetInt32("section.key"));

        // The config entry has its origin filled in
        var entry = snapshot.GetEntry("section.key");

        Assert.Equal("section.key", entry.Name);
        Assert.Equal("1", entry.Value);
        Assert.Equal("test", entry.BackendType);
        Assert.Equal("hello", entry.OriginPath);
    }

    #region Additional coverage

    [Fact]
    public void SnapshotIsReadOnly()
    {
        string path = this.MakeFile("config", "[old]\nvalue = 5\n");

        using var cfg = GitConfig.OpenOnDisk(path);
        using var snapshot = cfg.CreateSnapshot();

        Assert.Throws<InvalidOperationException>(() => snapshot.Set("old.value", 6));
        Assert.Throws<InvalidOperationException>(() => snapshot.Set("new.value", "x"));
        Assert.Throws<InvalidOperationException>(() => snapshot.DeleteEntry("old.value"));
        Assert.False(snapshot.DeleteEntry("old.value", false));
        Assert.Throws<InvalidOperationException>(() => snapshot.DeleteMultiVar("old.value", ".*"));
        Assert.ThrowsAny<GitConfigException>(() => snapshot.SetMultiVar("old.value", ".*", "7"));
        Assert.ThrowsAny<GitConfigException>(() => snapshot.Lock());

        Assert.Equal(5, snapshot.GetInt32("old.value"));
        Assert.Equal("[old]\nvalue = 5\n", this.ReadFile("config"));
    }

    [Fact]
    public void SnapshotKeepsEveryLevel()
    {
        string a = this.MakeFile("a", "[core]\nk = system\n");
        string b = this.MakeFile("b", "[core]\nk = local\nonly = b\n");

        using var cfg = WithFiles((a, GitConfigLevel.System), (b, GitConfigLevel.Local));
        using var snapshot = cfg.CreateSnapshot();

        Assert.Equal("local", snapshot.GetString("core.k"));
        Assert.Equal("b", snapshot.GetString("core.only"));

        using var system = snapshot.OpenLevel(GitConfigLevel.System);

        Assert.Equal("system", system.GetString("core.k"));
    }

    [Fact]
    public void SnapshotSurvivesTheDeletionOfTheFile()
    {
        string path = this.MakeFile("config", "[old]\nvalue = 5\n");

        using var cfg = GitConfig.OpenOnDisk(path);
        using var snapshot = cfg.CreateSnapshot();

        File.Delete(path);

        Assert.Equal(5, snapshot.GetInt32("old.value"));
    }

    [Fact]
    public void SnapshotEnumeratesTheSameEntries()
    {
        string path = this.MakeFile("config", "[a]\nk = 1\n[b \"c\"]\nl = 2\n");

        using var cfg = GitConfig.OpenOnDisk(path);
        using var snapshot = cfg.CreateSnapshot();

        Assert.Equal(cfg.Select(x => (x.Name, x.Value)), snapshot.Select(x => (x.Name, x.Value)));
    }

    #endregion
}
