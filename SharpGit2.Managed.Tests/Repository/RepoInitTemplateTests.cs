using Mono.Unix.Native;

using SharpGit2.Managed.Config;
using SharpGit2.Managed.Tests.Config;

namespace SharpGit2.Managed.Tests.Repo;

/// <summary>
/// Repository templates when initializing. In the serialized collection: some tests set the global search path,
/// and the modes depend on the umask.
/// </summary>
[Collection(SearchPathCollection.Name)]
public sealed class RepoTemplateTests : SharpGit2RepositoryTestBase
{
    // The shared group setting
    private const UnixFileMode SharedGroup = (UnixFileMode)0x5FD; // 02775

    private readonly string root;
    private readonly FilePermissions umask;
    private FakeSearchPaths? searchPaths;

    public RepoTemplateTests()
    {
        this.CreateSandbox(nameof(RepoTemplateTests), null);
        this.root = this.SandboxPath;

        this.umask = Syscall.umask(FilePermissions.S_IWGRP | FilePermissions.S_IWOTH);
        Syscall.umask(this.umask);
    }

    protected override void Dispose(bool disposing)
    {
        this.searchPaths?.Dispose();
        base.Dispose(disposing);
    }

    private string P(string relative) => Path.Combine(this.root, relative);

    // Creates the template files
    private string SetupTemplates(string name, bool setupGlobally)
    {
        string templates = P(name);
        FileSystemCopy(Fixture("template"), templates);

        // link.sample is a symlink to update.sample, where the file system supports symlinks
        string link = Path.Combine(templates, "hooks", "link.sample");
        if (OperatingSystem.IsWindows())
        {
            File.WriteAllText(link, "#!/bin/sh\necho hello, world\n");
        }
        else
        {
            File.CreateSymbolicLink(link, "update.sample");
        }

        // a file starting with a dot
        File.WriteAllText(Path.Combine(templates, "hooks", ".dotfile"), "something\n");

        if (setupGlobally)
        {
            string global = P("tmp_global_path");
            Directory.CreateDirectory(global);
            File.WriteAllText(Path.Combine(global, ".gitconfig"), $"[init]\n\ttemplatedir = {templates}\n");
            this.searchPaths = new FakeSearchPaths(global);
        }

        return templates;
    }

    private GitRepository SetupRepo(string name, GitRepositoryInitOptions options)
    {
        return this.Repository = GitRepository.InitRepository(P(name), in options);
    }

    private static bool CoreFileMode(GitRepository repo) => repo.Config.GetBoolean("core.filemode") ?? false;

    // Asserts that the hooks match the templates
    private void AssertHooksMatch(string templateDir, string repoDir, string hookPath, bool coreFileMode)
    {
        string expectedPath = Path.Combine(templateDir, hookPath);
        string actualPath = Path.Combine(repoDir, hookPath);

        Assert.True(Syscall.lstat(expectedPath, out var expected) == 0, expectedPath);
        Assert.True(Syscall.lstat(actualPath, out var actual) == 0, actualPath);

        Assert.Equal(expected.st_size, actual.st_size);

        if ((expected.st_mode & FilePermissions.S_IFMT) != FilePermissions.S_IFLNK)
        {
            // Files get 0666, less the umask; executables keep their x bits
            var forWrite = (expected.st_mode & FilePermissions.S_IXUSR) != 0 ? (FilePermissions)0x1FF : (FilePermissions)0x1B6;
            uint expectedMode = (uint)((expected.st_mode & FilePermissions.S_IFMT) | (forWrite & ~this.umask));
            uint actualMode = (uint)actual.st_mode;

            if (!coreFileMode)
            {
                expectedMode &= ~0x7Fu; // without core.filemode, the execute bit and the group and other bits are ignored
                actualMode &= ~0x7Fu;
            }

            Assert.Equal(Convert.ToString(expectedMode, 8), Convert.ToString(actualMode, 8));
        }
    }

