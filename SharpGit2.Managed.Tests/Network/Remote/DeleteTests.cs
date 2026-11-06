namespace SharpGit2.Managed.Tests.Network.Remote;

/// <summary>
/// Deleting a remote removes its remote-tracking branches, its configuration and the upstreams of its branches.
/// </summary>
public class DeleteTests : SharpGit2RepositoryTestBase
{
    public DeleteTests()
    {
        this.InitSandbox(nameof(DeleteTests), null, "testrepo.git");
    }

    private bool ConfigEntryExists(string name) => this.Repository!.Config.TryGetEntry(name, out _);

    [Fact]
    public void RemoveRemoteTrackingBranches()
    {
        this.Repository!.Remotes.Delete("test");

        Assert.False(this.Repository.References.TryLookup("refs/remotes/test/master", out _));
    }

    [Fact]
    public void RemoveRemoteConfigurationSettings()
    {
        Assert.NotEmpty(this.Repository!.Config.EnumerateRegex(@"remote\.test\.+"));

        this.Repository.Remotes.Delete("test");

        Assert.Empty(this.Repository.Config.EnumerateRegex(@"remote\.test\.+"));
    }

    [Fact]
    public void RemoveBranchUpstreamConfigurationSettings()
    {
        Assert.True(this.ConfigEntryExists("branch.mergeless.remote"));
        Assert.True(this.ConfigEntryExists("branch.master.remote"));

        this.Repository!.Remotes.Delete("test");

        Assert.False(this.ConfigEntryExists("branch.mergeless.remote"));
        Assert.False(this.ConfigEntryExists("branch.mergeless.merge"));
        Assert.False(this.ConfigEntryExists("branch.master.remote"));
        Assert.False(this.ConfigEntryExists("branch.master.merge"));
    }

    [Fact]
    public void NonexistentIsNotFound()
    {
        // Deleting a remote that doesn't exist fails with a not-found error.
        Assert.Throws<GitRemoteNotFoundException>(() => this.Repository!.Remotes.Delete("nonexistent"));
    }
}
