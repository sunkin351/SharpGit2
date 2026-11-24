using SharpGit2.Managed.Config;
using SharpGit2.Managed.Remote;
using SharpGit2.Managed.Tests.Config;

namespace SharpGit2.Managed.Tests.Network.Remote;

/// <summary>
/// Creating remotes through <c>Remotes.Create</c> and its fetchspec overloads, and through
/// <see cref="GitRemote.Create(string, GitRemoteCreateOptions?)"/>. An invalid name is an <see cref="ArgumentException"/>.
/// </summary>
public sealed class RemoteCreateTests : SharpGit2RepositoryTestBase
{
    private const string TestUrl = "http://github.com/libgit2/libgit2.git";

    private static readonly string[] InvalidNames = ["Inv@{id", "", "/", "//", ".lock", "a.lock"];

    public RemoteCreateTests()
    {
        this.CreateSandbox(nameof(RemoteCreateTests), null);
        this.FixtureSandbox("testrepo.git");
        this.Repository = GitRepository.Open(this.SandboxPath);
    }

    private GitRepository Repo => this.Repository!;

    // Counts the config entries whose names match a regex
    private int CountConfigEntriesMatch(string pattern) => this.Repo.Config.EnumerateRegex(pattern).Count();

    [Fact]
    public void Manual()
    {
        this.Repo.Config.Set("remote.origin.fetch", "+refs/heads/*:refs/remotes/origin/*");
        this.Repo.Config.Set("remote.origin.url", TestUrl);

        var remote = this.Repo.Remotes.Lookup("origin");
        Assert.Equal("origin", remote.Name);
        Assert.Equal(TestUrl, remote.Url);
    }

    [Fact]
    public void Named()
    {
        int sectionCount = this.CountConfigEntriesMatch(@"remote\.");

        var remote = this.Repo.Remotes.Create("valid-name", TestUrl);

        Assert.Equal("valid-name", remote.Name);
        Assert.Equal(TestUrl, remote.Url);
        Assert.Same(this.Repo, remote.Repository);

        using var config = this.Repo.GetConfigSnapshot();
        Assert.Equal("+refs/heads/*:refs/remotes/valid-name/*", config!.GetString("remote.valid-name.fetch"));
        Assert.Equal(TestUrl, config.GetString("remote.valid-name.url"));

        Assert.Equal(sectionCount + 2, this.CountConfigEntriesMatch(@"remote\."));
    }

    [Fact]
    public void NamedFailOnInvalidName()
    {
        Assert.ThrowsAny<ArgumentException>(() => this.Repo.Remotes.Create(null!, TestUrl));

        foreach (string name in InvalidNames)
        {
            Assert.ThrowsAny<ArgumentException>(() => this.Repo.Remotes.Create(name, TestUrl));
        }
    }

    [Fact]
    public void NamedFailOnInvalidUrl()
    {
        Assert.ThrowsAny<ArgumentException>(() => this.Repo.Remotes.Create("bad-url", ""));
        Assert.False(this.Repo.Remotes.TryLookup("bad-url", out _));
    }

    [Fact]
    public void NamedFailOnConflictingName()
    {
        Assert.Throws<GitRemoteExistsException>(() => this.Repo.Remotes.Create("test", TestUrl));
    }

    [Fact]
    public void WithFetchspec()
    {
        int sectionCount = this.CountConfigEntriesMatch(@"remote\.");

        var remote = this.Repo.Remotes.Create("test-new", "git://github.com/libgit2/libgit2", "+refs/*:refs/*");
        Assert.Equal("test-new", remote.Name);
        Assert.Equal("git://github.com/libgit2/libgit2", remote.Url);
        Assert.Same(this.Repo, remote.Repository);

        Assert.Equal(["+refs/*:refs/*"], remote.FetchRefSpecs);
        Assert.Equal(sectionCount + 2, this.CountConfigEntriesMatch(@"remote\."));
    }

    // A null fetchspec means no fetchspec: the default fetchspec is skipped
    [Fact]
    public void WithEmptyFetchspec()
    {
        int sectionCount = this.CountConfigEntriesMatch(@"remote\.");

        var remote = this.Repo.Remotes.Create("test-new", "git://github.com/libgit2/libgit2", null, GitRemoteCreateFlags.SkipDefaultFetchSpec);

        Assert.Empty(remote.FetchRefSpecs);
        Assert.Equal(sectionCount + 1, this.CountConfigEntriesMatch(@"remote\."));
    }

