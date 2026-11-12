using Mono.Unix.Native;

using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;

using static SharpGit2.Managed.Tests.Iterator.IteratorAssert;

namespace SharpGit2.Managed.Tests.Iterator;

/// <summary>
/// Tests of the work directory iterator.
/// </summary>
public class IteratorWorkDirTests : SharpGit2RepositoryTestBase
{
    private GitRepository Sandbox(string fixture)
    {
        this.InitSandbox(nameof(IteratorWorkDirTests), null, fixture);
        return this.Repository;
    }

    private string Sandboxed(string path) => Path.Combine(this.SandboxPath, path);

    private void WriteFile(string path, string content)
    {
        string fullPath = this.Sandboxed(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);
    }

    private void WorkDirIteratorTest(string sandbox, string? start, string? end, int expectedCount, int expectedIgnores, string[]? expectedNames, string? anIgnoredName)
    {
        var repo = this.Sandbox(sandbox);
        var i = (GitFileSystemIterator)GitIterator.ForWorkDir(repo, null, null, Options(GitIteratorFlags.DontAutoExpand, start, end));

        int count = 0, countAll = 0, countAllPostReset = 0;

        bool hasEntry = i.TryGetCurrent(out var entry);

        while (hasEntry)
        {
            bool ignored = i.CurrentIsIgnored;

            if (GitIndexEntry.IsDirectoryMode(entry.Mode))
            {
                Assert.NotEqual(GitIteratorResult.NotFound, i.AdvanceInto(out entry));
                hasEntry = i.TryGetCurrent(out entry);
                continue;
            }

            if (expectedNames != null)
            {
                Assert.Equal(expectedNames[countAll], entry.Path);
            }

            if (anIgnoredName != null && anIgnoredName == entry.Path)
            {
                Assert.True(ignored);
            }

            if (!ignored)
            {
                count++;
            }

            countAll++;

            hasEntry = i.Advance(out entry);
        }

        Assert.Equal(expectedCount, count);
        Assert.Equal(expectedCount + expectedIgnores, countAll);

        i.Reset();

        hasEntry = i.TryGetCurrent(out entry);

        while (hasEntry)
        {
            if (GitIndexEntry.IsDirectoryMode(entry.Mode))
            {
                i.AdvanceInto(out entry);
                hasEntry = i.TryGetCurrent(out entry);
                continue;
            }

            if (expectedNames != null)
            {
                Assert.Equal(expectedNames[countAllPostReset], entry.Path);
            }

            countAllPostReset++;
            hasEntry = i.Advance(out entry);
        }

        Assert.Equal(countAll, countAllPostReset);
    }

    [Fact]
    public void WorkDir0() => this.WorkDirIteratorTest("attr", null, null, 24, 5, null, "ign");

    private static readonly string[] StatusPaths =
    [
        "current_file", "ignored_file", "modified_file", "new_file", "staged_changes", "staged_changes_modified_file",
        "staged_delete_modified_file", "staged_new_file", "staged_new_file_modified_file", "subdir.txt",
        "subdir/current_file", "subdir/modified_file", "subdir/new_file", "这"
    ];

    [Fact]
    public void WorkDir1() => this.WorkDirIteratorTest("status", null, null, 13, 1, StatusPaths, "ignored_file");

    [Fact]
    public void WorkDir1Ranged0() => this.WorkDirIteratorTest(
        "status", "staged", "staged", 5, 0,
        ["staged_changes", "staged_changes_modified_file", "staged_delete_modified_file", "staged_new_file", "staged_new_file_modified_file"],
        null);

    [Fact]
    public void WorkDir1Ranged1() => this.WorkDirIteratorTest("status", "modified_file", "modified_file", 1, 0, ["modified_file"], null);

    [Fact]
    public void WorkDir1Ranged3() => this.WorkDirIteratorTest(
        "status", "subdir", "subdir/modified_file", 3, 0, ["subdir.txt", "subdir/current_file", "subdir/modified_file"], null);

    [Fact]
    public void WorkDir1Ranged4() => this.WorkDirIteratorTest(
        "status", "subdir/", null, 4, 0, ["subdir/current_file", "subdir/modified_file", "subdir/new_file", "这"], null);

