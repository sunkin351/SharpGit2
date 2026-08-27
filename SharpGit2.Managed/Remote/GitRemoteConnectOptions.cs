using System.Collections.Immutable;

using JetBrains.Annotations;

using SharpGit2.Managed.Remote.Push;

namespace SharpGit2.Managed.Remote;

[PublicAPI]
public struct GitRemoteConnectOptions
{
    public IGitRemoteCallbacks? Callbacks { get; set; }

    public GitRemoteRedirectType FollowRedirects { get; set; }

    public ImmutableArray<string> CustomHeaders { get; set; }

    public GitProxyOptions? ProxyOptions;

    internal readonly GitRemoteConnectOptions Normalize(GitRepository? repository)
    {
        ValidateCustomHeaders(this.CustomHeaders.AsSpan());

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
            if (string.IsNullOrEmpty(header) || header.ContainsAny('\r', '\n'))
            {
                throw new GitNetException($"Custom HTTP header '{header}' is malformed!");
            }

            string[] forbiddenHeaders = ForbiddenHeaders;
            for (int i = 0; i < forbiddenHeaders.Length; i++)
            {
                if (header.StartsWith(forbiddenHeaders[i]))
                {
                    throw new GitNetException($"Custom HTTP header '{header}' is already set by SharpGit2!");
                }
            }
        }
    }

    internal static GitRemoteConnectOptions FromFetchOptions(GitRemote remote, in GitFetchOptions fetchOptions)
    {
        GitRemoteConnectOptions options = new()
        {
            Callbacks = fetchOptions.Callbacks,
            ProxyOptions = fetchOptions.ProxyOptions,
            CustomHeaders = fetchOptions.CustomHeaders,
            FollowRedirects = fetchOptions.FollowRedirects
        };

        return options.Normalize(remote.Repository);
    }

    internal static GitRemoteConnectOptions FromPushOptions(GitRemote remote, in GitPushOptions pushOptions)
    {
        GitRemoteConnectOptions options = new()
        {
            Callbacks = pushOptions.Callbacks,
            ProxyOptions = pushOptions.ProxyOptions,
            CustomHeaders = pushOptions.CustomHeaders,
            FollowRedirects = pushOptions.FollowRedirects
        };

        return options.Normalize(remote.Repository);
    }
}

public struct GitFetchOptions
{
    public IGitRemoteCallbacks Callbacks;
    public GitFetchPruneType Prune;
    public GitRemoteUpdateFlags UpdateFetchHead;
    public GitRemoteAutoTagOption DownloadTags;
    public GitProxyOptions? ProxyOptions;
    public int Depth;
    public GitRemoteRedirectType FollowRedirects;
    public ImmutableArray<string> CustomHeaders;
}

public enum GitFetchPruneType
{
    Unspecified,
    Prune,
    NoPrune
}