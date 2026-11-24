using SharpGit2.Managed.Attributes;
using SharpGit2.Managed.Config;
using SharpGit2.Managed.Status;
using SharpGit2.Managed.Tests.Config;
using SharpGit2.Managed.Tests.Status;

namespace SharpGit2.Managed.Tests.Ignore;

/// <summary>
/// Tests of ignored files in status. <see cref="GitRepository.IsPathIgnored"/> is the path check used.
/// </summary>
/// <remarks>
/// The home and global search paths point to a fake home directory, so the ignore files of the machine don't count.
/// </remarks>
[Collection(SearchPathCollection.Name)]
public class IgnoreStatusTests : StatusTestBase
{
    private readonly string home;
    private readonly FakeSearchPaths searchPaths;

    public IgnoreStatusTests()
    {
        this.home = Path.Combine(TemporaryDirectory, $"{nameof(IgnoreStatusTests)}_home_{Random.Shared.GetHexString(6, true)}");
        Directory.CreateDirectory(this.home);
        this.searchPaths = new FakeSearchPaths(this.home);
    }

    protected override void Dispose(bool disposing)
    {
        this.searchPaths.Dispose();
        base.Dispose(disposing);

        try
        {
            Directory.Delete(this.home, true);
        }
        catch (DirectoryNotFoundException)
        {
        }
    }

    private void AssertIgnored(bool expected, string path)
    {
        Assert.True(expected == this.Repository!.IsPathIgnored(path), $"'{path}' should {(expected ? "" : "not ")}be ignored");
    }

    private void AssertIsIgnored(string path) => this.AssertIgnored(true, path);

    private void RefuteIsIgnored(string path) => this.AssertIgnored(false, path);

