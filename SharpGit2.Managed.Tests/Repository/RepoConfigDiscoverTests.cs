using SharpGit2.Managed.Config;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Remote.Transport;
using SharpGit2.Managed.Tests.Config;

namespace SharpGit2.Managed.Tests.Repo;

/// <summary>
/// Opening the repository's configuration.
/// </summary>
[Collection(SearchPathCollection.Name)]
public sealed class RepoConfigTests : SharpGit2RepositoryTestBase
{
    private readonly string alternate;

    public RepoConfigTests()
    {
        this.CreateSandbox(nameof(RepoConfigTests), null);
        this.FixtureSandbox("empty_standard_repo");
        Directory.Move(Path.Combine(this.SandboxPath, ".gitted"), Path.Combine(this.SandboxPath, ".git"));

        this.alternate = Path.Combine(Path.GetDirectoryName(this.SandboxPath)!, "alternate");
        Directory.CreateDirectory(this.alternate);
    }

    private static void SetSearchPaths(string? global, string? system, string? xdg)
    {
        SystemDirectory.SetDirectories(SystemDirectory.Type.Global, global == null ? [] : [global]);
        SystemDirectory.SetDirectories(SystemDirectory.Type.System, system == null ? [] : [system]);
        SystemDirectory.SetDirectories(SystemDirectory.Type.XDG, xdg == null ? [] : [xdg]);
    }

    protected override void Dispose(bool disposing)
    {
        SystemDirectory.Reset();
        base.Dispose(disposing);
    }

    [Fact]
    public void CanOpenGlobalWhenThereIsNoFile()
    {
        SetSearchPaths(this.alternate, this.alternate, this.alternate);

        using var repo = GitRepository.Open(this.SandboxPath);
        using var global = repo.Config.OpenLevel(GitConfigLevel.Global);

        global.Set("test.set", "42");
    }

    // A search path list with an empty entry, then "dummy" (relative to the test's directory).
    // The search paths are a list here, and "dummy" is a folder without a .gitconfig under the sandbox, so writing
    // to the global level creates its file there.
    [Fact]
    public void CanOpenMissingGlobalWithSeparators()
    {
        string dummy = Path.Combine(this.alternate, "dummy");
        Directory.CreateDirectory(dummy);
        string[] paths = ["", dummy];

        SystemDirectory.SetDirectories(SystemDirectory.Type.Global, paths);
        SystemDirectory.SetDirectories(SystemDirectory.Type.System, paths);
        SystemDirectory.SetDirectories(SystemDirectory.Type.XDG, paths);

        using var repo = GitRepository.Open(this.SandboxPath);
        using var global = repo.Config.OpenLevel(GitConfigLevel.Global);

        global.Set("test.set", "42");
    }

    private int Abbrev()
    {
        using var repo = GitRepository.Open(this.SandboxPath);

        return repo.ConfigMapLookup(GitConfigMapItem.Abbrev);
    }

