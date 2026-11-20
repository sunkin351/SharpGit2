using System.Collections.Immutable;
using System.Net;
using System.Text;

using SharpGit2.Managed.Remote;
using SharpGit2.Managed.Remote.Transport;
using SharpGit2.Managed.Tests.Network.Remote;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests.Network.Http;

/// <summary>
/// Fetches over the smart HTTP sub-transport from an in-process <c>git http-backend</c> (see
/// <see cref="GitHttpBackendHandler"/>). Covers authentication, redirects, custom headers and error responses.
/// </summary>
public class SmartHttpTests : SharpGit2RepositoryTestBase
{
    private const string Host = "http://git.test";
    private const string RepoUrl = Host + "/testrepo.git";

    private GitHttpBackendHandler handler = null!;
    private string serverPath = null!;
    private readonly List<GitCredentialRequest> credentialRequests = [];

    private void Setup()
    {
        Assert.SkipUnless(GitHttpBackendHandler.IsGitAvailable, "git is not installed");

        this.CreateSandbox(nameof(SmartHttpTests), null);

        this.serverPath = Path.Combine(this.SandboxPath, "testrepo.git");
        FileSystemCopy(Fixture("testrepo.git"), this.serverPath);

        this.handler = new GitHttpBackendHandler(this.SandboxPath);
        this.Repository = GitRepository.InitRepository(Path.Combine(this.SandboxPath, "client.git"), true);
    }

    private RemoteCallbacks Callbacks(Func<GitCredentialRequest, GitCredential?>? credentials = null)
    {
        return new RemoteCallbacks
        {
            transport = (remote, _) => new GitSmartTransport(remote, owner => new GitSmartHttpSubTransport(owner, _ => this.handler), true),
            credentials = credentials == null
                ? null
                : request =>
                {
                    this.credentialRequests.Add(request);
                    return credentials(request);
                }
        };
    }

    private GitFetchOptions Options(Func<GitCredentialRequest, GitCredential?>? credentials = null)
    {
        return new GitFetchOptions { Callbacks = this.Callbacks(credentials) };
    }

    private Task FetchAsync(string url, GitFetchOptions options, IEnumerable<string>? refSpecs = null)
    {
        var remote = this.Repository!.Remotes.Create("test", url);
        return FetchAndDisposeAsync(remote, options, refSpecs);

        static async Task FetchAndDisposeAsync(GitRemote remote, GitFetchOptions options, IEnumerable<string>? refSpecs)
        {
            using (remote)
            {
                await remote.FetchAsync(refSpecs, options);
            }
        }
    }

    private Dictionary<string, GitObjectID> ServerReferences(string prefix)
    {
        using var server = GitRepository.Open(this.serverPath, GitRepositoryOpenFlags.Bare);

        return server.References.EnumerateReferenceNames()
            .Where(name => name.StartsWith(prefix, StringComparison.Ordinal))
            .ToDictionary(name => name[prefix.Length..], name => server.References.NameToId(name));
    }

    private Dictionary<string, GitObjectID> ClientReferences(string prefix)
    {
        var repo = this.Repository!;

        return repo.References.EnumerateReferenceNames()
            .Where(name => name.StartsWith(prefix, StringComparison.Ordinal))
            .ToDictionary(name => name[prefix.Length..], name => repo.References.NameToId(name));
    }

    private static HttpResponseMessage? RequireBasic(HttpRequestMessage request, string username, string password)
    {
        return request.Headers.Authorization?.ToString() == GitHttpBackendHandler.BasicAuthorization(username, password)
            ? null
            : GitHttpBackendHandler.Unauthorized("Basic realm=\"git\"");
    }

    #region Fetching

