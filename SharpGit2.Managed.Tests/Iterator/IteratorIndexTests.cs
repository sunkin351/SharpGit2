using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;

using static SharpGit2.Managed.Tests.Iterator.IteratorAssert;

namespace SharpGit2.Managed.Tests.Iterator;

/// <summary>
/// Tests of the index iterator.
/// </summary>
public class IteratorIndexTests : SharpGit2RepositoryTestBase
{
    private const string BlobSha = "d44e18fb93b7107b5cd1b95d601591d77869a1b6";

    private GitRepository Sandbox(string fixture)
    {
        this.InitSandbox(nameof(IteratorIndexTests), null, fixture);
        return this.Repository;
    }

    private void IndexIteratorTest(string sandbox, string? start, string? end, GitIteratorFlags flags, int expectedCount, string[]? expectedNames, string[]? expectedIds)
    {
        var repo = this.Sandbox(sandbox);
        var index = repo.Index;
        var caps = index.Capabilities;

        var i = GitIterator.ForIndex(repo, index, Options(flags, start, end));
        int count = 0;

        while (i.Advance(out var entry))
        {
            if (expectedNames != null)
            {
                Assert.Equal(expectedNames[count], entry.Path);
            }

            if (expectedIds != null)
            {
                Assert.Equal(expectedIds[count], entry.Id.ToString());
            }

            count++;
        }

        Assert.Equal(expectedCount, count);
        Assert.Equal(caps, index.Capabilities);
    }

    private static readonly string[] ExpectedIndex0 =
    [
        "attr0", "attr1", "attr2", "attr3", "binfile", "gitattributes", "macro_bad", "macro_test", "root_test1",
        "root_test2", "root_test3", "root_test4.txt", "sub/abc", "sub/file", "sub/sub/file", "sub/sub/subsub.txt",
        "sub/subdir_test1", "sub/subdir_test2.txt", "subdir/.gitattributes", "subdir/abc", "subdir/subdir_test1",
        "subdir/subdir_test2.txt", "subdir2/subdir2_test1"
    ];

    private static readonly string[] ExpectedIndexIds0 =
    [
        "556f8c827b8e4a02ad5cab77dca2bcb3e226b0b3", "3b74db7ab381105dc0d28f8295a77f6a82989292",
        "2c66e14f77196ea763fb1e41612c1aa2bc2d8ed2", "c485abe35abd4aa6fd83b076a78bbea9e2e7e06c",
        "d800886d9c86731ae5c4a62b0b77c437015e00d2", "2b40c5aca159b04ea8d20ffe36cdf8b09369b14a",
        "5819a185d77b03325aaf87cafc771db36f6ddca7", "ff69f8639ce2e6010b3f33a74160aad98b48da2b",
        "45141a79a77842c59a63229403220a4e4be74e3d", "4d713dc48e6b1bd75b0d61ad078ba9ca3a56745d",
        "108bb4e7fd7b16490dc33ff7d972151e73d7166e", "a0f7217ae99f5ac3e88534f5cea267febc5fa85b",
        "3e42ffc54a663f9401cc25843d6c0e71a33e4249", "45b983be36b73c0788dc9cbcb76cbb80fc7bb057",
        "45b983be36b73c0788dc9cbcb76cbb80fc7bb057", "9e5bdc47d6a80f2be0ea3049ad74231b94609242",
        "e563cf4758f0d646f1b14b76016aa17fa9e549a4", "fb5067b1aef3ac1ada4b379dbcb7d17255df7d78",
        "99eae476896f4907224978b88e5ecaa6c5bb67a9", "3e42ffc54a663f9401cc25843d6c0e71a33e4249",
        "e563cf4758f0d646f1b14b76016aa17fa9e549a4", "fb5067b1aef3ac1ada4b379dbcb7d17255df7d78",
        "dccada462d3df8ac6de596fb8c896aba9344f941"
    ];

    [Fact]
    public void Index0() => this.IndexIteratorTest("attr", null, null, 0, ExpectedIndex0.Length, ExpectedIndex0, ExpectedIndexIds0);

    private static readonly string[] ExpectedIndex1 =
    [
        "current_file", "file_deleted", "modified_file", "staged_changes", "staged_changes_file_deleted",
        "staged_changes_modified_file", "staged_new_file", "staged_new_file_deleted_file",
        "staged_new_file_modified_file", "subdir.txt", "subdir/current_file", "subdir/deleted_file",
        "subdir/modified_file"
    ];

