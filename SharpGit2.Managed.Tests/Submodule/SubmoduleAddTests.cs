using SharpGit2.Managed.Index;
using SharpGit2.Managed.Status;

namespace SharpGit2.Managed.Tests.Submodule;

/// <summary>
/// Adding a submodule: the setup and the finalize of the add.
/// </summary>
public class SubmoduleAddTests : SubmoduleTestBase
{
    private const string ValidBlobId = "fa49b077972391ad58037050f2a75f74e3671e92";

    // Checks the URL of a submodule
    private void AssertSubmoduleUrl(string name, string url)
    {
        Assert.Equal(url, this.Repo.Config.CreateSnapshot().GetString($"submodule.{name}.url"));
    }

    [Fact]
    public void UrlAbsolute()
    {
        this.SetupFixtureSubmod2();

        // re-add existing submodule
        Assert.Throws<GitSubmoduleExistsException>(() => this.Repo.Submodules.AddSetup("whatever", "sm_unchanged", true));

        // add a submodule using a gitlink
        this.Repo.Submodules.AddSetup("https://github.com/libgit2/libgit2.git", "sm_libgit2", true);

        Assert.True(File.Exists(this.R("submod2/sm_libgit2/.git")));

        Assert.True(Directory.Exists(this.R("submod2/.git/modules")));
        Assert.True(Directory.Exists(this.R("submod2/.git/modules/sm_libgit2")));
        Assert.True(File.Exists(this.R("submod2/.git/modules/sm_libgit2/HEAD")));
        this.AssertSubmoduleUrl("sm_libgit2", "https://github.com/libgit2/libgit2.git");

        using (var repo = GitRepository.Open(this.R("submod2/sm_libgit2")))
        {
            // Verify worktree path is relative
            Assert.Equal("../../../sm_libgit2/", repo.Config.CreateSnapshot().GetString("core.worktree"));
        }

        // Verify gitdir path is relative
        Assert.Equal("gitdir: ../.git/modules/sm_libgit2/\n", File.ReadAllText(this.R("submod2/sm_libgit2/.git")));

        // add a submodule not using a gitlink
        this.Repo.Submodules.AddSetup("https://github.com/libgit2/libgit2.git", "sm_libgit2b", false);

        Assert.True(Directory.Exists(this.R("submod2/sm_libgit2b/.git")));
        Assert.True(File.Exists(this.R("submod2/sm_libgit2b/.git/HEAD")));
        Assert.False(Path.Exists(this.R("submod2/.git/modules/sm_libgit2b")));
        this.AssertSubmoduleUrl("sm_libgit2b", "https://github.com/libgit2/libgit2.git");
    }

    [Fact]
    public void UrlRelative()
    {
        // Default remote URL: https://github.com/libgit2/false.git
        this.InitSandbox("testrepo2");

        // Make sure the default isn't origin: rename origin to test_remote
        Assert.Empty(this.Repo.Remotes.Rename("origin", "test_remote"));
        Assert.False(this.Repo.Remotes.TryLookup("origin", out _));

        this.Repo.Submodules.AddSetup("../TestGitRepository", "TestGitRepository", true);

        this.AssertSubmoduleUrl("TestGitRepository", "https://github.com/libgit2/TestGitRepository");
    }

    [Fact]
    public void UrlRelativeToOrigin()
    {
        // Default remote URL: https://github.com/libgit2/false.git
        this.InitSandbox("testrepo2");

        this.Repo.Submodules.AddSetup("../TestGitRepository", "TestGitRepository", true);

        this.AssertSubmoduleUrl("TestGitRepository", "https://github.com/libgit2/TestGitRepository");
    }

    [Fact]
    public void UrlRelativeToWorkdir()
    {
        // In this repo, HEAD (master) has no remote tracking branch
        this.InitSandbox("testrepo");

        this.Repo.Submodules.AddSetup("./", "TestGitRepository", true);

        this.AssertSubmoduleUrl("TestGitRepository", this.Repo.WorkingDirectory!);
    }

    // Adds the submodule's entry
    private void AddEntry(string id, string path, GitFileMode mode)
    {
        this.Repo.Index.Add(new GitIndexEntry
        {
            Id = GitObjectID.Parse(id, GitObjectIDType.SHA1),
            Path = path,
            Mode = (uint)mode
        });
    }

    [Fact]
    public void PathExistsInIndex()
    {
        this.InitSandbox("testrepo");

        this.AddEntry(ValidBlobId, "subdirectory/test.txt", GitFileMode.Blob);

        Assert.Throws<GitSubmoduleExistsException>(() => this.Repo.Submodules.AddSetup("./", "subdirectory", true));
    }