    [Fact]
    public void WorkDir1Ranged5() => this.WorkDirIteratorTest(
        "status", "subdir/modified_file", "subdir/modified_file", 1, 0, ["subdir/modified_file"], null);

    // The walk starts at the byte 0xFF, which sorts after any UTF-8; a string can't hold that byte, so U+FFFF
    // (EF BF BF) is the closest.
    [Fact]
    public void WorkDir1RangedEmpty0() => this.WorkDirIteratorTest("status", "\uffff_does_not_exist", null, 0, 0, null, null);

    [Fact]
    public void WorkDir1RangedEmpty1() => this.WorkDirIteratorTest("status", "empty", "empty", 0, 0, null, null);

    [Fact]
    public void WorkDir1RangedEmpty2() => this.WorkDirIteratorTest("status", null, "aaaa_empty_before", 0, 0, null, null);

    [Fact]
    public void BuiltinIgnores()
    {
        (string Path, bool Ignored)[] expected =
        [
            ("dir/", true), ("file", false), ("ign", true), ("macro_bad", false), ("macro_test", false),
            ("root_test1", false), ("root_test2", false), ("root_test3", false), ("root_test4.txt", false),
            ("sub/", false), ("sub/.gitattributes", false), ("sub/abc", false), ("sub/dir/", true),
            ("sub/file", false), ("sub/ign/", true), ("sub/sub/", false), ("sub/sub/.gitattributes", false),
            ("sub/sub/dir", false), // a file, not a directory
            ("sub/sub/file", false)
        ];

        var repo = this.Sandbox("attr");

        Directory.CreateDirectory(this.Sandboxed("sub/sub/.git"));
        File.WriteAllText(this.Sandboxed("sub/.git"), "whatever");

        var i = (GitFileSystemIterator)GitIterator.ForWorkDir(repo, null, null, Options(GitIteratorFlags.DontAutoExpand, "dir", "sub/sub/file"));

        int index = 0;
        bool hasEntry = i.TryGetCurrent(out var entry);

        for (; hasEntry; index++)
        {
            bool ignored = i.CurrentIsIgnored;

            Assert.Equal(expected[index].Path, entry.Path);
            Assert.True(expected[index].Ignored == ignored, expected[index].Path);

            if (!ignored && entry.Mode is (uint)GitFileMode.Tree or (uint)GitFileMode.Commit)
            {
                // Advancing into a submodule is possible
                hasEntry = i.AdvanceInto(out entry) == GitIteratorResult.Entry;
            }
            else
            {
                hasEntry = i.Advance(out entry);
            }
        }

        Assert.Equal(expected.Length, index);
    }

    private static void CheckFirstThroughThirdRange(GitRepository repo, string start, string end)
    {
        var i = GitIterator.ForWorkDir(repo, null, null, Options(GitIteratorFlags.IgnoreCase, start, end));

        Assert.Equal(["FIRST", "second", "THIRD"], i.Enumerate().Select(e => e.Path));
    }

    [Fact]
    public void HandlesIgnoreCaseRange()
    {
        var repo = this.Sandbox("empty_standard_repo");

        foreach (string name in new[] { "before", "FIRST", "second", "THIRD", "zafter", "Zlast" })
        {
            this.WriteFile(name, "whatever\n");
        }

        CheckFirstThroughThirdRange(repo, "first", "third");
        CheckFirstThroughThirdRange(repo, "FIRST", "THIRD");
        CheckFirstThroughThirdRange(repo, "first", "THIRD");
        CheckFirstThroughThirdRange(repo, "FIRST", "third");
        CheckFirstThroughThirdRange(repo, "FirSt", "tHiRd");
    }

    [Fact]
    public void IgnoreCase()
    {
        var repo = this.Sandbox("icase");

        // Auto expand with no tree entries
        ExpectItems(GitIterator.ForWorkDir(repo, null, null, default), 20, null, 20, null);

        // Auto expand with tree entries
        ExpectItems(GitIterator.ForWorkDir(repo, null, null, Options(GitIteratorFlags.IncludeTrees)), 22, null, 22, null);

        // No auto expand (implies trees included)
        ExpectItems(GitIterator.ForWorkDir(repo, null, null, Options(GitIteratorFlags.DontAutoExpand)), 12, null, 22, null);
    }