    private static readonly string[] ExpectedIndexIds1 =
    [
        "a0de7e0ac200c489c41c59dfa910154a70264e6e", "5452d32f1dd538eb0405e8a83cc185f79e25e80f",
        "452e4244b5d083ddf0460acf1ecc74db9dcfa11a", "55d316c9ba708999f1918e9677d01dfcae69c6b9",
        "a6be623522ce87a1d862128ac42672604f7b468b", "906ee7711f4f4928ddcb2a5f8fbc500deba0d2a8",
        "529a16e8e762d4acb7b9636ff540a00831f9155a", "90b8c29d8ba39434d1c63e1b093daaa26e5bd972",
        "ed062903b8f6f3dccb2fa81117ba6590944ef9bd", "e8ee89e15bbe9b20137715232387b3de5b28972e",
        "53ace0d1cc1145a5f4fe4f78a186a60263190733", "1888c805345ba265b0ee9449b8877b6064592058",
        "a6191982709b746d5650e93c2acf34ef74e11504"
    ];

    [Fact]
    public void Index1() => this.IndexIteratorTest("status", null, null, 0, ExpectedIndex1.Length, ExpectedIndex1, ExpectedIndexIds1);

    [Fact]
    public void Range() => this.IndexIteratorTest(
        "attr", "root", "root", 0, 4,
        ["root_test1", "root_test2", "root_test3", "root_test4.txt"],
        ["45141a79a77842c59a63229403220a4e4be74e3d", "4d713dc48e6b1bd75b0d61ad078ba9ca3a56745d", "108bb4e7fd7b16490dc33ff7d972151e73d7166e", "a0f7217ae99f5ac3e88534f5cea267febc5fa85b"]);

    [Fact]
    public void RangeEmpty0() => this.IndexIteratorTest("attr", "empty", "empty", 0, 0, null, null);

    [Fact]
    public void RangeEmpty1() => this.IndexIteratorTest("attr", "z_empty_after", null, 0, 0, null, null);

    [Fact]
    public void RangeEmpty2() => this.IndexIteratorTest("attr", null, ".aaa_empty_before", 0, 0, null, null);

    private static void CheckIndexRange(GitRepository repo, string start, string end, bool ignoreCase, int expectedCount)
    {
        var index = repo.Index;
        var caps = index.Capabilities;

        if (ignoreCase != ((caps & GitIndexCapabilities.IgnoreCase) != 0))
        {
            index.Capabilities = caps ^ GitIndexCapabilities.IgnoreCase;
        }

        var i = GitIterator.ForIndex(repo, index, Options(0, start, end));

        Assert.Equal(ignoreCase, i.IgnoreCase);

        int count = 0;

        while (i.Advance(out _))
        {
            count++;
        }

        Assert.Equal(expectedCount, count);
    }

    [Fact]
    public void RangeIgnoreCase()
    {
        var repo = this.Sandbox("testrepo");

        // Reset the index to match HEAD
        var index = repo.Index;
        index.ReadTree(repo.GetHeadTree());
        index.Write();

        // Ranged checks, toggling case sensitivity
        CheckIndexRange(repo, "B", "C", false, 0);
        CheckIndexRange(repo, "B", "C", true, 1);
        CheckIndexRange(repo, "a", "z", false, 3);
        CheckIndexRange(repo, "a", "z", true, 4);
    }

    private static readonly string[] ExpectedIndexCs =
    [
        "B", "D", "F", "H", "J", "L/1", "L/B", "L/D", "L/a", "L/c", "a", "c", "e", "g", "i", "k/1", "k/B", "k/D", "k/a", "k/c"
    ];

    private static readonly string[] ExpectedIndexCi =
    [
        "a", "B", "c", "D", "e", "F", "g", "H", "i", "J", "k/1", "k/a", "k/B", "k/c", "k/D", "L/1", "L/a", "L/B", "L/c", "L/D"
    ];

    [Fact]
    public void CaseFoldingDefault()
    {
        var repo = this.Sandbox("icase");

        // The filesystem's case sensitivity, where the tests run
        bool fsIsCi = Path.Exists(Path.Combine(repo.WorkingDirectory!, ".git/CoNfIg"));
        bool indexIsCi = (repo.Index.Capabilities & GitIndexCapabilities.IgnoreCase) != 0;

        Assert.Equal(fsIsCi, indexIsCi);

        var i = GitIterator.ForIndex(repo, repo.Index, default);
        var expected = fsIsCi ? ExpectedIndexCi : ExpectedIndexCs;

        Assert.Equal(expected, i.Enumerate().Select(e => e.Path));
    }

