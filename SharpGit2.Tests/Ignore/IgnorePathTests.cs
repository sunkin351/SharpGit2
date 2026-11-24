using SharpGit2.Managed.Tests.Config;

namespace SharpGit2.Managed.Tests.Ignore;

/// <summary>
/// Tests of whether a path is ignored, by the ignore files that apply to it.
/// </summary>
/// <remarks>
/// The home and global search paths point into the sandbox, so the ignore files of the machine don't count.
/// </remarks>
[Collection(SearchPathCollection.Name)]
public class IgnorePathTests : SharpGit2RepositoryTestBase
{
    private readonly FakeSearchPaths searchPaths;
    private readonly string home;

    public IgnorePathTests()
    {
        this.CreateSandbox(nameof(IgnorePathTests), null);

        this.home = Path.Combine(this.SandboxPath, "home");
        Directory.CreateDirectory(this.home);
        this.searchPaths = new FakeSearchPaths(this.home);

        this.InitSandbox("attr");
    }

    protected override void Dispose(bool disposing)
    {
        this.searchPaths.Dispose();
        base.Dispose(disposing);
    }

    private void WriteFile(string path, string content)
    {
        string fullPath = Path.Combine(this.SandboxPath, path);

        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);

        // The cache notices a changed file by its time; make sure a rewrite in the same tick is seen.
        File.SetLastWriteTimeUtc(fullPath, DateTime.UtcNow.AddSeconds(Random.Shared.Next(1, 100000)));
    }

    private void AssertIgnored(bool expected, string path)
    {
        Assert.True(expected == this.Repository!.IsPathIgnored(path), $"'{path}' should {(expected ? "" : "not ")}be ignored");
    }

    [Fact]
    public void HonorTemporaryRules()
    {
        this.WriteFile(".gitignore", "/NewFolder\n/NewFolder/NewFolder");

        this.AssertIgnored(false, "File.txt");
        this.AssertIgnored(true, "NewFolder");
        this.AssertIgnored(true, "NewFolder/NewFolder");
        this.AssertIgnored(true, "NewFolder/NewFolder/File.txt");
    }

    [Fact]
    public void AllowRoot()
    {
        this.WriteFile(".gitignore", "/");

        this.AssertIgnored(false, "File.txt");
        this.AssertIgnored(false, "NewFolder");
        this.AssertIgnored(false, "NewFolder/NewFolder");
        this.AssertIgnored(false, "NewFolder/NewFolder/File.txt");
    }

    [Fact]
    public void IgnoreSpace()
    {
        this.WriteFile(".gitignore", "/\n\n/NewFolder \n/NewFolder/NewFolder");

        this.AssertIgnored(false, "File.txt");
        this.AssertIgnored(true, "NewFolder");
        this.AssertIgnored(true, "NewFolder/NewFolder");
        this.AssertIgnored(true, "NewFolder/NewFolder/File.txt");
    }

    [Fact]
    public void IntermittentSpace()
    {
        this.WriteFile(".gitignore", "foo bar\n");

        this.AssertIgnored(false, "foo");
        this.AssertIgnored(false, "bar");
        this.AssertIgnored(true, "foo bar");
    }

    [Fact]
    public void TrailingSpace()
    {
        this.WriteFile(".gitignore", "foo \nbar  \n");

        this.AssertIgnored(true, "foo");
        this.AssertIgnored(false, "foo ");
        this.AssertIgnored(true, "bar");
        this.AssertIgnored(false, "bar ");
        this.AssertIgnored(false, "bar  ");
    }

    [Fact]
    public void EscapedTrailingSpaces()
    {
        this.WriteFile(".gitignore", "foo\\ \nbar\\ \\ \nbaz \\ \nqux\\  \n");

        this.AssertIgnored(false, "foo");
        this.AssertIgnored(true, "foo ");
        this.AssertIgnored(false, "bar");
        this.AssertIgnored(false, "bar ");
        this.AssertIgnored(true, "bar  ");
        this.AssertIgnored(true, "baz  ");
        this.AssertIgnored(false, "baz ");
        this.AssertIgnored(true, "qux ");
        this.AssertIgnored(false, "qux");
        this.AssertIgnored(false, "qux  ");
    }

    [Fact]
    public void IgnoreDir()
    {
        this.WriteFile(".gitignore", "dir/\n");

        this.AssertIgnored(true, "dir");
        this.AssertIgnored(true, "dir/file");
    }

    [Fact]
    public void IgnoreDirWithTrailingSpace()
    {
        this.WriteFile(".gitignore", "dir/ \n");

        this.AssertIgnored(true, "dir");
        this.AssertIgnored(true, "dir/file");
    }

    [Fact]
    public void IgnoreRoot()
    {
        this.WriteFile(".gitignore", "/\n\n/NewFolder\n/NewFolder/NewFolder");

        this.AssertIgnored(false, "File.txt");
        this.AssertIgnored(true, "NewFolder");
        this.AssertIgnored(true, "NewFolder/NewFolder");
        this.AssertIgnored(true, "NewFolder/NewFolder/File.txt");
    }

    [Fact]
    public void FullPaths()
    {
        this.WriteFile(".gitignore", "Folder/*/Contained");

        this.AssertIgnored(true, "Folder/Middle/Contained");
        this.AssertIgnored(false, "Folder/Middle/More/More/Contained");

        this.WriteFile(".gitignore", "Folder/**/Contained");

        this.AssertIgnored(true, "Folder/Middle/Contained");
        this.AssertIgnored(true, "Folder/Middle/More/More/Contained");

        this.WriteFile(".gitignore", "Folder/**/Contained/*/Child");

        this.AssertIgnored(true, "Folder/Middle/Contained/Happy/Child");
        this.AssertIgnored(false, "Folder/Middle/Contained/Not/Happy/Child");
        this.AssertIgnored(true, "Folder/Middle/More/More/Contained/Happy/Child");
        this.AssertIgnored(false, "Folder/Middle/More/More/Contained/Not/Happy/Child");
    }

    [Fact]
    public void MoreStarStarCases()
    {
        File.Delete(Path.Combine(this.SandboxPath, ".gitignore"));
        this.WriteFile("dir/.gitignore", "sub/**/*.html\n");

        this.AssertIgnored(false, "aaa.html");
        this.AssertIgnored(false, "dir");
        this.AssertIgnored(false, "dir/sub");
        this.AssertIgnored(true, "dir/sub/sub2/aaa.html");
        this.AssertIgnored(true, "dir/sub/aaa.html");
        this.AssertIgnored(false, "dir/aaa.html");
        this.AssertIgnored(false, "sub");
        this.AssertIgnored(false, "sub/aaa.html");
        this.AssertIgnored(false, "sub/sub2/aaa.html");
    }

    [Fact]
    public void LeadingStars()
    {
        this.WriteFile(".gitignore", "*/onestar\n**/twostars\n*/parent1/kid1/*\n**/parent2/kid2/*\n");

        this.AssertIgnored(true, "dir1/onestar");
        this.AssertIgnored(true, "dir1/onestar/child"); // in ignored dir
        this.AssertIgnored(false, "dir1/dir2/onestar");

        this.AssertIgnored(true, "dir1/twostars");
        this.AssertIgnored(true, "dir1/twostars/child"); // in ignored dir
        this.AssertIgnored(true, "dir1/dir2/twostars");
        this.AssertIgnored(true, "dir1/dir2/twostars/child"); // in ignored dir
        this.AssertIgnored(true, "dir1/dir2/dir3/twostars");

        this.AssertIgnored(true, "dir1/parent1/kid1/file");
        this.AssertIgnored(true, "dir1/parent1/kid1/file/inside/parent");
        this.AssertIgnored(false, "dir1/dir2/parent1/kid1/file");
        this.AssertIgnored(false, "dir1/parent1/file");
        this.AssertIgnored(false, "dir1/kid1/file");

        this.AssertIgnored(true, "dir1/parent2/kid2/file");
        this.AssertIgnored(true, "dir1/parent2/kid2/file/inside/parent");
        this.AssertIgnored(true, "dir1/dir2/parent2/kid2/file");
        this.AssertIgnored(true, "dir1/dir2/dir3/parent2/kid2/file");
        this.AssertIgnored(false, "dir1/parent2/file");
        this.AssertIgnored(false, "dir1/kid2/file");
    }

    [Fact]
    public void GlobsAndPathDelimiters()
    {
        this.WriteFile(".gitignore", "foo/bar/**");
        this.AssertIgnored(true, "foo/bar/baz");
        this.AssertIgnored(true, "foo/bar/baz/quux");

        this.WriteFile(".gitignore", "_*/");
        this.AssertIgnored(true, "sub/_test/a/file");
        this.AssertIgnored(false, "test_folder/file");
        this.AssertIgnored(true, "_test/file");
        this.AssertIgnored(true, "_test/a/file");

        this.WriteFile(".gitignore", "**/_*/");
        this.AssertIgnored(true, "sub/_test/a/file");
        this.AssertIgnored(false, "test_folder/file");
        this.AssertIgnored(true, "_test/file");
        this.AssertIgnored(true, "_test/a/file");

        this.WriteFile(".gitignore", "**/_*/foo/bar/*ux");

        this.AssertIgnored(true, "sub/_test/foo/bar/qux/file");
        this.AssertIgnored(true, "_test/foo/bar/qux/file");
        this.AssertIgnored(true, "_test/foo/bar/crux/file");
        this.AssertIgnored(false, "_test/foo/bar/code/file");
    }

    [Fact]
    public void GlobsWithoutStar()
    {
        this.WriteFile(".gitignore", "*.foo\n**.bar\n");

        this.AssertIgnored(true, ".foo");
        this.AssertIgnored(true, "xyz.foo");
        this.AssertIgnored(true, ".bar");
        this.AssertIgnored(true, "x.bar");
        this.AssertIgnored(true, "xyz.bar");

        this.AssertIgnored(true, "test/.foo");
        this.AssertIgnored(true, "test/x.foo");
        this.AssertIgnored(true, "test/xyz.foo");
        this.AssertIgnored(true, "test/.bar");
        this.AssertIgnored(true, "test/x.bar");
        this.AssertIgnored(true, "test/xyz.bar");
    }

    [Fact]
    public void SkipGitignoreDirectory()
    {
        this.WriteFile(".git/info/exclude", "/NewFolder\n/NewFolder/NewFolder");
        File.Delete(Path.Combine(this.SandboxPath, ".gitignore"));
        Directory.CreateDirectory(Path.Combine(this.SandboxPath, ".gitignore"));
        this.WriteFile(".gitignore/garbage.txt", "new_file\n");

        this.AssertIgnored(false, "File.txt");
        this.AssertIgnored(true, "NewFolder");
        this.AssertIgnored(true, "NewFolder/NewFolder");
        this.AssertIgnored(true, "NewFolder/NewFolder/File.txt");
    }

    [Fact]
    public void SubdirectoryGitignore()
    {
        this.WriteFile(".gitignore", "file1\n");
        this.WriteFile("dir/.gitignore", "file2/\n");

        this.AssertIgnored(true, "file1");
        this.AssertIgnored(true, "dir/file1");
        this.AssertIgnored(true, "dir/file2/actual_file"); // in ignored dir
        this.AssertIgnored(false, "dir/file3");
    }

    [Fact]
    public void ExpandTildeToHomedir()
    {
        this.AssertIgnored(false, "example.global_with_tilde");

        // A fake home with fake global excludes
        File.WriteAllText(Path.Combine(this.home, "globalexclude"), "# found me\n*.global_with_tilde\n");

        this.Repository!.Config.Set("core.excludesfile", "~/globalexclude");
        this.Repository.FlushAttributeCache(); // must reset to pick up change

        this.AssertIgnored(true, "example.global_with_tilde");

        Directory.Delete(this.home, true);
        this.Repository.FlushAttributeCache();

        this.AssertIgnored(false, "example.global_with_tilde");
    }

    [Fact]
    public void GitignoreInSubdir()
    {
        // The .gitignore in a subdirectory only affects items in the subdirectory
        File.Delete(Path.Combine(this.SandboxPath, ".gitignore"));
        this.WriteFile("dir1/dir2/dir3/.gitignore", "dir1/\ndir1/subdir/");

        this.AssertIgnored(false, "dir1/file");
        this.AssertIgnored(false, "dir1/dir2/file");
        this.AssertIgnored(false, "dir1/dir2/dir3/file");
        this.AssertIgnored(true, "dir1/dir2/dir3/dir1/file");
        this.AssertIgnored(true, "dir1/dir2/dir3/dir1/subdir/foo");
    }

    [Fact]
    public void GitignoreInSubdirIgnoringCase()
    {
        this.Repository!.Config.Set("core.ignorecase", true);

        File.Delete(Path.Combine(this.SandboxPath, ".gitignore"));
        this.WriteFile("dir1/dir2/dir3/.gitignore", "DiR1/\nDiR1/subdir/\n");

        this.AssertIgnored(false, "dir1/file");
        this.AssertIgnored(false, "dir1/dir2/file");
        this.AssertIgnored(false, "dir1/dir2/dir3/file");
        this.AssertIgnored(true, "dir1/dir2/dir3/dir1/file");
        this.AssertIgnored(true, "dir1/dir2/dir3/dir1/subdir/foo");
    }

    [Fact]
    public void DontIgnoreFilesForFolder()
    {
        File.Delete(Path.Combine(this.SandboxPath, ".gitignore"));
        this.WriteFile("dir/.gitignore", "test/\n");

        // "test" as a file isn't ignored
        this.WriteFile("dir/test", "This is a file.");
        this.AssertIgnored(false, "dir/test");

        // "test" as a directory is
        File.Delete(Path.Combine(this.SandboxPath, "dir/test"));
        Directory.CreateDirectory(Path.Combine(this.SandboxPath, "dir/test"));
        this.AssertIgnored(true, "dir/test");

        // A missing "test" isn't a directory, so it isn't ignored
        Directory.Delete(Path.Combine(this.SandboxPath, "dir/test"));
        this.AssertIgnored(false, "dir/test");
    }

    [Fact]
    public void SymlinkToOutside()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "symlinks");

        this.WriteFile(".gitignore", "symlink\n");
        File.WriteAllText(Path.Combine(this.SandboxPath, "../target"), "target");
        File.CreateSymbolicLink(Path.Combine(this.SandboxPath, "symlink"), "../target");

        this.AssertIgnored(true, "symlink");
        this.AssertIgnored(true, "lala/../symlink");
    }

    [Fact]
    public void Test()
    {
        this.WriteFile(".gitignore", "/*/\n!/src\n");

        this.AssertIgnored(false, "src/foo.c");
        this.AssertIgnored(false, "src/foo/foo.c");
        this.AssertIgnored(false, "README.md");
        this.AssertIgnored(true, "dist/foo.o");
        this.AssertIgnored(true, "bin/foo");
    }

    [Fact]
    public void UnignoreDirSucceeds()
    {
        this.WriteFile(".gitignore", "*.c\n!src/*.c\n");

        this.AssertIgnored(false, "src/foo.c");
        this.AssertIgnored(true, "src/foo/foo.c");
    }

    [Fact]
    public void CaseInsensitiveUnignoresPreviousRule()
    {
        this.WriteFile(".gitignore", "/case\n!/Case/\n");

        this.Repository!.Config.Set("core.ignorecase", true);

        this.WriteFile("case/file", "content");

        this.AssertIgnored(false, "case/file");
    }

    [Fact]
    public void CaseSensitiveUnignoreDoesNothing()
    {
        this.WriteFile(".gitignore", "/case\n!/Case/\n");

        this.Repository!.Config.Set("core.ignorecase", false);

        this.WriteFile("case/file", "content");

        this.AssertIgnored(true, "case/file");
    }

    [Fact]
    public void IgnoredSubdirfilesWithSubdirRule()
    {
        this.WriteFile(".gitignore", "dir/*\n!dir/sub1/sub2/**\n");

        this.AssertIgnored(true, "dir/a.test");
        this.AssertIgnored(true, "dir/sub1/a.test");
        this.AssertIgnored(true, "dir/sub1/sub2");
    }

    [Fact]
    public void IgnoredSubdirfilesWithNegations()
    {
        this.WriteFile(".gitignore", "dir/*\n!dir/a.test\n");

        this.AssertIgnored(false, "dir/a.test");
        this.AssertIgnored(true, "dir/b.test");
        this.AssertIgnored(true, "dir/sub1/c.test");
    }

    [Fact]
    public void NegativeDirectoryRulesOnlyMatchDirectories()
    {
        this.WriteFile(".gitignore", "*\n!/**/\n!*.keep\n!.gitignore\n");

        this.AssertIgnored(true, "src");
        this.AssertIgnored(true, "src/A");
        this.AssertIgnored(false, "src/");
        this.AssertIgnored(false, "src/A.keep");
        this.AssertIgnored(false, ".gitignore");
    }

    [Fact]
    public void EscapedCharacter()
    {
        this.WriteFile(".gitignore", "\\c\n");

        this.AssertIgnored(true, "c");
        this.AssertIgnored(false, "\\c");
    }

    [Fact]
    public void EscapedNewline()
    {
        this.WriteFile(".gitignore", "\\\nnewline\n");

        this.AssertIgnored(true, "\nnewline");
    }

    [Fact]
    public void EscapedGlob()
    {
        this.WriteFile(".gitignore", "\\*\n");

        this.AssertIgnored(true, "*");
        this.AssertIgnored(false, "foo");
    }

    [Fact]
    public void EscapedComments()
    {
        this.WriteFile(".gitignore", "#foo\n\\#bar\n\\##baz\n\\#\\\\#qux\n");

        this.AssertIgnored(false, "#foo");
        this.AssertIgnored(true, "#bar");
        this.AssertIgnored(false, "\\#bar");
        this.AssertIgnored(true, "##baz");
        this.AssertIgnored(false, "\\##baz");
        this.AssertIgnored(true, "#\\#qux");
        this.AssertIgnored(false, "##qux");
        this.AssertIgnored(false, "\\##qux");
    }

    [Fact]
    public void EscapedSlash()
    {
        this.WriteFile(".gitignore", "\\\\\n\\\\preceding\ninter\\\\mittent\ntrailing\\\\\n");

        if (!OperatingSystem.IsWindows())
        {
            this.AssertIgnored(true, "\\");
            this.AssertIgnored(true, "\\preceding");
        }

        this.AssertIgnored(true, "inter\\mittent");
        this.AssertIgnored(true, "trailing\\");
    }

    [Fact]
    public void EscapedSpace()
    {
        this.WriteFile(".gitignore", "foo\\\\ \nbar\\\\\\ \n");

        this.AssertIgnored(true, "foo\\");
        this.AssertIgnored(false, "foo\\ ");
        this.AssertIgnored(false, "foo\\\\ ");
        this.AssertIgnored(false, "foo\\\\");
        this.AssertIgnored(true, "bar\\ ");
        this.AssertIgnored(false, "bar\\\\");
        this.AssertIgnored(false, "bar\\\\ ");
        this.AssertIgnored(false, "bar\\\\\\");
        this.AssertIgnored(false, "bar\\\\\\ ");
    }

    [Fact]
    public void InvalidPattern()
    {
        this.WriteFile(".gitignore", "[");

        this.AssertIgnored(false, "[f");
        this.AssertIgnored(false, "f");
    }

    [Fact]
    public void NegativePrefixRule()
    {
        this.WriteFile(".gitignore", "ff*\n!f\n");

        this.AssertIgnored(true, "fff");
        this.AssertIgnored(true, "ff");
        this.AssertIgnored(false, "f");
    }

    [Fact]
    public void NegativeMoreSpecific()
    {
        this.WriteFile(".gitignore", "*.txt\n!/dir/test.txt\n");

        this.AssertIgnored(true, "test.txt");
        this.AssertIgnored(false, "dir/test.txt");
        this.AssertIgnored(true, "outer/dir/test.txt");
    }

    [Fact]
    public void InternalRules()
    {
        // Adding rules with AddIgnoreRules, and dropping them with ClearInternalIgnoreRules
        this.AssertIgnored(false, "added.tmp");
        this.AssertIgnored(true, ".git");

        this.Repository!.AddIgnoreRules("*.tmp\n");
        this.AssertIgnored(true, "added.tmp");
        this.AssertIgnored(true, "dir/added.tmp");

        this.Repository.ClearInternalIgnoreRules();
        this.AssertIgnored(false, "added.tmp");
        this.AssertIgnored(true, ".git");
    }
}
