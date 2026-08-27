using SharpGit2.Managed.Remote;

namespace SharpGit2.Managed.Tests.Network.Remote;

public class RemoteTests : SharpGit2RepositoryTestBase
{
    private GitRemote remote;

    public RemoteTests()
    {
        this.InitSandbox(nameof(RemoteTests), null, "testrepo.git");

        remote = this.Repository.RemoteLookup("test") ?? throw new Exception("'test' remote was not found!");
    }

    [Fact]
    public void Parsing()
    {
        Assert.Equal("test", this.remote.Name);

        Assert.Equal("git://github.com/libgit2/libgit2", this.remote.Url!.ToString());
        Assert.Null(this.remote.PushUrl);

        Assert.Equal("git://github.com/libgit2/libgit2", this.remote.UrlForDirection(GitDirection.Fetch, null).ToString());
        Assert.Equal("git://github.com/libgit2/libgit2", this.remote.UrlForDirection(GitDirection.Push, null).ToString());

        var remote2 = this.Repository!.Remotes.Lookup("test_with_pushurl");

        Assert.NotNull(remote2);
        Assert.Equal("test_with_pushurl", remote2.Name);
        Assert.Equal("git://github.com/libgit2/fetchlibgit2", remote2.Url?.ToString());
        Assert.Equal("git://github.com/libgit2/pushlibgit2", remote2.PushUrl?.ToString());

        Assert.Equal("git://github.com/libgit2/fetchlibgit2", remote2.UrlForDirection(GitDirection.Fetch, null).ToString());
        Assert.Equal("git://github.com/libgit2/pushlibgit2", remote2.UrlForDirection(GitDirection.Push, null).ToString());
    }
}