    [Fact]
    public void CaseFoldingIgnoreCase() => this.IndexIteratorTest("icase", null, null, GitIteratorFlags.IgnoreCase, ExpectedIndexCi.Length, ExpectedIndexCi, null);

    [Fact]
    public void CaseFoldingDontIgnoreCase() => this.IndexIteratorTest("icase", null, null, GitIteratorFlags.DontIgnoreCase, ExpectedIndexCs.Length, ExpectedIndexCs, null);

    [Fact]
    public void IgnoreCase0()
    {
        var repo = this.Sandbox("icase");
        var index = repo.Index;

        // Autoexpand with no tree entries
        ExpectItems(GitIterator.ForIndex(repo, index, default), 20, null, 20, null);

        // Auto expand with tree entries
        ExpectItems(GitIterator.ForIndex(repo, index, Options(GitIteratorFlags.IncludeTrees)), 22, null, 22, null);

        // No auto expand (implies trees included)
        ExpectItems(GitIterator.ForIndex(repo, index, Options(GitIteratorFlags.DontAutoExpand)), 12, null, 22, null);
    }

    [Fact]
    public void IgnoreCase1()
    {
        var repo = this.Sandbox("icase");
        var index = repo.Index;
        var caps = index.Capabilities;

        GitIterator Index(GitIteratorFlags flags, string start, string end) => GitIterator.ForIndex(repo, index, Options(flags, start, end));

        // Force case sensitivity
        index.Capabilities = caps & ~GitIndexCapabilities.IgnoreCase;

        ExpectItems(Index(0, "c", "k/D"), 7, null, 7, null);
        ExpectItems(Index(0, "k", "k/Z"), 3, null, 3, null);

        ExpectItems(Index(GitIteratorFlags.IncludeTrees, "c", "k/D"), 8, null, 8, null);
        ExpectItems(Index(GitIteratorFlags.IncludeTrees, "k", "k/Z"), 4, null, 4, null);

        ExpectItems(Index(GitIteratorFlags.DontAutoExpand, "c", "k/D"), 5, null, 8, null);
        ExpectItems(Index(GitIteratorFlags.DontAutoExpand, "k", "k/Z"), 1, null, 4, null);

        // Force case insensitivity
        index.Capabilities = caps | GitIndexCapabilities.IgnoreCase;

        ExpectItems(Index(0, "c", "k/D"), 13, null, 13, null);
        ExpectItems(Index(0, "k", "k/Z"), 5, null, 5, null);

        ExpectItems(Index(GitIteratorFlags.IncludeTrees, "c", "k/D"), 14, null, 14, null);
        ExpectItems(Index(GitIteratorFlags.IncludeTrees, "k", "k/Z"), 6, null, 6, null);

        ExpectItems(Index(GitIteratorFlags.DontAutoExpand, "c", "k/D"), 9, null, 14, null);
        ExpectItems(Index(GitIteratorFlags.DontAutoExpand, "k", "k/Z"), 1, null, 6, null);

        index.Capabilities = caps;
    }

    private static readonly string?[] FileList = ["a", "B", "c", "D", "e", "k/1", "k/a", "L/1"];

    [Theory]
    [InlineData(null, null, false, new[] { "B", "D", "L/1", "a", "c", "e", "k/1", "k/a" })]
    [InlineData(null, null, true, new[] { "a", "B", "c", "D", "e", "k/1", "k/a", "L/1" })]
    [InlineData("c", null, false, new[] { "c", "e", "k/1", "k/a" })]
    [InlineData("c", null, true, new[] { "c", "D", "e", "k/1", "k/a", "L/1" })]
    [InlineData(null, "e", false, new[] { "B", "D", "L/1", "a", "c", "e" })]
    [InlineData(null, "e", true, new[] { "a", "B", "c", "D", "e" })]
    [InlineData("c", "k/D", false, new[] { "c", "e", "k/1" })]
    [InlineData("k", "k/D", false, new[] { "k/1" })]
    [InlineData("c", "k/D", true, new[] { "c", "D", "e", "k/1", "k/a" })]
    [InlineData("k", "k/D", true, new[] { "k/1", "k/a" })]
    public void PathList(string? start, string? end, bool ignoreCase, string[] expected)
    {
        var repo = this.Sandbox("icase");
        var flags = ignoreCase ? GitIteratorFlags.IgnoreCase : GitIteratorFlags.DontIgnoreCase;

        var i = GitIterator.ForIndex(repo, repo.Index, Options(flags, start, end, FileList));
        ExpectItems(i, expected.Length, expected, expected.Length, expected);
    }