    // Asserts that a file mode is as expected
    private static void AssertModeSeemsOkay(string @base, string path, uint expectMode, bool expectSetgid, bool coreFileMode)
    {
        Assert.Equal(0, Syscall.lstat(Path.Combine(@base, path), out var st));
        uint mode = (uint)st.st_mode;

        if (!coreFileMode)
        {
            expectMode &= ~0x7Fu;
            mode &= ~0x7Fu;
            expectSetgid = false;
        }

        Assert.Equal(expectSetgid, (mode & 0x400) != 0); // setgid bit
        Assert.Equal((expectMode & 0x40) != 0, (mode & 0x40) != 0); // owner execute bit
        Assert.Equal(Convert.ToString(expectMode & 0xF000, 8), Convert.ToString(mode & 0xF000, 8)); // file type bits
    }

    // Asserts that the templates were written as expected
    private void ValidateTemplates(GitRepository repo, string templatePath)
    {
        Assert.Equal(
            File.ReadAllText(Path.Combine(templatePath, "description")),
            File.ReadAllText(Path.Combine(repo.RepositoryPath!, "description")));

        bool fileMode = CoreFileMode(repo);

        this.AssertHooksMatch(templatePath, repo.RepositoryPath, "hooks/update.sample", fileMode);
        this.AssertHooksMatch(templatePath, repo.RepositoryPath, "hooks/link.sample", fileMode);
        this.AssertHooksMatch(templatePath, repo.RepositoryPath, "hooks/.dotfile", fileMode);
    }

    private const GitRepositoryInitFlags ExternalBare =
        GitRepositoryInitFlags.MakePath | GitRepositoryInitFlags.Bare | GitRepositoryInitFlags.ExternalTemplate;

    [FactOnUnix]
    public void ExternalTemplatesSpecifiedInOptions()
    {
        string templates = this.SetupTemplates("template", false);
        var repo = this.SetupRepo("templated.git", new GitRepositoryInitOptions { Flags = ExternalBare, TemplatePath = templates });

        this.ValidateTemplates(repo, templates);
    }

    [FactOnUnix]
    public void ExternalTemplatesSpecifiedInConfig()
    {
        string templates = this.SetupTemplates("template", true);
        var repo = this.SetupRepo("templated.git", new GitRepositoryInitOptions { Flags = ExternalBare });

        this.ValidateTemplates(repo, templates);
    }

    [FactOnUnix]
    public void ExternalTemplatesWithLeadingDot()
    {
        string templates = this.SetupTemplates(".template_with_leading_dot", true);
        var repo = this.SetupRepo("templated.git", new GitRepositoryInitOptions { Flags = ExternalBare });

        this.ValidateTemplates(repo, templates);
    }

    [FactOnUnix]
    public void ExtendedWithTemplateAndSharedMode()
    {
        string templates = this.SetupTemplates("template", false);
        var repo = this.SetupRepo("init_shared_from_tpl", new GitRepositoryInitOptions
        {
            Flags = GitRepositoryInitFlags.MakePath,
            TemplatePath = templates,
            Mode = SharedGroup,
        });

        bool fileMode = CoreFileMode(repo);
        string repoPath = repo.RepositoryPath!;

        AssertModeSeemsOkay(repoPath, "hooks", 0x4000 | (uint)SharedGroup, true, fileMode);
        AssertModeSeemsOkay(repoPath, "info", 0x4000 | (uint)SharedGroup, true, fileMode);
        AssertModeSeemsOkay(repoPath, "description", 0x81A4, false, fileMode);

        this.ValidateTemplates(repo, templates);
    }

    [Fact]
    public void TemplatedHeadIsUsed()
    {
        string templates = this.SetupTemplates("template", true);
        File.WriteAllText(Path.Combine(templates, "HEAD"), "foobar\n");

        this.SetupRepo("repo", new GitRepositoryInitOptions { Flags = GitRepositoryInitFlags.MakePath | GitRepositoryInitFlags.ExternalTemplate });

        Assert.Equal("foobar\n", File.ReadAllText(P("repo/.git/HEAD")));
    }

    [Fact]
    public void InitialHeadOptionOverridesTemplateHead()
    {
        string templates = this.SetupTemplates("template", true);
        File.WriteAllText(Path.Combine(templates, "HEAD"), "foobar\n");

        this.SetupRepo("repo", new GitRepositoryInitOptions
        {
            Flags = GitRepositoryInitFlags.MakePath | GitRepositoryInitFlags.ExternalTemplate,
            InitialHead = "manual",
        });

        Assert.Equal("ref: refs/heads/manual\n", File.ReadAllText(P("repo/.git/HEAD")));
    }