    [Fact]
    public void WithFetchspecInvalidName()
    {
        Assert.ThrowsAny<ArgumentException>(() => this.Repo.Remotes.Create(null!, TestUrl, null));
    }

    [Fact]
    public void WithFetchspecInvalidUrl()
    {
        Assert.ThrowsAny<ArgumentException>(() => this.Repo.Remotes.Create(null!, "", null));
    }

    [Fact]
    public void Anonymous()
    {
        int sectionCount = this.CountConfigEntriesMatch(@"remote\.");

        var remote = GitRemote.CreateAnonymous(this.Repo, TestUrl);
        Assert.Null(remote.Name);
        Assert.Equal(TestUrl, remote.Url);
        Assert.Same(this.Repo, remote.Repository);

        Assert.Empty(remote.FetchRefSpecs);
        Assert.Equal(sectionCount, this.CountConfigEntriesMatch(@"remote\."));
    }

    [Fact]
    public void AnonymousInvalidUrl()
    {
        Assert.ThrowsAny<ArgumentException>(() => GitRemote.CreateAnonymous(this.Repo, ""));
    }

    [Fact]
    public void Detached()
    {
        int sectionCount = this.CountConfigEntriesMatch(@"remote\.");

        var remote = GitRemote.CreateDetached(TestUrl);
        Assert.Null(remote.Name);
        Assert.Equal(TestUrl, remote.Url);
        Assert.Null(remote.Repository);

        Assert.Empty(remote.FetchRefSpecs);
        Assert.Equal(sectionCount, this.CountConfigEntriesMatch(@"remote\."));
    }

    [Fact]
    public void DetachedInvalidUrl()
    {
        Assert.ThrowsAny<ArgumentException>(() => GitRemote.CreateDetached(""));
    }

    [Fact]
    public void WithOptsNamed()
    {
        var remote = GitRemote.Create(TestUrl, new GitRemoteCreateOptions { Name = "test-new", Repository = this.Repo });
        Assert.Equal("test-new", remote.Name);
        Assert.Equal(TestUrl, remote.Url);
        Assert.Same(this.Repo, remote.Repository);

        Assert.Equal(["+refs/heads/*:refs/remotes/test-new/*"], remote.FetchRefSpecs);
    }

    [Fact]
    public void WithOptsNamedAndFetchspec()
    {
        var remote = GitRemote.Create(TestUrl, new GitRemoteCreateOptions { Name = "test-new", Repository = this.Repo, FetchSpec = "+refs/*:refs/*" });
        Assert.Equal("test-new", remote.Name);
        Assert.Equal(TestUrl, remote.Url);
        Assert.Same(this.Repo, remote.Repository);

        Assert.Equal(["+refs/*:refs/*"], remote.FetchRefSpecs);
    }

    [Fact]
    public void WithOptsNamedNoFetchspec()
    {
        var remote = GitRemote.Create(TestUrl, new GitRemoteCreateOptions
        {
            Name = "test-new",
            Repository = this.Repo,
            Flags = GitRemoteCreateFlags.SkipDefaultFetchSpec
        });
        Assert.Equal("test-new", remote.Name);
        Assert.Equal(TestUrl, remote.Url);
        Assert.Same(this.Repo, remote.Repository);

        Assert.Empty(remote.FetchRefSpecs);
    }

    [Fact]
    public void WithOptsAnonymous()
    {
        var remote = GitRemote.Create(TestUrl, new GitRemoteCreateOptions { Repository = this.Repo });
        Assert.Null(remote.Name);
        Assert.Equal(TestUrl, remote.Url);
        Assert.Same(this.Repo, remote.Repository);

        Assert.Empty(remote.FetchRefSpecs);
    }

    [Fact]
    public void WithOptsDetached()
    {
        foreach (var options in (GitRemoteCreateOptions?[])[new GitRemoteCreateOptions(), null])
        {
            var remote = GitRemote.Create(TestUrl, options);
            Assert.Null(remote.Name);
            Assert.Equal(TestUrl, remote.Url);
            Assert.Null(remote.Repository);

            Assert.Empty(remote.FetchRefSpecs);
        }
    }

