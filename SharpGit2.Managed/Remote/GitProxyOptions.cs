using JetBrains.Annotations;

namespace SharpGit2.Managed.Remote;

/// <summary>
/// How to connect through a proxy.
/// </summary>
[PublicAPI]
public sealed class GitProxyOptions
{
    /// <summary>
    /// Whether and how to use a proxy. The default is no proxy, even when the proxy environment variables are set.
    /// </summary>
    public GitProxyType ProxyType { get; set; }

    /// <summary>
    /// The proxy URL when <see cref="ProxyType"/> is <see cref="GitProxyType.Specified"/>. It may contain a user
    /// name and password, which are tried before <see cref="Credentials"/>.
    /// </summary>
    public string? Url { get; set; }

    /// <summary>
    /// Supplies credentials when the proxy asks for them (HTTP 407). Requests have
    /// <see cref="GitCredentialRequest.Target"/> set to <see cref="GitCredentialTarget.Proxy"/>.
    /// </summary>
    public GitCredentialAcquireCallback? Credentials { get; set; }
}

/// <summary>
/// The kinds of proxy to use.
/// </summary>
public enum GitProxyType
{
    /// <summary>
    /// Don't use a proxy.
    /// </summary>
    None,

    /// <summary>
    /// Look up the proxy like git does: <c>remote.&lt;name&gt;.proxy</c>, then <c>http.&lt;url&gt;.proxy</c>
    /// (from the most to the least specific URL), then <c>http.proxy</c>, then the <c>http_proxy</c> /
    /// <c>https_proxy</c> environment variables (honoring <c>no_proxy</c>).
    /// </summary>
    Auto,

    /// <summary>
    /// Use <see cref="GitProxyOptions.Url"/>.
    /// </summary>
    Specified
}
