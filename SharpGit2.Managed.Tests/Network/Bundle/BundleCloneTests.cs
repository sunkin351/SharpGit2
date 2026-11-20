using SharpGit2.Managed.Config;
using SharpGit2.Managed.Tests.Config;

namespace SharpGit2.Managed.Tests.Network.Bundle;

/// <summary>
/// Clones from bundle files: the initial branch and HEAD handling, detached HEADs, and refusing an incremental
/// bundle when the destination is empty.
/// </summary>
[Collection(SearchPathCollection.Name)]
public sealed class BundleCloneTests : SharpGit2RepositoryTestBase
{
    private readonly FakeSearchPaths searchPaths;
    private GitRepository? cloned;

    public BundleCloneTests()
    {
        this.CreateSandbox(nameof(BundleCloneTests), null);

        string home = Path.Combine(this.SandboxPath, "tmp_global_path");
        Directory.CreateDirectory(home);
        this.searchPaths = new FakeSearchPaths(home);
    }

    protected override void Dispose(bool disposing)
    {
        this.cloned?.Dispose();
        this.searchPaths.Dispose();
        base.Dispose(disposing);
    }

    private string ClonePath => Path.Combine(this.SandboxPath, "bundle-clone");

    // Clones a bundle fixture into the sandbox.
    private async Task<GitRepository> CloneBundle(string fixture)
    {
        this.cloned = await GitRepository.CloneAsync(Fixture(fixture), this.ClonePath);
        return this.cloned;
    }

    [Fact]
    public async Task SelfContainedSha1()
    {
        var repo = await this.CloneBundle("bundle/testrepo.bundle");

        // The recorded HEAD resolves to master by the usual rules.
        Assert.Equal("refs/heads/master", repo.References.Lookup("HEAD").SymbolicTarget);
        Assert.Equal("refs/remotes/origin/master", repo.BranchUpstreamName("refs/heads/master"));

        // Remote-tracking references are created from the advertisement.
        Assert.True(repo.References.TryLookup("refs/remotes/origin/br2", out _));
        Assert.True(repo.References.TryLookup("refs/remotes/origin/HEAD", out _));

        // the objects really arrived
        repo.Objects.LookupCommit(GitObjectID.Parse("a65fedf39aefe402d3bb6e24df4d4f5fe4547750", GitObjectIDType.SHA1));

        // and the working directory was populated
        Assert.True(File.Exists(Path.Combine(this.ClonePath, "README")));
    }

    // Clone's behavior when a remote advertises no HEAD. (git
    // 2.56 differs: it creates and checks out the bundle's branch of the initial branch's name.)
    [Fact]
    public async Task NoHeadLeavesInitialBranchUnborn()
    {
        var repo = await this.CloneBundle("bundle/nohead.bundle");

        Assert.Equal("refs/heads/master", repo.References.Lookup("HEAD").SymbolicTarget);
        Assert.True(repo.IsHeadUnborn);
        Assert.Equal("refs/remotes/origin/master", repo.BranchUpstreamName("refs/heads/master"));

        Assert.False(repo.References.TryLookup("refs/heads/master", out _));

        // The bundle advertised no HEAD, so none is invented.
        Assert.False(repo.References.TryLookup("refs/remotes/origin/HEAD", out _));
        Assert.False(File.Exists(Path.Combine(this.ClonePath, "README")));
    }

    // A configured initial branch missing from the bundle stays unborn instead of being checked out in place of the
    // only branch available, as git does.
    [Fact]
    public async Task NoHeadLeavesOtherBranchUnborn()
    {
        // Points the global configuration at an empty file in the sandbox.
        string global = Path.Combine(this.SandboxPath, "tmp_global_path", ".gitconfig");
        File.WriteAllText(global, "");
        GitConfig.OpenOnDisk(global).Set("init.defaultbranch", "trunk");

        var repo = await this.CloneBundle("bundle/nohead.bundle");

        Assert.True(repo.IsHeadUnborn);
        Assert.False(repo.References.TryLookup("refs/heads/master", out _));
        Assert.False(repo.References.TryLookup("refs/heads/trunk", out _));
        Assert.False(File.Exists(Path.Combine(this.ClonePath, "README")));
    }

    // A recorded HEAD matching no advertised branch clones detached.
    [Fact]
    public async Task DetachedHead()
    {
        var repo = await this.CloneBundle("bundle/detached.bundle");

        Assert.True(repo.IsHeadDetached);
        Assert.Equal(GitObjectID.Parse("a65fedf39aefe402d3bb6e24df4d4f5fe4547750", GitObjectIDType.SHA1), repo.References.NameToId("HEAD"));
    }

    [Fact]
    public async Task SelfContainedSha256()
    {
        var repo = await this.CloneBundle("bundle/testrepo_256.bundle");

        Assert.Equal(GitObjectIDType.SHA256, repo.ObjectIdType);
        Assert.Equal("refs/heads/master", repo.References.Lookup("HEAD").SymbolicTarget);
        Assert.True(File.Exists(Path.Combine(this.ClonePath, "README")));
    }

    // Its prerequisites aren't in an empty repository
    [Fact]
    public async Task IncrementalIntoEmptyFails()
    {
        var e = await Assert.ThrowsAsync<GitBundleException>(() => this.CloneBundle("bundle/incremental.bundle"));
        Assert.Contains("missing", e.Message);

        // clone cleaned up after itself
        Assert.False(Path.Exists(this.ClonePath));
    }
}
