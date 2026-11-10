using System.Text;

using SharpGit2.Managed.Index;

namespace SharpGit2.Managed.Tests.Index;

/// <summary>
/// Tests of <see cref="GitIndex.RemoveAll"/>.
/// </summary>
public class IndexRemoveAllTests : SharpGit2RepositoryTestBase
{
    private readonly GitIndex index;

    public IndexRemoveAllTests()
    {
        this.InitSandbox(nameof(IndexRemoveAllTests), null, "mergedrepo");
        this.index = this.Repository.Index;
    }

    private void AddFiles(params string[] paths)
    {
        foreach (string path in paths)
        {
            var entry = new GitIndexEntry { Path = path, Mode = (uint)GitFileMode.Blob };
            this.index.AddFromBuffer(in entry, Encoding.UTF8.GetBytes(path));
        }
    }

    [Fact]
    public void RemovesMatchingPaths()
    {
        this.AddFiles("file.zzz", "more.zzz", "file.bar", "dir/deep.zzz");

        Assert.True(this.index.RemoveAll(new GitPathspec("*.zzz")));

        Assert.False(this.index.TryGetByPath("file.zzz", 0, out _));
        Assert.False(this.index.TryGetByPath("more.zzz", 0, out _));
        Assert.False(this.index.TryGetByPath("dir/deep.zzz", 0, out _));
        Assert.True(this.index.TryGetByPath("file.bar", 0, out _));
        Assert.True(this.index.TryGetByPath("one.txt", 0, out _));
    }

    [Fact]
    public void ConflictsMoveToResolveUndo()
    {
        Assert.True(this.index.RemoveAll(new GitPathspec("conflicts-*")));

        Assert.False(this.index.HasConflicts());
        Assert.Equal(2, this.index.EntryCount);
        Assert.NotNull(this.index.GetReucEntry("conflicts-one.txt"));
        Assert.NotNull(this.index.GetReucEntry("conflicts-two.txt"));
    }

    [Fact]
    public void WithoutAPathspecEverythingGoes()
    {
        Assert.True(this.index.RemoveAll());

        Assert.Equal(0, this.index.EntryCount);
    }

    [Fact]
    public void CallbackFiltering()
    {
        this.AddFiles("file.zzz", "more.zzz", "other.zzz", "file.bar");
        var seen = new List<(string, string?)>();

        // Only the ".zzz" paths match
        Assert.True(this.index.RemoveAll(null, (path, match) =>
        {
            seen.Add((path, match));
            return path.EndsWith(".zzz") ? GitIndexMatchResult.Apply : GitIndexMatchResult.Skip;
        }));

        Assert.Contains(("file.bar", null), seen);
        Assert.Equal(["conflicts-one.txt", "conflicts-two.txt", "file.bar", "one.txt", "two.txt"], this.index.Select(e => e.Path).Distinct());
    }

    [Fact]
    public void TheMatchedPatternIsReported()
    {
        this.AddFiles("a.zzz", "b.bar");
        var seen = new Dictionary<string, string?>();

        this.index.RemoveAll(new GitPathspec("*.zzz", "b.bar"), (path, match) =>
        {
            seen[path] = match;
            return GitIndexMatchResult.Apply;
        });

        Assert.Equal("*.zzz", seen["a.zzz"]);
        Assert.Equal("b.bar", seen["b.bar"]);
    }

    [Fact]
    public void TheCallbackCanStop()
    {
        this.AddFiles("a.zzz", "b.zzz", "c.zzz");

        // Cancelling partway through the paths
        Assert.False(this.index.RemoveAll(new GitPathspec("*.zzz"), (path, _) =>
            path == "b.zzz" ? GitIndexMatchResult.Stop : GitIndexMatchResult.Apply));

        Assert.False(this.index.TryGetByPath("a.zzz", 0, out _));
        Assert.True(this.index.TryGetByPath("b.zzz", 0, out _));
        Assert.True(this.index.TryGetByPath("c.zzz", 0, out _));
    }
}

/// <summary>
/// Tests of reading the index file.
/// </summary>
public class IndexReadIndexTests : SharpGit2RepositoryTestBase
{
    private readonly GitIndex index;

    public IndexReadIndexTests()
    {
        this.InitSandbox(nameof(IndexReadIndexTests), null, "testrepo");

        // Instead of a hard reset: the HEAD tree, with stat data as if checked out
        this.index = this.Repository.Index;
        this.index.ReadTree(this.Repository.GetHeadTree());

        for (int i = 0; i < this.index.EntryCount; i++)
        {
            ref var entry = ref this.index.GetEntryForUpdate(i);
            entry.ChangeTime = new GitIndexTime(1700000000, 1);
            entry.ModifiedTime = new GitIndexTime(1700000000, 2);
        }

        this.index.Write();
    }

    private static GitObjectID Id(string id) => GitObjectID.Parse(id, GitObjectIDType.SHA1);

    [Fact]
    public void MaintainsStatCache()
    {
        Assert.Equal(4, this.index.EntryCount);

        var treeId = this.index.WriteTree();

        // read-tree, then read-index
        var newIndex = new GitIndex(GitObjectIDType.SHA1);
        newIndex.ReadTree(this.Repository!.Objects.LookupTree(in treeId));

        // A new entry without stat data
        var newEntry = new GitIndexEntry
        {
            Path = "Hello",
            Id = Id("0123456789012345678901234567890123456789"),
            FileSize = 1234,
            Mode = 0x81A4
        };

        newIndex.Add(in newEntry);
        Assert.Equal(5, newIndex.EntryCount);

        this.index.ReadIndex(newIndex);

        Assert.Equal(5, this.index.EntryCount);

        foreach (ref readonly var entry in this.index)
        {
            if (entry.Path == "Hello")
            {
                Assert.Equal(0, entry.ChangeTime.Seconds);
                Assert.Equal(0, entry.ModifiedTime.Seconds);

                // Without stat data, so no size either
                Assert.Equal(0u, entry.FileSize);
            }
            else
            {
                Assert.NotEqual(0, entry.ChangeTime.Seconds);
                Assert.NotEqual(0, entry.ModifiedTime.Seconds);
            }
        }
    }