    [Fact]
    public void PathListWithDirs()
    {
        var repo = this.Sandbox("icase");
        var index = repo.Index;
        string[] expectedCs = ["k/1", "k/B", "k/D", "k/a", "k/c"];
        string[] expectedCi = ["k/1", "k/a", "k/B", "k/c", "k/D"];

        // A prefix "k" matches folders, even without a trailing slash
        ExpectItems(GitIterator.ForIndex(repo, index, Options(GitIteratorFlags.DontIgnoreCase, pathList: ["k"])), 5, expectedCs, 5, expectedCs);

        // "k/" matches a folder
        ExpectItems(GitIterator.ForIndex(repo, index, Options(GitIteratorFlags.DontIgnoreCase, pathList: ["k/"])), 5, expectedCs, 5, expectedCs);

        // Case-sensitively, the wrong case doesn't find the directory
        var i = GitIterator.ForIndex(repo, index, Options(GitIteratorFlags.DontIgnoreCase, pathList: ["K/"]));
        Assert.False(i.Advance(out _));

        // Case-insensitive matching works, with or without the trailing slash
        ExpectItems(GitIterator.ForIndex(repo, index, Options(GitIteratorFlags.IgnoreCase, pathList: ["K/"])), 5, expectedCi, 5, expectedCi);
        ExpectItems(GitIterator.ForIndex(repo, index, Options(GitIteratorFlags.IgnoreCase, pathList: ["K"])), 5, expectedCi, 5, expectedCi);
    }

    [Fact]
    public void PathListWithDirsIncludeTrees()
    {
        string[] expected = ["k/", "k/1", "k/B", "k/D", "k/a", "k/c"];

        var repo = this.Sandbox("icase");

        ExpectItems(
            GitIterator.ForIndex(repo, repo.Index, Options(GitIteratorFlags.DontIgnoreCase | GitIteratorFlags.IncludeTrees, pathList: ["k"])),
            6, expected, 6, expected);
    }

    [Fact]
    public void PathList1()
    {
        var repo = this.Sandbox("icase");
        var index = repo.Index;

        // The case setting of the index isn't forced
        bool defaultIgnoreCase = (index.Capabilities & GitIndexCapabilities.IgnoreCase) != 0;

        // (c D e k/1 k/a gives 5) vs (c e k/1 gives 3)
        int expect = defaultIgnoreCase ? 5 : 3;

        var i = GitIterator.ForIndex(repo, index, Options(0, "b", "k/D", ["0", "c", "D", "e", "k/1", "k/a"]));
        ExpectItems(i, expect, null, expect, null);
    }

    [Theory]
    [InlineData("k/")]
    [InlineData("k")]
    public void PathList2And4(string directory)
    {
        var repo = this.Sandbox("icase");
        var index = repo.Index;
        bool defaultIgnoreCase = (index.Capabilities & GitIndexCapabilities.IgnoreCase) != 0;

        // (c D e k/1 k/a k/B k/c k/D) vs (c e k/1 k/B k/D)
        int expect = defaultIgnoreCase ? 8 : 5;

        var i = GitIterator.ForIndex(repo, index, Options(0, "b", "k/D", ["0", "c", "D", "e", directory, "k.a", "k.b", "kZZZZZZZ"]));
        ExpectItems(i, expect, null, expect, null);
    }

    [Fact]
    public void PathListIgnoreCase()
    {
        var repo = this.Sandbox("icase");
        var index = repo.Index;
        var caps = index.Capabilities;

        // Force case sensitivity
        index.Capabilities = caps & ~GitIndexCapabilities.IgnoreCase;

        ExpectItems(GitIterator.ForIndex(repo, index, Options(0, "c", "k/D", FileList)), 3, null, 3, null);
        ExpectItems(GitIterator.ForIndex(repo, index, Options(0, "k", "k/Z", FileList)), 1, null, 1, null);

        // Force case insensitivity
        index.Capabilities = caps | GitIndexCapabilities.IgnoreCase;

        ExpectItems(GitIterator.ForIndex(repo, index, Options(0, "c", "k/D", FileList)), 5, null, 5, null);
        ExpectItems(GitIterator.ForIndex(repo, index, Options(0, "k", "k/Z", FileList)), 2, null, 2, null);

        index.Capabilities = caps;
    }