    [Fact]
    public void EmptyTemplatePath()
    {
        this.SetupRepo("foo", new GitRepositoryInitOptions
        {
            Flags = GitRepositoryInitFlags.MakePath | GitRepositoryInitFlags.ExternalTemplate,
            TemplatePath = "",
        });
    }

    [Fact]
    public void NonexistentTemplatePath()
    {
        this.SetupRepo("bar", new GitRepositoryInitOptions
        {
            Flags = GitRepositoryInitFlags.MakePath | GitRepositoryInitFlags.ExternalTemplate,
            TemplatePath = "/tmp/path/that/does/not/exist/for/libgit2/test",
        });
    }
}

/// <summary>
/// The repository initialization cases that <see cref="RepositoryInitTests"/> doesn't cover. Relative paths are
/// under the sandbox here.
/// </summary>
[Collection(SearchPathCollection.Name)]
public sealed class RepoInitTests : SharpGit2RepositoryTestBase
{
    private readonly string root;
    private FakeSearchPaths? searchPaths;

    public RepoInitTests()
    {
        this.CreateSandbox(nameof(RepoInitTests), null);
        this.root = this.SandboxPath;
    }

    protected override void Dispose(bool disposing)
    {
        this.searchPaths?.Dispose();
        base.Dispose(disposing);
    }

    private string P(string relative) => Path.Combine(this.root, relative);

    // Points the global configuration at an empty file in the sandbox.
    private void CreateTmpGlobalConfig(string key, string value)
    {
        string global = P("tmp_global_path");
        Directory.CreateDirectory(global);

        int dot = key.LastIndexOf('.');
        File.WriteAllText(Path.Combine(global, ".gitconfig"), $"[{key[..dot]}]\n\t{key[(dot + 1)..]} = {value}\n");

        this.searchPaths = new FakeSearchPaths(global);
    }

    // Ensures the repository was initialized
    private void EnsureRepositoryInit(string workingDirectory, bool isBare, string expectedPathRepository, string? expectedWorkingDirectory)
    {
        Assert.False(Directory.Exists(P(workingDirectory)));

        var repo = this.Repository = GitRepository.InitRepository(P(workingDirectory), isBare);

        if (repo.WorkingDirectory != null || expectedWorkingDirectory != null)
        {
            Assert.EndsWith(expectedWorkingDirectory!, repo.WorkingDirectory);
        }

        Assert.EndsWith(expectedPathRepository, repo.RepositoryPath);
        Assert.Equal(isBare, repo.IsBare);

        if (OperatingSystem.IsWindows() && !isBare)
        {
            Assert.True((File.GetAttributes(repo.RepositoryPath!) & FileAttributes.Hidden) != 0);
        }

        Assert.True(repo.IsEmpty());
    }

    // Standard repositories, with and without a trailing slash in the path
    [Theory]
    [InlineData("testrepo/")]
    [InlineData("testrepo")]
    public void StandardRepo(string path) => this.EnsureRepositoryInit(path, false, "testrepo/.git/", "testrepo/");

    // Bare repositories, with and without a trailing slash in the path
    [Theory]
    [InlineData("testrepo.git/")]
    [InlineData("testrepo.git")]
    public void BareRepo(string path) => this.EnsureRepositoryInit(path, true, "testrepo.git/", null);

    [Fact]
    public void BareRepoEscapingCurrentWorkdir()
    {
        string pathRepository = P("a/b/c");
        Directory.CreateDirectory(pathRepository);

        string previous = Environment.CurrentDirectory;
        Environment.CurrentDirectory = pathRepository;

        try
        {
            // Initializes a bare repository at a relative path that escapes the current working directory
            using (var repo = GitRepository.InitRepository("../d/e.git", true))
            {
                Assert.EndsWith("/a/b/d/e.git/", repo.RepositoryPath);
            }

            // and open it the same way
            using var opened = GitRepository.Open("../d/e.git");
        }
        finally
        {
            Environment.CurrentDirectory = previous;
        }
    }