    [Fact]
    public async Task Fetch()
    {
        this.Setup();

        await this.FetchAsync(RepoUrl, this.Options());

        Assert.Equal(this.ServerReferences("refs/heads/"), this.ClientReferences("refs/remotes/test/"));

        // Annotated tags pointing at fetched commits are followed (auto tag download).
        var serverTags = this.ServerReferences("refs/tags/");
        var clientTags = this.ClientReferences("refs/tags/");

        Assert.Subset(serverTags.ToHashSet(), clientTags.ToHashSet());
        Assert.Contains("hard_tag", clientTags.Keys);
        Assert.Contains("wrapped_tag", clientTags.Keys);
        Assert.Contains("test", clientTags.Keys);
        Assert.Contains("e90810b", clientTags.Keys);
        Assert.Contains("taggerless", clientTags.Keys);

        // Every object of master's history arrived
        var commit = this.Repository!.Objects.LookupCommit(this.ServerReferences("refs/heads/")["master"]);
        commit.GetTree().Walk(GitTreeWalkMode.Pre, (_, entry) =>
        {
            Assert.True(this.Repository.ObjectDatabase.Exists(entry.ObjectId), $"Missing {entry.ObjectId}");
            return 0;
        });

        Assert.NotEmpty(this.Repository.ReadFetchHead());

        var requests = this.handler.Requests;
        Assert.Equal(HttpMethod.Get, requests[0].Method);
        Assert.Equal("/testrepo.git/info/refs?service=git-upload-pack", requests[0].Uri.PathAndQuery);
        Assert.Equal(HttpMethod.Post, requests[1].Method);
        Assert.Equal("/testrepo.git/git-upload-pack", requests[1].Uri.PathAndQuery);
        Assert.Equal("application/x-git-upload-pack-request", requests[1].Headers["Content-Type"]);
        Assert.Equal("application/x-git-upload-pack-result", requests[1].Headers["Accept"]);
        Assert.All(requests, r => Assert.Equal("git/2.0 (SharpGit2)", r.Headers["User-Agent"]));
    }

    [Fact]
    public async Task FetchReportsTransferProgress()
    {
        this.Setup();

        ulong receivedBytes = 0;
        var options = this.Options();
        ((RemoteCallbacks)options.Callbacks!).transferProgress = stats => receivedBytes = stats.ReceivedBytes;

        await this.FetchAsync(RepoUrl, options);

        // Fetching reports the bytes received.
        Assert.True(receivedBytes > 0);
    }

