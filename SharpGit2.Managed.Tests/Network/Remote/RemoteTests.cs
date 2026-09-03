using SharpGit2.Managed.Remote;

namespace SharpGit2.Managed.Tests.Network.Remote;

public class RemoteTests : SharpGit2RepositoryTestBase
{
    public RemoteTests()
    {
        this.InitSandbox(nameof(RemoteTests), null, "testrepo.git");
    }

    [Fact]
    public void Parsing()
    {
        var remotes = this.Repository!.Remotes;
        var remote = remotes.Lookup("test");

        Assert.Equal("test", remote.Name);

        Uri originalUrl = new("git://github.com/libgit2/libgit2");

        Assert.Equal(originalUrl, remote.Url);
        Assert.Null(remote.PushUrl);

        Assert.Equal(originalUrl, remote.UrlForDirection(GitDirection.Fetch, null));
        Assert.Equal(originalUrl, remote.UrlForDirection(GitDirection.Push, null));

        var remote2 = remotes.Lookup("test_with_pushurl");

        Assert.NotNull(remote2);

        Uri fetchUrl = new("git://github.com/libgit2/fetchlibgit2"), pushUrl = new("git://github.com/libgit2/pushlibgit2");

        Assert.Equal("test_with_pushurl", remote2.Name);
        Assert.Equal(fetchUrl, remote2.Url);
        Assert.Equal(pushUrl, remote2.PushUrl);

        Assert.Equal(fetchUrl, remote2.UrlForDirection(GitDirection.Fetch, null));
        Assert.Equal(pushUrl, remote2.UrlForDirection(GitDirection.Push, null));
    }

    [Fact]
    public void InstanceUrl()
    {
        var remote = this.Repository!.Remotes.Lookup("test");

        Uri originalUrl = new("git://github.com/libgit2/libgit2");

        Assert.Equal("test", remote.Name);
        Assert.Equal(originalUrl, remote.Url);

        Assert.Equal(originalUrl, remote.UrlForDirection(GitDirection.Fetch, null));
        Assert.Equal(originalUrl, remote.UrlForDirection(GitDirection.Push, null));

        var newUrl = new Uri("https://github.com/new/remote/url");
        remote.Url = newUrl;
        Assert.Equal(newUrl, remote.Url);
        Assert.Null(remote.PushUrl);

        Assert.Equal(newUrl, remote.UrlForDirection(GitDirection.Fetch, null));
        Assert.Equal(newUrl, remote.UrlForDirection(GitDirection.Push, null));

        var newPushUrl = new Uri("https://github.com/new/push/url");
        remote.PushUrl = newPushUrl;
        Assert.Equal(newUrl, remote.Url);
        Assert.Equal(newPushUrl, remote.PushUrl);

        Assert.Equal(newUrl, remote.UrlForDirection(GitDirection.Fetch, null));
        Assert.Equal(newPushUrl, remote.UrlForDirection(GitDirection.Push, null));
    }

    [Fact]
    public void PushUrl()
    {
        Uri url = new("git://github.com/libgit2/notlibgit2");

        var remotes = this.Repository!.Remotes;

        remotes.SetPushUrl("test", url);
        var mod = remotes.Lookup("test");

        Assert.NotNull(mod);
        Assert.Equal(url, mod.PushUrl);

        remotes.SetPushUrl("test", (Uri?)null);
        mod = remotes.Lookup("test");

        Assert.NotNull(mod);
        Assert.Null(mod.PushUrl);
    }

    [Fact]
    public void ErrorWhenNotFound()
    {
        var remotes = this.Repository!.Remotes;

        Assert.False(remotes.TryLookup("does-not-exist", out var remote));
        Assert.Null(remote); // out parameter should be assigned null on failure

        Assert.Throws<GitRemoteNotFoundException>(() => remotes.Lookup("does-not-exist"));
    }
}