    [Fact]
    public void IgnoreCaseStartsAndEnds()
    {
        var repo = this.Sandbox("icase");

        GitIterator WorkDir(GitIteratorFlags flags, string start, string end) => GitIterator.ForWorkDir(repo, null, null, Options(flags, start, end));

        const GitIteratorFlags cs = GitIteratorFlags.DontIgnoreCase, ci = GitIteratorFlags.IgnoreCase;

        ExpectItems(WorkDir(cs, "c", "k/D"), 7, null, 7, null);
        ExpectItems(WorkDir(cs, "k", "k/Z"), 3, null, 3, null);

        ExpectItems(WorkDir(cs | GitIteratorFlags.IncludeTrees, "c", "k/D"), 8, null, 8, null);
        ExpectItems(WorkDir(cs | GitIteratorFlags.IncludeTrees, "k", "k/Z"), 4, null, 4, null);

        ExpectItems(WorkDir(cs | GitIteratorFlags.DontAutoExpand, "c", "k/D"), 5, null, 8, null);
        ExpectItems(WorkDir(cs | GitIteratorFlags.DontAutoExpand, "k", "k/Z"), 1, null, 4, null);

        ExpectItems(WorkDir(ci, "c", "k/D"), 13, null, 13, null);
        ExpectItems(WorkDir(ci, "k", "k/Z"), 5, null, 5, null);

        ExpectItems(WorkDir(ci | GitIteratorFlags.IncludeTrees, "c", "k/D"), 14, null, 14, null);
        ExpectItems(WorkDir(ci | GitIteratorFlags.IncludeTrees, "k", "k/Z"), 6, null, 6, null);

        ExpectItems(WorkDir(ci | GitIteratorFlags.DontAutoExpand, "c", "k/D"), 9, null, 14, null);
        ExpectItems(WorkDir(ci | GitIteratorFlags.DontAutoExpand, "k", "k/Z"), 1, null, 6, null);
    }

    private static void BuildWorkDirTree(string root, int directories, int subs)
    {
        for (int i = 0; i < directories; ++i)
        {
            string directory;

            if (i % 2 == 0)
            {
                directory = $"{root}/dir{i:D2}";
                Directory.CreateDirectory(directory);
                File.WriteAllText($"{directory}/file", $"{directory}/file");
            }
            else
            {
                directory = $"{root}/DIR{i:D2}";
                Directory.CreateDirectory(directory);
            }

            for (int j = 0; j < subs; ++j)
            {
                string sub = (j % 4) switch
                {
                    0 => $"{directory}/sub{j:D2}",
                    1 => $"{directory}/sUB{j:D2}",
                    2 => $"{directory}/Sub{j:D2}",
                    _ => $"{directory}/SUB{j:D2}"
                };

                Directory.CreateDirectory(sub);

                if (j % 2 == 0)
                {
                    File.WriteAllText($"{sub}/file", $"{sub}/file");
                }
            }
        }
    }

    [Fact]
    public void Depth()
    {
        var repo = this.Sandbox("icase");

        BuildWorkDirTree(this.SandboxPath, 10, 10);
        BuildWorkDirTree(this.Sandboxed("DIR01/sUB01"), 50, 0);
        BuildWorkDirTree(this.Sandboxed("dir02/sUB01"), 50, 0);

        // Auto expand with no tree entries
        ExpectItems(GitIterator.ForWorkDir(repo, null, null, default), 125, null, 125, null);

        // Auto expand with tree entries (empty directories silently skipped)
        ExpectItems(GitIterator.ForWorkDir(repo, null, null, Options(GitIteratorFlags.IncludeTrees)), 337, null, 337, null);
    }