    [Fact]
    public void ReadWithNoConfigsAtAll()
    {
        string localConfig = Path.Combine(this.SandboxPath, ".git", "config");
        SetSearchPaths(this.alternate, this.alternate, this.alternate);

        // with none
        File.Delete(localConfig);
        Assert.Equal(GitConfigMapValues.AbbrevDefault, this.Abbrev());

        // with no local config, just system
        SystemDirectory.Reset();
        string one = Path.Combine(this.alternate, "1");
        Directory.CreateDirectory(one);
        File.WriteAllText(Path.Combine(one, "gitconfig"), "[core]\n\tabbrev = 10\n");
        SetSearchPaths(this.alternate, one, this.alternate);
        Assert.Equal(10, this.Abbrev());

        // with just xdg + system
        string two = Path.Combine(this.alternate, "2");
        Directory.CreateDirectory(two);
        File.WriteAllText(Path.Combine(two, "config"), "[core]\n\tabbrev = 20\n");
        SetSearchPaths(this.alternate, one, two);
        Assert.Equal(20, this.Abbrev());

        // with global + xdg + system
        string three = Path.Combine(this.alternate, "3");
        Directory.CreateDirectory(three);
        File.WriteAllText(Path.Combine(three, ".gitconfig"), "[core]\n\tabbrev = 30\n");
        SetSearchPaths(three, one, two);
        Assert.Equal(30, this.Abbrev());

        // with all configs
        File.WriteAllText(localConfig, "[core]\n\tabbrev = 40\n");
        Assert.Equal(40, this.Abbrev());

        // with all configs, then the files deleted while the repository is open: the values were read already
        using (var repo = GitRepository.Open(this.SandboxPath))
        {
            Assert.Equal(40, repo.ConfigMapLookup(GitConfigMapItem.Abbrev));

            File.Delete(localConfig);
            File.Delete(Path.Combine(one, "gitconfig"));
            File.Delete(Path.Combine(two, "config"));
            File.Delete(Path.Combine(three, ".gitconfig"));

            Assert.Equal(40, repo.ConfigMapLookup(GitConfigMapItem.Abbrev));
        }

        // reopen
        Assert.Equal(7, this.Abbrev());

        Assert.False(File.Exists(localConfig));
        Assert.False(File.Exists(Path.Combine(three, ".gitconfig")));
    }
}

/// <summary>
/// Discovering repositories (<see cref="GitRepository.Discover"/>). A missing repository is a
/// <see cref="GitRepositoryNotFoundException"/>, as for <see cref="GitRepository.Open(string)"/>. The paths are
/// absolute, under a temporary folder.
/// </summary>
public sealed class RepoDiscoverTests : SharpGit2RepositoryTestBase
{
    private readonly string tempRepo;
    private readonly string discover;
    private readonly string subRepository;
    private readonly string subRepositoryGitDir;
    private readonly string subRepositorySub;
    private readonly string subRepositorySubSub;
    private readonly string subRepositorySubSubSub;
    private readonly string alternate;
    private readonly string alternateSub;
    private readonly string alternateSubSub;
    private readonly string alternateSubSubSub;
    private readonly string malformed1;
    private readonly string malformed2;
    private readonly string malformed3;
    private readonly string notFound;
    private string ceilingDirs;

    public RepoDiscoverTests()
    {
        this.CreateSandbox(nameof(RepoDiscoverTests), null);

        this.tempRepo = Path.Combine(this.SandboxPath, "temprepo");
        this.discover = Path.Combine(this.tempRepo, "discover.git");
        this.subRepository = Path.Combine(this.discover, "sub_repo");
        this.subRepositoryGitDir = Path.Combine(this.subRepository, ".git");
        this.subRepositorySub = Path.Combine(this.subRepository, "sub");
        this.subRepositorySubSub = Path.Combine(this.subRepositorySub, "subsub");
        this.subRepositorySubSubSub = Path.Combine(this.subRepositorySubSub, "subsubsub");
        this.alternate = Path.Combine(this.discover, "alternate_sub_repo");
        this.alternateSub = Path.Combine(this.alternate, "sub");
        this.alternateSubSub = Path.Combine(this.alternateSub, "subsub");
        this.alternateSubSubSub = Path.Combine(this.alternateSubSub, "subsubsub");
        this.malformed1 = Path.Combine(this.discover, "alternate_malformed_repo1");
        this.malformed2 = Path.Combine(this.discover, "alternate_malformed_repo2");
        this.malformed3 = Path.Combine(this.discover, "alternate_malformed_repo3");
        this.notFound = Path.Combine(this.discover, "alternate_not_found_repo");

        Directory.CreateDirectory(this.discover);
        this.ceilingDirs = AsDir(this.tempRepo);

        GitRepository.InitRepository(this.discover, true).Dispose();
        GitRepository.InitRepository(this.subRepository, false).Dispose();
        Directory.CreateDirectory(this.subRepositorySubSubSub);

        Directory.CreateDirectory(this.alternateSubSubSub);
        WriteFile(Path.Combine(this.alternate, ".git"), "gitdir: ../sub_repo/.git");
        WriteFile(Path.Combine(this.alternateSubSub, ".git"), "gitdir: ../../../sub_repo/.git");
        WriteFile(Path.Combine(this.alternateSubSubSub, ".git"), "gitdir: ../../../../");

        WriteFile(Path.Combine(this.malformed1, ".git"), "Anything but not gitdir:");
        WriteFile(Path.Combine(this.malformed2, ".git"), "gitdir:");
        WriteFile(Path.Combine(this.malformed3, ".git"), "gitdir: \n\n\n");
        WriteFile(Path.Combine(this.notFound, ".git"), "gitdir: a_repository_that_surely_does_not_exist");
    }