    private bool RoundTripWithReadIndex(string treeId)
    {
        var tree = this.Repository!.Objects.LookupTree(Id(treeId));

        var treeIndex = new GitIndex();
        treeIndex.ReadTree(tree);

        this.index.ReadIndex(treeIndex);

        return this.index.WriteTree() == Id(treeId);
    }

    [Fact]
    public void ProducesTreesameIndexes()
    {
        Assert.True(this.RoundTripWithReadIndex("53fc32d17276939fc79ed05badaef2db09990016"));
        Assert.True(this.RoundTripWithReadIndex("944c0f6e4dfa41595e6eb3ceecdb14f50fe18162"));
        Assert.True(this.RoundTripWithReadIndex("1810dff58d8a660512d4832e740f692884338ccd"));
        Assert.True(this.RoundTripWithReadIndex("d52a8fe84ceedf260afe4f0287bbfca04a117e83"));
        Assert.True(this.RoundTripWithReadIndex("c36d8ea75da8cb510fcb0c408c1d7e53f9a99dbe"));
        Assert.True(this.RoundTripWithReadIndex("7b2417a23b63e1fdde88c80e14b33247c6e5785a"));
        Assert.True(this.RoundTripWithReadIndex("f82a8eb4cb20e88d1030fd10d89286215a715396"));
        Assert.True(this.RoundTripWithReadIndex("fd093bff70906175335656e6ce6ae05783708765"));
        Assert.True(this.RoundTripWithReadIndex("ae90f12eea699729ed24555e40b9fd669da12a12"));
    }

    [Fact]
    public void ReadAndWrites()
    {
        var treeId = Id("ae90f12eea699729ed24555e40b9fd669da12a12");
        var tree = this.Repository!.Objects.LookupTree(in treeId);

        var treeIndex = new GitIndex(GitObjectIDType.SHA1);
        treeIndex.ReadTree(tree);

        this.index.ReadIndex(treeIndex);
        this.index.Write();

        var newIndex = GitIndex.Open(this.index.Path!, GitObjectIDType.SHA1);

        Assert.Equal(treeId, newIndex.WriteTree(this.Repository));
    }

    private static int conflictCounter;

    private static void AddConflicts(GitIndex index, string fileName)
    {
        string[] ancestorIds = [IndexConflictsTests.OneAncestorId, IndexConflictsTests.TwoAncestorId];
        string[] ourIds = [IndexConflictsTests.OneOurId, IndexConflictsTests.TwoOurId];
        string[] theirIds = [IndexConflictsTests.OneTheirId, IndexConflictsTests.TwoTheirId];

        int i = conflictCounter = (conflictCounter + 1) % 2;

        GitIndexEntry Side(string id) => new() { Path = fileName, Mode = 0x81A4, Id = Id(id) };

        index.AddConflict(Side(ancestorIds[i]), Side(ourIds[i]), Side(theirIds[i]));
    }

    [Fact]
    public void HandlesConflicts()
    {
        var tree = this.Repository!.Objects.LookupTree(Id("ae90f12eea699729ed24555e40b9fd669da12a12"));

        var oldIndex = new GitIndex();
        var newIndex = new GitIndex();
        oldIndex.ReadTree(tree);
        newIndex.ReadTree(tree);

        // Conflicts only on the old side are removed
        AddConflicts(oldIndex, "orig_side-1.txt");
        AddConflicts(oldIndex, "orig_side-2.txt");

        // Conflicts on both sides stay
        AddConflicts(oldIndex, "both_sides-1.txt");
        AddConflicts(newIndex, "both_sides-1.txt");
        AddConflicts(oldIndex, "both_sides-2.txt");
        AddConflicts(newIndex, "both_sides-2.txt");

        // Conflicts on the new side are added
        AddConflicts(newIndex, "new_side-1.txt");
        AddConflicts(newIndex, "new_side-2.txt");

        oldIndex.ReadIndex(newIndex);

        var conflicts = oldIndex.EnumerateConflicts().ToList();

        Assert.Equal(["both_sides-1.txt", "both_sides-2.txt", "new_side-1.txt", "new_side-2.txt"], conflicts.Select(c => c.Path));
    }

    [Fact]
    public void ReadingDropsResolveUndoAndKeepsTheTreeCacheWhereUnchanged()
    {
        this.index.AddReuc("gone", 0x81A4, default, 0x81A4, default, 0x81A4, default);
        this.index.WriteTree();
        Assert.Equal(4, this.index.Tree!.EntryCount);

        // The same entries: nothing changes in the tree cache
        var same = new GitIndex();
        same.ReadTree(this.Repository!.GetHeadTree());

        this.index.ReadIndex(same);

        Assert.Equal(0, this.index.ReucEntryCount);
        Assert.Equal(4, this.index.Tree.EntryCount);
        Assert.True(this.index.IsDirty);

        // A new entry invalidates it
        var entry = new GitIndexEntry { Path = "new/file", Mode = 0x81A4, Id = Id("a8233120f6ad708f843d861ce2b7228ec4e3dec6") };
        same.Add(in entry);

        this.index.ReadIndex(same);
        Assert.Equal(-1, this.index.Tree.EntryCount);
    }
}