    [Fact]
    public void ReinitBareRepo()
    {
        GitRepository.InitRepository(P("reinit.git"), true).Dispose();
        GitRepository.InitRepository(P("reinit.git"), true).Dispose();
    }

    [Fact]
    public void ReinitNondefaultVersion()
    {
        using (var repo = GitRepository.InitRepository(P("reinit.git"), true))
        {
            // a supported but not default version
            repo.Config.Set("core.repositoryformatversion", "1");
        }

        using var reinit = GitRepository.InitRepository(P("reinit.git"), true);
        Assert.Equal(1, reinit.Config.GetInt32("core.repositoryformatversion"));
    }

    [Fact]
    public void ReinitUnsupportedVersion()
    {
        using (var repo = GitRepository.InitRepository(P("reinit.git"), true))
        {
            // as if made by a too new version of git
            repo.Config.Set("core.repositoryformatversion", "42");
        }

        Assert.ThrowsAny<GitException>(() => GitRepository.InitRepository(P("reinit.git"), true).Dispose());
    }

    [Fact]
    public void AdditionalTemplates()
    {
        this.EnsureRepositoryInit("tester", false, "tester/.git/", "tester/");
        string gitDir = this.Repository!.RepositoryPath!;

        Assert.True(File.Exists(Path.Combine(gitDir, "description")));
        Assert.True(File.Exists(Path.Combine(gitDir, "info/exclude")));
        Assert.True(Directory.Exists(Path.Combine(gitDir, "hooks")));
    }

    // Asserts a config entry set on init, by repository type; null means the entry is missing
    private void AssertConfigEntryOnInitByType(string key, bool? expected, bool isBare)
    {
        string repoPath = P(isBare ? "config_entry/test.bare.git" : "config_entry/test.non.bare.git");

        using var repo = GitRepository.InitRepository(repoPath, isBare);

        Assert.Equal(expected, repo.Config.GetBoolean(key));
    }

    private void AssertConfigEntryOnInit(string key, bool? expected)
    {
        this.AssertConfigEntryOnInitByType(key, expected, true);
        this.AssertConfigEntryOnInitByType(key, expected, false);
    }

    private static bool IsChmodSupported => !OperatingSystem.IsWindows();

    [Fact]
    public void DetectFileMode() => this.AssertConfigEntryOnInit("core.filemode", IsChmodSupported);

    [Fact]
    public void DetectIgnoreCase()
    {
        File.WriteAllText(P("testCAPS"), "whatever\n");
        bool foundWithoutMatch = File.Exists(P("Testcaps"));
        File.Delete(P("testCAPS"));

        this.AssertConfigEntryOnInit("core.ignorecase", foundWithoutMatch ? true : null);
    }

    [FactOnWin32]
    public void SymlinksWin32EnabledByGlobalConfig()
    {
        this.CreateTmpGlobalConfig("core.symlinks", "true");

        using var repo = GitRepository.InitRepository(P("config_entry/test.non.bare.git"), false);

        // core.symlinks remains set, through the global config
        Assert.True(repo.Config.GetBoolean("core.symlinks"));

        // and the repository's config doesn't set it
        using var local = repo.Config.OpenLevel(GitConfigLevel.Local);
        Assert.Null(local.GetBoolean("core.symlinks"));
    }

    [FactOnWin32]
    public void SymlinksWin32OffByDefault() => this.AssertConfigEntryOnInit("core.symlinks", false);

    [FactOnUnix]
    public void SymlinksPosixDetected() => this.AssertConfigEntryOnInit("core.symlinks", null);

    // See RepositoryInitTests.DetectPrecomposeUnicodeRequired

    [Fact]
    public void ReinitDoesNotOverwriteIgnoreCase()
    {
        using (var repo = GitRepository.InitRepository(P("not.overwrite.git"), true))
        {
            // something unlikely
            repo.Config.Set("core.ignorecase", 42);
        }

        using var reinit = GitRepository.InitRepository(P("not.overwrite.git"), true);
        Assert.Equal(42, reinit.Config.GetInt32("core.ignorecase"));
    }

