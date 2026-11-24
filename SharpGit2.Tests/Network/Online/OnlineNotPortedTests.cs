namespace SharpGit2.Managed.Tests.Network.Online;

/// <summary>
/// Online tests that need features SharpGit2 doesn't have yet: the SSH transport, the server timeout options, and
/// custom TLS trust (certificate locations and X.509 certificates).
/// </summary>
/// <remarks>
/// Not written at all, as they depend on particular public hosts rather than on SharpGit2: the clone tests against
/// googlesource, Azure DevOps (including paths with whitespace), GitHub's redirect to HTTPS and a namespaced server
/// from the environment; the proxy tests that need a real proxy (the proxy handling is covered offline in
/// SmartHttpTests); the fetch proxy test; and the badssl.com certificate tests (the rejection of an untrusted
/// certificate is covered by OnlineFetchTests against the test server's self-signed one).
/// </remarks>
[Trait("Category", OnlineTestSettings.Category)]
public sealed class OnlineNotPortedTests
{
    private const string NoSsh = "The SSH transport isn't ported yet";
    private const string NoTimeouts = "The server timeout options aren't ported yet";
    private const string NoCustomCerts = "The custom TLS certificate options aren't ported yet";
    private const string NoGitProtocol = "The git:// transport isn't ported yet";

    [Fact(Skip = NoSsh)]
    public void SshGithub()
    {
    }

    [Fact(Skip = NoSsh)]
    public void SshGithubShallow()
    {
    }

    [Fact(Skip = NoSsh)]
    public void SshAuthMethods()
    {
    }

    [Fact(Skip = NoSsh)]
    public void SshCertcheckAcceptsUnknown()
    {
    }

    [Fact(Skip = NoSsh)]
    public void SshCertcheckOverrideKnownhosts()
    {
    }

    [Fact(Skip = NoSsh)]
    public void SshWithPaths()
    {
    }

    [Fact(Skip = NoSsh)]
    public void SshCannotChangeUsername()
    {
    }

    [Fact(Skip = NoSsh)]
    public void SshCert()
    {
    }

    [Fact(Skip = NoSsh)]
    public void SshMemoryAuth()
    {
    }

    [Fact(Skip = NoSsh)]
    public void SshTimeoutNoInfiniteLoop()
    {
    }

    [Fact(Skip = NoTimeouts)]
    public void ConnectTimeoutConfigurable()
    {
    }

    [Fact(Skip = NoTimeouts)]
    public void ConnectTimeoutDefault()
    {
    }

    [Fact(Skip = NoTimeouts)]
    public void TimeoutConfigurableTimesOut()
    {
    }

    [Fact(Skip = NoTimeouts)]
    public void TimeoutConfigurableSucceedsSlowly()
    {
    }

    [Fact(Skip = NoCustomCerts)]
    public void CustomCertFile()
    {
    }

    [Fact(Skip = NoCustomCerts)]
    public void CustomCertPath()
    {
    }

    [Fact(Skip = NoCustomCerts)]
    public void CustomCertRawX509()
    {
    }

    [Fact(Skip = NoGitProtocol)]
    public void NoTagsGit()
    {
    }
}
