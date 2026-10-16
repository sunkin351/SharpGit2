namespace SharpGit2.Managed.Remote;

public sealed class GitProxyOptions
{
    public GitProxyType ProxyType { get; set; }

    public string Url { get; set; }

    public GitCredential? Credentials { get; set; }
}

public enum GitProxyType
{
    None,
    Auto,
    Specified
}