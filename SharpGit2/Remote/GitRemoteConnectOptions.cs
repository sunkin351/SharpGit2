using System.Collections.Immutable;

using JetBrains.Annotations;

using SharpGit2.Managed.Remote.Push;

namespace SharpGit2.Managed.Remote;

internal struct GitRemoteConnectOptionsInternal
{
    /// <summary>Callbacks for progress, credentials and certificates.</summary>
    public IGitRemoteCallbacks? Callbacks;
    /// <summary>Whether to follow HTTP redirects. Unset (0) uses the "http.followRedirects" configuration.</summary>
    public GitRemoteRedirectType FollowRedirects;
    /// <summary>Extra HTTP headers ("Name: value") to send.</summary>
    public ImmutableArray<string> CustomHeaders;
    /// <summary>
    /// How to connect through a proxy, or <see langword="null"/> for no proxy (see <see cref="GitProxyType.Auto"/> to
    /// use the configured one).
    /// </summary>
    public GitProxyOptions? ProxyOptions;

    public GitRemoteConnectOptionsInternal Normalize(GitRepository? repository)
    {
        GitRemoteConnectOptions.ValidateCustomHeaders(this.CustomHeaders.AsSpan());

        if (this.FollowRedirects == 0)
        {
            string? value = repository?.Config.GetString("http.followRedirects");

            GitRemoteRedirectType redirectType;
            if (value == null || string.Equals(value, "initial", StringComparison.OrdinalIgnoreCase))
            {
                redirectType = GitRemoteRedirectType.Initial;
            }
            else
            {
                redirectType = bool.TryParse(value, out bool b)
                    ? (b ? GitRemoteRedirectType.All : GitRemoteRedirectType.None)
                    : throw new GitConfigException($"Invalid configuration setting '{value}' for 'http.followRedirects'!");
            }

            return this with { FollowRedirects = redirectType };
        }

        return this;
    }
}

/// <summary>Options for connecting to a remote.</summary>
[PublicAPI]
public sealed class GitRemoteConnectOptions
{
    private GitRemoteConnectOptionsInternal optionsStruct;

    /// <summary>Callbacks for progress, credentials and certificates.</summary>
    public IGitRemoteCallbacks? Callbacks
    {
        get => this.optionsStruct.Callbacks;
        set => this.optionsStruct.Callbacks = value;
    }

    /// <summary>Whether to follow HTTP redirects. Unset (0) uses the "http.followRedirects" configuration.</summary>
    public GitRemoteRedirectType FollowRedirects
    {
        get => this.optionsStruct.FollowRedirects;
        set => this.optionsStruct.FollowRedirects = value;
    }

    /// <summary>Extra HTTP headers ("Name: value") to send.</summary>
    public ImmutableArray<string> CustomHeaders
    {
        get => this.optionsStruct.CustomHeaders;
        set => this.optionsStruct.CustomHeaders = value;
    }

    /// <summary>
    /// How to connect through a proxy, or <see langword="null"/> for no proxy (see <see cref="GitProxyType.Auto"/> to
    /// use the configured one).
    /// </summary>
    public GitProxyOptions? ProxyOptions
    {
        get => this.optionsStruct.ProxyOptions;
        set => this.optionsStruct.ProxyOptions = value;
    }

    internal GitRemoteConnectOptions Normalize(GitRepository? repository)
    {
        return new GitRemoteConnectOptions()
        {
            optionsStruct = this.optionsStruct.Normalize(repository)
        };
    }

    internal static GitRemoteConnectOptionsInternal NormalizeInternal(GitRemoteConnectOptions? options, GitRepository? repository)
    {
        var internalOptions = options?.optionsStruct ?? default;

        return internalOptions.Normalize(repository);
    }

    private static readonly string[] ForbiddenHeaders = [
        "User-Agent",
        "Host",
        "Accept",
        "Content-Type",
        "Transfer-Encoding",
        "Content-Length",
    ];