    [Fact]
    public void FileExistsInIndex()
    {
        this.InitSandbox("testrepo");

        this.AddEntry(ValidBlobId, "subdirectory", GitFileMode.Blob);

        Assert.Throws<GitSubmoduleExistsException>(() => this.Repo.Submodules.AddSetup("./", "subdirectory", true));
    }

    [Fact]
    public async Task SubmoduleClone()
    {
        this.InitSandbox("empty_standard_repo");

        // Create the submodule's structure, clone into it, then finalize
        var sm = this.Repo.Submodules.AddSetup(Fixture("testrepo.git"), "testrepo-add", true);
        (await sm.CloneAsync()).Dispose();
        sm.AddFinalize();

        // Create the submodule commit
        var treeId = this.Repo.Index.WriteTree();
        var sig = new GitSignature("Submoduler", "submoduler@local", DateTimeOffset.Now);
        this.Repo.CreateCommitInternal(Constants.GitHeadFile, sig, sig, "A submodule\n", null, in treeId, [], true);

        AssertSubmoduleExists(this.Repo, "testrepo-add");
    }

    [Fact]
    public async Task SubmoduleCloneIntoNonemptyDirSucceeds()
    {
        this.InitSandbox("empty_standard_repo");

        Directory.CreateDirectory(this.R("empty_standard_repo/sm"));
        this.MakeFile("empty_standard_repo/sm/foobar", "");

        // Create the submodule's structure, clone into it, then finalize
        var sm = this.Repo.Submodules.AddSetup(Fixture("testrepo.git"), "sm", true);
        (await sm.CloneAsync()).Dispose();
        sm.AddFinalize();

        Assert.True(Path.Exists(this.R("empty_standard_repo/sm/foobar")));

        AssertSubmoduleExists(this.Repo, "sm");
    }

    [Fact]
    public async Task SubmoduleCloneTwiceFails()
    {
        this.InitSandbox("empty_standard_repo");

        // Create the submodule's structure, clone into it, then finalize
        var sm = this.Repo.Submodules.AddSetup(Fixture("testrepo.git"), "sm", true);
        (await sm.CloneAsync()).Dispose();
        sm.AddFinalize();

        await Assert.ThrowsAsync<InvalidOperationException>(() => sm.CloneAsync());

        // A failed clone leaves the checkout of the first one in place
        Assert.True(File.Exists(this.R("empty_standard_repo/sm/.git")));
        Assert.True(File.Exists(this.R("empty_standard_repo/sm/README")));

        using var smrepo = sm.Open();
        Assert.Equal(GitStatusFlags.Current, smrepo.GetFileStatus("README"));
    }

    [Fact]
    public async Task FailedSubmoduleCloneKeepsTheWorkingDirectory()
    {
        // A clone that fails (here, a source that doesn't exist) leaves the gitlink and the user's files
        this.InitSandbox("empty_standard_repo");

        Directory.CreateDirectory(this.R("empty_standard_repo/sm"));
        this.MakeFile("empty_standard_repo/sm/foobar", "");

        var sm = this.Repo.Submodules.AddSetup(this.R("does-not-exist.git"), "sm", true);

        await Assert.ThrowsAnyAsync<Exception>(() => sm.CloneAsync());

        Assert.True(File.Exists(this.R("empty_standard_repo/sm/foobar")));
        Assert.True(File.Exists(this.R("empty_standard_repo/sm/.git")));

        // The submodule's repository is still there (and still empty), so cloning can be tried again
        using var smrepo = sm.Open();
        Assert.True(smrepo.IsEmpty());
    }

    [Fact]
    public void AbsolutePathFails()
    {
        // An absolute path outside of the working directory isn't a submodule path; one inside it is made relative.
        this.InitSandbox("testrepo");

        Assert.Throws<GitSubmoduleException>(() => this.Repo.Submodules.AddSetup("./", "/elsewhere/sm", true));

        var sm = this.Repo.Submodules.AddSetup("./", this.Repo.WorkingDirectory + "inside", true);
        Assert.Equal("inside", sm.Path);
    }

    [Fact]
    public void BareFails()
    {
        // Adding to a bare repository
        this.InitSandbox("testrepo.git");

        Assert.Throws<GitBareRepositoryException>(() => this.Repo.Submodules.AddSetup("./", "sm", true));
    }
}
