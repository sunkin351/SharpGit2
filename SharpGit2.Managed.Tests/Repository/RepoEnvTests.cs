using SharpGit2.Managed.Tests.Config;

namespace SharpGit2.Managed.Tests.Repo;

/// <summary>
/// Opening repositories from the environment (<see cref="GitRepositoryOpenFlags.FromEnvironment"/>). The environment
/// and the current directory are process wide, so this runs in the serialized collection.
/// </summary>
[Collection(SearchPathCollection.Name)]
public sealed class RepoEnvTests : SharpGit2RepositoryTestBase
{
    private static readonly string[] GitEnvironment =
    [
        "GIT_DIR", "GIT_CEILING_DIRECTORIES", "GIT_INDEX_FILE", "GIT_NAMESPACE", "GIT_OBJECT_DIRECTORY",
        "GIT_ALTERNATE_OBJECT_DIRECTORIES", "GIT_WORK_TREE", "GIT_COMMON_DIR", "GIT_CONFIG_SYSTEM", "GIT_CONFIG_GLOBAL",
        "GIT_CONFIG_NOSYSTEM",
    ];

    private readonly string root;
    private readonly string previousDirectory = Environment.CurrentDirectory;

    public RepoEnvTests()
    {
        ClearGitEnvironment();

        this.CreateSandbox(nameof(RepoEnvTests), null);
        this.root = this.SandboxPath;

        // The paths are relative to the sandbox
        Environment.CurrentDirectory = this.root;
    }

    protected override void Dispose(bool disposing)
    {
        Environment.CurrentDirectory = this.previousDirectory;
        ClearGitEnvironment();
        base.Dispose(disposing);
    }

