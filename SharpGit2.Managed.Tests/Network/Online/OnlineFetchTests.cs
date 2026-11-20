using System.Security.Cryptography.X509Certificates;
using System.Text;

using SharpGit2.Managed.RefSpec;
using SharpGit2.Managed.Remote;
using SharpGit2.Managed.Tests.Network.Remote;

namespace SharpGit2.Managed.Tests.Network.Online;

/// <summary>
/// Fetches from a real Forgejo/Gitea server: the fetch tests, and the authentication and certificate tests done as
/// fetches. The clone tests are in the clone classes.
/// </summary>
/// <remarks>
/// Configure the server with <see cref="OnlineTestSettings"/>; without it every test is skipped. Run only these
/// with <c>--filter Category=Online</c>, or leave them out with <c>--filter Category!=Online</c>.
/// </remarks>
[Trait("Category", OnlineTestSettings.Category)]
public class OnlineFetchTests : SharpGit2RepositoryTestBase
{
    private const string ReachableCommit = "be3563ae3f795b2b4353bcce3a527ad0a4f7f644";

    private readonly List<GitCredentialRequest> credentialRequests = [];
    private int updateCount;

    private void Setup()
    {
        this.CreateSandbox(nameof(OnlineFetchTests), null);
        this.Repository = GitRepository.InitRepository(Path.Combine(this.SandboxPath, "fetch"), false);
    }

