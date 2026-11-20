using System.Diagnostics;

using SharpGit2.Managed.Attributes;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Tests.Config;
using SharpGit2.Managed.Tests.Network.Http;

namespace SharpGit2.Managed.Tests.Attributes;

/// <summary>
/// A sandbox whose home, global and system search paths point into it, so the attribute files of the machine don't
/// count.
/// </summary>
[Collection(SearchPathCollection.Name)]
public abstract class AttributeSandboxTestBase : SharpGit2RepositoryTestBase
{
    private FakeSearchPaths? searchPaths;

    protected string SystemDirectory { get; private set; } = null!;

    protected void InitAttributeSandbox(string fixture)
    {
        this.CreateSandbox(this.GetType().Name, null);

        string home = Path.Combine(this.SandboxPath, "home");
        this.SystemDirectory = Path.Combine(this.SandboxPath, "system");
        Directory.CreateDirectory(home);
        Directory.CreateDirectory(this.SystemDirectory);

        this.searchPaths = new FakeSearchPaths(home, system: this.SystemDirectory);

        this.InitSandbox(fixture);
    }

    protected override void Dispose(bool disposing)
    {
        this.searchPaths?.Dispose();
        base.Dispose(disposing);
    }

    protected void WriteFile(string path, string content)
    {
        string fullPath = Path.IsPathRooted(path) ? path : Path.Combine(this.SandboxPath, path);

        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);

        // The cache notices a change by the file's stamp; make sure a rewrite within the same tick is seen.
        File.SetLastWriteTimeUtc(fullPath, DateTime.UtcNow.AddSeconds(Random.Shared.Next(1, 100000)));
    }
}

/// <summary>
/// Tests attributes read from the repository's attribute files.
/// </summary>
public class AttributeRepositoryTests : AttributeSandboxTestBase
{
    public AttributeRepositoryTests()
    {
        this.InitAttributeSandbox("attr");
    }

    private static readonly (string Path, string Attr, AttrExpect Expected, string? Str)[] GetOneCases =
    [
        ("root_test1", "repoattr", AttrExpect.True, null),
        ("root_test1", "rootattr", AttrExpect.True, null),
        ("root_test1", "missingattr", AttrExpect.Undefined, null),
        ("root_test1", "subattr", AttrExpect.Undefined, null),
        ("root_test1", "negattr", AttrExpect.Undefined, null),
        ("root_test2", "repoattr", AttrExpect.True, null),
        ("root_test2", "rootattr", AttrExpect.False, null),
        ("root_test2", "missingattr", AttrExpect.Undefined, null),
        ("root_test2", "multiattr", AttrExpect.False, null),
        ("root_test3", "repoattr", AttrExpect.True, null),
        ("root_test3", "rootattr", AttrExpect.Undefined, null),
        ("root_test3", "multiattr", AttrExpect.String, "3"),
        ("root_test3", "multi2", AttrExpect.Undefined, null),
        ("sub/subdir_test1", "repoattr", AttrExpect.True, null),
        ("sub/subdir_test1", "rootattr", AttrExpect.True, null),
        ("sub/subdir_test1", "missingattr", AttrExpect.Undefined, null),
        ("sub/subdir_test1", "subattr", AttrExpect.String, "yes"),
        ("sub/subdir_test1", "negattr", AttrExpect.False, null),
        ("sub/subdir_test1", "another", AttrExpect.Undefined, null),
        ("sub/subdir_test2.txt", "repoattr", AttrExpect.True, null),
        ("sub/subdir_test2.txt", "rootattr", AttrExpect.True, null),
        ("sub/subdir_test2.txt", "missingattr", AttrExpect.Undefined, null),
        ("sub/subdir_test2.txt", "subattr", AttrExpect.String, "yes"),
        ("sub/subdir_test2.txt", "negattr", AttrExpect.False, null),
        ("sub/subdir_test2.txt", "another", AttrExpect.String, "zero"),
        ("sub/subdir_test2.txt", "reposub", AttrExpect.True, null),
        ("sub/sub/subdir.txt", "another", AttrExpect.String, "one"),
        ("sub/sub/subdir.txt", "reposubsub", AttrExpect.True, null),
        ("sub/sub/subdir.txt", "reposub", AttrExpect.Undefined, null),
        ("does-not-exist", "foo", AttrExpect.String, "yes"),
        ("sub/deep/file", "deepdeep", AttrExpect.True, null),
        ("sub/sub/d/no", "test", AttrExpect.String, "a/b/d/*"),
        ("sub/sub/d/yes", "test", AttrExpect.Undefined, null),
    ];