    [Fact]
    public void WithOptsInsteadOfDisabled()
    {
        var remote = GitRemote.Create("http://example.com/libgit2/libgit2", new GitRemoteCreateOptions
        {
            Repository = this.Repo,
            Flags = GitRemoteCreateFlags.SkipInsteadOf
        });

        Assert.Equal("http://example.com/libgit2/libgit2", remote.Url);
        Assert.Null(remote.PushUrl);
    }

    // Creates a remote with the given name and URL
    private GitRemote CreateWithName(string name, string url) =>
        GitRemote.Create(url, new GitRemoteCreateOptions { Repository = this.Repo, Name = name });

    [Fact]
    public void WithOptsInvalidName()
    {
        foreach (string name in InvalidNames)
        {
            Assert.ThrowsAny<ArgumentException>(() => this.CreateWithName(name, TestUrl));
        }
    }

    [Fact]
    public void WithOptsConflictingName()
    {
        Assert.Throws<GitRemoteExistsException>(() => this.CreateWithName("test", TestUrl));
    }

    [Fact]
    public void WithOptsInvalidUrl()
    {
        Assert.ThrowsAny<ArgumentException>(() => this.CreateWithName("test-new", ""));
    }
}

/// <summary>
/// <c>url.&lt;base&gt;.insteadOf</c> and <c>pushInsteadOf</c> rewrite the URLs of named, anonymous and detached remotes.
/// </summary>
public sealed class RemoteInsteadOfTests
{
    private static readonly string RepoPath = SharpGit2BasicTests.Fixture("testrepo2/.gitted");

    private static GitRemote Lookup(string name)
    {
        var repo = GitRepository.Open(RepoPath);
        return repo.Remotes.Lookup(name);
    }

    private static GitRemote Anonymous(string url)
    {
        var repo = GitRepository.Open(RepoPath);
        return GitRemote.CreateAnonymous(repo, url);
    }

    [Fact]
    public void NotApplicable()
    {
        var remote = Lookup("origin");
        Assert.Equal("https://github.com/libgit2/false.git", remote.Url);
        Assert.Null(remote.PushUrl);
    }

    [Fact]
    public void UrlInsteadOfFetch()
    {
        var remote = Lookup("insteadof-url-fetch");
        Assert.Equal("http://github.com/url/fetch/libgit2", remote.Url);
        Assert.Null(remote.PushUrl);
    }

    [Fact]
    public void UrlInsteadOfPush()
    {
        var remote = Lookup("insteadof-url-push");
        Assert.Equal("http://example.com/url/push/libgit2", remote.Url);
        Assert.Equal("git@github.com:url/push/libgit2", remote.PushUrl);
    }

    [Fact]
    public void UrlInsteadOfBoth()
    {
        var remote = Lookup("insteadof-url-both");
        Assert.Equal("http://github.com/url/both/libgit2", remote.Url);
        Assert.Equal("git@github.com:url/both/libgit2", remote.PushUrl);
    }

    [Fact]
    public void PushUrlInsteadOfFetch()
    {
        var remote = Lookup("insteadof-pushurl-fetch");
        Assert.Equal("http://github.com/url/fetch/libgit2", remote.Url);
        Assert.Equal("http://github.com/url/fetch/libgit2-push", remote.PushUrl);
    }

    [Fact]
    public void PushUrlInsteadOfPush()
    {
        var remote = Lookup("insteadof-pushurl-push");
        Assert.Equal("http://example.com/url/push/libgit2", remote.Url);
        Assert.Equal("http://example.com/url/push/libgit2-push", remote.PushUrl);
    }

    [Fact]
    public void PushUrlInsteadOfBoth()
    {
        var remote = Lookup("insteadof-pushurl-both");
        Assert.Equal("http://github.com/url/both/libgit2", remote.Url);
        Assert.Equal("http://github.com/url/both/libgit2-push", remote.PushUrl);
    }