    [Fact]
    public void ReinitOverwritesFileMode()
    {
        bool expected = IsChmodSupported;

        using (var repo = GitRepository.InitRepository(P("overwrite.git"), true))
        {
            repo.Config.Set("core.filemode", !expected);
        }

        using var reinit = GitRepository.InitRepository(P("overwrite.git"), true);
        Assert.Equal(expected, reinit.Config.GetBoolean("core.filemode"));
    }

    // logAllRefUpdates depends on the type of repository
    [Fact]
    public void SetsLogAllRefUpdatesAccordingToTypeOfRepository()
    {
        this.AssertConfigEntryOnInitByType("core.logallrefupdates", null, true);
        this.AssertConfigEntryOnInitByType("core.logallrefupdates", true, false);
    }

    [Fact]
    public void Extended0()
    {
        // without MKDIR this fails
        Assert.ThrowsAny<Exception>(() => GitRepository.InitRepository(P("extended"), new GitRepositoryInitOptions()).Dispose());

        // with the directory made first, it succeeds
        Directory.CreateDirectory(P("extended"));
        using var repo = GitRepository.InitRepository(P("extended"), new GitRepositoryInitOptions());

        Assert.EndsWith("/extended/", repo.WorkingDirectory);
        Assert.EndsWith("/extended/.git/", repo.RepositoryPath);
        Assert.False(repo.IsBare);
        Assert.True(repo.IsEmpty());
    }

    [Fact]
    public void Extended1()
    {
        var options = new GitRepositoryInitOptions
        {
            Flags = GitRepositoryInitFlags.MakePath,
            Mode = (UnixFileMode)0x5FD, // the shared group mode
            WorkingDirectoryPath = "../c_wd",
            Description = "Awesomest test repository evah",
            InitialHead = "development",
            OriginUrl = "https://github.com/libgit2/libgit2.git",
        };

        using var repo = GitRepository.InitRepository(P("root/b/c.git"), in options);

        Assert.EndsWith("/c_wd/", repo.WorkingDirectory);
        Assert.EndsWith("/c.git/", repo.RepositoryPath);
        Assert.True(File.Exists(P("root/b/c_wd/.git")));
        Assert.False(repo.IsBare);

        // not empty, because HEAD is set to "development"
        Assert.False(repo.IsEmpty());

        Assert.True(Directory.Exists(repo.RepositoryPath));

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(0, Syscall.lstat(repo.RepositoryPath, out var st));
            Assert.True((st.st_mode & FilePermissions.S_ISGID) != 0);
        }

        var head = repo.References.Lookup("HEAD");
        Assert.Equal(GitReferenceType.Symbolic, head.ReferenceType);
        Assert.Equal("refs/heads/development", head.SymbolicTarget);