    private void AssertCached()
    {
        var cache = this.Repository!.AttributeCache;

        Assert.True(cache.IsCached(GitAttributeFile.SourceType.File, ".git/info/attributes"));
        Assert.True(cache.IsCached(GitAttributeFile.SourceType.File, ".gitattributes"));
        Assert.True(cache.IsCached(GitAttributeFile.SourceType.File, "sub/.gitattributes"));
    }

    [Fact]
    public void GetOne()
    {
        foreach (var row in GetOneCases)
        {
            var (path, attr, expected, str) = row;
            AttrAssert.Check(expected, str, $"{path} {attr}", this.Repository!.GetAttribute(path, attr));
        }

        this.AssertCached();
    }

    [Fact]
    public void GetOneStartDeep()
    {
        foreach (var row in GetOneCases.Reverse())
        {
            var (path, attr, expected, str) = row;
            AttrAssert.Check(expected, str, $"{path} {attr}", this.Repository!.GetAttribute(path, attr));
        }

        this.AssertCached();
    }

    [Fact]
    public void GetMany()
    {
        string[] names = ["repoattr", "rootattr", "missingattr", "subattr"];
        var values = new GitAttributeValue[4];

        this.Repository!.GetAttributes("root_test1", names, values);

        Assert.True(values[0].IsTrue);
        Assert.True(values[1].IsTrue);
        Assert.True(values[2].IsUnspecified);
        Assert.True(values[3].IsUnspecified);

        this.Repository.GetAttributes("root_test2", names, values);

        Assert.True(values[0].IsTrue);
        Assert.True(values[1].IsFalse);
        Assert.True(values[2].IsUnspecified);
        Assert.True(values[3].IsUnspecified);

        this.Repository.GetAttributes("sub/subdir_test1", names, values);

        Assert.True(values[0].IsTrue);
        Assert.True(values[1].IsTrue);
        Assert.True(values[2].IsUnspecified);
        Assert.Equal("yes", values[3].String);
    }

    [Fact]
    public void ForEach()
    {
        var repo = this.Repository!;

        Assert.Equal(2, repo.EnumerateAttributes("root_test1").Count());

        // repoattr, rootattr, subattr, negattr
        Assert.Equal(4, repo.EnumerateAttributes("sub/subdir_test1").Count());

        // repoattr, rootattr, subattr, reposub, negattr, another
        Assert.Equal(
            ["another", "negattr", "repoattr", "reposub", "rootattr", "subattr"],
            repo.EnumerateAttributes("sub/subdir_test2.txt").Select(a => a.Key).Order(StringComparer.Ordinal));

        // Stopping early is just not enumerating further
        Assert.Equal(2, repo.EnumerateAttributes("sub/subdir_test1").Take(2).Count());
    }

    [Fact]
    public void ManpageExample()
    {
        var repo = this.Repository!;

        Assert.True(repo.GetAttribute("sub/abc", "foo").IsTrue);
        Assert.True(repo.GetAttribute("sub/abc", "bar").IsUnspecified);
        Assert.True(repo.GetAttribute("sub/abc", "baz").IsFalse);
        Assert.Equal("filfre", repo.GetAttribute("sub/abc", "merge").String);
        Assert.True(repo.GetAttribute("sub/abc", "frotz").IsUnspecified);
    }

    private const string Content = "I'm going to be dynamically processed\r\nAnd my line endings...\r\n...are going to be\nnormalized!\r\n";

    private void AssertProperNormalization(GitIndex index, string fileName, string expectedId)
    {
        this.WriteFile(fileName, Content);
        index.AddByPath(fileName);

        Assert.True(index.TryFind(fileName, out int position));
        Assert.Equal(expectedId, index[position].Id.ToString());
    }