    internal static void ValidateCustomHeaders(ReadOnlySpan<string> customHeaders)
    {
        foreach (string header in customHeaders)
        {
            if (string.IsNullOrEmpty(header) || header.ContainsAny('\r', '\n') || header.IndexOf(':') < 1)
            {
                throw new GitNetException($"Custom HTTP header '{header}' is malformed!");
            }

            string[] forbiddenHeaders = ForbiddenHeaders;
            for (int i = 0; i < forbiddenHeaders.Length; ++i)
            {
                if (header.StartsWith(forbiddenHeaders[i]))
                {
                    throw new GitNetException($"Custom HTTP header '{header}' is already set by SharpGit2!");
                }
            }
        }
    }

    /// <summary>
    /// Takes the connect options of a fetch from its fetch options.
    /// </summary>
    internal static GitRemoteConnectOptions FromFetchOptions(GitFetchOptions? fetchOptions)
    {
        return new GitRemoteConnectOptions
        {
            Callbacks = fetchOptions?.Callbacks,
            ProxyOptions = fetchOptions?.ProxyOptions,
            CustomHeaders = fetchOptions?.CustomHeaders ?? default,
            FollowRedirects = fetchOptions?.FollowRedirects ?? default
        };
    }

    /// <summary>
    /// Takes the connect options of a push from its push options.
    /// </summary>
    internal static GitRemoteConnectOptions FromPushOptions(GitPushOptions? pushOptions)
    {
        return new GitRemoteConnectOptions
        {
            Callbacks = pushOptions?.Callbacks,
            ProxyOptions = pushOptions?.ProxyOptions,
            CustomHeaders = pushOptions?.CustomHeaders ?? default,
            FollowRedirects = pushOptions?.FollowRedirects ?? default
        };
    }
}

/// <summary>
/// Options for <see cref="GitRemote.FetchAsync"/> and <see cref="GitRemote.DownloadAsync"/>.
/// </summary>
[PublicAPI]
public sealed class GitFetchOptions
{
    /// <summary>
    /// The <see cref="Depth"/> of a fetch of the full history.
    /// </summary>
    public const int DepthFull = 0;

    /// <summary>
    /// The <see cref="Depth"/> that converts a shallow repository into a complete one.
    /// </summary>
    public const int DepthUnshallow = int.MaxValue;

    /// <summary>
    /// Callbacks for progress, credentials, certificates and reference updates.
    /// </summary>
    public IGitRemoteCallbacks? Callbacks { get; set; }

    /// <summary>
    /// Whether to remove remote-tracking references that no longer exist on the remote. Unspecified uses the
    /// remote's configuration (<see cref="GitRemote.PruneRefs"/>).
    /// </summary>
    public GitFetchPruneType Prune { get; set; }

    /// <summary>
    /// How to update references; by default FETCH_HEAD is written.
    /// </summary>
    public GitRemoteUpdateFlags UpdateFlags { get; set; } = GitRemoteUpdateFlags.FetchHead;

    /// <summary>
    /// Whether to download tags. Unspecified uses the remote's configuration (<see cref="GitRemote.AutoTag"/>).
    /// </summary>
    public GitRemoteAutoTagOption DownloadTags { get; set; }

    /// <summary>
    /// How to connect through a proxy, or <see langword="null"/> for no proxy (see <see cref="GitProxyType.Auto"/> to
    /// use the configured one).
    /// </summary>
    public GitProxyOptions? ProxyOptions { get; set; }

    /// <summary>
    /// The depth of history to fetch (a shallow fetch), <see cref="DepthFull"/> (0) for the full history, or
    /// <see cref="DepthUnshallow"/> to make a shallow repository complete.
    /// </summary>
    public int Depth { get; set; }

    /// <summary>
    /// Whether to follow HTTP redirects. Unset (0) uses the "http.followRedirects" configuration.
    /// </summary>
    public GitRemoteRedirectType FollowRedirects { get; set; }

    /// <summary>
    /// Extra HTTP headers ("Name: value") to send.
    /// </summary>
    public ImmutableArray<string> CustomHeaders { get; set; }

    internal GitFetchOptions Copy() => (GitFetchOptions)this.MemberwiseClone();
}

/// <summary>
/// Whether a fetch prunes remote-tracking references.
/// </summary>
public enum GitFetchPruneType
{
    /// <summary>Use the configuration.</summary>
    Unspecified,

    /// <summary>Remove remote-tracking references that no longer exist on the remote.</summary>
    Prune,

    /// <summary>Don't remove any.</summary>
    NoPrune
}