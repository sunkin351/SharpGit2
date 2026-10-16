using System.Collections.Immutable;

using JetBrains.Annotations;

using SharpGit2.Managed.Remote.Push;

namespace SharpGit2.Managed.Remote;

internal struct GitRemoteConnectOptionsInternal
{
    public IGitRemoteCallbacks? Callbacks;
    public GitRemoteRedirectType FollowRedirects;
    public ImmutableArray<string> CustomHeaders;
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

[PublicAPI]
public sealed class GitRemoteConnectOptions
{
    private GitRemoteConnectOptionsInternal optionsStruct;

    public IGitRemoteCallbacks? Callbacks
    {
        get => this.optionsStruct.Callbacks;
        set => this.optionsStruct.Callbacks = value;
    }

    public GitRemoteRedirectType FollowRedirects
    {
        get => this.optionsStruct.FollowRedirects;
        set => this.optionsStruct.FollowRedirects = value;
    }

    public ImmutableArray<string> CustomHeaders
    {
        get => this.optionsStruct.CustomHeaders;
        set => this.optionsStruct.CustomHeaders = value;
    }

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

    internal static GitRemoteConnectOptionsInternal FromFetchOptions(GitRemote remote, in GitFetchOptions fetchOptions)
    {
        GitRemoteConnectOptionsInternal options = new()
        {
            Callbacks = fetchOptions.Callbacks,
            ProxyOptions = fetchOptions.ProxyOptions,
            CustomHeaders = fetchOptions.CustomHeaders,
            FollowRedirects = fetchOptions.FollowRedirects
        };

        return options.Normalize(remote.Repository);
    }

    internal static GitRemoteConnectOptionsInternal FromPushOptions(GitRemote remote, in GitPushOptions pushOptions)
    {
        GitRemoteConnectOptionsInternal options = new()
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