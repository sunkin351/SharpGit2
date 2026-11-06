using SharpGit2.Managed.Config;
using SharpGit2.Managed.Config.Backend;

namespace SharpGit2.Managed.Tests.Config;

/// <summary>
/// Tests the in-memory configuration backend.
/// </summary>
public class MemoryBackendTests
{
    private const string BackendType = "test";

    private static IGitConfigBackend SetupBackend(string cfg)
    {
        var backend = GitConfig.GetBackendFromString(cfg, BackendType, null);

        backend.Open(GitConfigLevel.Local, null);

        return backend;
    }

    private static IGitConfigBackend SetupValuesBackend(params (string Key, string Value)[] values)
    {
        var backend = GitConfig.GetBackendFromValues(
            values.Select(x => new KeyValuePair<string, string>(x.Key, x.Value)),
            BackendType,
            null);

        backend.Open(GitConfigLevel.Local, null);

        return backend;
    }

    private static void AssertContains(IGitConfigBackend backend, string name, string value)
    {
        var entry = backend.Get(name);

        Assert.NotNull(entry);
        Assert.Equal(value, entry.Value);
    }

    private static void AssertContainsAll(IGitConfigBackend backend, params (string Name, string? Value)[] expected)
    {
        var actual = backend.Select(x => (x.Name, x.Value)).ToList();

        // Every entry has to be seen exactly once
        Assert.Equal(expected.Order().ToList(), actual.Order().ToList());
    }

    [Fact]
    public void WriteOperationsFail()
    {
        using var backend = SetupBackend("");

        Assert.True(backend.IsReadOnly);

        Assert.Throws<InvalidOperationException>(() => backend.Set("general.foo", "var"));
        Assert.Throws<InvalidOperationException>(() => backend.Delete("general.foo"));
        Assert.Throws<InvalidOperationException>(() => backend.Lock());
        Assert.Throws<InvalidOperationException>(() => backend.Unlock(false));
    }

    [Fact]
    public void Simple()
    {
        using var backend = SetupBackend("[general]\nfoo=bar\n");

        AssertContains(backend, "general.foo", "bar");
    }

    [Fact]
    public void MalformedFailsToOpen()
    {
        const string cfg = "[general\nfoo=bar\n";

        using var backend = GitConfig.GetBackendFromString(cfg, BackendType, null);

        Assert.ThrowsAny<GitConfigException>(() => backend.Open(GitConfigLevel.Local, null));
    }

    [Fact]
    public void MultipleVars()
    {
        using var backend = SetupBackend("[general]\nfoo=bar\nkey=value\n");

        AssertContains(backend, "general.foo", "bar");
        AssertContains(backend, "general.key", "value");
    }

    [Fact]
    public void MultipleSections()
    {
        using var backend = SetupBackend("[general]\nfoo=bar\n\n[other]\nkey=value\n");

        AssertContains(backend, "general.foo", "bar");
        AssertContains(backend, "other.key", "value");
    }

    [Fact]
    public void MultiVarGetsCorrectString()
    {
        using var backend = SetupBackend("[general]\nfoo=bar1\nfoo=bar2\n");

        AssertContains(backend, "general.foo", "bar2");
    }

    [Fact]
    public void ForeachSeesMultiVar()
    {
        using var backend = SetupBackend("[general]\nfoo=bar1\nfoo=bar2\n");

        AssertContainsAll(backend, ("general.foo", "bar1"), ("general.foo", "bar2"));
    }

    [Fact]
    public void Values()
    {
        using var backend = SetupValuesBackend(
            ("general.foo", "bar1"),
            ("general.foo", "bar2"),
            ("other.key", "value"),
            ("empty.value", ""));

        AssertContainsAll(
            backend,
            ("general.foo", "bar1"),
            ("general.foo", "bar2"),
            ("other.key", "value"),
            ("empty.value", ""));

        AssertContains(backend, "general.foo", "bar2");
    }

    [Fact]
    public void InvalidValuesFailToOpen()
    {
        using var backend = GitConfig.GetBackendFromValues(
            [
                new KeyValuePair<string, string>("general.foo", "bar1"),
                new KeyValuePair<string, string>("", "bar2"),
                new KeyValuePair<string, string>("other.key", "value")
            ],
            BackendType,
            null);

        Assert.ThrowsAny<Exception>(() => backend.Open(GitConfigLevel.Local, null));
    }

    #region Additional coverage

    [Fact]
    public void EntriesRecordTheirOrigin()
    {
        var backend = GitConfig.GetBackendFromString("[general]\nfoo=bar\n", BackendType, "origin-path");
        backend.Open(GitConfigLevel.Global, null);

        using (backend)
        {
            var entry = backend.Get("general.foo");

            Assert.NotNull(entry);
            Assert.Equal(BackendType, entry.BackendType);
            Assert.Equal("origin-path", entry.OriginPath);
            Assert.Equal(GitConfigLevel.Global, entry.Level);
            Assert.Equal(0u, entry.IncludeDepth);
        }
    }

    [Fact]
    public void MissingKeyIsNull()
    {
        using var backend = SetupBackend("[general]\nfoo=bar\n");

        Assert.Null(backend.Get("general.missing"));
        Assert.Null(backend.Get("missing.foo"));
    }

    [Fact]
    public void KeysAreLowercasedExceptForSubsections()
    {
        using var backend = SetupBackend("[General \"Sub\"]\nFoo=bar\n");

        AssertContains(backend, "general.Sub.foo", "bar");
    }

    [Fact]
    public void EmptyConfigHasNoEntries()
    {
        using var backend = SetupBackend("");

        Assert.Empty(backend);
    }

    [Fact]
    public void MemoryBackendInsideAConfig()
    {
        using var cfg = new GitConfig();

        cfg.AddBackend(
            GitConfig.GetBackendFromString("[general]\nfoo=bar\nnum=12\nflag=yes\n", BackendType, null),
            GitConfigLevel.App,
            null,
            false);

        Assert.Equal("bar", cfg.GetString("general.foo"));
        Assert.Equal(12, cfg.GetInt32("general.num"));
        Assert.True(cfg.GetBoolean("general.flag"));

        // Memory backends can never be written to
        Assert.Throws<InvalidOperationException>(() => cfg.Set("general.foo", "other"));
    }

    [Fact]
    public void MemoryBackendLayersUnderAFileBackend()
    {
        using var cfg = new GitConfig();

        cfg.AddBackend(
            GitConfig.GetBackendFromString("[general]\nfoo=memory\nonly=memory\n", BackendType, null),
            GitConfigLevel.App,
            null,
            false);
        cfg.AddBackend(
            GitConfig.GetBackendFromValues([new KeyValuePair<string, string>("general.foo", "values")], BackendType, null),
            GitConfigLevel.Local,
            null,
            false);

        // App is a higher priority than Local
        Assert.Equal("memory", cfg.GetString("general.foo"));
        Assert.Equal("memory", cfg.GetString("general.only"));
    }

    [Fact]
    public void NullArgumentsAreRejected()
    {
        Assert.Throws<ArgumentNullException>(() => GitConfig.GetBackendFromString(null!, BackendType, null));
        Assert.Throws<ArgumentNullException>(() => GitConfig.GetBackendFromValues(null!, BackendType, null));
    }

    [Fact]
    public void SnapshotOfAMemoryBackendIsEquivalent()
    {
        using var backend = SetupBackend("[general]\nfoo=bar\n");

        var snapshot = backend.Snapshot();

        AssertContains(snapshot, "general.foo", "bar");
    }

    #endregion
}