    [Fact]
    public void PathListWithDirectory()
    {
        var repo = this.Sandbox("testrepo2");

        ExpectItems(GitIterator.ForIndex(repo, repo.Index, Options(pathList: ["subdir"])), 4, null, 4, null);
    }

    private static void CreatePaths(GitIndex index, string? root, int depth)
    {
        string prefix = root != null ? root + "/" : "";

        for (int i = 0; i < 8; i++)
        {
            string path = $"{prefix}item{i}";
            bool file = depth == 0 || i % 2 == 0;

            if (file)
            {
                var entry = new GitIndexEntry { Path = path, Mode = (uint)GitFileMode.Blob, Id = GitObjectID.Parse(BlobSha, GitObjectIDType.SHA1) };
                index.Add(in entry);
            }
            else if (depth > 0)
            {
                CreatePaths(index, path, depth - 1);
            }
        }
    }

    [Fact]
    public void PathListForDeeplyNestedItem()
    {
        var repo = this.Sandbox("icase");
        var index = repo.Index;

        CreatePaths(index, null, 3);

        GitIterator Index(params string?[] pathList) => GitIterator.ForIndex(repo, index, Options(GitIteratorFlags.DontIgnoreCase, pathList: pathList));

        // The single path asked for
        string[] expected = ["item1/item3/item5/item7"];
        ExpectItems(Index("item1/item3/item5/item7"), 1, expected, 1, expected);

        expected = [.. Enumerable.Range(0, 8).Select(n => $"item1/item3/item5/item{n}")];
        ExpectItems(Index("item1/item3/item5/"), 8, expected, 8, expected);

        expected =
        [
            "item1/item3/item0",
            .. Enumerable.Range(0, 8).Select(n => $"item1/item3/item1/item{n}"),
            "item1/item3/item2",
            .. Enumerable.Range(0, 8).Select(n => $"item1/item3/item3/item{n}"),
            "item1/item3/item4",
            .. Enumerable.Range(0, 8).Select(n => $"item1/item3/item5/item{n}"),
            "item1/item3/item6",
            .. Enumerable.Range(0, 8).Select(n => $"item1/item3/item7/item{n}"),
        ];
        ExpectItems(Index("item1/item3/"), 36, expected, 36, expected);

        // Only the paths asked for, also given things that don't exist or have the wrong type
        expected = ["item0", "item1/item2", "item5/item7/item4", "item6", "item7/item3/item1/item6"];
        ExpectItems(
            Index("item7/item3/item1/item6", "item6", "item5/item7/item4", "item1/item2", "item0", "item2/", "itemN", "item1/itemA", "item5/item3/item4/"),
            5, expected, 5, expected);
    }

    [Fact]
    public void AdvanceOver()
    {
        var repo = this.Sandbox("icase");
        var index = repo.Index;

        CreatePaths(index, null, 1);

        var i = GitIterator.ForIndex(repo, index, Options(GitIteratorFlags.DontIgnoreCase | GitIteratorFlags.DontAutoExpand));

        foreach (string path in new[] { "B", "D", "F", "H", "J", "L/", "a", "c", "e", "g", "i", "item0", "item1/", "item2", "item3/", "item4", "item5/", "item6", "item7/", "k/" })
        {
            ExpectAdvanceOver(i, path, GitIteratorStatus.Normal);
        }

        Assert.False(i.Advance(out _));
    }

    [Fact]
    public void AdvanceInto()
    {
        var repo = this.Sandbox("icase");

        var i = GitIterator.ForIndex(repo, repo.Index, Options(GitIteratorFlags.DontIgnoreCase | GitIteratorFlags.DontAutoExpand));

        foreach (string path in new[] { "B", "D", "F", "H", "J", "L/", "L/1", "L/B", "L/D", "L/a", "L/c", "a", "c", "e", "g", "i", "k/", "k/1", "k/B", "k/D", "k/a", "k/c" })
        {
            ExpectAdvanceInto(i, path);
        }

        Assert.False(i.Advance(out _));
    }