    [Fact]
    public void StagingProperlyNormalizesLineEndingsAccordingToGitattributesDirectives()
    {
        var index = this.Repository!.Index;

        this.WriteFile(".gitattributes", "* text=auto\n*.txt text\n*.data binary\n");

        this.AssertProperNormalization(index, "text.txt", "22c74203bace3c2e950278c7ab08da0fca9f4e9b");
        this.AssertProperNormalization(index, "huh.dunno", "22c74203bace3c2e950278c7ab08da0fca9f4e9b");
        this.AssertProperNormalization(index, "binary.data", "66eeff1fcbacf589e6d70aa70edd3fce5be2b37c");
    }

    [Fact]
    public void BareRepoWithIndex()
    {
        string[] names = ["test1", "test2", "test3", "test4"];
        var values = new GitAttributeValue[4];
        var index = this.Repository!.Index;

        this.WriteFile(".gitattributes", "*.txt test1 test2=foobar -test3\ntrial.txt -test1 test2=barfoo !test3 test4\n");
        index.AddByPath(".gitattributes");

        File.Delete(Path.Combine(this.SandboxPath, ".gitattributes"));
        Assert.False(File.Exists(Path.Combine(this.SandboxPath, ".gitattributes")));

        this.Repository.SetBare();

        this.Repository.GetAttributes("file.txt", names, values);

        Assert.True(values[0].IsTrue);
        Assert.Equal("foobar", values[1].String);
        Assert.True(values[2].IsFalse);
        Assert.True(values[3].IsUnspecified);

        this.Repository.GetAttributes("trial.txt", names, values);

        Assert.True(values[0].IsFalse);
        Assert.Equal("barfoo", values[1].String);
        Assert.True(values[2].IsUnspecified);
        Assert.True(values[3].IsTrue);

        this.Repository.GetAttributes("sub/sub/subdir.txt", names, values);

        Assert.True(values[0].IsTrue);
        Assert.Equal("foobar", values[1].String);
        Assert.True(values[2].IsFalse);
        Assert.True(values[3].IsUnspecified);
    }

    [Fact]
    public void InMemoryRepoWithoutIndex()
    {
        var inMemory = GitRepository.WrapObjectDatabase(new GitObjectDatabase(), repositoryOwns: true);
        var values = new GitAttributeValue[1];

        // Attributes can be queried without an index
        inMemory.GetAttributes("fake.txt", ["fake"], values);

        Assert.True(values[0].IsUnspecified);
    }

    [Fact]
    public void SysDir()
    {
        this.WriteFile(Path.Combine(this.SystemDirectory, "gitattributes"), "file merge=foo");

        using var repo = GitRepository.Open(this.SandboxPath);

        Assert.Equal("foo", repo.GetAttribute("file", "merge").String);
    }

    [Fact]
    public void SysDirWithSession()
    {
        this.WriteFile(Path.Combine(this.SystemDirectory, "gitattributes"), "file foo=1 bar=2");

        using var repo = GitRepository.Open(this.SandboxPath);
        var session = new GitAttributeSession(repo);
        var values = new GitAttributeValue[2];

        repo.GetAttributesWithSession(session, default, "file", ["foo", "bar"], values);

        Assert.Equal("1", values[0].String);
        Assert.Equal("2", values[1].String);
    }

    [Fact]
    public void Rewrite()
    {
        var repo = this.Repository!;

        this.WriteFile(".gitattributes", "file.txt foo=first\n");
        Assert.Equal("first", repo.GetAttribute("file.txt", "foo").String);

        this.WriteFile(".gitattributes", "file.txt foo=second\n");
        Assert.Equal("second", repo.GetAttribute("file.txt", "foo").String);

        this.WriteFile(".gitattributes", "file.txt other=value\n");
        Assert.True(repo.GetAttribute("file.txt", "foo").IsUnspecified);
    }

    [Fact]
    public void RewriteSysDir()
    {
        string systemFile = Path.Combine(this.SystemDirectory, "gitattributes");

        using var repo = GitRepository.Open(this.SandboxPath);

        this.WriteFile(systemFile, "file foo=first");
        Assert.Equal("first", repo.GetAttribute("file", "foo").String);

        this.WriteFile(systemFile, "file foo=second");
        Assert.Equal("second", repo.GetAttribute("file", "foo").String);
    }

