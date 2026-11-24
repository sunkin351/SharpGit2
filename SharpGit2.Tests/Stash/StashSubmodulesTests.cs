using SharpGit2.Managed.Stash;
using SharpGit2.Managed.Status;
using SharpGit2.Managed.Tests.Submodule;

namespace SharpGit2.Managed.Tests.Stash;

/// <summary>
/// Stash tests with submodules, on the "submodules" fixture.
/// </summary>
public class StashSubmodulesTests : StashTestBase
{
    private readonly string sandboxRoot;
    private readonly GitRepository submoduleRepo;

    public StashSubmodulesTests()
    {
        this.sandboxRoot = this.SandboxPath;

        // Sets up the fixture with submodules
        this.InitSandbox("submodules", "testrepo.git");

        SubmoduleTestBase.RewriteGitmodules(this.Repo.WorkingDirectory!);

        string gitted = this.P("testrepo/.gitted");
        if (Path.Exists(gitted))
        {
            FileSystemRename(gitted, this.P("testrepo/.git"));
        }

        this.Repo.ReinitFilesystem(true);

        var submodule = this.Repo.Submodules.Lookup("testrepo");

        // Each test opens the submodule's repository
        this.submoduleRepo = submodule.Open();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            this.submoduleRepo.Dispose();
        }

        base.Dispose(disposing);

        // Cleans up the fixtures next to the repository
        if (Directory.Exists(this.sandboxRoot))
        {
            Directory.Delete(this.sandboxRoot, true);
        }
    }

    // The submodule changes of both tests: a modified file, then committed in the submodule
    private void ModifyAndCommitInSubmodule()
    {
        // modify file in submodule
        File.WriteAllText(this.P("testrepo/README"), "heyheyhey");

        AssertStatus(this.Repo, "testrepo", GitStatusFlags.WorkTreeModified);

        // add file to index in submodule
        this.submoduleRepo.Index.AddByPath("README");

        // commit the changed index of the submodule (default signature at time 1372350000)
        var signature = new GitSignature("libgit2", "libgit2@example.com", DateTimeOffset.FromUnixTimeSeconds(1372350000));
        CommitFromIndex(this.submoduleRepo, signature, "Modify it");
        AssertStatus(this.Repo, "testrepo", GitStatusFlags.WorkTreeModified);
    }

    [Fact]
    public void DoesNotStashModifiedSubmodules()
    {
        AssertStatus(this.Repo, "modified", GitStatusFlags.WorkTreeModified);

        this.ModifyAndCommitInSubmodule();

        this.Repo.Stashes.Save(Signature, null, GitStashFlags.None);

        AssertStatus(this.Repo, "testrepo", GitStatusFlags.WorkTreeModified);
        AssertStatus(this.Repo, "modified", GitStatusFlags.Current);
    }

    [Fact]
    public void StashIsEmptyWithModifiedSubmodules()
    {
        this.Repo.Stashes.Save(Signature, null, GitStashFlags.None);
        AssertStatus(this.Repo, "modified", GitStatusFlags.Current);

        this.ModifyAndCommitInSubmodule();

        Assert.Throws<GitUnchangedException>(() => this.Repo.Stashes.Save(Signature, null, GitStashFlags.None));
    }
}