    [Fact]
    public void AdvanceIntoAndOver()
    {
        var repo = this.Sandbox("icase");
        var index = repo.Index;

        CreatePaths(index, null, 2);

        var i = GitIterator.ForIndex(repo, index, Options(GitIteratorFlags.DontIgnoreCase | GitIteratorFlags.DontAutoExpand));

        foreach (string path in new[] { "B", "D", "F", "H", "J", "L/", "L/1", "L/B", "L/D", "L/a", "L/c", "a", "c", "e", "g", "i", "item0", "item1/", "item1/item0", "item1/item1/" })
        {
            ExpectAdvanceInto(i, path);
        }

        foreach (string path in Enumerable.Range(0, 8).Select(n => $"item1/item1/item{n}"))
        {
            ExpectAdvanceInto(i, path);
        }

        ExpectAdvanceInto(i, "item1/item2");
        ExpectAdvanceOver(i, "item1/item3/", GitIteratorStatus.Normal);
        ExpectAdvanceOver(i, "item1/item4", GitIteratorStatus.Normal);
        ExpectAdvanceOver(i, "item1/item5/", GitIteratorStatus.Normal);
        ExpectAdvanceOver(i, "item1/item6", GitIteratorStatus.Normal);
        ExpectAdvanceOver(i, "item1/item7/", GitIteratorStatus.Normal);
        ExpectAdvanceInto(i, "item2");
        ExpectAdvanceOver(i, "item3/", GitIteratorStatus.Normal);
        ExpectAdvanceOver(i, "item4", GitIteratorStatus.Normal);
        ExpectAdvanceOver(i, "item5/", GitIteratorStatus.Normal);
        ExpectAdvanceOver(i, "item6", GitIteratorStatus.Normal);
        ExpectAdvanceOver(i, "item7/", GitIteratorStatus.Normal);

        foreach (string path in new[] { "k/", "k/1", "k/B", "k/D", "k/a", "k/c" })
        {
            ExpectAdvanceInto(i, path);
        }

        Assert.False(i.Advance(out _));
    }

    private static void AddConflict(GitIndex index, string ancestorPath, string ourPath, string theirPath)
    {
        var id = GitObjectID.Parse(BlobSha, GitObjectIDType.SHA1);

        index.AddConflict(
            new GitIndexEntry { Path = ancestorPath, Mode = (uint)GitFileMode.Blob, Id = id },
            new GitIndexEntry { Path = ourPath, Mode = (uint)GitFileMode.Blob, Id = id },
            new GitIndexEntry { Path = theirPath, Mode = (uint)GitFileMode.Blob, Id = id });
    }

    [Fact]
    public void IncludeConflicts()
    {
        var repo = this.Sandbox("icase");
        var index = repo.Index;

        AddConflict(index, "CONFLICT1", "CONFLICT1", "CONFLICT1");
        AddConflict(index, "ZZZ-CONFLICT2.ancestor", "ZZZ-CONFLICT2.ours", "ZZZ-CONFLICT2.theirs");
        AddConflict(index, "ancestor.conflict3", "ours.conflict3", "theirs.conflict3");
        AddConflict(index, "zzz-conflict4", "zzz-conflict4", "zzz-conflict4");

        // Without conflicts
        var flags = GitIteratorFlags.DontIgnoreCase | GitIteratorFlags.DontAutoExpand;
        var i = GitIterator.ForIndex(repo, index, Options(flags));

        foreach (string path in new[] { "B", "D", "F", "H", "J", "L/", "a", "c", "e", "g", "i", "k/" })
        {
            ExpectAdvanceOver(i, path, GitIteratorStatus.Normal);
        }

        Assert.False(i.Advance(out _));

        // With conflicts
        i = GitIterator.ForIndex(repo, index, Options(flags | GitIteratorFlags.IncludeConflicts));

        foreach (string path in new[]
        {
            "B", "CONFLICT1", "CONFLICT1", "CONFLICT1", "D", "F", "H", "J", "L/", "ZZZ-CONFLICT2.ancestor",
            "ZZZ-CONFLICT2.ours", "ZZZ-CONFLICT2.theirs", "a", "ancestor.conflict3", "c", "e", "g", "i", "k/",
            "ours.conflict3", "theirs.conflict3", "zzz-conflict4", "zzz-conflict4", "zzz-conflict4"
        })
        {
            ExpectAdvanceOver(i, path, GitIteratorStatus.Normal);
        }

        Assert.False(i.Advance(out _));
    }
}