    private static void WriteFile(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private static string AsDir(string path) => Path.GetFullPath(path).TrimEnd('/') + "/";

    // Adds a ceiling directory
    private void AppendCeilingDir(string path) => this.ceilingDirs += Path.PathSeparator + AsDir(path);

    // Checks that discovery finds the repository
    private void EnsureRepositoryDiscover(string startPath, string expected)
    {
        Assert.Equal(AsDir(new DirectoryInfo(expected).ResolveLinkTarget(true)?.FullName ?? expected), GitRepository.Discover(startPath, true, this.ceilingDirs));
    }

    private static void AssertNotFound(string startPath, string? ceiling) =>
        Assert.Throws<GitRepositoryNotFoundException>(() => GitRepository.Discover(startPath, false, ceiling));

    [Fact]
    public void DiscoveringRepoWithExactPathSucceeds()
    {
        Assert.NotNull(GitRepository.Discover(this.discover, false, this.ceilingDirs));
        Assert.NotNull(GitRepository.Discover(this.subRepository, false, this.ceilingDirs));
    }

    [Fact]
    public void DiscoveringNonexistentDirFails()
    {
        AssertNotFound(this.discover + "-nonexistent", null);
    }

    [Fact]
    public void DiscoveringRepoWithSubdirectorySucceeds()
    {
        this.EnsureRepositoryDiscover(this.subRepositorySub, this.subRepositoryGitDir);
        this.EnsureRepositoryDiscover(this.subRepositorySubSub, this.subRepositoryGitDir);
        this.EnsureRepositoryDiscover(this.subRepositorySubSubSub, this.subRepositoryGitDir);
    }

    [Fact]
    public void DiscoveringRepositoryWithAlternativeGitdirSucceeds()
    {
        this.EnsureRepositoryDiscover(this.alternate, this.subRepositoryGitDir);
        this.EnsureRepositoryDiscover(this.alternateSub, this.subRepositoryGitDir);
        this.EnsureRepositoryDiscover(this.alternateSubSub, this.subRepositoryGitDir);
        this.EnsureRepositoryDiscover(this.alternateSubSubSub, this.discover);
    }

    [Fact]
    public void DiscoveringRepositoryWithMalformedAlternativeGitdirFails()
    {
        Assert.ThrowsAny<Exception>(() => GitRepository.Discover(this.malformed1, false, this.ceilingDirs));
        Assert.ThrowsAny<Exception>(() => GitRepository.Discover(this.malformed2, false, this.ceilingDirs));
        Assert.ThrowsAny<Exception>(() => GitRepository.Discover(this.malformed3, false, this.ceilingDirs));

        // The path doesn't exist
        AssertNotFound(this.notFound, this.ceilingDirs);
    }

    [Fact]
    public void DiscoveringRepositoryWithCeiling()
    {
        this.AppendCeilingDir(this.subRepositorySub);

        // a ceiling directory can't prevent the starting directory from being checked
        this.EnsureRepositoryDiscover(this.subRepository, this.subRepositoryGitDir);

        this.EnsureRepositoryDiscover(this.subRepositorySub, this.subRepositoryGitDir);
        AssertNotFound(this.subRepositorySubSub, this.ceilingDirs);
        AssertNotFound(this.subRepositorySubSubSub, this.ceilingDirs);
    }

    [Fact]
    public void OtherCeiling()
    {
        this.AppendCeilingDir(this.subRepository);

        this.EnsureRepositoryDiscover(this.subRepository, this.subRepositoryGitDir);

        AssertNotFound(this.subRepositorySub, this.ceilingDirs);
        AssertNotFound(this.subRepositorySubSub, this.ceilingDirs);
        AssertNotFound(this.subRepositorySubSubSub, this.ceilingDirs);
    }

    [Fact]
    public void CeilingShouldNotAffectGitdirRedirection()
    {
        this.AppendCeilingDir(this.subRepository);

        this.EnsureRepositoryDiscover(this.alternate, this.subRepositoryGitDir);
        this.EnsureRepositoryDiscover(this.alternateSub, this.subRepositoryGitDir);
        this.EnsureRepositoryDiscover(this.alternateSubSub, this.subRepositoryGitDir);
        this.EnsureRepositoryDiscover(this.alternateSubSubSub, this.discover);
    }

    [Fact]
    public void DiscoveryStartingAtFileSucceeds()
    {
        string file = Path.Combine(this.subRepository, "file");
        File.WriteAllBytes(file, []);

        this.EnsureRepositoryDiscover(file, this.subRepositoryGitDir);
    }

    [FactOnWin32]
    public void DiscoveryStartingAtSystemRootCausesNoHang()
    {
        AssertNotFound("C:/", null);
        AssertNotFound("//localhost/", null);
    }
}

/// <summary>
/// Search paths from the environment. The paths are computed once, and there's no recomputing them or
/// <c>$PATH</c> substitution in a search path, so only the cases that don't need those are here.
/// </summary>
[Collection(SearchPathCollection.Name)]
public class CoreEnvTests
{
    [Fact(Skip = "The search paths aren't computed again from HOME (no git_sysdir_set(GIT_SYSDIR_GLOBAL, NULL))")]
    public void FindsGlobalFilesInHome()
    {
    }