    [Fact]
    public void Unlink()
    {
        var repo = this.Repository!;

        this.WriteFile(".gitattributes", "file.txt foo=value1\n");
        Assert.Equal("value1", repo.GetAttribute("file.txt", "foo").String);

        File.Delete(Path.Combine(this.SandboxPath, ".gitattributes"));

        Assert.True(repo.GetAttribute("file.txt", "foo").IsUnspecified);
    }
}

/// <summary>
/// Tests attribute macros.
/// </summary>
public class AttributeMacroTests : AttributeSandboxTestBase
{
    [Fact]
    public void Macros()
    {
        this.InitAttributeSandbox("attr");
        var repo = this.Repository!;

        string[] names = ["rootattr", "binary", "diff", "crlf", "merge", "text", "frotz"];
        var values = new GitAttributeValue[7];

        repo.GetAttributes("binfile", names, values, 0);

        Assert.True(values[0].IsTrue);
        Assert.True(values[1].IsTrue);
        Assert.True(values[2].IsFalse);
        Assert.True(values[3].IsFalse);
        Assert.True(values[4].IsFalse);
        Assert.True(values[5].IsFalse);
        Assert.True(values[6].IsUnspecified);

        string[] names2 = ["mymacro", "positive", "negative", "rootattr", "another"];
        values = new GitAttributeValue[5];

        repo.GetAttributes("macro_test", names2, values, 0);

        Assert.True(values[0].IsTrue);
        Assert.True(values[1].IsTrue);
        Assert.True(values[2].IsFalse);
        Assert.True(values[3].IsUnspecified);
        Assert.Equal("77", values[4].String);

        string[] names3 = ["macro2", "multi2", "multi3"];
        values = new GitAttributeValue[3];

        repo.GetAttributes("macro_test", names3, values, 0);

        Assert.True(values[0].IsTrue);
        Assert.True(values[1].IsFalse);
        Assert.Equal("answer", values[2].String);
    }

    [Fact]
    public void BadMacros()
    {
        this.InitAttributeSandbox("attr");

        string[] names = ["rootattr", "positive", "negative", "firstmacro", "secondmacro", "thirdmacro"];
        var values = new GitAttributeValue[6];

        this.Repository!.GetAttributes("macro_bad", names, values, 0);

        // These three only confirm that the "mymacro" rule ran
        Assert.True(values[0].IsUnspecified);
        Assert.True(values[1].IsTrue);
        Assert.True(values[2].IsFalse);

        // Attributes file used by the macro test:
        // [attr]firstmacro -thirdmacro -secondmacro
        // [attr]secondmacro firstmacro -firstmacro
        // [attr]thirdmacro secondmacro=hahaha -firstmacro
        // macro_bad firstmacro secondmacro thirdmacro
        //
        // Expected output: -firstmacro secondmacro="hahaha" thirdmacro
        Assert.True(values[3].IsFalse);
        Assert.Equal("hahaha", values[4].String);
        Assert.True(values[5].IsTrue);
    }

    [Fact]
    public void MacrosInRootWdApply()
    {
        this.InitAttributeSandbox("empty_standard_repo");

        this.WriteFile(".gitattributes", "[attr]customattr key=value\n");
        this.WriteFile("dir/.gitattributes", "file customattr\n");

        Assert.Equal("value", this.Repository!.GetAttribute("dir/file", "key", 0).String);
    }

    [Fact]
    public void ChangingMacroInRootWdUpdatesAttributes()
    {
        this.InitAttributeSandbox("empty_standard_repo");
        var repo = this.Repository!;

        this.WriteFile(".gitattributes", "[attr]customattr key=first\nfile customattr\n");
        Assert.Equal("first", repo.GetAttribute("file", "key", 0).String);

        this.WriteFile(".gitattributes", "[attr]customattr key=second\nfile customattr\n");
        Assert.Equal("second", repo.GetAttribute("file", "key", 0).String);
    }