    private static void ClearGitEnvironment()
    {
        foreach (string name in GitEnvironment)
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    private static void SetEnv(string name, string? value) => Environment.SetEnvironmentVariable(name, value);

    private string SandboxAttr()
    {
        FileSystemCopy(Fixture("attr"), Path.Combine(this.root, "attr"));
        Directory.Move(Path.Combine(this.root, "attr", ".gitted"), Path.Combine(this.root, "attr", ".git"));
        return Path.Combine(this.root, "attr");
    }

    private static GitRepository OpenFromEnv(string? path) => GitRepository.Open(path, GitRepositoryOpenFlags.FromEnvironment);

    // Opening from the environment succeeds
    private static void EnvPass(string? path)
    {
        using var repo = OpenFromEnv(path);

        Assert.EndsWith("attr/.git/", repo.RepositoryPath);
        Assert.EndsWith("attr/", repo.WorkingDirectory);
        Assert.False(repo.IsBare);
    }

    // Opening from the environment fails
    private static void EnvFail(string? path)
    {
        Assert.ThrowsAny<Exception>(() => OpenFromEnv(path).Dispose());
    }

    // Changing the directory from the environment, both succeeding and failing
    private void EnvCd(string path, Action<string?> passOrFail)
    {
        Environment.CurrentDirectory = Path.Combine(this.root, path);

        try
        {
            passOrFail(null);
        }
        finally
        {
            Environment.CurrentDirectory = this.root;
        }
    }

    // Checks the objects of a repository opened from the environment
    private static void EnvCheckObjects(bool a, bool t, bool p)
    {
        using var repo = OpenFromEnv("attr");

        Check(repo, "45141a79a77842c59a63229403220a4e4be74e3d", GitObjectType.Blob, a);
        Check(repo, "1385f264afb75a56a5bec74243be9b367ba4ca08", GitObjectType.Blob, t);
        Check(repo, "0df1a5865c8abfc09f1f2182e6a31be550e99f07", GitObjectType.Commit, p);

        static void Check(GitRepository repo, string sha, GitObjectType type, bool expected)
        {
            var id = GitObjectID.Parse(sha, GitObjectIDType.SHA1);

            if (expected)
            {
                Assert.True(repo.Objects.Lookup(in id).IsObjectType(type), sha);
            }
            else
            {
                Assert.ThrowsAny<Exception>(() => repo.Objects.Lookup(in id, type));
            }
        }
    }

    [Fact]
    public void Open()
    {
        string repoDir = this.SandboxAttr();
        FileSystemCopy(Fixture("testrepo.git"), Path.Combine(this.root, "testrepo.git"));
        FileSystemCopy(Fixture("peeled.git"), Path.Combine(this.root, "peeled.git"));
        const string tObj = "testrepo.git/objects";
        const string pObj = "peeled.git/objects";
        char sep = Path.PathSeparator;

        // GIT_DIR that doesn't exist
        SetEnv("GIT_DIR", "does-not-exist");
        EnvFail(null);

        // an explicit start path overrides GIT_DIR
        EnvPass("attr");
        EnvPass("attr/.git");
        EnvPass("attr/sub");
        EnvPass("attr/sub/sub");

        // GIT_DIR with relative paths
        SetEnv("GIT_DIR", "attr/.git");
        EnvPass(null);
        SetEnv("GIT_DIR", "attr");
        EnvFail(null);
        SetEnv("GIT_DIR", "attr/sub");
        EnvFail(null);
        SetEnv("GIT_DIR", "attr/sub/sub");
        EnvFail(null);

        // GIT_DIR with absolute paths
        SetEnv("GIT_DIR", $"{repoDir}/.git");
        EnvPass(null);
        SetEnv("GIT_DIR", repoDir);
        EnvFail(null);
        SetEnv("GIT_DIR", $"{repoDir}/sub");
        EnvFail(null);
        SetEnv("GIT_DIR", $"{repoDir}/sub/sub");
        EnvFail(null);
        SetEnv("GIT_DIR", null);

        // searching from the current directory
        this.EnvCd("attr", EnvPass);
        this.EnvCd("attr/.git", EnvPass);
        this.EnvCd("attr/sub", EnvPass);
        this.EnvCd("attr/sub/sub", EnvPass);

        // A ceiling directory blocks ascending into it, but doesn't block the start path itself
        SetEnv("GIT_CEILING_DIRECTORIES", repoDir);
        this.EnvCd("attr", EnvPass);
        this.EnvCd("attr/sub", EnvFail);
        this.EnvCd("attr/sub/sub", EnvFail);

        SetEnv("GIT_CEILING_DIRECTORIES", $"{repoDir}/sub");
        this.EnvCd("attr", EnvPass);
        this.EnvCd("attr/sub", EnvPass);
        this.EnvCd("attr/sub/sub", EnvFail);

        // multiple ceiling directories
        SetEnv("GIT_CEILING_DIRECTORIES", $"123{sep}{repoDir}/sub{sep}abc");
        this.EnvCd("attr", EnvPass);
        this.EnvCd("attr/sub", EnvPass);
        this.EnvCd("attr/sub/sub", EnvFail);

        SetEnv("GIT_CEILING_DIRECTORIES", $"{repoDir}{sep}{repoDir}/sub");
        this.EnvCd("attr", EnvPass);
        this.EnvCd("attr/sub", EnvFail);
        this.EnvCd("attr/sub/sub", EnvFail);

        SetEnv("GIT_CEILING_DIRECTORIES", $"{repoDir}/sub{sep}{repoDir}");
        this.EnvCd("attr", EnvPass);
        this.EnvCd("attr/sub", EnvFail);
        this.EnvCd("attr/sub/sub", EnvFail);

        SetEnv("GIT_CEILING_DIRECTORIES", $"{repoDir}{sep}{repoDir}/sub/sub");
        this.EnvCd("attr", EnvPass);
        this.EnvCd("attr/sub", EnvFail);
        this.EnvCd("attr/sub/sub", EnvFail);

        SetEnv("GIT_CEILING_DIRECTORIES", null);

        // index files
        SetEnv("GIT_INDEX_FILE", Fixture("gitgit.index"));
        using (var repo = OpenFromEnv("attr"))
        {
            Assert.Equal(Fixture("gitgit.index"), repo.Index.Path);
            Assert.Equal(1437, repo.Index.EntryCount);
        }

        SetEnv("GIT_INDEX_FILE", null);

        // namespaces
        SetEnv("GIT_NAMESPACE", "some-namespace");
        using (var repo = OpenFromEnv("attr"))
        {
            Assert.Equal("some-namespace", repo.Namespace);
        }

        SetEnv("GIT_NAMESPACE", null);

        // object directories and alternates
        EnvCheckObjects(true, false, false);

        SetEnv("GIT_OBJECT_DIRECTORY", tObj);
        EnvCheckObjects(false, true, false);
        SetEnv("GIT_OBJECT_DIRECTORY", null);

        SetEnv("GIT_ALTERNATE_OBJECT_DIRECTORIES", tObj);
        EnvCheckObjects(true, true, false);
        SetEnv("GIT_ALTERNATE_OBJECT_DIRECTORIES", null);

        SetEnv("GIT_OBJECT_DIRECTORY", pObj);
        EnvCheckObjects(false, false, true);
        SetEnv("GIT_OBJECT_DIRECTORY", null);

        SetEnv("GIT_OBJECT_DIRECTORY", tObj);
        SetEnv("GIT_ALTERNATE_OBJECT_DIRECTORIES", pObj);
        EnvCheckObjects(false, true, true);
        SetEnv("GIT_ALTERNATE_OBJECT_DIRECTORIES", null);
        SetEnv("GIT_OBJECT_DIRECTORY", null);

        SetEnv("GIT_ALTERNATE_OBJECT_DIRECTORIES", $"{tObj}{sep}{pObj}");
        EnvCheckObjects(true, true, true);
        SetEnv("GIT_ALTERNATE_OBJECT_DIRECTORIES", null);

        SetEnv("GIT_ALTERNATE_OBJECT_DIRECTORIES", $"{pObj}{sep}{tObj}");
        EnvCheckObjects(true, true, true);
        SetEnv("GIT_ALTERNATE_OBJECT_DIRECTORIES", null);
    }

    [Fact]
    public void WorkTree()
    {
        this.SandboxAttr();
        string testPath = Path.Combine(this.root, "test_workdir") + "/";
        Directory.CreateDirectory(testPath);

        SetEnv("GIT_WORK_TREE", testPath);

        using var repo = OpenFromEnv("attr");
        Assert.Equal(testPath, repo.WorkingDirectory);
    }

    [Fact]
    public void CommonDir()
    {
        this.SandboxAttr();
        string testPath = Path.Combine(this.root, "test_commondir") + "/";
        FileSystemCopy(Fixture("testrepo.git"), testPath);

        SetEnv("GIT_COMMON_DIR", testPath);

        using var repo = OpenFromEnv("attr");
        Assert.Equal(testPath, repo.CommonDirectory);
    }

    [Fact]
    public void Config()
    {
        this.SandboxAttr();

        string systemPath = Path.Combine(this.root, "test_system_conf");
        string globalPath = Path.Combine(this.root, "test_global_conf");
        File.WriteAllText(systemPath, "[tttest]\n\tsys = true\n");
        File.WriteAllText(globalPath, "[tttest]\n\tglb = true\n");

        SetEnv("GIT_CONFIG_SYSTEM", systemPath);
        SetEnv("GIT_CONFIG_GLOBAL", globalPath);

        // the system and global files can be overridden
        using (var repo = OpenFromEnv("attr"))
        {
            Assert.True(repo.Config.GetBoolean("tttest.sys"));
            Assert.True(repo.Config.GetBoolean("tttest.glb"));
        }

        // and the system file ignored
        SetEnv("GIT_CONFIG_NOSYSTEM", "TrUe");

        using (var repo = OpenFromEnv("attr"))
        {
            Assert.Null(repo.Config.GetBoolean("tttest.sys"));
            Assert.True(repo.Config.GetBoolean("tttest.glb"));
        }
    }
}