    private RemoteCallbacks Callbacks(Func<GitCredentialRequest, GitCredential?>? credentials = null)
    {
        return new RemoteCallbacks
        {
            updateReference = (string _, in GitObjectID _, in GitObjectID _, GitRefSpec? _) => this.updateCount++,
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

    private async Task FetchAsync(string url, GitFetchOptions? options = null, IEnumerable<string>? refSpecs = null)
    {
        using var remote = this.Repository!.Remotes.Create("test", url);
        await remote.FetchAsync(refSpecs, options);
    }

    private Dictionary<string, GitObjectID> References(string prefix)
    {
        var repo = this.Repository!;

        return repo.References.EnumerateReferenceNames()
            .Where(name => name.StartsWith(prefix, StringComparison.Ordinal))
            .ToDictionary(name => name[prefix.Length..], name => repo.References.NameToId(name));
    }

    private static GitCredential UserPass() => new GitUserPassCredential(OnlineTestSettings.RequireUser(), OnlineTestSettings.RequirePassword());

    private static GitCredential UserToken() => new GitUserPassCredential(OnlineTestSettings.RequireUser(), OnlineTestSettings.RequireToken());

    /// <summary>
    /// Fetches, then checks that every advertised branch arrived and that progress was reported.
    /// </summary>
    private async Task DoFetchAsync(string url, GitRemoteAutoTagOption tags, bool acceptCertificate = false)
    {
        this.Setup();

        ulong bytesReceived = 0;
        var options = this.Options();
        options.DownloadTags = tags;
        ((RemoteCallbacks)options.Callbacks!).transferProgress = stats => bytesReceived = stats.ReceivedBytes;

        if (acceptCertificate)
        {
            ((RemoteCallbacks)options.Callbacks!).certificateCheck = (_, _, _) => GitCertificateCheckResult.Accept;
        }

        using var remote = this.Repository!.Remotes.Create("test", url);
        await remote.FetchAsync(null, options);

        var advertisedBranches = remote.EnumerateRemoteReferences()
            .Where(head => head.Name.StartsWith("refs/heads/", StringComparison.Ordinal))
            .ToDictionary(head => head.Name["refs/heads/".Length..], head => head.Oid);

        Assert.NotEmpty(advertisedBranches);
        Assert.Equal(advertisedBranches, this.References("refs/remotes/test/"));
        Assert.True(bytesReceived > 0);

        int tagCount = this.References("refs/tags/").Count;

        if (tags == GitRemoteAutoTagOption.None)
        {
            Assert.Equal(0, tagCount);
        }
        else
        {
            Assert.True(tagCount > 0);
        }

        // One update per created remote-tracking branch and tag
        Assert.Equal(advertisedBranches.Count + tagCount, this.updateCount);
    }

    [Fact]
    public Task DefaultHttp() => this.DoFetchAsync(OnlineTestSettings.RepoUrl(OnlineTestSettings.PublicRepo), GitRemoteAutoTagOption.Auto);

    [Fact]
    public Task DefaultHttps()
    {
        // The test HTTPS server has a self-signed certificate
        return this.DoFetchAsync(OnlineTestSettings.HttpsRepoUrl(OnlineTestSettings.PublicRepo), GitRemoteAutoTagOption.Auto, acceptCertificate: true);
    }

    [Fact]
    public Task NoTagsHttp() => this.DoFetchAsync(OnlineTestSettings.RepoUrl(OnlineTestSettings.PublicRepo), GitRemoteAutoTagOption.None);

    [Fact]
    public async Task FetchTwice()
    {
        // Fetching twice in a row succeeds.
        this.Setup();

        using var remote = this.Repository!.Remotes.Create("test", OnlineTestSettings.RepoUrl(OnlineTestSettings.PublicRepo));

        await remote.ConnectAsync(GitDirection.Fetch);
        await remote.DownloadAsync();
        remote.Disconnect();

        await remote.ConnectAsync(GitDirection.Fetch);
        await remote.DownloadAsync();
        remote.Disconnect();
    }

    [Fact]
    public async Task Twice()
    {
        // Fetches twice from the same remote.
        this.Setup();

        using var remote = this.Repository!.Remotes.Create("test", OnlineTestSettings.RepoUrl(OnlineTestSettings.PublicRepo));

        await remote.FetchAsync();
        await remote.FetchAsync();
    }

    [Fact]
    public async Task FetchWithEmptyHttpProxy()
    {
        // An empty HTTP proxy setting means no proxy.
        this.Setup();
        this.Repository!.Config.Set("http.proxy", "");

        var options = new GitFetchOptions { ProxyOptions = new GitProxyOptions { ProxyType = GitProxyType.Auto } };

        await this.FetchAsync(OnlineTestSettings.RepoUrl(OnlineTestSettings.PublicRepo), options);
    }

    [Fact]
    public async Task DoesntRetrieveAPackWhenTheRepositoryIsUpToDate()
    {
        // Fetching an up-to-date repository retrieves no pack. This test fetches instead of cloning first.
        this.Setup();

        using var remote = this.Repository!.Remotes.Create("test", OnlineTestSettings.RepoUrl(OnlineTestSettings.PublicRepo));
        await remote.FetchAsync();

        bool invoked = false;
        this.updateCount = 0;

        var callbacks = this.Callbacks();
        callbacks.transferProgress = _ => invoked = true;

        await remote.ConnectAsync(GitDirection.Fetch, new GitRemoteConnectOptions { Callbacks = callbacks });
        await remote.DownloadAsync(null, new GitFetchOptions { Callbacks = callbacks });

        Assert.False(invoked);

        remote.UpdateTips(callbacks, GitRemoteUpdateFlags.FetchHead);
        Assert.Equal(0, this.updateCount);

        remote.Disconnect();
    }

    [Fact]
    public async Task ReportUnchangedTips()
    {
        // Unchanged tips are reported.
        this.Setup();

        using var remote = this.Repository!.Remotes.Create("test", OnlineTestSettings.RepoUrl(OnlineTestSettings.PublicRepo));
        await remote.FetchAsync();

        this.updateCount = 0;
        var callbacks = this.Callbacks();

        await remote.ConnectAsync(GitDirection.Fetch, new GitRemoteConnectOptions { Callbacks = callbacks });
        await remote.DownloadAsync(null, new GitFetchOptions { Callbacks = callbacks });

        remote.UpdateTips(callbacks, GitRemoteUpdateFlags.ReportUnchanged);
        Assert.True(this.updateCount > 0);

        remote.Disconnect();
    }

    [Fact]
    public async Task CanCancel()
    {
        // The progress callback cancels the download half way.
        this.Setup();

        var callbacks = this.Callbacks();
        callbacks.transferProgress = stats =>
        {
            if (stats.ReceivedObjects > stats.TotalObjects / 2)
            {
                throw new CancelledAtHalfException();
            }
        };

        using var remote = this.Repository!.Remotes.Create("test", OnlineTestSettings.RepoUrl(OnlineTestSettings.PublicRepo));

        await remote.ConnectAsync(GitDirection.Fetch, new GitRemoteConnectOptions { Callbacks = callbacks });
        await Assert.ThrowsAsync<CancelledAtHalfException>(() => remote.DownloadAsync(null, new GitFetchOptions { Callbacks = callbacks }));
        remote.Disconnect();
    }

    private sealed class CancelledAtHalfException : Exception;

    [Fact]
    public async Task LsDisconnected()
    {
        // The advertised references are still listed after disconnecting.
        this.Setup();

        using var remote = this.Repository!.Remotes.Create("test", OnlineTestSettings.RepoUrl(OnlineTestSettings.PublicRepo));
        await remote.ConnectAsync(GitDirection.Fetch);

        int before = remote.EnumerateRemoteReferences().Count();
        remote.Disconnect();
        int after = remote.EnumerateRemoteReferences().Count();

        Assert.Equal(before, after);
    }

    [Fact]
    public async Task RemoteSymrefs()
    {
        // Symbolic references on the remote are listed.
        this.Setup();

        using var remote = this.Repository!.Remotes.Create("test", OnlineTestSettings.RepoUrl(OnlineTestSettings.PublicRepo));
        await remote.ConnectAsync(GitDirection.Fetch);
        remote.Disconnect();

        var head = remote.EnumerateRemoteReferences().First();

        Assert.Equal("HEAD", head.Name);
        Assert.Equal("refs/heads/master", head.SymRefTarget);
    }

    [Fact]
    public async Task FetchReachableCommit()
    {
        // Fetches a reachable commit.
        this.Setup();

        string url = OnlineTestSettings.RepoUrl(OnlineTestSettings.PublicRepo);

        await this.FetchAsync(url, null, [$"+{ReachableCommit}:refs/success"]);

        Assert.Equal(GitObjectID.Parse(ReachableCommit, GitObjectIDType.SHA1), this.Repository!.References.NameToId("refs/success"));
        Assert.Equal(
            $"{ReachableCommit}\t\t'{ReachableCommit}' of {url}\n",
            File.ReadAllText(Path.Combine(this.Repository.RepositoryPath!, "FETCH_HEAD")));
    }

    [Fact]
    public async Task FetchReachableCommitWithoutDestination()
    {
        // Fetches a reachable commit without a destination.
        this.Setup();

        string url = OnlineTestSettings.RepoUrl(OnlineTestSettings.PublicRepo);

        await this.FetchAsync(url, null, [ReachableCommit]);

        Assert.False(this.Repository!.References.TryLookup("refs/success", out _));
        Assert.Equal(
            $"{ReachableCommit}\t\t'{ReachableCommit}' of {url}\n",
            File.ReadAllText(Path.Combine(this.Repository.RepositoryPath!, "FETCH_HEAD")));
    }

    #region Authentication

    [Fact]
    public async Task PrivateRepositoryWithPassword()
    {
        // Fetches a private repository with a password.
        this.Setup();

        string url = OnlineTestSettings.RepoUrl(OnlineTestSettings.PrivateRepo);
        await this.FetchAsync(url, this.Options(_ => UserPass()));

        var request = this.credentialRequests[0];
        Assert.Equal(url, request.Url);
        Assert.Equal(GitCredentialTarget.Remote, request.Target);
        Assert.True(request.AllowedTypes.HasFlag(GitCredentialType.UserPassPlaintext));
        Assert.Equal(1, request.Attempt);
        Assert.Null(request.Rejected);

        Assert.NotEmpty(this.References("refs/remotes/test/"));
    }

    [Fact]
    public async Task PrivateRepositoryWithToken()
    {
        this.Setup();

        await this.FetchAsync(OnlineTestSettings.RepoUrl(OnlineTestSettings.PrivateRepo), this.Options(_ => UserToken()));

        Assert.Single(this.credentialRequests);
        Assert.NotEmpty(this.References("refs/remotes/test/"));
    }

    [Fact]
    public async Task PrivateRepositoryWithoutCredentialsFails()
    {
        this.Setup();

        await Assert.ThrowsAsync<GitNetAuthException>(() =>
            this.FetchAsync(OnlineTestSettings.RepoUrl(OnlineTestSettings.PrivateRepo), this.Options(_ => null)));
    }

    [Fact]
    public async Task WrongPasswordIsNotRetried()
    {
        // The callback isn't asked again here: Forgejo leaves out the challenge when it rejects a credential, so the fetch
        // fails after one try, as it does with git. SmartHttpTests covers the retry against a server that does challenge.
        this.Setup();

        var wrong = new GitUserPassCredential(OnlineTestSettings.RequireUser(), "definitely-not-the-password");

        var ex = await Assert.ThrowsAsync<GitNetAuthException>(() => this.FetchAsync(
            OnlineTestSettings.RepoUrl(OnlineTestSettings.PrivateRepo),
            this.Options(_ => wrong)));

        Assert.Equal("remote authentication failed: the credentials were rejected", ex.Message);
        Assert.Single(this.credentialRequests);
    }

    [Fact]
    public async Task CredentialsInTheUrl()
    {
        // The callback gives nothing, so the fetch fails.
        this.Setup();

        var url = new UriBuilder(OnlineTestSettings.RepoUrl(OnlineTestSettings.PrivateRepo))
        {
            UserName = Uri.EscapeDataString(OnlineTestSettings.RequireUser()),
            Password = Uri.EscapeDataString(OnlineTestSettings.RequireToken())
        };

        await this.FetchAsync(url.Uri.AbsoluteUri, this.Options(_ => new GitUserPassCredential("fooooooo", "wrong")));

        Assert.Empty(this.credentialRequests);
        Assert.NotEmpty(this.References("refs/remotes/test/"));

        // FETCH_HEAD doesn't keep the credentials
        Assert.All(this.Repository!.ReadFetchHead(), entry => Assert.Equal(OnlineTestSettings.RepoUrl(OnlineTestSettings.PrivateRepo), entry.RemoteUrl));
    }

    [Fact]
    public async Task WrongCredentialsInTheUrlAreNotRetried()
    {
        // The callback isn't asked once the URL credentials fail: Forgejo leaves out the challenge when it rejects them,
        // so the fetch fails without asking, as it does with git. SmartHttpTests covers the fallback.
        this.Setup();

        var url = new UriBuilder(OnlineTestSettings.RepoUrl(OnlineTestSettings.PrivateRepo))
        {
            UserName = "fooooooo",
            Password = "TotallyInvalidPassword42!"
        };

        var ex = await Assert.ThrowsAsync<GitNetAuthException>(() => this.FetchAsync(
            url.Uri.AbsoluteUri,
            this.Options(_ => throw new InvalidOperationException("The callback should not be asked"))));

        Assert.Equal("remote authentication failed: the credentials were rejected", ex.Message);
        Assert.Empty(this.credentialRequests);
    }

    [Fact]
    public async Task CredentialsViaCustomHeader()
    {
        // A custom header with an unrelated name is accepted.
        this.Setup();

        string basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{OnlineTestSettings.RequireUser()}:{OnlineTestSettings.RequireToken()}"));

        var options = this.Options(_ => throw new InvalidOperationException("The custom header should have authenticated"));
        options.CustomHeaders = [$"Authorization: Basic {basic}"];

        await this.FetchAsync(OnlineTestSettings.RepoUrl(OnlineTestSettings.PrivateRepo), options);
    }

    #endregion

    #region Certificates (HTTPS with a self-signed certificate)

    [Fact]
    public async Task SelfSignedCertificateIsRejectedByDefault()
    {
        // A self-signed certificate is rejected by default.
        this.Setup();

        await Assert.ThrowsAsync<GitNetCertificateException>(() =>
            this.FetchAsync(OnlineTestSettings.HttpsRepoUrl(OnlineTestSettings.PublicRepo), this.Options()));
    }

    [Fact]
    public async Task CertificateCheckCanAcceptASelfSignedCertificate()
    {
        // The certificate check callback can accept a self-signed certificate.
        this.Setup();

        var checks = new List<(GitCertificate Certificate, bool Valid, string Host, byte[] Raw)>();
        var options = this.Options();
        ((RemoteCallbacks)options.Callbacks!).certificateCheck = (certificate, valid, host) =>
        {
            checks.Add((certificate, valid, host, ((GitCertificateX509)certificate).RawData.ToArray()));
            return GitCertificateCheckResult.Accept;
        };

        string url = OnlineTestSettings.HttpsRepoUrl(OnlineTestSettings.PublicRepo);
        await this.FetchAsync(url, options);

        Assert.NotEmpty(checks);
        Assert.All(checks, check =>
        {
            Assert.IsType<GitCertificateX509>(check.Certificate);
            Assert.False(check.Valid);
            Assert.Equal(new Uri(url).Host, check.Host);

            using var parsed = X509CertificateLoader.LoadCertificate(check.Raw);
            Assert.NotNull(parsed.Subject);
        });

        Assert.NotEmpty(this.References("refs/remotes/test/"));
    }

    [Fact]
    public async Task CertificateCheckCanReject()
    {
        // The certificate check callback can reject a certificate.
        this.Setup();

        var options = this.Options();
        ((RemoteCallbacks)options.Callbacks!).certificateCheck = (_, _, _) => GitCertificateCheckResult.Reject;

        var error = await Assert.ThrowsAsync<GitNetCertificateException>(() =>
            this.FetchAsync(OnlineTestSettings.HttpsRepoUrl(OnlineTestSettings.PublicRepo), options));

        Assert.Contains("user rejected certificate", error.Message);
    }

    [Fact]
    public async Task CertificateCheckUseDefaultRejectsASelfSignedCertificate()
    {
        this.Setup();

        var options = this.Options();
        ((RemoteCallbacks)options.Callbacks!).certificateCheck = (_, _, _) => GitCertificateCheckResult.UseDefault;

        await Assert.ThrowsAsync<GitNetCertificateException>(() =>
            this.FetchAsync(OnlineTestSettings.HttpsRepoUrl(OnlineTestSettings.PublicRepo), options));
    }

    [Fact]
    public async Task CertificateCheckExceptionIsTunnelled()
    {
        this.Setup();

        var options = this.Options();
        ((RemoteCallbacks)options.Callbacks!).certificateCheck = (_, _, _) => throw new CertificateCallbackException();

        await Assert.ThrowsAsync<CertificateCallbackException>(() =>
            this.FetchAsync(OnlineTestSettings.HttpsRepoUrl(OnlineTestSettings.PublicRepo), options));
    }

    private sealed class CertificateCallbackException : Exception;

    [Fact]
    public async Task AuthenticatedFetchOverHttps()
    {
        this.Setup();

        var options = this.Options(_ => UserToken());
        ((RemoteCallbacks)options.Callbacks!).certificateCheck = (_, _, _) => GitCertificateCheckResult.Accept;

        await this.FetchAsync(OnlineTestSettings.HttpsRepoUrl(OnlineTestSettings.PrivateRepo), options);

        Assert.Single(this.credentialRequests);
        Assert.NotEmpty(this.References("refs/remotes/test/"));
    }

    #endregion
}