    [Fact]
    public async Task SecondFetchDownloadsNothing()
    {
        this.Setup();

        using var remote = this.Repository!.Remotes.Create("test", RepoUrl);

        await remote.FetchAsync(null, this.Options());
        this.handler.ClearRequests();

        await remote.FetchAsync(null, this.Options());

        // Everything is local, so no pack is requested
        Assert.All(this.handler.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
    }

    [Fact]
    public async Task DownloadAllTags()
    {
        this.Setup();

        var options = this.Options();
        options.DownloadTags = GitRemoteAutoTagOption.All;

        await this.FetchAsync(RepoUrl, options);

        Assert.Equal(this.ServerReferences("refs/tags/"), this.ClientReferences("refs/tags/"));
    }

    [Fact]
    public async Task DownloadNoTags()
    {
        this.Setup();

        var options = this.Options();
        options.DownloadTags = GitRemoteAutoTagOption.None;

        await this.FetchAsync(RepoUrl, options);

        Assert.Empty(this.ClientReferences("refs/tags/"));
        Assert.Equal(this.ServerReferences("refs/heads/"), this.ClientReferences("refs/remotes/test/"));
    }

    [Fact]
    public async Task RemoteSymrefs()
    {
        // Symbolic references on the remote are listed.
        this.Setup();

        using var remote = this.Repository!.Remotes.Create("test", RepoUrl);
        await remote.ConnectAsync(GitDirection.Fetch, this.ConnectOptions());
        remote.Disconnect();

        var head = remote.EnumerateRemoteReferences().First();

        Assert.Equal("HEAD", head.Name);
        Assert.Equal("refs/heads/master", head.SymRefTarget);
    }

    [Fact]
    public async Task LsDisconnected()
    {
        // The advertised references are still listed after disconnecting.
        this.Setup();

        using var remote = this.Repository!.Remotes.Create("test", RepoUrl);
        await remote.ConnectAsync(GitDirection.Fetch, this.ConnectOptions());

        int before = remote.EnumerateRemoteReferences().Count();
        remote.Disconnect();
        int after = remote.EnumerateRemoteReferences().Count();

        Assert.Equal(before, after);
    }

    private GitRemoteConnectOptions ConnectOptions() => new() { Callbacks = this.Callbacks() };

    [Fact]
    public async Task FetchReachableCommit()
    {
        // Fetches a commit reachable from a tip. Over stateless HTTP, git serves any such commit without
        // uploadpack.allowReachableSHA1InWant.
        this.Setup();

        const string Commit = "be3563ae3f795b2b4353bcce3a527ad0a4f7f644";

        await this.FetchAsync(RepoUrl, this.Options(), [$"+{Commit}:refs/success"]);

        Assert.Equal(GitObjectID.Parse(Commit, GitObjectIDType.SHA1), this.Repository!.References.NameToId("refs/success"));
        Assert.Equal(
            $"{Commit}\t\t'{Commit}' of {RepoUrl}\n",
            File.ReadAllText(Path.Combine(this.Repository.RepositoryPath!, "FETCH_HEAD")));
    }

    [Fact]
    public async Task FetchReachableCommitWithoutDestination()
    {
        // Fetches a reachable commit without a destination.
        this.Setup();

        const string Commit = "be3563ae3f795b2b4353bcce3a527ad0a4f7f644";

        await this.FetchAsync(RepoUrl, this.Options(), [Commit]);

        Assert.False(this.Repository!.References.TryLookup("refs/success", out _));
        Assert.Equal(
            $"{Commit}\t\t'{Commit}' of {RepoUrl}\n",
            File.ReadAllText(Path.Combine(this.Repository.RepositoryPath!, "FETCH_HEAD")));
    }

    #endregion

    #region Authentication

    [Fact]
    public async Task BasicAuthentication()
    {
        this.Setup();
        this.handler.Intercept = request => RequireBasic(request, "user", "pass");

        await this.FetchAsync(RepoUrl, this.Options(_ => new GitUserPassCredential("user", "pass")));

        var request = Assert.Single(this.credentialRequests);
        Assert.Equal(RepoUrl, request.Url);
        Assert.Null(request.UsernameFromUrl);
        Assert.Equal(GitCredentialType.UserPassPlaintext, request.AllowedTypes);
        Assert.Equal(GitCredentialTarget.Remote, request.Target);
        Assert.Equal(1, request.Attempt);
        Assert.Null(request.Rejected);

        // The credential is sent up front on the later requests
        var requests = this.handler.Requests;
        Assert.Null(requests[0].Authorization);
        Assert.All(requests.Skip(1), r => Assert.Equal(GitHttpBackendHandler.BasicAuthorization("user", "pass"), r.Authorization));
        Assert.Equal(this.ServerReferences("refs/heads/"), this.ClientReferences("refs/remotes/test/"));
    }

    [Fact]
    public async Task StockUserPassCallbackAuthenticates()
    {
        // GitUserPassCredential.FromRequest with the user name from the URL.
        this.Setup();
        this.handler.Intercept = request => RequireBasic(request, "bob", "pass");

        await this.FetchAsync("http://bob@git.test/testrepo.git", this.Options(request => GitUserPassCredential.FromRequest(request, null, "pass")));

        var request = Assert.Single(this.credentialRequests);
        Assert.Equal("bob", request.UsernameFromUrl);
        Assert.Equal(this.ServerReferences("refs/heads/"), this.ClientReferences("refs/remotes/test/"));
    }

    [Fact]
    public async Task BasicAuthenticationWithUnicodeCredentials()
    {
        this.Setup();
        this.handler.Intercept = request => RequireBasic(request, "üser", "pässwörd");

        await this.FetchAsync(RepoUrl, this.Options(_ => new GitUserPassCredential("üser", "pässwörd")));

        Assert.Single(this.credentialRequests);
    }
    [Fact]
    public async Task RejectedCredentialsAskTheCallbackAgain()
    {
        this.Setup();
        this.handler.Intercept = request => RequireBasic(request, "user", "pass");

        var wrong = new GitUserPassCredential("user", "wrong");
        var right = new GitUserPassCredential("user", "pass");

        await this.FetchAsync(RepoUrl, this.Options(request => request.Attempt == 1 ? wrong : right));

        Assert.Equal([1, 2], this.credentialRequests.Select(r => r.Attempt));
        Assert.Null(this.credentialRequests[0].Rejected);
        Assert.Same(wrong, this.credentialRequests[1].Rejected);
    }

    [Fact]
    public async Task GivingUpFailsWithAnAuthenticationError()
    {
        // The callback is asked again after each authentication failure, until it stops.
        this.Setup();
        this.handler.Intercept = request => RequireBasic(request, "user", "pass");

        await Assert.ThrowsAsync<GitNetAuthException>(() =>
            this.FetchAsync(RepoUrl, this.Options(request => request.Attempt < 3 ? new GitUserPassCredential("foo", "bar") : null)));

        Assert.Equal(3, this.credentialRequests.Count);
    }
    [Fact]
    public async Task CallbackExceptionIsTunnelled()
    {
        // A failure from the credential callback is tunnelled through the fetch.
        this.Setup();
        this.handler.Intercept = request => RequireBasic(request, "user", "pass");

        await Assert.ThrowsAsync<CallbackFailedException>(() =>
            this.FetchAsync(RepoUrl, this.Options(_ => throw new CallbackFailedException())));
    }

    private sealed class CallbackFailedException : Exception;

    [Fact]
    public async Task AuthenticationWithoutCallbackFails()
    {
        this.Setup();
        this.handler.Intercept = request => RequireBasic(request, "user", "pass");

        // Without callbacks there is nothing to hand out the fake transport, so connect one directly
        using var remote = GitRemote.CreateDetached(RepoUrl);
        var transport = new GitSmartTransport(remote, owner => new GitSmartHttpSubTransport(owner, _ => this.handler), true);

        try
        {
            var error = await Assert.ThrowsAsync<GitNetAuthException>(async () => await transport.ConnectAsync(RepoUrl, GitDirection.Fetch, null));
            Assert.Equal("remote authentication required but no callback set", error.Message);
        }
        finally
        {
            transport.Dispose();
        }
    }

    [Fact]
    public async Task CallbackGivingNothingFails()
    {
        this.Setup();
        this.handler.Intercept = request => RequireBasic(request, "user", "pass");

        var error = await Assert.ThrowsAsync<GitNetAuthException>(() => this.FetchAsync(RepoUrl, this.Options(_ => null)));
        Assert.Equal("remote authentication required but no credentials were given", error.Message);
    }
    [Fact]
    public async Task CredentialsInTheUrlAreTriedFirst()
    {
        // The callback gives nothing, so the fetch fails.
        this.Setup();
        this.handler.Intercept = request => RequireBasic(request, "user", "pass");

        await this.FetchAsync("http://user:pass@git.test/testrepo.git", this.Options(_ => new GitUserPassCredential("fooooooo", "wrong")));

        Assert.Empty(this.credentialRequests);
        Assert.All(this.handler.Requests.Skip(1), r => Assert.Equal(GitHttpBackendHandler.BasicAuthorization("user", "pass"), r.Authorization));

        // The user info never goes on the wire as part of the URL
        Assert.All(this.handler.Requests, r => Assert.Empty(r.Uri.UserInfo));
    }
    [Fact]
    public async Task WrongCredentialsInTheUrlFallBackToTheCallback()
    {
        // Wrong credentials in the URL fall back to the callback's credentials.
        this.Setup();
        this.handler.Intercept = request => RequireBasic(request, "user", "pass");

        await this.FetchAsync("http://user:wrong@git.test/testrepo.git", this.Options(_ => new GitUserPassCredential("user", "pass")));

        var request = Assert.Single(this.credentialRequests);
        Assert.Equal(RepoUrl, request.Url);
        Assert.Equal("user", request.UsernameFromUrl);
        Assert.Equal(1, request.Attempt);

        var rejected = Assert.IsType<GitUserPassCredential>(request.Rejected);
        Assert.Equal("user", rejected.Username);
        Assert.Equal("wrong", rejected.Password);
    }

    [Fact]
    public async Task UnsupportedAuthenticationScheme()
    {
        this.Setup();
        this.handler.Intercept = _ => GitHttpBackendHandler.Unauthorized("Bearer realm=\"git\"");

        var error = await Assert.ThrowsAsync<GitNetAuthException>(() =>
            this.FetchAsync(RepoUrl, this.Options(_ => new GitUserPassCredential("user", "pass"))));

        Assert.Contains("do not support", error.Message);
        Assert.Empty(this.credentialRequests);
    }

    [Fact]
    public async Task RejectionWithoutAChallengeIsNotRetried()
    {
        // Forgejo and Gitea answer a wrong password with a 401 that has no WWW-Authenticate header
        this.Setup();
        this.handler.Intercept = request => request.Headers.Authorization == null
            ? GitHttpBackendHandler.Unauthorized("Basic realm=\"git\"")
            : GitHttpBackendHandler.Unauthorized();

        var error = await Assert.ThrowsAsync<GitNetAuthException>(() =>
            this.FetchAsync(RepoUrl, this.Options(_ => new GitUserPassCredential("user", "wrong"))));

        Assert.Equal("remote authentication failed: the credentials were rejected", error.Message);
        Assert.Single(this.credentialRequests);
    }

    [Fact]
    public async Task CredentialOfTheWrongTypeIsRefused()
    {
        this.Setup();
        this.handler.Intercept = request => RequireBasic(request, "user", "pass");

        await Assert.ThrowsAsync<GitNetAuthException>(() => this.FetchAsync(RepoUrl, this.Options(_ => new GitDefaultCredential())));
    }

    [Fact]
    public async Task ChallengeSchemesDecideTheAllowedTypes()
    {
        this.Setup();

        bool first = true;
        this.handler.Intercept = _ =>
        {
            if (!first)
            {
                return null;
            }

            first = false;
            return GitHttpBackendHandler.Unauthorized("Negotiate", "NTLM", "Basic realm=\"git\"");
        };

        await this.FetchAsync(RepoUrl, this.Options(_ => new GitUserPassCredential("user", "pass")));

        var request = Assert.Single(this.credentialRequests);
        Assert.Equal(GitCredentialType.UserPassPlaintext | GitCredentialType.Default, request.AllowedTypes);
    }
    // Proxy credentials are requested, and the proxy host and port come from the options.
    [Fact]
    public async Task ProxyAuthentication()
    {
        // The fake handler stands in for SocketsHttpHandler, so this checks the 407 handling, not the proxying
        this.Setup();

        bool challenged = false;
        this.handler.Intercept = _ =>
        {
            if (challenged)
            {
                return null;
            }

            challenged = true;
            var response = new HttpResponseMessage(HttpStatusCode.ProxyAuthenticationRequired) { Content = new ByteArrayContent([]) };
            response.Headers.TryAddWithoutValidation("Proxy-Authenticate", "Basic realm=\"proxy\"");
            return response;
        };

        var proxyRequests = new List<GitCredentialRequest>();
        var options = this.Options(_ => throw new InvalidOperationException("The remote did not ask for credentials"));
        options.ProxyOptions = new GitProxyOptions
        {
            ProxyType = GitProxyType.Specified,
            Url = "proxy.test:3128",
            Credentials = (request, _) =>
            {
                proxyRequests.Add(request);
                return ValueTask.FromResult<GitCredential?>(new GitUserPassCredential("proxyuser", "proxypass"));
            }
        };

        await this.FetchAsync(RepoUrl, options);

        var proxyRequest = Assert.Single(proxyRequests);
        Assert.Equal(GitCredentialTarget.Proxy, proxyRequest.Target);
        Assert.Equal("http://proxy.test:3128/", proxyRequest.Url);
        Assert.Equal(GitCredentialType.UserPassPlaintext, proxyRequest.AllowedTypes);
    }
    [Fact]
    public async Task ProxyCredentialsInTheUrlAreTriedFirst()
    {
        this.Setup();

        bool challenged = false;
        this.handler.Intercept = _ =>
        {
            if (challenged)
            {
                return null;
            }

            challenged = true;
            var response = new HttpResponseMessage(HttpStatusCode.ProxyAuthenticationRequired) { Content = new ByteArrayContent([]) };
            response.Headers.TryAddWithoutValidation("Proxy-Authenticate", "Basic realm=\"proxy\"");
            return response;
        };

        var options = this.Options();
        options.ProxyOptions = new GitProxyOptions
        {
            ProxyType = GitProxyType.Specified,
            Url = "http://puser:ppass@proxy.test:3128",
            Credentials = (_, _) => throw new InvalidOperationException("The URL credentials should have been used")
        };

        await this.FetchAsync(RepoUrl, options);
    }

    [Fact]
    public async Task InvalidProxyUrl()
    {
        // An invalid proxy URL fails the fetch.
        this.Setup();

        var options = this.Options();
        options.ProxyOptions = new GitProxyOptions { ProxyType = GitProxyType.Specified, Url = "http://:1234" };

        await Assert.ThrowsAsync<GitNetException>(() => this.FetchAsync(RepoUrl, options));
    }
    [Fact]
    public async Task AutoProxyWithEmptyConfigurationConnectsDirectly()
    {
        // An empty HTTP proxy setting means no proxy.
        this.Setup();
        this.Repository!.Config.Set("http.proxy", "");

        var options = this.Options();
        options.ProxyOptions = new GitProxyOptions { ProxyType = GitProxyType.Auto };

        await this.FetchAsync(RepoUrl, options);
    }

    #endregion

    #region Redirects

    [Fact]
    public async Task RedirectOnTheInitialRequestIsFollowed()
    {
        this.Setup();
        this.handler.Intercept = request => request.RequestUri!.AbsolutePath.StartsWith("/old/", StringComparison.Ordinal)
            ? GitHttpBackendHandler.Redirect("/testrepo.git/info/refs?service=git-upload-pack")
            : null;

        await this.FetchAsync(Host + "/old/testrepo.git", this.Options());

        // Later requests go to the new location
        Assert.Equal("/testrepo.git/git-upload-pack", this.handler.Requests.Last().Uri.PathAndQuery);
        Assert.Equal(this.ServerReferences("refs/heads/"), this.ClientReferences("refs/remotes/test/"));
    }

    private static HttpResponseMessage? RedirectInitialToOtherHost(HttpRequestMessage request)
    {
        return request.RequestUri!.Host == "old.test"
            ? GitHttpBackendHandler.Redirect(RepoUrl + "/info/refs?service=git-upload-pack")
            : null;
    }

    [Fact]
    public async Task RedirectToAnotherHostIsFollowedForTheInitialRequestByDefault()
    {
        // A redirect on the initial request is followed by default.
        this.Setup();
        this.handler.Intercept = RedirectInitialToOtherHost;

        await this.FetchAsync("http://old.test/testrepo.git", this.Options());

        Assert.Equal("git.test", this.handler.Requests.Last().Uri.Host);
    }

    [Fact]
    public async Task RedirectToAnotherHostIsRefusedWhenRedirectsAreOff()
    {
        // With redirects disabled, a redirect is not followed.
        this.Setup();
        this.handler.Intercept = RedirectInitialToOtherHost;

        var options = this.Options();
        options.FollowRedirects = GitRemoteRedirectType.None;

        await Assert.ThrowsAsync<GitNetException>(() => this.FetchAsync("http://old.test/testrepo.git", options));
    }

    [Fact]
    public async Task RedirectToAnotherHostOnALaterRequestIsRefusedByDefault()
    {
        // By default, a redirect on a later request fails.
        this.Setup();
        this.handler.Intercept = request => request.Method == HttpMethod.Post && request.RequestUri!.Host == "git.test"
            ? GitHttpBackendHandler.Redirect("http://other.test/testrepo.git/git-upload-pack", HttpStatusCode.TemporaryRedirect)
            : null;

        await Assert.ThrowsAsync<GitNetException>(() => this.FetchAsync(RepoUrl, this.Options()));
    }

    [Fact]
    public async Task RedirectToAnotherHostIsFollowedForTheInitialRequestWhenInitialRedirectsAreAllowed()
    {
        this.Setup();
        this.handler.Intercept = RedirectInitialToOtherHost;

        var options = this.Options();
        options.FollowRedirects = GitRemoteRedirectType.Initial;

        await this.FetchAsync("http://old.test/testrepo.git", options);

        Assert.Equal("git.test", this.handler.Requests.Last().Uri.Host);
    }

    [Fact]
    public async Task RedirectToAnotherHostOnALaterRequestIsRefusedWhenInitialRedirectsAreAllowed()
    {
        this.Setup();
        this.handler.Intercept = request => request.Method == HttpMethod.Post && request.RequestUri!.Host == "git.test"
            ? GitHttpBackendHandler.Redirect("http://other.test/testrepo.git/git-upload-pack", HttpStatusCode.TemporaryRedirect)
            : null;

        var options = this.Options();
        options.FollowRedirects = GitRemoteRedirectType.Initial;

        await Assert.ThrowsAsync<GitNetException>(() => this.FetchAsync(RepoUrl, options));
    }

    [Fact]
    public async Task RedirectToAnotherHostOnALaterRequestIsFollowedWhenAllRedirectsAreAllowed()
    {
        this.Setup();
        this.handler.Intercept = request => request.Method == HttpMethod.Post && request.RequestUri!.Host == "git.test"
            ? GitHttpBackendHandler.Redirect("http://other.test/testrepo.git/git-upload-pack", HttpStatusCode.TemporaryRedirect)
            : null;

        var options = this.Options();
        options.FollowRedirects = GitRemoteRedirectType.All;

        await this.FetchAsync(RepoUrl, options);

        Assert.Equal("other.test", this.handler.Requests.Last().Uri.Host);
    }

    [Fact]
    public async Task FollowRedirectsConfiguration()
    {
        // With redirects turned off in the configuration, the fetch is not redirected.
        this.Setup();
        this.handler.Intercept = RedirectInitialToOtherHost;
        this.Repository!.Config.Set("http.followRedirects", "false");

        await Assert.ThrowsAsync<GitNetException>(() => this.FetchAsync("http://old.test/testrepo.git", this.Options()));
    }

    [Fact]
    public async Task AuthenticationAfterARedirectIsForTheNewHost()
    {
        // Authentication stays with the current host: a later redirect to another host is refused.
        this.Setup();
        this.handler.Intercept = request => RedirectInitialToOtherHost(request) ?? RequireBasic(request, "user", "pass");

        await this.FetchAsync("http://old.test/testrepo.git", this.Options(_ => new GitUserPassCredential("user", "pass")));

        Assert.Equal(RepoUrl, Assert.Single(this.credentialRequests).Url);
    }

    [Fact]
    public async Task EndlessRedirectsFail()
    {
        this.Setup();
        this.handler.Intercept = _ => GitHttpBackendHandler.Redirect("/testrepo.git/info/refs?service=git-upload-pack", HttpStatusCode.Found);

        var error = await Assert.ThrowsAsync<GitNetException>(() => this.FetchAsync(RepoUrl, this.Options()));
        Assert.Contains("too many redirects", error.Message);
    }

    #endregion

    #region Headers and errors
    [Fact]
    public async Task CustomHeadersAreSent()
    {
        this.Setup();

        var options = this.Options();
        options.CustomHeaders = ["X-Custom: this should be ok"];

        await this.FetchAsync(RepoUrl, options);

        Assert.All(this.handler.Requests, r => Assert.Equal("this should be ok", r.Headers["X-Custom"]));
    }
    [Fact]
    public async Task LongCustomHeaderIsSent()
    {
        // A long custom header is sent.
        this.Setup();

        string value = new('a', 1500);
        var options = this.Options();
        options.CustomHeaders = [$"X-Custom: {value}"];

        await this.FetchAsync(RepoUrl, options);

        Assert.All(this.handler.Requests, r => Assert.Equal(value, r.Headers["X-Custom"]));
    }
    [Theory]
    [InlineData("")]
    [InlineData("this is a header about nothing")]
    [InlineData("X-Custom: almost OK\n")]
    [InlineData("Accept: defined-by-git")]
    public async Task InvalidCustomHeadersAreRefused(string header)
    {
        // Custom headers are sent with each request.
        this.Setup();

        var options = this.Options();
        options.CustomHeaders = [header];

        await Assert.ThrowsAsync<GitNetException>(() => this.FetchAsync(RepoUrl, options));
        Assert.Empty(this.handler.Requests);
    }
    [Fact]
    public async Task AuthorizationThroughACustomHeader()
    {
        // A custom header with an unrelated name is accepted.
        this.Setup();
        this.handler.Intercept = request => RequireBasic(request, "user", "pass");

        var options = this.Options();
        options.CustomHeaders = [$"Authorization: {GitHttpBackendHandler.BasicAuthorization("user", "pass")}"];

        await this.FetchAsync(RepoUrl, options);
    }

    [Fact]
    public async Task NotFound()
    {
        this.Setup();

        var error = await Assert.ThrowsAsync<GitNetException>(() => this.FetchAsync(Host + "/missing.git", this.Options()));
        Assert.Contains("404", error.Message);
    }

    [Fact]
    public async Task WrongContentType()
    {
        this.Setup();
        this.handler.Intercept = _ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("<html></html>", Encoding.UTF8, "text/html")
        };

        var error = await Assert.ThrowsAsync<GitNetException>(() => this.FetchAsync(RepoUrl, this.Options()));
        Assert.Contains("content-type", error.Message);
    }

