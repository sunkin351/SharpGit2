using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.RefSpec;
using SharpGit2.Managed.Remote;
using SharpGit2.Managed.Remote.Push;
using SharpGit2.Managed.Remote.Transport;

namespace SharpGit2.Managed.Tests.Network.Remote;

/// <summary>
/// Remote lookup, URL and push URL handling, and their errors.
/// </summary>
public class RemoteTests : SharpGit2RepositoryTestBase
{
    private GitRemote remote;
    private GitRefSpec refSpec;

    public RemoteTests()
    {
        this.InitSandbox(nameof(RemoteTests), null, "testrepo.git");

        this.remote = this.Repository.Remotes.Lookup("test");
        this.refSpec = this.remote.GetRefSpec(0);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            this.remote.Dispose();
        }

        base.Dispose(disposing);
    }

    [Fact]
    public void Parsing()
    {
        Assert.Equal("test", this.remote.Name);
        Assert.Equal("git://github.com/libgit2/libgit2", this.remote.Url);
        Assert.Null(this.remote.PushUrl);

        Assert.Equal("git://github.com/libgit2/libgit2", this.remote.UrlForDirection(GitDirection.Fetch, null));
        Assert.Equal("git://github.com/libgit2/libgit2", this.remote.UrlForDirection(GitDirection.Push, null));

        using var remote2 = this.Repository!.Remotes.Lookup("test_with_pushurl");

        Assert.Equal("test_with_pushurl", remote2.Name);
        Assert.Equal("git://github.com/libgit2/fetchlibgit2", remote2.Url);
        Assert.Equal("git://github.com/libgit2/pushlibgit2", remote2.PushUrl);

        Assert.Equal("git://github.com/libgit2/fetchlibgit2", remote2.UrlForDirection(GitDirection.Fetch, null));
        Assert.Equal("git://github.com/libgit2/pushlibgit2", remote2.UrlForDirection(GitDirection.Push, null));
    }

    [Fact]
    public void RemoteReady()
    {
        var callbacks = new RemoteCallbacks
        {
            remoteReady = (remote, direction) =>
            {
                if (direction == GitDirection.Push)
                {
                    Assert.Null(remote.PushUrl);
                    remote.PushUrl = "push_url";
                }
                else
                {
                    Assert.Equal("git://github.com/libgit2/libgit2", remote.Url);
                    remote.Url = "fetch_url";
                }
            }
        };

        Assert.Equal("test", this.remote.Name);
        Assert.Equal("git://github.com/libgit2/libgit2", this.remote.Url);
        Assert.Null(this.remote.PushUrl);

        Assert.Equal("fetch_url", this.remote.UrlForDirection(GitDirection.Fetch, callbacks));
        Assert.Equal("push_url", this.remote.UrlForDirection(GitDirection.Push, callbacks));
    }

    // The URL-resolve callback tests are not included: the callback is deprecated, and RemoteReady replaces it.

    [Fact]
    public void InstanceUrl()
    {
        const string OrigUrl = "git://github.com/libgit2/libgit2";

        Assert.Equal("test", this.remote.Name);
        Assert.Equal(OrigUrl, this.remote.Url);

        Assert.Equal(OrigUrl, this.remote.UrlForDirection(GitDirection.Fetch, null));
        Assert.Equal(OrigUrl, this.remote.UrlForDirection(GitDirection.Push, null));

        // Setting the URL on the instance also updates the fetch and push URLs
        this.remote.Url = "https://github.com/new/remote/url";
        Assert.Equal("https://github.com/new/remote/url", this.remote.Url);
        Assert.Null(this.remote.PushUrl);

        Assert.Equal("https://github.com/new/remote/url", this.remote.UrlForDirection(GitDirection.Fetch, null));
        Assert.Equal("https://github.com/new/remote/url", this.remote.UrlForDirection(GitDirection.Push, null));

        // Setting the push URL on the instance updates only the push URL
        this.remote.PushUrl = "https://github.com/new/push/url";
        Assert.Equal("https://github.com/new/remote/url", this.remote.Url);
        Assert.Equal("https://github.com/new/push/url", this.remote.PushUrl);

        Assert.Equal("https://github.com/new/remote/url", this.remote.UrlForDirection(GitDirection.Fetch, null));
        Assert.Equal("https://github.com/new/push/url", this.remote.UrlForDirection(GitDirection.Push, null));
    }

    [Fact]
    public void PushUrl()
    {
        var remotes = this.Repository!.Remotes;
        string name = this.remote.Name!;

        remotes.SetPushUrl(name, "git://github.com/libgit2/notlibgit2");
        using (var mod = remotes.Lookup(name))
        {
            Assert.Equal("git://github.com/libgit2/notlibgit2", mod.PushUrl);
        }

        remotes.SetPushUrl(name, null);
        using (var mod = remotes.Lookup(name))
        {
            Assert.Null(mod.PushUrl);
        }
    }

    [Fact]
    public void ErrorWhenNotFound()
    {
        var remotes = this.Repository!.Remotes;

        Assert.False(remotes.TryLookup("does-not-exist", out var notFound));
        Assert.Null(notFound); // out parameter should be assigned null on failure

        Assert.Throws<GitRemoteNotFoundException>(() => remotes.Lookup("does-not-exist"));
    }

    [Fact]
    public async Task ErrorWhenNoPushAvailable()
    {
        using var r = GitRemote.CreateAnonymous(this.Repository!, Fixture("testrepo.git"));

        var callbacks = new RemoteCallbacks { transport = (owner, _) => new NoPushTransport(GitTransport.CreateLocal(owner)) };
        await r.ConnectAsync(GitDirection.Push, new GitRemoteConnectOptions { Callbacks = callbacks });

        // Connecting for push with a transport that can't push throws
        await Assert.ThrowsAsync<NotSupportedException>(() => r.UploadAsync(["refs/heads/master"]));
    }

    /// <summary>
    /// The local transport, without push.
    /// </summary>
    private sealed class NoPushTransport(GitTransport inner) : GitTransport
    {
        public override GitRemoteCapabilities Capabilities => inner.Capabilities;

        public override GitObjectIDType OidType => inner.OidType;

        public override bool IsConnected => inner.IsConnected;

        public override ValueTask ConnectAsync(string url, GitDirection direction, GitRemoteConnectOptions? options, CancellationToken cancelToken = default)
            => inner.ConnectAsync(url, direction, options, cancelToken);

        public override void Close() => inner.Close();

        public override void Dispose() => inner.Dispose();

        public override void SetConnectOptions(GitRemoteConnectOptions options) => inner.SetConnectOptions(options);

        public override IEnumerable<GitRemoteHead> EnumerateRemoteReferences() => inner.EnumerateRemoteReferences();

        public override ValueTask PushAsync(GitPush push, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("remote transport doesn't support push");

        public override ValueTask NegotiateFetchAsync(GitRepository repository, GitFetchNegotiation fetchData, CancellationToken cancelToken)
            => inner.NegotiateFetchAsync(repository, fetchData, cancelToken);

        public override IEnumerable<GitObjectID> GetShallowRoots() => inner.GetShallowRoots();

        public override ValueTask DownloadPackAsync(GitRepository repository, GitIndexerProgress stats, CancellationToken cancelToken)
            => inner.DownloadPackAsync(repository, stats, cancelToken);
    }

    [Fact]
    public void RefSpecParsing()
    {
        Assert.Equal("refs/heads/*", this.refSpec.Source);
        Assert.Equal("refs/remotes/test/*", this.refSpec.Destination);
    }

    [Fact]
    public void AddFetchSpec()
    {
        int size = this.remote.RefSpecCount;

        this.Repository!.Remotes.AddFetch("test", "refs/*:refs/*");
        size++;

        this.remote.Dispose();
        this.remote = this.Repository.Remotes.Lookup("test");

        Assert.Equal(size, this.remote.RefSpecCount);

        var spec = this.remote.GetRefSpec(size - 1);
        Assert.Equal("refs/*", spec.Source);
        Assert.Equal("refs/*", spec.Destination);
        Assert.Equal("refs/*:refs/*", spec.InputString);
        Assert.Equal(GitDirection.Fetch, spec.Direction);

        Assert.Throws<ArgumentException>(() => this.Repository.Remotes.AddFetch("test", "refs/*/foo/*:refs/*"));
    }

    [Fact]
    public void Dup()
    {
        using var dup = this.remote.Clone();

        Assert.Equal(this.remote.Name, dup.Name);
        Assert.Equal(this.remote.Url, dup.Url);
        Assert.Equal(this.remote.PushUrl, dup.PushUrl);

        Assert.Equal(["+refs/heads/*:refs/remotes/test/*"], this.remote.FetchRefSpecs);
        Assert.Empty(this.remote.PushRefSpecs);
    }

    [Fact]
    public void AddPushSpec()
    {
        int size = this.remote.RefSpecCount;

        this.Repository!.Remotes.AddPush("test", "refs/*:refs/*");
        size++;

        this.remote.Dispose();
        this.remote = this.Repository.Remotes.Lookup("test");

        Assert.Equal(size, this.remote.RefSpecCount);

        var spec = this.remote.GetRefSpec(size - 1);
        Assert.Equal("refs/*", spec.Source);
        Assert.Equal("refs/*", spec.Destination);
        Assert.Equal("refs/*:refs/*", spec.InputString);
        Assert.Equal(GitDirection.Push, spec.Direction);
    }

    [Fact]
    public void FnMatch()
    {
        Assert.True(this.refSpec.SourceMatches("refs/heads/master"));
        Assert.True(this.refSpec.SourceMatches("refs/heads/multi/level/branch"));
    }

    [Fact]
    public void Transform()
    {
        Assert.True(this.refSpec.TryTransform("refs/heads/master", out string? name));
        Assert.Equal("refs/remotes/test/master", name);
    }

    [Fact]
    public void TransformDestinationToSource()
    {
        Assert.True(this.refSpec.TryTransformReverse("refs/remotes/test/master", out string? name));
        Assert.Equal("refs/heads/master", name);
    }

    [Fact]
    public void MissingRefSpecs()
    {
        this.Repository!.Config.Set("remote.specless.url", "http://example.com");

        using var specless = this.Repository.Remotes.Lookup("specless");

        Assert.Equal(0, specless.RefSpecCount);
    }

    [Fact]
    public async Task NonMatchUpstreamRefSpec()
    {
        using var taggy = this.Repository!.Remotes.Create("taggy", this.Repository.RepositoryPath!);

        // Give the current branch a dummy upstream ref, so the lookup of that upstream's refspecs runs
        this.Repository.Config.Set("branch.master.remote", "taggy");
        this.Repository.Config.Set("branch.master.merge", "refs/heads/foo");

        await taggy.FetchAsync(["refs/tags/*:refs/tags/*"]);
    }

    [Fact]
    public void List()
    {
        Assert.Equal(5, this.Repository!.Remotes.EnumerateNames().Count());

        var config = this.Repository.Config;

        // Create a new remote
        config.Set("remote.specless.url", "http://example.com");

        // Update a remote that had no url or push URL entry before
        config.Set("remote.no-remote-url.pushurl", "http://example.com");

        Assert.Equal(
            ["empty-remote-pushurl", "empty-remote-url", "joshaber", "no-remote-url", "specless", "test", "test_with_pushurl"],
            this.Repository.Remotes.EnumerateNames());
    }

    // Loading a missing remote is a not-found error
    [Fact]
    public void LoadingAMissingRemoteReturnsNotFound()
    {
        Assert.Throws<GitRemoteNotFoundException>(() => this.Repository!.Remotes.Lookup("just-left-few-minutes-ago"));
    }

    // Loading a remote with an invalid name is rejected
    [Fact]
    public void LoadingWithAnInvalidNameIsAnError()
    {
        Assert.Throws<ArgumentException>(() => this.Repository!.Remotes.Lookup("Inv@{id"));
    }

    /*
     * $ git remote add addtest http://example.com/project
     *
     * $ cat .git/config
     * [...]
     * [remote "addtest"]
     *         url = http://example.com/project
     *         fetch = +refs/heads/\*:refs/remotes/addtest/\*
     */
    // Adding a remote
    [Fact]
    public void Add()
    {
        using (var created = this.Repository!.Remotes.Create("addtest", "http://github.com/libgit2/libgit2"))
        {
            Assert.Equal(GitRemoteAutoTagOption.Auto, created.AutoTag);
        }

        using var remote = this.Repository.Remotes.Lookup("addtest");
        Assert.Equal(GitRemoteAutoTagOption.Auto, remote.AutoTag);

        var spec = remote.GetRefSpec(0);
        Assert.Equal("refs/heads/*", spec.Source);
        Assert.True(spec.Force);
        Assert.Equal("refs/remotes/addtest/*", spec.Destination);
        Assert.Equal("http://github.com/libgit2/libgit2", remote.Url);
    }

    [Fact]
    public void TagOpt()
    {
        var remotes = this.Repository!.Remotes;
        string name = this.remote.Name!;

        remotes.SetAutoTag(name, GitRemoteAutoTagOption.All);
        Assert.Equal("--tags", this.Repository.Config.GetString("remote.test.tagopt"));

        remotes.SetAutoTag(name, GitRemoteAutoTagOption.None);
        Assert.Equal("--no-tags", this.Repository.Config.GetString("remote.test.tagopt"));

        remotes.SetAutoTag(name, GitRemoteAutoTagOption.Auto);
        Assert.False(this.Repository.Config.TryGetEntry("remote.test.tagopt", out _));
    }

    [Fact]
    public async Task CanLoadWithAnEmptyUrl()
    {
        using var remote = this.Repository!.Remotes.Lookup("empty-remote-url");

        Assert.Null(remote.Url);
        Assert.Null(remote.PushUrl);

        await Assert.ThrowsAsync<InvalidOperationException>(() => remote.ConnectAsync(GitDirection.Fetch));
    }

    [Fact]
    public async Task CanLoadWithOnlyAnEmptyPushUrl()
    {
        using var remote = this.Repository!.Remotes.Lookup("empty-remote-pushurl");

        Assert.Null(remote.Url);
        Assert.Null(remote.PushUrl);

        await Assert.ThrowsAsync<InvalidOperationException>(() => remote.ConnectAsync(GitDirection.Fetch));
    }

    // A remote with neither a URL nor a push URL is a not-found error
    [Fact]
    public void NotFoundWhenNeitherUrlNorPushUrl()
    {
        Assert.Throws<GitRemoteNotFoundException>(() => this.Repository!.Remotes.Lookup("no-remote-url"));
    }

    private static readonly string[] FetchRefSpecStrings =
    [
        "+refs/heads/*:refs/remotes/origin/*",
        "refs/tags/*:refs/tags/*",
        "+refs/pull/*:refs/pull/*",
    ];

    private static readonly string[] PushRefSpecStrings =
    [
        "refs/heads/*:refs/heads/*",
        "refs/tags/*:refs/tags/*",
        "refs/notes/*:refs/notes/*",
    ];

    [Fact]
    public void QueryRefSpecs()
    {
        var remotes = this.Repository!.Remotes;

        // A null fetchspec skips the default fetchspec
        remotes.Create("query", "git://github.com/libgit2/libgit2", null, GitRemoteCreateFlags.SkipDefaultFetchSpec).Dispose();

        for (int i = 0; i < 3; i++)
        {
            remotes.AddFetch("query", FetchRefSpecStrings[i]);
            remotes.AddPush("query", PushRefSpecStrings[i]);
        }

        using var query = remotes.Lookup("query");

        Assert.Equal(FetchRefSpecStrings, query.FetchRefSpecs);
        Assert.Equal(PushRefSpecStrings, query.PushRefSpecs);

        remotes.Delete("test");
    }
}
