namespace SharpGit2.Managed.Tests.Network;

/// <summary>
/// The ssh-exec transport refuses options injected through the user name, host name or path. SSH isn't supported yet.
/// </summary>
public sealed class SshExecTests
{
    private const string NotPorted = "The SSH transport isn't ported yet";

    [Fact(Skip = NotPorted)]
    public void RejectInjectionUsername()
    {
    }

    [Fact(Skip = NotPorted)]
    public void RejectInjectionHostname()
    {
    }

    [Fact(Skip = NotPorted)]
    public void RejectInjectionPath()
    {
    }
}