        using var remote = repo.Remotes.Lookup("origin");
        Assert.Equal("origin", remote.Name);
        Assert.Equal(options.OriginUrl, remote.Url);
    }

    // A relative git directory, and a second case with an absolute working directory path
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RelativeGitdir(bool absoluteWorkdir)
    {
        var options = new GitRepositoryInitOptions
        {
            WorkingDirectoryPath = absoluteWorkdir ? P("root/b/c_wd") : "../c_wd",
            Flags = GitRepositoryInitFlags.MakePath | GitRepositoryInitFlags.RelativeGitlink,
        };

        using var repo = GitRepository.InitRepository(P("root/b/my_repository"), in options);

        if (!absoluteWorkdir)
        {
            Assert.Equal("ref: refs/heads/master\n", File.ReadAllText(P("root/b/my_repository/HEAD")));
        }

        Assert.EndsWith("root/b/c_wd/", repo.WorkingDirectory);
        Assert.EndsWith("root/b/my_repository/", repo.RepositoryPath);
        Assert.False(repo.IsBare);
        Assert.True(repo.IsEmpty());

        // the gitlink and the worktree setting are relative
        Assert.Equal("../c_wd/", repo.Config.GetString("core.worktree"));
        Assert.Equal("gitdir: ../my_repository/\n", File.ReadAllText(P("root/b/c_wd/.git")));
    }

    [Fact]
    public void CanReinitAnInitializedRepository()
    {
        Directory.CreateDirectory(P("extended"));
        using var repo = GitRepository.InitRepository(P("extended"), false);
        using var reinit = GitRepository.InitRepository(P("extended"), false);

        Assert.Equal(repo.RepositoryPath, reinit.RepositoryPath);
    }

    [Fact]
    public void InitWithInitialCommit()
    {
        using var repo = GitRepository.InitRepository(P("committed"), false);

        // the index is created when it's asked for in a new repository
        var index = repo.Index;

        File.WriteAllText(P("committed/file.txt"), "some stuff\n");
        index.AddByPath("file.txt");
        index.Write();

        using (var local = repo.Config.OpenLevel(GitConfigLevel.Local))
        {
            local.Set("user.name", "Test User");
            local.Set("user.email", "t@example.com");
        }

        var signature = repo.GetDefaultSignature();
        var tree = repo.Objects.LookupTree(index.WriteTree());

        repo.Commits.Create(signature, signature, "First", tree, new GitCommitCreateOptions { UpdateReference = "HEAD" });

        Assert.False(repo.IsHeadUnborn);
    }

    [Fact(Skip = "Invasive file system test (GITTEST_INVASIVE_FS_STRUCTURE in libgit2)")]
    public void AtFilesystemRoot()
    {
    }

    [Fact]
    public void NonexistingDirectory()
    {
        // Init creates the whole directory hierarchy; the extended version without MakePath doesn't
        Assert.ThrowsAny<Exception>(() => GitRepository.InitRepository(P("nonexisting/path"), new GitRepositoryInitOptions()).Dispose());
    }

    [FactOnWin32]
    public void NonexistingRoot()
    {
        Assert.ThrowsAny<Exception>(() => GitRepository.InitRepository("Q:/non/existent/path", false).Dispose());
        Assert.ThrowsAny<Exception>(() => GitRepository.InitRepository("Q:\\non\\existent\\path", false).Dispose());
    }

    [FactOnUnix]
    public void UnwriteableDirectory()
    {
        if (Syscall.geteuid() == 0)
        {
            Assert.Skip("root can write anywhere");
        }

        Directory.CreateDirectory(P("unwriteable"));
        File.SetUnixFileMode(P("unwriteable"), UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead);

        try
        {
            Assert.ThrowsAny<Exception>(() => GitRepository.InitRepository(P("unwriteable/repo"), false).Dispose());
        }
        finally
        {
            File.SetUnixFileMode(P("unwriteable"), (UnixFileMode)0x1FF);
        }
    }

    [Fact]
    public void DefaultBranchConfig()
    {
        this.CreateTmpGlobalConfig("init.defaultbranch", "my_default_branch");

        using var repo = GitRepository.InitRepository(P("repo"), false);

        Assert.Equal("refs/heads/my_default_branch", repo.References.Lookup("HEAD").SymbolicTarget);
    }

    [Fact]
    public void DefaultBranchConfigEmpty()
    {
        this.CreateTmpGlobalConfig("init.defaultbranch", "");

        using var repo = GitRepository.InitRepository(P("repo"), false);

        Assert.Equal("refs/heads/master", repo.References.Lookup("HEAD").SymbolicTarget);
    }

    [FactOnWin32]
    public void LongPath()
    {
        // files in repositories have to fit within MAX_PATH, so a repository path is at most (MAX_PATH - padding)
        int padding = "objects/pack/pack-.pack.lock".Length + GitObjectID.MaxHexSize;
        string prefix = this.root + "/";
        int max = 260 - prefix.Length - padding;

        string path = prefix + new string('a', max - 1);
        GitRepository.InitRepository(path, true).Dispose();

        // longer paths are rejected
        Assert.ThrowsAny<Exception>(() => GitRepository.InitRepository(path + "z", true).Dispose());
    }

    [FactOnWin32]
    public void AbsolutePathWithBackslashes()
    {
        string path = P("path/to/newrepo").Replace('/', '\\');

        using var repo = GitRepository.InitRepository(path, new GitRepositoryInitOptions
        {
            Flags = GitRepositoryInitFlags.MakeDirectory | GitRepositoryInitFlags.MakePath,
        });
    }
}
