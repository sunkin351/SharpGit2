using System.Collections.Immutable;

using JetBrains.Annotations;

namespace SharpGit2.Managed.Remote.Push;

/// <summary>
/// Options for <see cref="GitRemote.PushAsync"/> and <see cref="GitRemote.UploadAsync"/>.
/// </summary>
[PublicAPI]
public sealed class GitPushOptions
{
    /// <summary>
    /// Callbacks for progress, credentials, certificates, the push negotiation and the per-reference results.
    /// </summary>
    public IGitRemoteCallbacks? Callbacks { get; set; }

    /// <summary>
    /// How to connect through a proxy, or <see langword="null"/> for no proxy (see <see cref="GitProxyType.Auto"/> to use
    /// the configured one).
    /// </summary>
    public GitProxyOptions? ProxyOptions { get; set; }

    /// <summary>
    /// The number of threads the pack builder may use, or 0 to pick automatically. The default is 1.
    /// </summary>
    public uint PackBuilderParallelism { get; set; } = 1;

    /// <summary>
    /// Whether to follow HTTP redirects. Unset (0) uses the "http.followRedirects" configuration.
    /// </summary>
    public GitRemoteRedirectType FollowRedirects { get; set; }

    /// <summary>
    /// Extra HTTP headers ("Name: value") to send.
    /// </summary>
    public ImmutableArray<string> CustomHeaders { get; set; }

    /// <summary>
    /// "Push options" (<c>git push -o</c>) to deliver to the server's hooks. The server must support them.
    /// </summary>
    public ImmutableArray<string> RemotePushOptions { get; set; }
}
