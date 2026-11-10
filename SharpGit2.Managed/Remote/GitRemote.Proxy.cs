using SharpGit2.Managed.Config;

namespace SharpGit2.Managed.Remote;

public sealed partial class GitRemote
{
    /// <summary>
    /// Finds the proxy to use for <paramref name="url"/> when the proxy type is <see cref="GitProxyType.Auto"/>.
    /// </summary>
    /// <returns>
    /// The configured proxy URL; an empty string when the configuration explicitly sets no proxy; or null when
    /// nothing is configured.
    /// </returns>
    internal string? GetHttpProxy(Uri url)
    {
        return this.GetHttpProxyFromConfig(url) ?? GetHttpProxyFromEnvironment(url);
    }

    /// <summary>
    /// Gets the proxy set in the configuration for the URL, or null when none is set.
    /// </summary>
    private string? GetHttpProxyFromConfig(Uri url)
    {
        var config = this.Repository?.Config ?? GitConfig.OpenDefault();

        // remote.<name>.proxy config setting
        if (!string.IsNullOrEmpty(this.Name) && LookupConfig(config, $"remote.{this.Name}.proxy") is { } remoteProxy)
        {
            return remoteProxy;
        }

        // http.<url>.proxy, from the full URL down to the bare host
        string path = url.AbsolutePath;

        while (true)
        {
            string formatted = GitNetUrl.Format(url, path.Length > 0 ? path : "");

            if (LookupConfig(config, $"http.{formatted}.proxy") is { } urlProxy)
            {
                return urlProxy;
            }

            if (path.Length == 0)
            {
                break;
            }

            path = UrlConfigTrim(path);
        }

        return LookupConfig(config, "http.proxy");

        // A variable without a value counts as not set
        static string? LookupConfig(GitConfig config, string name)
        {
            return config.TryGetEntry(name, out var entry) ? entry.Value : null;
        }
    }

    /// <summary>
    /// Trims a URL for config lookup: "/a/b" becomes "/a/", and "/a/" becomes "/a".
    /// </summary>
    private static string UrlConfigTrim(string path)
    {
        int length = path.Length;

        if (path[length - 1] == '/')
        {
            length--;
        }
        else
        {
            while (length > 0 && path[length - 1] != '/')
            {
                length--;
            }
        }

        return path[..length];
    }

    /// <summary>
    /// Gets the proxy from the http_proxy and https_proxy environment variables, honoring no_proxy.
    /// </summary>
    private static string? GetHttpProxyFromEnvironment(Uri url)
    {
        bool useSsl = url.Scheme == Uri.UriSchemeHttps;

        string? proxy = Environment.GetEnvironmentVariable(useSsl ? "https_proxy" : "http_proxy")
                        ?? Environment.GetEnvironmentVariable(useSsl ? "HTTPS_PROXY" : "HTTP_PROXY");

        if (proxy == null)
        {
            return null;
        }

        string? noProxy = Environment.GetEnvironmentVariable("no_proxy") ?? Environment.GetEnvironmentVariable("NO_PROXY");

        return GitNetUrl.MatchesPatternList(url, noProxy) ? null : proxy;
    }
}