    [Fact]
    public void NonexistentFilesAreNotFound()
    {
        Assert.Null(SystemDirectory.FindGlobalFile("nonexistentfile", false));
        Assert.Null(SystemDirectory.FindSystemFile("nonexistentfile", false));
    }

    [Fact(Skip = "\"$PATH\" in a search path isn't substituted (GIT_OPT_SET_SEARCH_PATH)")]
    public void SearchPathWithPathSubstitution()
    {
    }

    [Fact(Skip = "\"$PATH\" in a search path isn't substituted (GIT_OPT_SET_SEARCH_PATH)")]
    public void Substitution()
    {
    }
}

/// <summary>
/// Path length validation (<see cref="GitPath.ValidatePathLength"/>).
/// </summary>
public class PathValidateTests : SharpGit2RepositoryTestBase
{
    // Long paths: a root, then 25 folders of 9 characters (or 24 of them and one folder of 9 non-ASCII characters),
    // then a file name
    private static string Long(char separator, string root, string last, int folders = 25) =>
        root + string.Concat(Enumerable.Repeat("aaaaaaaaa" + separator, folders)) + last;

    private static readonly string Cents = new('\u00a2', 9);

    [Fact]
    public void Length()
    {
        foreach (string path in (string[])["/foo/bar", "C:\\Foo\\Bar", "\\\\?\\C:\\Foo\\Bar", "\\\\?\\UNC\\server\\C$\\folder"])
        {
            GitPath.ValidatePathLength(null, path);
        }

        string cents260 = Long('\\', "C:\\", Cents + "\\260.txt", 24);
        string centsLong = Long('\\', "C:\\", Cents + "\\long.txt", 24);

        if (OperatingSystem.IsWindows())
        {
            // In the absence of a repository configuration, 259 character paths succeed, and 260 or more fail
            GitPath.ValidatePathLength(null, Long('\\', "C:\\", "ok.txt"));
            GitPath.ValidatePathLength(null, Long('\\', "C:\\", "260.txt"));
            Assert.Throws<GitFileSystemException>(() => GitPath.ValidatePathLength(null, Long('\\', "C:\\", "longer_than_260.txt")));

            // characters are counted, not bytes
            GitPath.ValidatePathLength(null, cents260);
            Assert.Throws<GitFileSystemException>(() => GitPath.ValidatePathLength(null, centsLong));
        }
        else
        {
            GitPath.ValidatePathLength(null, Long('/', "/c/", "ok.txt"));
            GitPath.ValidatePathLength(null, Long('/', "/c/", "260.txt"));
            GitPath.ValidatePathLength(null, Long('/', "/c/", "longer_than_260.txt"));
            GitPath.ValidatePathLength(null, cents260);
            GitPath.ValidatePathLength(null, centsLong);
        }
    }