    [Fact]
    public async Task UserAgentFollowsTheOptions()
    {
        this.Setup();

        GitOptions.OverrideForThread(new UserAgentOverride());

        try
        {
            using var remote = this.Repository!.Remotes.Create("test", RepoUrl);
            await remote.ConnectAsync(GitDirection.Fetch, this.ConnectOptions());
        }
        finally
        {
            GitOptions.OverrideForThread(null);
        }

        Assert.Equal("product/1.0 (comment)", this.handler.Requests[0].Headers["User-Agent"]);
    }

    private sealed class UserAgentOverride : GitOptions.IOverride
    {
        public string? UserAgent => "comment";
        public string? UserAgentProduct => "product/1.0";
    }

    #endregion

    [Fact]
    public void ParseAuthChallenges()
    {
        var (schemes, types) = GitSmartHttpSubTransport.ParseAuthChallenges(
        [
            new("Basic", "realm=\"x\""),
            new("Digest", "realm=\"x\""),
            new("Bearer", null)
        ]);

        Assert.Equal(HttpAuthSchemeType.Basic | HttpAuthSchemeType.Digest, schemes);
        Assert.Equal(GitCredentialType.UserPassPlaintext, types);

        (schemes, types) = GitSmartHttpSubTransport.ParseAuthChallenges([new("Negotiate", null)]);

        Assert.Equal(HttpAuthSchemeType.Negotiate, schemes);
        Assert.Equal(GitCredentialType.UserPassPlaintext | GitCredentialType.Default, types);
    }

    [Fact]
    public void CustomHeaderValidationAcceptsWellFormedHeaders()
    {
        GitRemoteConnectOptions.ValidateCustomHeaders(ImmutableArray.Create("X-A: b", "X-Empty:").AsSpan());
    }
}