    // The paths are relative to the working directory of the test
    private GitRepository MakeTestData(string repoName, params string[] files)
    {
        var repo = this.Sandbox(repoName);

        foreach (string file in files)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(this.P(file))!);
            this.MakeFile(file, "contents");
        }

        return repo;
    }

    private void MakeDirectory(string path) => Directory.CreateDirectory(this.P(path));

    [Fact]
    public void Test0()
    {
        (string Path, bool Expected)[] testCases =
        [
            // pattern "ign" from .gitignore
            ("file", false),
            ("ign", true),
            ("sub", false),
            ("sub/file", false),
            ("sub/ign", true),
            ("sub/ign/file", true),
            ("sub/ign/sub", true),
            ("sub/ign/sub/file", true),
            ("sub/sub", false),
            ("sub/sub/file", false),
            ("sub/sub/ign", true),
            ("sub/sub/sub", false),
            // pattern "dir/" from .gitignore
            ("dir", true),
            ("dir/", true),
            ("sub/dir", true),
            ("sub/dir/", true),
            ("sub/dir/file", true), // contained in ignored parent
            ("sub/sub/dir", false), // this is a file, not a directory
        ];

        var repo = this.Sandbox("attr");

        foreach (var (path, expected) in testCases)
        {
            this.AssertIgnored(expected, path);
        }

        // Confirm that the ignore files were cached
        Assert.True(repo.AttributeCache.IsCached(GitAttributeFile.SourceType.File, ".git/info/exclude"));
        Assert.True(repo.AttributeCache.IsCached(GitAttributeFile.SourceType.File, ".gitignore"));
    }

    [Fact]
    public void Test1()
    {
        var repo = this.Sandbox("attr");

        this.MakeFile(".gitignore", "/*.txt\n/dir/\n");
        repo.FlushAttributeCache();

        this.AssertIsIgnored("root_test4.txt");
        this.RefuteIsIgnored("sub/subdir_test2.txt");
        this.AssertIsIgnored("dir");
        this.AssertIsIgnored("dir/");
        this.RefuteIsIgnored("sub/dir");
        this.RefuteIsIgnored("sub/dir/");
    }

    [Fact]
    public void EmptyRepoWithGitignoreRewrite()
    {
        var repo = this.Sandbox("empty_standard_repo");

        this.MakeFile("look-ma.txt", "I'm going to be ignored!");

        Assert.Equal((1, GitStatusFlags.WorkTreeNew), Single(repo));
        Assert.Equal(GitStatusFlags.WorkTreeNew, repo.GetFileStatus("look-ma.txt"));
        this.RefuteIsIgnored("look-ma.txt");

        this.MakeFile(".gitignore", "*.nomatch\n");

        Assert.Equal((2, GitStatusFlags.WorkTreeNew), Single(repo));
        Assert.Equal(GitStatusFlags.WorkTreeNew, repo.GetFileStatus("look-ma.txt"));
        this.RefuteIsIgnored("look-ma.txt");

        this.MakeFile(".gitignore", "*.txt\n");

        Assert.Equal((2, GitStatusFlags.Ignored), Single(repo));
        Assert.Equal(GitStatusFlags.Ignored, repo.GetFileStatus("look-ma.txt"));
        this.AssertIsIgnored("look-ma.txt");
    }

    [Fact]
    public void IgnorePatternContainsSpace()
    {
        var repo = this.Sandbox("empty_standard_repo");
        this.MakeFile(".gitignore", "foo bar.txt\n");

        this.MakeFile("foo bar.txt", "I'm going to be ignored!");

        Assert.Equal(GitStatusFlags.Ignored, repo.GetFileStatus("foo bar.txt"));

        this.MakeDirectory("foo");
        this.MakeFile("foo/look-ma.txt", "I'm not going to be ignored!");

        Assert.Equal(GitStatusFlags.WorkTreeNew, repo.GetFileStatus("foo/look-ma.txt"));
    }

    [Fact]
    public void IgnorePatternIgnoreCase()
    {
        var repo = this.Sandbox("empty_standard_repo");
        this.MakeFile(".gitignore", "a.txt\n");

        this.MakeFile("A.txt", "Differs in case");

        bool ignoreCase = IgnoreCase(repo);

        // The intended check: IGNORED when the case is ignored, WorkTreeNew otherwise.
        Assert.Equal(ignoreCase ? GitStatusFlags.Ignored : GitStatusFlags.WorkTreeNew, repo.GetFileStatus("A.txt"));
    }

    [Fact]
    public void Subdirectories()
    {
        var repo = this.Sandbox("empty_standard_repo");

        this.MakeFile("ignore_me", "I'm going to be ignored!");

        this.MakeFile(".gitignore", "ignore_me\n");

        Assert.Equal((2, GitStatusFlags.Ignored), Single(repo));
        Assert.Equal(GitStatusFlags.Ignored, repo.GetFileStatus("ignore_me"));
        this.AssertIsIgnored("ignore_me");

        // Here the ignored items are reported, which seems more useful than git's behavior. git skips the following
        // items completely, even if --ignored is passed to status. If these steps are mirrored and
        // "git status -uall --ignored" is run, "test/ignore_me/" isn't in the results.
        this.MakeDirectory("test/ignore_me");
        this.MakeFile("test/ignore_me/file", "I'm going to be ignored!");
        this.MakeFile("test/ignore_me/file2", "Me, too!");

        Assert.Equal(3, repo.GetStatus().Count);

        Assert.Equal(GitStatusFlags.Ignored, repo.GetFileStatus("test/ignore_me/file"));
        this.AssertIsIgnored("test/ignore_me/file");
    }

    private static readonly string[] TestFiles1 =
    [
        "dir/a/ignore_me",
        "dir/b/ignore_me",
        "dir/ignore_me",
        "ignore_also/file",
        "ignore_me",
        "test/ignore_me/file",
        "test/ignore_me/file2",
        "test/ignore_me/and_me/file",
    ];

    private static readonly GitStatusOptions RecurseIgnored = new()
    {
        Flags = GitStatusOptionFlags.Defaults | GitStatusOptionFlags.RecurseIgnoredDirectories
    };

    [Fact]
    public void SubdirectoriesRecursion()
    {
        // Try again with recursion into ignored directories turned on
        var repo = this.MakeTestData("empty_standard_repo", TestFiles1);
        this.MakeFile(".gitignore", "ignore_me\n/ignore_also\n");

        AssertStatuses(repo, RecurseIgnored,
            (".gitignore", GitStatusFlags.WorkTreeNew),
            ("dir/a/ignore_me", GitStatusFlags.Ignored),
            ("dir/b/ignore_me", GitStatusFlags.Ignored),
            ("dir/ignore_me", GitStatusFlags.Ignored),
            ("ignore_also/file", GitStatusFlags.Ignored),
            ("ignore_me", GitStatusFlags.Ignored),
            ("test/ignore_me/and_me/file", GitStatusFlags.Ignored),
            ("test/ignore_me/file", GitStatusFlags.Ignored),
            ("test/ignore_me/file2", GitStatusFlags.Ignored));

        AssertStatuses(repo, new GitStatusOptions { Flags = GitStatusOptionFlags.Defaults },
            (".gitignore", GitStatusFlags.WorkTreeNew),
            ("dir/a/ignore_me", GitStatusFlags.Ignored),
            ("dir/b/ignore_me", GitStatusFlags.Ignored),
            ("dir/ignore_me", GitStatusFlags.Ignored),
            ("ignore_also/", GitStatusFlags.Ignored),
            ("ignore_me", GitStatusFlags.Ignored),
            ("test/ignore_me/", GitStatusFlags.Ignored));
    }

    [Fact]
    public void SubdirectoriesNotAtRoot()
    {
        var repo = this.MakeTestData("empty_standard_repo", TestFiles1);
        this.MakeFile("dir/.gitignore", "ignore_me\n/ignore_also\n");
        this.MakeFile("test/.gitignore", "and_me\n");

        AssertStatuses(repo, RecurseIgnored,
            ("dir/.gitignore", GitStatusFlags.WorkTreeNew),
            ("dir/a/ignore_me", GitStatusFlags.Ignored),
            ("dir/b/ignore_me", GitStatusFlags.Ignored),
            ("dir/ignore_me", GitStatusFlags.Ignored),
            ("ignore_also/file", GitStatusFlags.WorkTreeNew),
            ("ignore_me", GitStatusFlags.WorkTreeNew),
            ("test/.gitignore", GitStatusFlags.WorkTreeNew),
            ("test/ignore_me/and_me/file", GitStatusFlags.Ignored),
            ("test/ignore_me/file", GitStatusFlags.WorkTreeNew),
            ("test/ignore_me/file2", GitStatusFlags.WorkTreeNew));
    }

    [Fact]
    public void LeadingSlashIgnores()
    {
        var repo = this.MakeTestData("empty_standard_repo", TestFiles1);

        // Use a fake home directory, so the ignore files of the machine don't count
        File.WriteAllText(Path.Combine(this.home, ".gitignore"), "/ignore_me\n");
        repo.Config.Set("core.excludesfile", "~/.gitignore");

        this.MakeFile(".git/info/exclude", "/ignore_also\n");
        this.MakeFile("dir/.gitignore", "/ignore_me\n");
        this.MakeFile("test/.gitignore", "/and_me\n");

        AssertStatuses(repo, RecurseIgnored,
            ("dir/.gitignore", GitStatusFlags.WorkTreeNew),
            ("dir/a/ignore_me", GitStatusFlags.WorkTreeNew),
            ("dir/b/ignore_me", GitStatusFlags.WorkTreeNew),
            ("dir/ignore_me", GitStatusFlags.Ignored),
            ("ignore_also/file", GitStatusFlags.Ignored),
            ("ignore_me", GitStatusFlags.Ignored),
            ("test/.gitignore", GitStatusFlags.WorkTreeNew),
            ("test/ignore_me/and_me/file", GitStatusFlags.WorkTreeNew),
            ("test/ignore_me/file", GitStatusFlags.WorkTreeNew),
            ("test/ignore_me/file2", GitStatusFlags.WorkTreeNew));
    }

    [Fact]
    public void MultipleLeadingSlash()
    {
        this.MakeTestData("empty_standard_repo", "a.test", "b.test", "c.test", "d.test");
        this.MakeFile(".gitignore", "a.test\n/b.test\n//c.test\n///d.test\n");

        this.AssertIsIgnored("a.test");
        this.AssertIsIgnored("b.test");
        this.RefuteIsIgnored("c.test");
        this.RefuteIsIgnored("d.test");
    }

    [Fact]
    public void ContainedDirWithMatchingName()
    {
        var repo = this.MakeTestData("empty_standard_repo", "subdir_match/aaa/subdir_match/file", "subdir_match/zzz_ignoreme");
        this.MakeFile("subdir_match/.gitignore", "*_ignoreme\n");

        this.RefuteIsIgnored("subdir_match/aaa/subdir_match/file");
        this.AssertIsIgnored("subdir_match/zzz_ignoreme");

        AssertStatuses(repo, RecurseIgnored,
            ("subdir_match/.gitignore", GitStatusFlags.WorkTreeNew),
            ("subdir_match/aaa/subdir_match/file", GitStatusFlags.WorkTreeNew),
            ("subdir_match/zzz_ignoreme", GitStatusFlags.Ignored));
    }

    [Fact]
    public void TrailingSlashStar()
    {
        this.MakeTestData("empty_standard_repo", "file", "subdir/file", "subdir/sub2/sub3/file");
        this.MakeFile("subdir/.gitignore", "/**/*\n");

        this.RefuteIsIgnored("file");
        this.AssertIsIgnored("subdir/sub2/sub3/file");
        this.AssertIsIgnored("subdir/file");
    }

    [Fact]
    public void AddingInternalIgnores()
    {
        var repo = this.Sandbox("empty_standard_repo");

        this.RefuteIsIgnored("one.txt");
        this.RefuteIsIgnored("two.bar");

        repo.AddIgnoreRules("*.nomatch\n");

        this.RefuteIsIgnored("one.txt");
        this.RefuteIsIgnored("two.bar");

        repo.AddIgnoreRules("*.txt\n");

        this.AssertIsIgnored("one.txt");
        this.RefuteIsIgnored("two.bar");

        repo.AddIgnoreRules("*.bar\n");

        this.AssertIsIgnored("one.txt");
        this.AssertIsIgnored("two.bar");

        repo.ClearInternalIgnoreRules();

        this.RefuteIsIgnored("one.txt");
        this.RefuteIsIgnored("two.bar");

        repo.AddIgnoreRules("multiple\n*.rules\n# comment line\n*.bar\n");

        this.RefuteIsIgnored("one.txt");
        this.AssertIsIgnored("two.bar");
    }

    [Fact]
    public void AddInternalAsFirstThing()
    {
        var repo = this.Sandbox("empty_standard_repo");

        repo.AddIgnoreRules("\n#################\n## Eclipse\n#################\n\n*.pydevproject\n.project\n.metadata\nbin/\ntmp/\n*.tmp\n\n");

        this.AssertIsIgnored("one.tmp");
        this.RefuteIsIgnored("two.bar");
    }

    [Fact]
    public void InternalIgnoresInsideDeepPaths()
    {
        var repo = this.Sandbox("empty_standard_repo");

        repo.AddIgnoreRules("Debug\nthis/is/deep\npatterned*/dir\n");

        this.AssertIsIgnored("Debug");
        this.AssertIsIgnored("and/Debug");
        this.AssertIsIgnored("really/Debug/this/file");
        this.AssertIsIgnored("Debug/what/I/say");

        this.RefuteIsIgnored("and/NoDebug");
        this.RefuteIsIgnored("NoDebug/this");
        this.RefuteIsIgnored("please/NoDebug/this");

        this.AssertIsIgnored("this/is/deep");
        // A pattern containing a slash must match every slash of the path
        this.RefuteIsIgnored("and/this/is/deep");
        this.AssertIsIgnored("this/is/deep/too");
        // A pattern containing a slash must match every slash of the path
        this.RefuteIsIgnored("but/this/is/deep/and/ignored");

        this.RefuteIsIgnored("this/is/not/deep");
        this.RefuteIsIgnored("is/this/not/as/deep");
        this.RefuteIsIgnored("this/is/deepish");
        this.RefuteIsIgnored("xthis/is/deep");
    }

    [Fact]
    public void AutomaticallyIgnoreBadFiles()
    {
        var repo = this.Sandbox("empty_standard_repo");

        this.AssertIsIgnored(".git");
        this.AssertIsIgnored("this/file/.");
        this.AssertIsIgnored("path/../funky");
        this.RefuteIsIgnored("path/whatever.c");

        repo.AddIgnoreRules("*.c\n");

        this.AssertIsIgnored(".git");
        this.AssertIsIgnored("this/file/.");
        this.AssertIsIgnored("path/../funky");
        this.AssertIsIgnored("path/whatever.c");

        repo.ClearInternalIgnoreRules();

        this.AssertIsIgnored(".git");
        this.AssertIsIgnored("this/file/.");
        this.AssertIsIgnored("path/../funky");
        this.RefuteIsIgnored("path/whatever.c");
    }

    [Fact]
    public void FilenamesWithSpecialPrefixesDoNotInterfereWithStatusRetrieval()
    {
        foreach (string fileName in (string[])["!file", "#blah", "[blah]", "[attr]", "[attr]blah"])
        {
            var repo = this.Sandbox("empty_standard_repo");

            this.MakeFile(fileName, "Please don't ignore me!");

            Assert.Equal((1, GitStatusFlags.WorkTreeNew), Single(repo));
            Assert.Equal(GitStatusFlags.WorkTreeNew, repo.GetFileStatus(fileName));

            this.CleanupSandbox();
        }
    }

    [Fact]
    public void Issue1766NegatedIgnores()
    {
        var repo = this.Sandbox("empty_standard_repo");

        this.MakeDirectory("a");
        this.MakeFile("a/.gitignore", "*\n!.gitignore\n");
        this.MakeFile("a/ignoreme", "I should be ignored\n");

        this.RefuteIsIgnored("a/.gitignore");
        this.AssertIsIgnored("a/ignoreme");

        this.MakeDirectory("b");
        this.MakeFile("b/.gitignore", "*\n!.gitignore\n");
        this.MakeFile("b/ignoreme", "I should be ignored\n");

        this.RefuteIsIgnored("b/.gitignore");
        this.AssertIsIgnored("b/ignoreme");

        // Shouldn't have changed the results from the first couple either
        this.RefuteIsIgnored("a/.gitignore");
        this.AssertIsIgnored("a/ignoreme");

        // The status should show the two ignore files and nothing else
        Assert.Equal(GitStatusFlags.WorkTreeNew, repo.GetFileStatus("a/.gitignore"));
        Assert.Equal(GitStatusFlags.Ignored, repo.GetFileStatus("a/ignoreme"));
        Assert.Equal(GitStatusFlags.WorkTreeNew, repo.GetFileStatus("b/.gitignore"));
        Assert.Equal(GitStatusFlags.Ignored, repo.GetFileStatus("b/ignoreme"));

        AssertStatuses(repo, new GitStatusOptions { Flags = GitStatusOptionFlags.Defaults },
            ("a/.gitignore", GitStatusFlags.WorkTreeNew),
            ("a/ignoreme", GitStatusFlags.Ignored),
            ("b/.gitignore", GitStatusFlags.WorkTreeNew),
            ("b/ignoreme", GitStatusFlags.Ignored));
    }

    private static void AddOneToIndex(GitRepository repo, string file) => repo.Index.AddByPath(file);

    private static readonly GitStatusOptions IncludeAndRecurseIgnored = new()
    {
        Flags = GitStatusOptionFlags.Defaults | GitStatusOptionFlags.IncludeIgnored | GitStatusOptionFlags.RecurseIgnoredDirectories
    };

    // Further broken scenarios that were reported
    [Fact]
    public void MoreBreakage()
    {
        var repo = this.MakeTestData("empty_standard_repo",
            "d1/pfx-d2/d3/d4/d5/tracked",
            "d1/pfx-d2/d3/d4/d5/untracked",
            "d1/pfx-d2/d3/d4/untracked");
        this.MakeFile(".gitignore",
            "/d1/pfx-*\n" +
            "!/d1/pfx-d2/\n" +
            "/d1/pfx-d2/*\n" +
            "!/d1/pfx-d2/d3/\n" +
            "/d1/pfx-d2/d3/*\n" +
            "!/d1/pfx-d2/d3/d4/\n");
        AddOneToIndex(repo, "d1/pfx-d2/d3/d4/d5/tracked");

        AssertStatuses(repo, IncludeAndRecurseIgnored,
            (".gitignore", GitStatusFlags.WorkTreeNew),
            ("d1/pfx-d2/d3/d4/d5/tracked", GitStatusFlags.IndexNew),
            ("d1/pfx-d2/d3/d4/d5/untracked", GitStatusFlags.WorkTreeNew),
            ("d1/pfx-d2/d3/d4/untracked", GitStatusFlags.WorkTreeNew));

        this.RefuteIsIgnored("d1/pfx-d2/d3/d4/d5/tracked");
        this.RefuteIsIgnored("d1/pfx-d2/d3/d4/d5/untracked");
        this.RefuteIsIgnored("d1/pfx-d2/d3/d4/untracked");
    }

    [Fact]
    public void NegativeIgnoresInsideIgnores()
    {
        var repo = this.MakeTestData("empty_standard_repo",
            "top/mid/btm/tracked",
            "top/mid/btm/untracked",
            "zoo/bar",
            "zoo/foo/bar");
        this.MakeFile(".gitignore", "top\n!top/mid/btm\nzoo/*\n!zoo/bar\n!zoo/foo/bar\n");
        AddOneToIndex(repo, "top/mid/btm/tracked");

        AssertStatuses(repo, IncludeAndRecurseIgnored,
            (".gitignore", GitStatusFlags.WorkTreeNew),
            ("top/mid/btm/tracked", GitStatusFlags.IndexNew),
            ("top/mid/btm/untracked", GitStatusFlags.Ignored),
            ("zoo/bar", GitStatusFlags.WorkTreeNew),
            ("zoo/foo/bar", GitStatusFlags.Ignored));

        this.AssertIsIgnored("top/mid/btm/tracked");
        this.AssertIsIgnored("top/mid/btm/untracked");
        this.RefuteIsIgnored("foo/bar");
    }

    [Fact]
    public void NegativeIgnoresInSlashStar()
    {
        var repo = this.MakeTestData("empty_standard_repo", "bin/look-ma.txt", "bin/what-about-me.txt");
        this.MakeFile(".gitignore", "bin/*\n!bin/w*\n");

        this.AssertIsIgnored("bin/look-ma.txt");
        this.RefuteIsIgnored("bin/what-about-me.txt");

        var paths = repo.GetStatus(new GitStatusOptions { Flags = GitStatusOptionFlags.Defaults })
            .Select(static e => e.IndexToWorkDir!.NewFile.Path)
            .ToArray();

        Assert.Contains("bin/look-ma.txt", paths);
        Assert.Contains("bin/what-about-me.txt", paths);
    }

    [Fact]
    public void NegativeIgnoresWithoutTrailingSlashInsideIgnores()
    {
        var repo = this.MakeTestData("empty_standard_repo",
            "parent/file.txt",
            "parent/force.txt",
            "parent/child1/file.txt",
            "parent/child2/file.txt");
        this.MakeFile(".gitignore", "parent/*\n!parent/force.txt\n!parent/child1\n!parent/child2/\n");

        AddOneToIndex(repo, "parent/force.txt");

        this.AssertIsIgnored("parent/file.txt");
        this.RefuteIsIgnored("parent/force.txt");
        this.RefuteIsIgnored("parent/child1/file.txt");
        this.RefuteIsIgnored("parent/child2/file.txt");

        var paths = repo.GetStatus(new GitStatusOptions { Flags = GitStatusOptionFlags.Defaults })
            .Where(static e => e.IndexToWorkDir != null)
            .Select(static e => e.IndexToWorkDir!.NewFile.Path)
            .ToArray();

        // Either parent/file.txt or parent/force.txt counts as a file found in the parent
        Assert.True(paths.Contains("parent/file.txt") || paths.Contains("parent/force.txt"));
        Assert.Contains("parent/child1/file.txt", paths);
        Assert.Contains("parent/child2/file.txt", paths);
    }

    [Fact]
    public void NegativeDirectoryIgnores()
    {
        this.MakeTestData("empty_standard_repo",
            "parent/child1/bar.txt",
            "parent/child2/bar.txt",
            "parent/child3/foo.txt",
            "parent/child4/bar.txt",
            "parent/nested/child5/bar.txt",
            "parent/nested/child6/bar.txt",
            "parent/nested/child7/bar.txt",
            "padded_parent/child8/bar.txt");
        this.MakeFile(".gitignore",
            "foo.txt\n" +
            "parent/child1\n" +
            "parent/child2\n" +
            "parent/child4\n" +
            "parent/nested/child5\n" +
            "nested/child6\n" +
            "nested/child7\n" +
            "padded_parent/child8\n" +
            // test simple exact match
            "!parent/child1\n" +
            // test negating file without negating dir
            "!parent/child2/bar.txt\n" +
            // A negative pattern on a directory whose content is ignored
            "!parent/child3\n" +
            // test with partial match at end
            "!child4\n" +
            // test with partial match with '/' at end
            "!nested/child5\n" +
            // test with complete match
            "!nested/child6\n" +
            // test with trailing '/'
            "!child7/\n" +
            // test with partial dir match
            "!_parent/child8\n");

        this.RefuteIsIgnored("parent/child1/bar.txt");
        this.AssertIsIgnored("parent/child2/bar.txt");
        this.AssertIsIgnored("parent/child3/foo.txt");
        this.RefuteIsIgnored("parent/child4/bar.txt");
        this.AssertIsIgnored("parent/nested/child5/bar.txt");
        this.RefuteIsIgnored("parent/nested/child6/bar.txt");
        this.RefuteIsIgnored("parent/nested/child7/bar.txt");
        this.AssertIsIgnored("padded_parent/child8/bar.txt");
    }

    [Fact]
    public void UnignoreEntryInIgnoredDir()
    {
        this.MakeTestData("empty_standard_repo",
            "bar.txt",
            "parent/bar.txt",
            "parent/child/bar.txt",
            "nested/parent/child/bar.txt");
        this.MakeFile(".gitignore", "bar.txt\n!parent/child/bar.txt\n");

        this.AssertIsIgnored("bar.txt");
        this.AssertIsIgnored("parent/bar.txt");
        this.RefuteIsIgnored("parent/child/bar.txt");
        this.AssertIsIgnored("nested/parent/child/bar.txt");
    }

    [Fact]
    public void DoNotUnignoreBasenamePrefix()
    {
        this.MakeTestData("empty_standard_repo", "foo_bar.txt");
        this.MakeFile(".gitignore", "foo_bar.txt\n!bar.txt\n");

        this.AssertIsIgnored("foo_bar.txt");
    }

    [Fact]
    public void FilenameWithCr()
    {
        this.Sandbox("empty_standard_repo");

        this.MakeFile(".gitignore", "Icon\r\r\n");
        this.AssertIsIgnored("Icon\r");

        this.MakeFile(".gitignore", "Ico\rn\n");
        this.AssertIsIgnored("Ico\rn");

        this.MakeFile(".gitignore", "Ico\rn\r\n");
        this.AssertIsIgnored("Ico\rn");
        this.RefuteIsIgnored("Ico\rn\r");

        this.MakeFile(".gitignore", "Ico\rn\r\r\n");
        this.AssertIsIgnored("Ico\rn\r");
        this.RefuteIsIgnored("Icon\r");

        this.MakeFile(".gitignore", "Icon\r\n");
        this.RefuteIsIgnored("Icon\r");
        this.AssertIsIgnored("Icon");
    }

    [Fact]
    public void SubdirDoesntMatchAbove()
    {
        var repo = this.Sandbox("empty_standard_repo");

        bool icase = false;
        using (var config = repo.GetConfigSnapshot())
        {
            if (config != null && config.TryGetEntry("core.ignorecase", out var entry))
            {
                Assert.True(GitConfig.TryParseBoolean(entry.Value, out icase));
            }
        }

        this.MakeDirectory("src");
        this.MakeDirectory("src/src");
        this.MakeFile("src/.gitignore", "src\n");
        this.MakeFile(".gitignore", "");

        this.RefuteIsIgnored("src/test.txt");
        this.AssertIsIgnored("src/src/test.txt");
        this.RefuteIsIgnored("src/foo/test.txt");

        this.AssertIgnored(icase, "SRC/src/test.txt");
        this.AssertIgnored(icase, "src/SRC/test.txt");
    }

    [Fact]
    public void NegateExactPrevious()
    {
        this.Sandbox("empty_standard_repo");

        this.MakeFile(".gitignore", "*.com\ntags\n!tags/\n.buildpath");
        this.MakeFile(".buildpath", "");

        this.AssertIsIgnored(".buildpath");
    }

    [Fact]
    public void NegateStarStar()
    {
        this.Sandbox("empty_standard_repo");

        this.MakeFile(".gitignore", "code/projects/**/packages/*\n!code/projects/**/packages/repositories.config");

        this.MakeDirectory("code/projects/foo/bar/packages");
        this.MakeFile("code/projects/foo/bar/packages/repositories.config", "");

        this.RefuteIsIgnored("code/projects/foo/bar/packages/repositories.config");
    }

    [Fact]
    public void IgnoreAllToplevelDirsIncludeFiles()
    {
        this.MakeTestData("empty_standard_repo", "README.md", "src/main.c", "src/foo/foo.c", "dist/foo.o", "dist/main.o");
        this.MakeFile(".gitignore", "/*/\n!/src\n");

        this.AssertIsIgnored("dist/foo.o");
        this.AssertIsIgnored("dist/main.o");

        this.RefuteIsIgnored("README.md");
        this.RefuteIsIgnored("src/foo.c");
        this.RefuteIsIgnored("src/foo/foo.c");
    }

    [Fact]
    public void SubdirIgnoreAllToplevelDirsIncludeFiles()
    {
        this.MakeTestData("empty_standard_repo",
            "project/README.md",
            "project/src/main.c",
            "project/src/foo/foo.c",
            "project/dist/foo.o",
            "project/dist/main.o");
        this.MakeFile("project/.gitignore", "/*/\n!/src\n");

        this.AssertIsIgnored("project/dist/foo.o");
        this.AssertIsIgnored("project/dist/main.o");

        this.RefuteIsIgnored("project/src/foo.c");
        this.RefuteIsIgnored("project/src/foo/foo.c");
        this.RefuteIsIgnored("project/README.md");
    }

    [Fact]
    public void SubdirIgnoreEverythingExceptCertainFiles()
    {
        this.MakeTestData("empty_standard_repo",
            "project/README.md",
            "project/some_file",
            "project/src/main.c",
            "project/src/foo/foo.c",
            "project/dist/foo.o",
            "project/dist/main.o");
        this.MakeFile("project/.gitignore", "/*\n!/src\n!README.md\n");

        this.AssertIsIgnored("project/some_file");
        this.AssertIsIgnored("project/dist/foo.o");
        this.AssertIsIgnored("project/dist/main.o");

        this.RefuteIsIgnored("project/README.md");
        this.RefuteIsIgnored("project/src/foo.c");
        this.RefuteIsIgnored("project/src/foo/foo.c");
    }

    [Fact]
    public void Deeper()
    {
        this.MakeTestData("empty_standard_repo", "foo.data", "bar.data", "dont_ignore/foo.data", "dont_ignore/bar.data");
        this.MakeFile(".gitignore", "*.data\n!dont_ignore/*.data\n");

        this.AssertIsIgnored("foo.data");
        this.AssertIsIgnored("bar.data");

        this.RefuteIsIgnored("dont_ignore/foo.data");
        this.RefuteIsIgnored("dont_ignore/bar.data");
    }

    [Fact]
    public void UnignoredDirWithIgnoredContents()
    {
        this.MakeTestData("empty_standard_repo", "dir/a.test", "dir/subdir/a.test");
        this.MakeFile(".gitignore", "*.test\n!dir/*\n");

        this.RefuteIsIgnored("dir/a.test");
        this.AssertIsIgnored("dir/subdir/a.test");
    }

    [Fact]
    public void UnignoredSubdirs()
    {
        this.MakeTestData("empty_standard_repo", "dir/a.test", "dir/subdir/a.test");
        this.MakeFile(".gitignore", "dir/*\n!dir/*/\n");

        this.AssertIsIgnored("dir/a.test");
        this.RefuteIsIgnored("dir/subdir/a.test");
    }

    [Fact]
    public void SkipsBom()
    {
        this.MakeTestData("empty_standard_repo", "a.test", "b.test", "c.test", "foo.txt", "bar.txt");
        File.WriteAllBytes(this.P(".gitignore"), [0xEF, 0xBB, 0xBF, .. "*.test\n"u8]);

        this.AssertIsIgnored("a.test");
        this.AssertIsIgnored("b.test");
        this.AssertIsIgnored("c.test");
        this.RefuteIsIgnored("foo.txt");
        this.RefuteIsIgnored("bar.txt");
    }

    [Fact]
    public void LeadingSpacesAreSignificant()
    {
        this.MakeTestData("empty_standard_repo", "a.test", "b.test", "c.test", "d.test");
        this.MakeFile(".gitignore", " a.test\n# this is a comment\nb.test\n\tc.test\n # not a comment\nd.test\n");

        this.RefuteIsIgnored("a.test");
        this.AssertIsIgnored(" a.test");
        this.RefuteIsIgnored("# this is a comment");
        this.AssertIsIgnored("b.test");
        this.RefuteIsIgnored("c.test");
        this.AssertIsIgnored("\tc.test");
        this.AssertIsIgnored(" # not a comment");
        this.AssertIsIgnored("d.test");
    }

    [Fact]
    public void OverrideNestedWildcardUnignore()
    {
        var repo = this.Sandbox("empty_standard_repo");

        this.MakeDirectory("dir/subdir");
        this.MakeFile(".gitignore", "a.test\n");
        this.MakeFile("dir/.gitignore", "!*.test\n");
        this.MakeFile("dir/subdir/.gitignore", "a.test\n");
        this.MakeFile("dir/a.test", "pong");
        this.MakeFile("dir/subdir/a.test", "pong");

        var options = new GitStatusOptions
        {
            Show = GitStatusShow.IndexAndWorkDir,
            Flags = GitStatusOptionFlags.IncludeUntracked | GitStatusOptionFlags.RecurseUntrackedDirectories
        };

        var list = repo.GetStatus(options);

        Assert.Equal(
            [".gitignore", "dir/.gitignore", "dir/a.test", "dir/subdir/.gitignore"],
            list.Select(static e => e.IndexToWorkDir!.OldFile.Path));
        Assert.All(list, static e => Assert.Equal(GitStatusFlags.WorkTreeNew, e.Status));
    }
}