    [FactOnWin32]
    public void LengthWithCoreLongPath()
    {
        this.InitSandbox(nameof(PathValidateTests), null, "empty_bare.git");
        var repo = this.Repository!;
        string path = Long('/', "/c/", "longer_than_260.txt");

        // fails by default
        Assert.Throws<GitFileSystemException>(() => GitPath.ValidatePathLength(repo, path));

        // core.longpaths explicitly on
        repo.Config.Set("core.longpaths", true);
        GitPath.ValidatePathLength(repo, path);

        // core.longpaths explicitly off
        repo.Config.Set("core.longpaths", false);
        Assert.Throws<GitFileSystemException>(() => GitPath.ValidatePathLength(repo, path));
    }
}

/// <summary>
/// The user agent. <see cref="GitOptions.UserAgent"/> and <see cref="GitOptions.UserAgentProduct"/> are
/// <see langword="null"/> for the defaults, which are applied where the header is made
/// (<c>GitSmartHttpSubTransport.UserAgent</c>): "git/2.0" and "SharpGit2".
/// </summary>
public class UserAgentTests
{
    private sealed class Overrides : GitOptions.IOverride
    {
        public string? UserAgent { get; init; }
        public string? UserAgentProduct { get; init; }
    }

    [Fact]
    public void GetDefault()
    {
        Assert.Null(GitOptions.UserAgent);
        Assert.Null(GitOptions.UserAgentProduct);

        Assert.Equal("git/2.0 (SharpGit2)", GitSmartHttpSubTransport.UserAgent);
    }

    [Fact]
    public void Set()
    {
        try
        {
            GitOptions.OverrideForThread(new Overrides { UserAgent = "foo bar 4.24" });
            Assert.Equal("foo bar 4.24", GitOptions.UserAgent);
            Assert.Equal("git/2.0 (foo bar 4.24)", GitSmartHttpSubTransport.UserAgent);

            GitOptions.OverrideForThread(new Overrides { UserAgent = "foo bar 4.24", UserAgentProduct = "baz/2.2.3" });
            Assert.Equal("baz/2.2.3 (foo bar 4.24)", GitSmartHttpSubTransport.UserAgent);

            // empty values: no comment, and no header at all without a product
            GitOptions.OverrideForThread(new Overrides { UserAgent = "", UserAgentProduct = "baz/2.2.3" });
            Assert.Equal("baz/2.2.3", GitSmartHttpSubTransport.UserAgent);

            GitOptions.OverrideForThread(new Overrides { UserAgent = "", UserAgentProduct = "" });
            Assert.Equal("", GitOptions.UserAgent);
            Assert.Equal("", GitOptions.UserAgentProduct);
            Assert.Null(GitSmartHttpSubTransport.UserAgent);
        }
        finally
        {
            // back to the defaults
            GitOptions.OverrideForThread(null);
        }

        Assert.Equal("git/2.0 (SharpGit2)", GitSmartHttpSubTransport.UserAgent);
    }
}