    [Fact]
    public void FileSystem()
    {
        string[] expectBase =
        [
            "DIR01/Sub02/file", "DIR01/sub00/file", "current_file", "dir00/Sub02/file", "dir00/file",
            "dir00/sub00/file", "modified_file", "new_file"
        ];
        string[] expectTrees =
        [
            "DIR01/", "DIR01/SUB03/", "DIR01/Sub02/", "DIR01/Sub02/file", "DIR01/sUB01/", "DIR01/sub00/",
            "DIR01/sub00/file", "current_file", "dir00/", "dir00/SUB03/", "dir00/Sub02/", "dir00/Sub02/file",
            "dir00/file", "dir00/sUB01/", "dir00/sub00/", "dir00/sub00/file", "modified_file", "new_file"
        ];
        string[] expectNoAuto = ["DIR01/", "current_file", "dir00/", "modified_file", "new_file"];

        this.Sandbox("status");

        string root = this.Sandboxed("subdir");
        BuildWorkDirTree(root, 2, 4);

        ExpectItems(GitIterator.ForFileSystem(root, default), 8, expectBase, 8, expectBase);
        ExpectItems(GitIterator.ForFileSystem(root, Options(GitIteratorFlags.IncludeTrees)), 18, expectTrees, 18, expectTrees);
        ExpectItems(GitIterator.ForFileSystem(root, Options(GitIteratorFlags.DontAutoExpand)), 5, expectNoAuto, 18, expectTrees);

        // A stable sort, with a case-insensitive comparison
        static string[] SortIgnoreCase(string[] paths) => [.. paths.OrderBy(p => p, Comparer<string>.Create((a, b) => GitIndexPath.Compare(a, b, true)))];

        expectBase = SortIgnoreCase(expectBase);
        expectTrees = SortIgnoreCase(expectTrees);
        expectNoAuto = SortIgnoreCase(expectNoAuto);

        ExpectItems(GitIterator.ForFileSystem(root, Options(GitIteratorFlags.IgnoreCase)), 8, expectBase, 8, expectBase);
        ExpectItems(GitIterator.ForFileSystem(root, Options(GitIteratorFlags.IgnoreCase | GitIteratorFlags.IncludeTrees)), 18, expectTrees, 18, expectTrees);
        ExpectItems(GitIterator.ForFileSystem(root, Options(GitIteratorFlags.IgnoreCase | GitIteratorFlags.DontAutoExpand)), 5, expectNoAuto, 18, expectTrees);
    }

    [Fact]
    public void FileSystem2()
    {
        string[] expectFiles =
        [
            "heads/br2", "heads/dir", "heads/executable", "heads/ident", "heads/long-file-name", "heads/master",
            "heads/merge-conflict", "heads/packed-test", "heads/subtrees", "heads/test", "heads/testrepo-worktree",
            "symref", "tags/e90810b", "tags/foo/bar", "tags/foo/foo/bar", "tags/point_to_blob", "tags/test"
        ];

        string[] expectReftable = ["heads"];

        var repository = this.Sandbox("testrepo");

        // A reftable repository's refs/ only holds the stub that keeps old gits away
        string[] expected = RepositoryHasRefFormat(repository, "files") ? expectFiles : expectReftable;

        ExpectItems(GitIterator.ForFileSystem(this.Sandboxed(".git/refs"), default), expected.Length, expected, expected.Length, expected);
    }

    [Fact(Skip = "Invasive speed test (GITTEST_INVASIVE_SPEED in libgit2)")]
    public void FileSystemGunk()
    {
    }