    [Fact]
    public void AnonymousRemoteFetch()
    {
        var remote = Anonymous("http://example.com/url/fetch/libgit2");
        Assert.Equal("http://github.com/url/fetch/libgit2", remote.Url);
        Assert.Null(remote.PushUrl);
    }

    [Fact]
    public void AnonymousRemotePush()
    {
        var remote = Anonymous("http://example.com/url/push/libgit2");
        Assert.Equal("http://example.com/url/push/libgit2", remote.Url);
        Assert.Equal("git@github.com:url/push/libgit2", remote.PushUrl);
    }

    [Fact]
    public void AnonymousRemoteBoth()
    {
        var remote = Anonymous("http://example.com/url/both/libgit2");
        Assert.Equal("http://github.com/url/both/libgit2", remote.Url);
        Assert.Equal("git@github.com:url/both/libgit2", remote.PushUrl);
    }
}

/// <summary>
/// The detached remote tests: without a repository, the rules come from the global configuration (a fake global
/// configuration in the tests). Serialized: the search paths are process-wide.
/// </summary>
[Collection(SearchPathCollection.Name)]
public sealed class RemoteInsteadOfDetachedTests : SharpGit2RepositoryTestBase
{
    private readonly FakeSearchPaths searchPaths;
    private readonly string globalConfig;

    public RemoteInsteadOfDetachedTests()
    {
        this.CreateSandbox(nameof(RemoteInsteadOfDetachedTests), null);

        string home = Path.Combine(this.SandboxPath, "home");
        Directory.CreateDirectory(home);

        this.globalConfig = Path.Combine(home, ".gitconfig");
        this.searchPaths = new FakeSearchPaths(home);
    }

    protected override void Dispose(bool disposing)
    {
        this.searchPaths.Dispose();
        base.Dispose(disposing);
    }

    // Points the global configuration at a fake file, then opens the default config and sets a value
    private void SetGlobal(params (string Name, string Value)[] entries)
    {
        using var config = GitConfig.OpenOnDisk(this.globalConfig);

        foreach (var (name, value) in entries)
        {
            config.Set(name, value);
        }
    }

    [Fact]
    public void DetachedRemoteFetchInsteadOf()
    {
        this.SetGlobal(("url.http://github.com/url/fetch.insteadOf", "http://example.com/url/fetch"));

        var remote = GitRemote.CreateDetached("http://example.com/url/fetch/libgit2");
        Assert.Equal("http://github.com/url/fetch/libgit2", remote.Url);
        Assert.Null(remote.PushUrl);
    }

    [Fact]
    public void DetachedRemotePushInsteadOf()
    {
        this.SetGlobal(("url.git@github.com:url/push.pushInsteadOf", "http://example.com/url/push"));

        var remote = GitRemote.CreateDetached("http://example.com/url/push/libgit2");
        Assert.Equal("http://example.com/url/push/libgit2", remote.Url);
        Assert.Equal("git@github.com:url/push/libgit2", remote.PushUrl);
    }

    [Fact]
    public void DetachedRemoteBothInsteadOf()
    {
        this.SetGlobal(
            ("url.http://github.com/url/both.insteadOf", "http://example.com/url/both"),
            ("url.git@github.com:url/both.pushInsteadOf", "http://example.com/url/both"));

        var remote = GitRemote.CreateDetached("http://example.com/url/both/libgit2");
        Assert.Equal("http://github.com/url/both/libgit2", remote.Url);
        Assert.Equal("git@github.com:url/both/libgit2", remote.PushUrl);
    }
}

/// <summary>Listing the remotes of a repository.</summary>
public sealed class RemoteListTests : SharpGit2RepositoryTestBase
{
    private const string TestUrl = "http://github.com/libgit2/libgit2.git";

    [Fact]
    public void AlwaysChecksDiskConfig()
    {
        this.InitSandbox(nameof(RemoteListTests), null, "testrepo");

        using var repo = GitRepository.Open(this.Repository.RepositoryPath!);

        Assert.Single(this.Repository.Remotes.EnumerateNames());

        this.Repository.Remotes.Create("valid-name", TestUrl);

        Assert.Equal(2, this.Repository.Remotes.EnumerateNames().Count());
        Assert.Equal(2, repo.Remotes.EnumerateNames().Count());
    }
}