    [Fact]
    public void MacrosInSubdirDoNotApply()
    {
        this.InitAttributeSandbox("empty_standard_repo");

        this.WriteFile("dir/.gitattributes", "[attr]customattr key=value\nfile customattr\n");

        // Macros in subdirectories are ignored
        Assert.True(this.Repository!.GetAttribute("dir/file", "key", 0).IsUnspecified);
    }

    [Fact]
    public void AddingMacroSucceeds()
    {
        this.InitAttributeSandbox("empty_standard_repo");
        var repo = this.Repository!;

        repo.AddAttributeMacro("macro", "key=value");
        this.WriteFile(".gitattributes", "file.txt macro\n");

        Assert.Equal("value", repo.GetAttribute("file.txt", "key", 0).String);
    }

    [Fact]
    public void AddingBooleanMacrosSucceeds()
    {
        this.InitAttributeSandbox("empty_standard_repo");
        var repo = this.Repository!;

        repo.AddAttributeMacro("macro-pos", "positive");
        repo.AddAttributeMacro("macro-neg", "-negative");
        this.WriteFile(".gitattributes", "file.txt macro-pos macro-neg\n");

        Assert.True(repo.GetAttribute("file.txt", "positive", 0).IsTrue);
        Assert.True(repo.GetAttribute("file.txt", "negative", 0).IsFalse);
    }

    [Fact]
    public void RedefiningMacroSucceeds()
    {
        this.InitAttributeSandbox("empty_standard_repo");
        var repo = this.Repository!;

        repo.AddAttributeMacro("macro", "key=value1");
        repo.AddAttributeMacro("macro", "key=value2");
        this.WriteFile(".gitattributes", "file.txt macro");

        Assert.Equal("value2", repo.GetAttribute("file.txt", "key", 0).String);
    }

    [Fact]
    public void RecursiveMacroResolves()
    {
        this.InitAttributeSandbox("empty_standard_repo");
        var repo = this.Repository!;

        repo.AddAttributeMacro("expandme", "key=value");
        repo.AddAttributeMacro("macro", "expandme");
        this.WriteFile(".gitattributes", "file.txt macro");

        Assert.Equal("value", repo.GetAttribute("file.txt", "key", 0).String);
    }
}

/// <summary>
/// Tests the set, unset and value states of attributes.
/// </summary>
public class AttributeFlagsTests : AttributeSandboxTestBase
{
    private const GitAttributeCheckFlags FileThenIndex = GitAttributeCheckFlags.NoSystem | GitAttributeCheckFlags.FileThenIndex;
    private const GitAttributeCheckFlags IndexThenFile = GitAttributeCheckFlags.NoSystem | GitAttributeCheckFlags.IndexThenFile;

    [Fact]
    public void Bare()
    {
        this.InitAttributeSandbox("testrepo.git");

        Assert.True(this.Repository!.IsBare);
        Assert.True(this.Repository.GetAttribute("README.md", "diff", GitAttributeCheckFlags.NoSystem).IsUnspecified);
    }

    [Fact]
    public void IndexVsWorkdir()
    {
        this.InitAttributeSandbox("attr_index");
        var repo = this.Repository!;

        Assert.False(repo.IsBare);

        // Working directory, then index
        Assert.True(repo.GetAttribute("README.md", "bar", FileThenIndex).IsFalse);
        Assert.Equal("goop", repo.GetAttribute("README.md", "blargh", FileThenIndex).String);
        Assert.True(repo.GetAttribute("README.txt", "foo", FileThenIndex).IsFalse);

        // Index, then working directory
        Assert.True(repo.GetAttribute("README.md", "bar", IndexThenFile).IsTrue);
        Assert.Equal("garble", repo.GetAttribute("README.md", "blargh", IndexThenFile).String);
        Assert.True(repo.GetAttribute("README.txt", "foo", IndexThenFile).IsTrue);
    }