    [Fact]
    public void SkipsUnreadableDirs()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "chmod isn't supported");
        Assert.SkipWhen(Environment.UserName == "root", "root can read anything");

        this.Sandbox("empty_standard_repo");

        this.WriteFile("r/a", "hello");
        this.WriteFile("r/b/problem", "not me");
        this.WriteFile("r/c/foo", "aloha");
        this.WriteFile("r/d", "final");

        File.SetUnixFileMode(this.Sandboxed("r/b"), 0);

        try
        {
            var i = GitIterator.ForFileSystem(this.Sandboxed("r"), default);

            Assert.True(i.Advance(out var e));
            Assert.Equal("a", e.Path);

            Assert.True(i.Advance(out e));
            Assert.Equal("c/foo", e.Path);

            Assert.True(i.Advance(out e));
            Assert.Equal("d", e.Path);

            Assert.False(i.Advance(out _));
        }
        finally
        {
            File.SetUnixFileMode(this.Sandboxed("r/b"), (UnixFileMode)0x1FF);
        }
    }

    [Fact]
    public void SkipsFifosAndSpecialFiles()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "no FIFOs");

        this.Sandbox("empty_standard_repo");

        Directory.CreateDirectory(this.Sandboxed("dir"));
        this.WriteFile("file", "not me");

        Assert.Equal(0, Syscall.mkfifo(this.Sandboxed("fifo"), FilePermissions.ACCESSPERMS));
        Assert.True(Path.Exists(this.Sandboxed("fifo")));

        var i = GitIterator.ForFileSystem(this.SandboxPath, Options(GitIteratorFlags.IncludeTrees | GitIteratorFlags.DontAutoExpand));

        Assert.True(i.Advance(out var e)); // .git
        Assert.True(GitIndexEntry.IsDirectoryMode(e.Mode));
        Assert.True(i.Advance(out e)); // dir
        Assert.True(GitIndexEntry.IsDirectoryMode(e.Mode));

        // Skips the FIFO
        Assert.True(i.Advance(out e)); // file
        Assert.True(GitIndexEntry.IsRegularMode(e.Mode));

        Assert.False(i.Advance(out _));
    }

    private static readonly string?[] FileList = ["a", "B", "c", "D", "e", "k.a", "k.b", "k/1", "k/a", "kZZZZZZZ", "L/1"];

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

        ExpectItems(GitIterator.ForWorkDir(repo, null, null, Options(flags, start, end, FileList)), expected.Length, expected, expected.Length, expected);
    }

    [Fact]
    public void PathListWithDirs()
    {
        var repo = this.Sandbox("icase");
        string[] expectedCs = ["k/1", "k/B", "k/D", "k/a", "k/c"];
        string[] expectedCi = ["k/1", "k/a", "k/B", "k/c", "k/D"];

        ExpectItems(GitIterator.ForWorkDir(repo, null, null, Options(GitIteratorFlags.DontIgnoreCase, pathList: ["k"])), 5, expectedCs, 5, expectedCs);
        ExpectItems(GitIterator.ForWorkDir(repo, null, null, Options(GitIteratorFlags.DontIgnoreCase, pathList: ["k/"])), 5, expectedCs, 5, expectedCs);

        var i = GitIterator.ForWorkDir(repo, null, null, Options(GitIteratorFlags.DontIgnoreCase, pathList: ["K/"]));
        Assert.False(i.Advance(out _));

        ExpectItems(GitIterator.ForWorkDir(repo, null, null, Options(GitIteratorFlags.IgnoreCase, pathList: ["K/"])), 5, expectedCi, 5, expectedCi);
        ExpectItems(GitIterator.ForWorkDir(repo, null, null, Options(GitIteratorFlags.IgnoreCase, pathList: ["K"])), 5, expectedCi, 5, expectedCi);
    }

    private static void CreatePaths(string root, int depth)
    {
        for (int i = 0; i < 8; i++)
        {
            string path = Path.Combine(root, $"item{i}");

            if (depth == 0 || i % 2 == 0)
            {
                File.WriteAllText(path, "This is a file!\n");
            }
            else
            {
                Directory.CreateDirectory(path);

                if (depth > 0)
                {
                    CreatePaths(path, depth - 1);
                }
            }
        }
    }

    [Fact]
    public void PathListForDeeplyNestedItem()
    {
        var repo = this.Sandbox("icase");
        CreatePaths(repo.WorkingDirectory!, 3);

        GitIterator WorkDir(params string?[] pathList) => GitIterator.ForWorkDir(repo, null, null, Options(GitIteratorFlags.DontIgnoreCase, pathList: pathList));

        // The single path asked for, found efficiently, without stat'ing the entire world
        string[] expected = ["item1/item3/item5/item7"];
        var i = WorkDir("item1/item3/item5/item7");
        ExpectItems(i, 1, expected, 1, expected);
        Assert.Equal(4, i.StatCalls);

        expected = [.. Enumerable.Range(0, 8).Select(n => $"item1/item3/item5/item{n}")];
        i = WorkDir("item1/item3/item5/");
        ExpectItems(i, 8, expected, 8, expected);
        Assert.Equal(11, i.StatCalls);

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
        i = WorkDir("item1/item3/");
        ExpectItems(i, 36, expected, 36, expected);
        Assert.Equal(42, i.StatCalls);

        expected = ["item0", "item1/item2", "item5/item7/item4", "item6", "item7/item3/item1/item6"];
        i = WorkDir("item7/item3/item1/item6", "item6", "item5/item7/item4", "item1/item2", "item0", "item2/", "itemN", "item1/itemA", "item5/item3/item4/");
        ExpectItems(i, 5, expected, 5, expected);
        Assert.Equal(14, i.StatCalls);
    }

    [Fact]
    public void BoundedSubmodules()
    {
        var repo = this.Sandbox("submod2");
        var index = repo.Index;
        var head = repo.GetHeadTree();

        string[] expected = ["sm_changed_head"];

        // A submodule matches, with or without a trailing '/'
        ExpectItems(GitIterator.ForWorkDir(repo, index, head, Options(GitIteratorFlags.DontIgnoreCase, pathList: ["sm_changed_head"])), 1, expected, 1, expected);
        ExpectItems(GitIterator.ForWorkDir(repo, index, head, Options(GitIteratorFlags.DontIgnoreCase, pathList: ["sm_changed_head/"])), 1, expected, 1, expected);

        // Start and end work with a submodule
        expected = ["sm_changed_head", "sm_changed_index"];
        ExpectItems(GitIterator.ForWorkDir(repo, index, head, Options(GitIteratorFlags.DontIgnoreCase, "sm_changed_head", "sm_changed_index")), 2, expected, 2, expected);
    }

    [Fact]
    public void AdvanceOver()
    {
        var repo = this.Sandbox("icase");

        // An empty directory
        Directory.CreateDirectory(this.Sandboxed("empty"));

        // A directory whose contents are all ignored
        this.WriteFile("all_ignored/one", "This is ignored\n");
        this.WriteFile("all_ignored/two", "This, too, is ignored\n");
        this.WriteFile("all_ignored/.gitignore", ".gitignore\none\ntwo\n");

        // A directory whose contents aren't all ignored
        this.WriteFile("some_ignored/one", "This is ignored\n");
        this.WriteFile("some_ignored/two", "This is not ignored\n");
        this.WriteFile("some_ignored/.gitignore", ".gitignore\none\n");

        // A directory with empty children
        Directory.CreateDirectory(this.Sandboxed("empty_children/empty1"));
        Directory.CreateDirectory(this.Sandboxed("empty_children/empty2"));
        Directory.CreateDirectory(this.Sandboxed("empty_children/empty3"));

        // A directory that will disappear
        Directory.CreateDirectory(this.Sandboxed("missing_directory"));

        var i = GitIterator.ForWorkDir(repo, null, null, Options(GitIteratorFlags.DontIgnoreCase | GitIteratorFlags.DontAutoExpand));

        Directory.Delete(this.Sandboxed("missing_directory"));

        ExpectAdvanceOver(i, "B", GitIteratorStatus.Normal);
        ExpectAdvanceOver(i, "D", GitIteratorStatus.Normal);
        ExpectAdvanceOver(i, "F", GitIteratorStatus.Normal);
        ExpectAdvanceOver(i, "H", GitIteratorStatus.Normal);
        ExpectAdvanceOver(i, "J", GitIteratorStatus.Normal);
        ExpectAdvanceOver(i, "L/", GitIteratorStatus.Normal);
        ExpectAdvanceOver(i, "a", GitIteratorStatus.Normal);
        ExpectAdvanceOver(i, "all_ignored/", GitIteratorStatus.Ignored);
        ExpectAdvanceOver(i, "c", GitIteratorStatus.Normal);
        ExpectAdvanceOver(i, "e", GitIteratorStatus.Normal);
        ExpectAdvanceOver(i, "empty/", GitIteratorStatus.Empty);
        ExpectAdvanceOver(i, "empty_children/", GitIteratorStatus.Empty);
        ExpectAdvanceOver(i, "g", GitIteratorStatus.Normal);
        ExpectAdvanceOver(i, "i", GitIteratorStatus.Normal);
        ExpectAdvanceOver(i, "k/", GitIteratorStatus.Normal);
        ExpectAdvanceOver(i, "missing_directory/", GitIteratorStatus.Empty);
        ExpectAdvanceOver(i, "some_ignored/", GitIteratorStatus.Normal);

        Assert.False(i.Advance(out _));
    }

    [Fact]
    public void AdvanceOverWithPathList()
    {
        string?[] pathList =
        [
            "dirA/subdir1/subdir2/file", "dirB/subdir1/subdir2", "dirC/subdir1/nonexistent",
            "dirD/subdir1/nonexistent", "dirD/subdir1/subdir2", "dirD/nonexistent"
        ];

        var repo = this.Sandbox("icase");

        // A file in the path list
        this.WriteFile("dirA/subdir1/subdir2/file", "foo!");

        // A directory in the path list
        this.WriteFile("dirB/subdir1/subdir2/file", "foo!");

        // A directory that would hold a path list entry, which doesn't exist: only advancing over it reveals it,
        // and it must be told apart from an empty or ignored directory.
        this.WriteFile("dirC/subdir1/subdir2/file", "foo!");

        // A mix of actual and nonexistent paths
        this.WriteFile("dirD/subdir1/subdir2/file", "foo!");

        var i = GitIterator.ForWorkDir(repo, null, null, Options(GitIteratorFlags.DontIgnoreCase | GitIteratorFlags.DontAutoExpand, pathList: pathList));

        ExpectAdvanceOver(i, "dirA/", GitIteratorStatus.Normal);
        ExpectAdvanceOver(i, "dirB/", GitIteratorStatus.Normal);
        ExpectAdvanceOver(i, "dirC/", GitIteratorStatus.Filtered);
        ExpectAdvanceOver(i, "dirD/", GitIteratorStatus.Normal);

        Assert.False(i.Advance(out _));
    }

    [Fact]
    public void AdvanceInto()
    {
        var repo = this.Sandbox("icase");

        Directory.CreateDirectory(this.Sandboxed("Empty"));

        var i = GitIterator.ForWorkDir(repo, null, null, Options(GitIteratorFlags.DontIgnoreCase | GitIteratorFlags.DontAutoExpand));

        foreach (string path in new[] { "B", "D", "Empty/", "F", "H", "J", "L/", "L/1", "L/B", "L/D", "L/a", "L/c", "a", "c", "e", "g", "i", "k/", "k/1", "k/B", "k/D", "k/a", "k/c" })
        {
            ExpectAdvanceInto(i, path);
        }

        Assert.False(i.Advance(out _));
    }

    [Fact]
    public void PathListWithDirectory()
    {
        string[] expected = ["subdir/README", "subdir/new.txt", "subdir/subdir2/README", "subdir/subdir2/new.txt"];

        var repo = this.Sandbox("testrepo2");

        ExpectItems(GitIterator.ForWorkDir(repo, null, null, Options(GitIteratorFlags.DontIgnoreCase, pathList: ["subdir/"])), 4, expected, 4, expected);
    }

    [Fact]
    public void PathListWithDirectoryIncludeTrees()
    {
        string[] expected = ["subdir/", "subdir/README", "subdir/new.txt", "subdir/subdir2/", "subdir/subdir2/README", "subdir/subdir2/new.txt"];

        var repo = this.Sandbox("testrepo2");

        ExpectItems(
            GitIterator.ForWorkDir(repo, null, null, Options(GitIteratorFlags.DontIgnoreCase | GitIteratorFlags.IncludeTrees, pathList: ["subdir/"])),
            6, expected, 6, expected);
    }

    [Fact]
    public void HashWhenRequested()
    {
        (string Id, string Path)[] expected =
        [
            ("ffb36e513f5fdf8a6ba850a20142676a2ac4807d", "asparagus.txt"),
            ("68f6182f4c85d39e1309d97c7e456156dc9c0096", "beef.txt"),
            ("4b7c5650008b2e747fe1809eeb5a1dde0e80850a", "bouilli.txt"),
            ("c4e6cca3ec6ae0148ed231f97257df8c311e015f", "gravy.txt"),
            ("7c7e08f9559d9e1551b91e1cf68f1d0066109add", "oyster.txt"),
            ("898d12687fb35be271c27c795a6b32c8b51da79e", "veal.txt"),
        ];

        var repo = this.Sandbox("merge-recursive");

        // Without hashes
        var i = GitIterator.ForWorkDir(repo, null, null, default);

        foreach (var (_, path) in expected)
        {
            Assert.True(i.Advance(out var entry));
            Assert.True(entry.Id.IsZero);
            Assert.Equal(path, entry.Path);
        }

        Assert.False(i.Advance(out _));

        // With hashes
        i = GitIterator.ForWorkDir(repo, null, null, Options(GitIteratorFlags.IncludeHash));

        foreach (var (id, path) in expected)
        {
            Assert.True(i.Advance(out var entry));
            Assert.Equal(id, entry.Id.ToString());
            Assert.Equal(path, entry.Path);
        }

        Assert.False(i.Advance(out _));
    }
}
