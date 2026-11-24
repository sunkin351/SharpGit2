using SharpGit2.Managed.Index;
using SharpGit2.Managed.Tests.Network.Http;

namespace SharpGit2.Managed.Tests.Index;

/// <summary>
/// Tests for how the index stores its entries: stable slots, a lazily sorted order, and a map for lookups by path.
/// </summary>
public class IndexStorageTests : SharpGit2RepositoryTestBase
{
    private static GitIndexEntry Entry(string path, int stage = 0, uint size = 0)
    {
        var entry = new GitIndexEntry { Path = path, Mode = 0x81A4, FileSize = size };
        entry.Stage = stage;
        return entry;
    }

    private static string[] Paths(GitIndex index) => index.Select(e => e.Path).ToArray();

    [Fact]
    public void LookupsByPathDontSort()
    {
        var index = new GitIndex();

        index.InsertUnchecked(Entry("b"));
        index.InsertUnchecked(Entry("a"));
        Assert.False(index.IsSorted);

        Assert.True(index.TryGetByPath("a", 0, out var entry));
        Assert.Equal("a", entry.Path);
        Assert.False(index.TryGetByPath("a", 1, out _));
        Assert.False(index.IsSorted);

        // Anything positional sorts
        Assert.Equal("a", index[0].Path);
        Assert.True(index.IsSorted);
    }

    [Fact]
    public void AppendingInOrderStaysSorted()
    {
        var index = new GitIndex();

        index.InsertUnchecked(Entry("a"));
        index.InsertUnchecked(Entry("a", 1));
        index.InsertUnchecked(Entry("b"));

        Assert.True(index.IsSorted);
    }

    [Fact]
    public void RandomOrderEndsUpSorted()
    {
        var index = new GitIndex();
        var paths = Enumerable.Range(0, 500).Select(i => $"dir{i % 7}/file{i}").ToArray();

        foreach (string path in paths.OrderBy(_ => Random.Shared.Next()))
        {
            index.InsertUnchecked(Entry(path));
        }

        Assert.Equal(paths.Order(StringComparer.Ordinal), Paths(index));

        foreach (string path in paths)
        {
            Assert.True(index.TryGetByPath(path, 0, out var entry));
            Assert.Equal(path, entry.Path);
        }
    }

    [Fact]
    public void RemovedSlotsAreReused()
    {
        var index = new GitIndex();

        int a = index.InsertUnchecked(Entry("a"));
        index.InsertUnchecked(Entry("b"));

        index.RemoveAtUnchecked(0);
        Assert.False(index.TryGetByPath("a", 0, out _));

        int c = index.InsertUnchecked(Entry("c"));

        Assert.Equal(a, c);
        Assert.Equal(["b", "c"], Paths(index));
    }

    [Fact]
    public void SnapshotsDontSeeLaterChanges()
    {
        var index = new GitIndex();

        index.InsertUnchecked(Entry("a", size: 1));
        index.InsertUnchecked(Entry("b", size: 1));
        index.InsertUnchecked(Entry("c", size: 1));

        using var enumerator = index.GetEnumerator();

        // Remove, reuse the slot, change an entry in place, add new ones
        index.RemoveAtUnchecked(0);
        index.InsertUnchecked(Entry("0"));
        index.GetEntryForUpdate(index.EntryCount - 1).FileSize = 99;
        index.InsertUnchecked(Entry("d"));

        var seen = new List<(string, uint)>();
        while (enumerator.MoveNext())
        {
            seen.Add((enumerator.Current.Path, enumerator.Current.FileSize));
        }

        Assert.Equal([("a", 1u), ("b", 1u), ("c", 1u)], seen);
        Assert.Equal(["0", "b", "c", "d"], Paths(index));
        Assert.True(index.TryGetByPath("c", 0, out var entry));
        Assert.Equal(99u, entry.FileSize);
    }

    [Fact]
    public void FindReturnsTheFirstStage()
    {
        var index = new GitIndex();

        index.InsertUnchecked(Entry("a", 3));
        index.InsertUnchecked(Entry("a", 1));
        index.InsertUnchecked(Entry("a", 2));

        Assert.True(index.TryFind("a", out int position));
        Assert.Equal(0, position);
        Assert.Equal(1, index[position].Stage);

        Assert.True(index.TryGetByPath("a", GitIndexStage.Any, out var entry));
        Assert.Equal(1, entry.Stage);
    }

    [Fact]
    public void SpellingsThatOnlyDifferInCaseAreBothKept()
    {
        var index = new GitIndex();
        index.Capabilities = GitIndexCapabilities.IgnoreCase;

        index.InsertUnchecked(Entry("foo"));
        index.InsertUnchecked(Entry("Foo"));

        // Ordered case-sensitively among themselves, and the latest one is found by path
        Assert.Equal(["Foo", "foo"], Paths(index));
        Assert.True(index.TryGetByPath("FOO", 0, out var entry));
        Assert.Equal("Foo", entry.Path);

        // Removing it makes the other spelling findable
        Assert.True(index.TryFindPosition("Foo", 0, out _));
        index.RemoveAtUnchecked(0);
        Assert.True(index.TryGetByPath("FOO", 0, out entry));
        Assert.Equal("foo", entry.Path);
    }

    [Fact]
    public void GitIndexWithSpellingsThatOnlyDifferInCase()
    {
        Assert.SkipUnless(GitHttpBackendHandler.IsGitAvailable, "git is not available");

        this.InitSandbox(nameof(IndexStorageTests), null, "testrepo");

        string indexPath = this.Repository.Index.Path!;
        const string blob = "a8233120f6ad708f843d861ce2b7228ec4e3dec6";

        IndexVersionTests.RunGit(this.SandboxPath, indexPath, "update-index", "--add", "--info-only", "--cacheinfo", $"100644,{blob},Dup");
        IndexVersionTests.RunGit(this.SandboxPath, indexPath, "update-index", "--add", "--info-only", "--cacheinfo", $"100644,{blob},dup");
        byte[] written = File.ReadAllBytes(indexPath);

        var index = GitIndex.Open(indexPath);
        index.Capabilities = GitIndexCapabilities.IgnoreCase;

        Assert.True(index.TryFind("DUP", out int position));
        Assert.Equal("Dup", index[position].Path);
        Assert.Equal("dup", index[position + 1].Path);

        // The map was rebuilt for the case change: the case-sensitively later spelling is found
        Assert.True(index.TryGetByPath("DUP", 0, out var entry));
        Assert.Equal("dup", entry.Path);

        index.Capabilities = GitIndexCapabilities.None;
        Assert.False(index.TryGetByPath("DUP", 0, out _));
        Assert.True(index.TryGetByPath("Dup", 0, out _));

        // Written back case-sensitively sorted, whatever the in-memory order
        index.Capabilities = GitIndexCapabilities.IgnoreCase;
        index.Write();
        Assert.Equal(written, File.ReadAllBytes(indexPath));
    }
}