    [Fact]
    public void Subdir()
    {
        this.InitAttributeSandbox("attr_index");
        var repo = this.Repository!;

        // Working directory, then index
        Assert.Equal("1234", repo.GetAttribute("sub/sub/README.md", "bar", FileThenIndex).String);
        Assert.Equal("one", repo.GetAttribute("sub/sub/README.txt", "another", FileThenIndex).String);
        Assert.True(repo.GetAttribute("sub/sub/README.txt", "again", FileThenIndex).IsTrue);
        Assert.Equal("10", repo.GetAttribute("sub/sub/README.txt", "beep", FileThenIndex).String);

        // Index, then working directory
        Assert.Equal("1337", repo.GetAttribute("sub/sub/README.md", "bar", IndexThenFile).String);
        Assert.Equal("one", repo.GetAttribute("sub/sub/README.txt", "another", IndexThenFile).String);
        Assert.True(repo.GetAttribute("sub/sub/README.txt", "again", IndexThenFile).IsTrue);
        Assert.Equal("5", repo.GetAttribute("sub/sub/README.txt", "beep", IndexThenFile).String);
    }

    [Fact]
    public void FromHeadAndCommit()
    {
        // Covers the HEAD and commit sources, with and without a .gitattributes file in the tree.
        this.InitAttributeSandbox("attr_index");
        var repo = this.Repository!;

        var options = new GitAttributeOptions { Flags = GitAttributeCheckFlags.NoSystem | GitAttributeCheckFlags.IndexOnly | GitAttributeCheckFlags.IncludeHead };
        var head = repo.GetHead()!.DirectTarget;

        Assert.True(repo.GetAttribute(in options, "README.md", "bar").IsTrue);

        options.Flags = GitAttributeCheckFlags.NoSystem | GitAttributeCheckFlags.IncludeCommit;
        options.AttributeCommitId = head;

        repo.GetAttribute(in options, "nothing/here", "bar");
    }
}

/// <summary>
/// Compares the attributes with <c>git check-attr --all</c>.
/// </summary>
public class AttributeGitComparisonTests : AttributeSandboxTestBase
{
    [Fact]
    public void GitSeesTheSameAttributes()
    {
        Assert.SkipUnless(GitHttpBackendHandler.IsGitAvailable, "git is not available");

        this.InitAttributeSandbox("attr");

        string[] paths =
        [
            // Not the file whose macros refer to each other: AttributeMacroTests.BadMacros checks that one instead.
            "root_test1", "root_test2", "root_test3", "root_test4.txt", "binfile", "macro_test",
            "does-not-exist", "sub/subdir_test1", "sub/subdir_test2.txt", "sub/sub/subdir.txt", "sub/abc",
            "sub/deep/file", "sub/sub/d/no", "sub/sub/d/yes", "dir/file"
        ];

        foreach (string path in paths)
        {
            var expected = GitCheckAttrAll(this.SandboxPath, path);
            var actual = new SortedDictionary<string, string>(StringComparer.Ordinal);

            foreach (var (name, value) in this.Repository!.EnumerateAttributes(path))
            {
                // git doesn't list unspecified attributes ("!name")
                if (!value.IsUnspecified)
                {
                    actual[name] = value.Type switch
                    {
                        GitAttributeValue.ValueType.True => "set",
                        GitAttributeValue.ValueType.False => "unset",
                        _ => value.String!
                    };
                }
            }

            // The built-in "binary" macro also sets -crlf.
            if (actual.GetValueOrDefault("binary") == "set" && !expected.ContainsKey("crlf"))
            {
                actual.Remove("crlf");
            }

            Assert.True(expected.SequenceEqual(actual), $"{path}: git [{string.Join(", ", expected)}], ours [{string.Join(", ", actual)}]");
        }
    }

    private static SortedDictionary<string, string> GitCheckAttrAll(string workDir, string path)
    {
        var info = new ProcessStartInfo("git", ["check-attr", "--all", "--", path])
        {
            WorkingDirectory = workDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };

        info.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        info.Environment["GIT_CONFIG_GLOBAL"] = "/dev/null";
        info.Environment["XDG_CONFIG_HOME"] = "/nonexistent";
        info.Environment["GIT_ATTR_NOSYSTEM"] = "1";

        using var process = Process.Start(info)!;
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();

        Assert.True(process.ExitCode == 0, process.StandardError.ReadToEnd());

        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);

        foreach (string line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            // "<path>: <attr>: <value>"
            string rest = line[(path.Length + 2)..];
            int separator = rest.IndexOf(": ", StringComparison.Ordinal);

            result[rest[..separator]] = rest[(separator + 2)..];
        }

        return result;
    }
}
