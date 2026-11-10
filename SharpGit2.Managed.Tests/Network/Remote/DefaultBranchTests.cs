using SharpGit2.Managed.Remote;

namespace SharpGit2.Managed.Tests.Network.Remote;

/// <summary>
/// Choosing a remote's default branch: HEAD's branch, the initial branch, and detached or unborn HEADs.
/// </summary>
public class DefaultBranchTests : SharpGit2RepositoryTestBase
{
    private readonly GitRepository repoB;
    private readonly GitRemote remote;

    private GitRepository RepoA => this.Repository!;

    public DefaultBranchTests()
    {
        this.InitSandbox(nameof(DefaultBranchTests), null, "testrepo.git");

        this.repoB = GitRepository.InitRepository(Path.GetFullPath(Path.Combine(this.SandboxPath, "..", "repo-b.git")), true);
        this.remote = this.repoB.Remotes.Create("origin", this.RepoA.RepositoryPath);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            this.remote.Dispose();
            this.repoB.Dispose();
        }

        base.Dispose(disposing);

        // repo-b.git lives next to the sandbox, so the base class does not remove it
        string repoBPath = Path.GetFullPath(Path.Combine(this.SandboxPath, "..", "repo-b.git"));
        if (Directory.Exists(repoBPath))
        {
            Directory.Delete(repoBPath, true);
        }
    }

    private async Task AssertDefaultBranch(string expected)
    {
        await this.remote.ConnectAsync(GitDirection.Fetch);

        Assert.Equal(expected, this.remote.GetDefaultBranch());
    }

    // Points HEAD at the given reference.
    private void SetHead(string referenceName) => this.RepoA.References.Create(Constants.GitHeadFile, referenceName, true);

    // Detaches HEAD.
    private void DetachHead()
    {
        var id = this.RepoA.References.NameToId(Constants.GitHeadFile);
        this.RepoA.References.Create(Constants.GitHeadFile, in id, true);
    }

    [Fact]
    public Task Master() => this.AssertDefaultBranch("refs/heads/master");

    [Fact]
    public async Task MasterDoesNotWin()
    {
        this.SetHead("refs/heads/not-good");

        await this.AssertDefaultBranch("refs/heads/not-good");
    }

    [Fact]
    public async Task MasterOnDetached()
    {
        this.DetachHead();

        await this.AssertDefaultBranch("refs/heads/master");
    }

    [Fact]
    public async Task NoDefaultBranch()
    {
        using var remoteB = this.repoB.Remotes.Create("self", this.repoB.RepositoryPath);

        await remoteB.ConnectAsync(GitDirection.Fetch);

        Assert.Empty(remoteB.EnumerateRemoteReferences());
        Assert.Null(remoteB.GetDefaultBranch());
    }

    [Fact]
    public async Task DetachedSharingNonBranchId()
    {
        var id = this.RepoA.References.NameToId(Constants.GitHeadFile);

        this.DetachHead();
        this.RepoA.References.Remove("refs/heads/master");
        this.RepoA.References.Remove("refs/heads/not-good");
        this.RepoA.References.Create("refs/foo/bar", in id, true);

        await this.remote.ConnectAsync(GitDirection.Fetch);
        Assert.Null(this.remote.GetDefaultBranch());

        // Checkout is not implemented, so the clone skips it.
        string clonePath = Path.Combine(this.SandboxPath, "..", "local-detached");
        using var cloned = await GitRepository.CloneAsync(
            this.RepoA.RepositoryPath,
            clonePath,
            new GitCloneOptions { CheckoutOptions = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.None } });

        try
        {
            Assert.True(cloned.IsHeadDetached);
            Assert.Equal(id, cloned.References.NameToId(Constants.GitHeadFile));
        }
        finally
        {
            cloned.Dispose();
            Directory.Delete(clonePath, true);
        }
    }

    [Fact]
    public async Task UnbornHeadWithBranches()
    {
        this.RepoA.References.Create(Constants.GitHeadFile, "refs/heads/i-dont-exist", true);

        string clonePath = Path.Combine(this.SandboxPath, "..", "semi-empty");

        try
        {
            using var cloned = await GitRepository.CloneAsync(this.RepoA.RepositoryPath, clonePath);

            Assert.True(cloned.IsHeadUnborn);
        }
        finally
        {
            if (Directory.Exists(clonePath))
            {
                Directory.Delete(clonePath, true);
            }
        }
    }
}
