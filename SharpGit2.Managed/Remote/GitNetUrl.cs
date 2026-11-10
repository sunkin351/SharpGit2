using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace SharpGit2.Managed.Remote;

/// <summary>
/// Helpers for remote URL strings. Remote URLs stay as strings because scp-like SSH addresses
/// (<c>user@host:path</c>) and plain local paths are not valid <see cref="Uri"/>s.
/// </summary>
internal static class GitNetUrl
{
    private const string FileUrlPrefix = "file://";

    /// <summary>
    /// True when the string starts with "scheme://".
    /// </summary>
    public static bool IsUrl(ReadOnlySpan<char> url)
    {
        return TryGetScheme(url, out _);
    }

    /// <summary>
    /// Gets the scheme of a "scheme://..." URL.
    /// </summary>
    public static bool TryGetScheme(ReadOnlySpan<char> url, out ReadOnlySpan<char> scheme)
    {
        for (int i = 0; i < url.Length; ++i)
        {
            char c = url[i];

            if (c == ':' && url[(i + 1)..].StartsWith("//"))
            {
                scheme = url[..i];
                return i > 0;
            }

            if (!IsValidSchemeChar(c))
            {
                break;
            }
        }

        scheme = default;
        return false;
    }

    private static bool IsValidSchemeChar(char c)
    {
        return char.IsAsciiLetterOrDigit(c) || c is '+' or '-' or '.';
    }

    /// <summary>
    /// The length of the "file:///" or "file://localhost/" prefix of a local file URL, or -1.
    /// </summary>
    private static int LocalFileUrlPrefixLength(ReadOnlySpan<char> url)
    {
        if (!url.StartsWith(FileUrlPrefix, StringComparison.Ordinal))
        {
            return -1;
        }

        var rest = url[FileUrlPrefix.Length..];

        if (rest.StartsWith('/'))
        {
            return FileUrlPrefix.Length + 1;
        }

        if (rest.StartsWith("localhost/", StringComparison.Ordinal))
        {
            return FileUrlPrefix.Length + "localhost/".Length;
        }

        return -1;
    }

    /// <summary>
    /// Whether the URL is a local "file://" URL.
    /// </summary>
    public static bool IsLocalFileUrl(ReadOnlySpan<char> url)
    {
        return LocalFileUrlPrefixLength(url) > 0;
    }

    /// <summary>
    /// Converts a local "file://" URL to a file system path.
    /// </summary>
    /// <exception cref="ArgumentException">The URL is not a valid local file URL.</exception>
    public static string FileUrlToPath(string fileUrl)
    {
        int offset = LocalFileUrlPrefixLength(fileUrl);

        if (offset < 0 || offset == fileUrl.Length || fileUrl[offset] == '/')
        {
            throw new ArgumentException($"'{fileUrl}' is not a valid local file URI", nameof(fileUrl));
        }

        // A Unix absolute path starts with a forward slash, so keep it.
        // On Windows the path starts with the drive letter ("file:///C:/...").
        if (!OperatingSystem.IsWindows())
        {
            offset--;
        }

        return Uri.UnescapeDataString(fileUrl[offset..]);
    }

    /// <summary>
    /// Converts a local "file://" URL to a file system path; any other string is returned unchanged.
    /// </summary>
    public static string PathFromUrlOrPath(string urlOrPath)
    {
        return IsLocalFileUrl(urlOrPath) ? FileUrlToPath(urlOrPath) : urlOrPath;
    }

    /// <summary>
    /// Parses an absolute http(s) URL.
    /// </summary>
    public static bool TryParseHttpUrl(string url, [NotNullWhen(true)] out Uri? uri)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            return true;
        }

        uri = null;
        return false;
    }

    /// <summary>
    /// Appends a service path (with optional query) to the repository URL.
    /// The base URL's query and user info are dropped.
    /// </summary>
    public static Uri JoinPath(Uri baseUrl, string pathAndQuery)
    {
        int queryIndex = pathAndQuery.IndexOf('?');

        ReadOnlySpan<char> path = queryIndex >= 0 ? pathAndQuery.AsSpan(0, queryIndex) : pathAndQuery;
        ReadOnlySpan<char> query = queryIndex >= 0 ? pathAndQuery.AsSpan(queryIndex + 1) : default;

        string server = baseUrl.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped);

        string joined = string.Concat(
            server,
            baseUrl.AbsolutePath.AsSpan().TrimEnd('/'),
            "/",
            path.TrimStart('/'));

        if (!query.IsEmpty)
        {
            joined = string.Concat(joined, "?", query);
        }

        return new Uri(joined, UriKind.Absolute);
    }

    /// <summary>
    /// Computes the new repository URL after a redirect.
    /// </summary>
    /// <param name="current">The current repository URL.</param>
    /// <param name="location">The redirect location, as sent by the server.</param>
    /// <param name="allowOffsite">Whether the redirect may go to a different host.</param>
    /// <param name="serviceSuffix">The service path that was requested (removed from the redirected URL), or null.</param>
    /// <exception cref="GitNetException">The redirect is not allowed or not valid.</exception>
    public static Uri ApplyRedirect(Uri current, string location, bool allowOffsite, string? serviceSuffix)
    {
        string prefix, pathAndQuery;

        if (location.StartsWith('/') && !location.StartsWith("//", StringComparison.Ordinal))
        {
            // Same server: keep scheme, user info and host. Only the path is replaced, so a
            // location without a query keeps the current query (it may be the service query).
            prefix = current.GetComponents(UriComponents.Scheme | UriComponents.UserInfo | UriComponents.Host | UriComponents.Port, UriFormat.UriEscaped);
            pathAndQuery = location.Contains('?') ? location : location + current.Query;
        }
        else
        {
            if (!TryParseHttpUrl(location, out var target))
            {
                throw new GitNetException($"Invalid redirect location '{location}'!");
            }

            if (!string.Equals(current.Scheme, target.Scheme, StringComparison.Ordinal)
                && target.Scheme != Uri.UriSchemeHttps)
            {
                throw new GitNetException($"Cannot redirect from '{current.Scheme}' to '{target.Scheme}'!");
            }

            if (!allowOffsite && !string.Equals(current.Host, target.Host, StringComparison.OrdinalIgnoreCase))
            {
                throw new GitNetException($"Cannot redirect from '{current.Host}' to '{target.Host}'!");
            }

            prefix = target.GetComponents(UriComponents.Scheme | UriComponents.UserInfo | UriComponents.Host | UriComponents.Port, UriFormat.UriEscaped);
            pathAndQuery = target.PathAndQuery;
        }

        int queryIndex = pathAndQuery.IndexOf('?');
        string path = queryIndex >= 0 ? pathAndQuery[..queryIndex] : pathAndQuery;
        string? query = queryIndex >= 0 ? pathAndQuery[(queryIndex + 1)..] : null;

        if (path.Length == 0)
        {
            path = "/";
        }

        if (serviceSuffix != null)
        {
            RemoveServiceSuffix(ref path, ref query, serviceSuffix);
        }

        string result = query != null ? $"{prefix}{path}?{query}" : prefix + path;

        return new Uri(result, UriKind.Absolute);
    }

    /// <summary>
    /// Formats a URL as "scheme://[user[:pass]@]host[:port]path[?query]", with the port left out when it is
    /// the scheme's default.
    /// </summary>
    internal static string Format(Uri url, string path)
    {
        var builder = new StringBuilder();

        builder.Append(url.Scheme).Append("://");

        if (url.UserInfo.Length > 0)
        {
            builder.Append(url.UserInfo).Append('@');
        }

        builder.Append(url.Host);

        if (!url.IsDefaultPort)
        {
            builder.Append(':').Append(url.Port.ToString(CultureInfo.InvariantCulture));
        }

        builder.Append(path);

        if (url.Query.Length > 1)
        {
            builder.Append(url.Query);
        }

        return builder.ToString();
    }

    /// <summary>
    /// Whether the URL's host matches one of the comma separated patterns of a <c>no_proxy</c> list ("*", "host",
    /// ".domain", "*.domain", each optionally with ":port").
    /// </summary>
    /// <remarks>Host names are compared ignoring case.</remarks>
    public static bool MatchesPatternList(Uri url, ReadOnlySpan<char> patternList)
    {
        foreach (var range in patternList.Split(','))
        {
            if (MatchesPattern(url, patternList[range]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether the URL's host and port match one pattern of a <c>no_proxy</c> list.
    /// </summary>
    public static bool MatchesPattern(Uri url, ReadOnlySpan<char> pattern)
    {
        int wildcard = 0;

        if (pattern.IsEmpty)
        {
            return false;
        }

        if (pattern is "*")
        {
            return true;
        }

        if (pattern.Length > 1 && pattern[0] == '*' && pattern[1] == '.')
        {
            wildcard = 2;
        }
        else if (pattern[0] == '.')
        {
            wildcard = 1;
        }

        var domain = pattern[wildcard..];
        int colon = domain.IndexOf(':');

        if (colon >= 0)
        {
            var port = domain[(colon + 1)..];
            domain = domain[..colon];

            // A port in the pattern, when there is one, must match the URL's port
            if (!port.IsEmpty && !port.SequenceEqual(url.Port.ToString(CultureInfo.InvariantCulture)))
            {
                return false;
            }
        }

        string host = url.DnsSafeHost;

        // No wildcard? Host must match exactly.
        if (wildcard == 0)
        {
            return host.AsSpan().Equals(domain, StringComparison.OrdinalIgnoreCase);
        }

        // A wildcard pattern must at least match the end of the host
        if (!host.AsSpan().EndsWith(domain, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // *.domain matches a host that is just "domain", as well as one ending in ".domain"
        return host.Length == domain.Length || host[host.Length - domain.Length - 1] == '.';
    }

    /// <summary>
    /// Strips the service suffix, e.g. "/info/refs?service=git-upload-pack" (with or without its query),
    /// from the end of a redirected URL.
    /// </summary>
    internal static void RemoveServiceSuffix(ref string path, ref string? query, string serviceSuffix)
    {
        int serviceQueryIndex = serviceSuffix.IndexOf('?');
        int fullSuffixLength = serviceSuffix.Length;
        int suffixLength = serviceQueryIndex >= 0 ? serviceQueryIndex : fullSuffixLength;
        int truncate = -1;

        // A redirect to a path without a query, such as "/newloc/info/refs"
        if (suffixLength > 0 && path.Length >= suffixLength)
        {
            int suffixOffset = path.Length - suffixLength;

            if (path.AsSpan(suffixOffset).SequenceEqual(serviceSuffix.AsSpan(0, suffixLength))
                && (serviceQueryIndex < 0 || string.Equals(query, serviceSuffix[(serviceQueryIndex + 1)..], StringComparison.Ordinal)))
            {
                truncate = suffixOffset;
            }
        }

        // A redirect whose path carries the query, such as "/newloc/info/refs?service=git-upload-pack"
        if (truncate < 0 && path.EndsWith(serviceSuffix, StringComparison.Ordinal))
        {
            truncate = path.Length - fullSuffixLength;
        }

        // Leave at least "/" as the path
        if (truncate == 0)
        {
            truncate = 1;
        }

        if (truncate > 0)
        {
            path = path[..truncate];
            query = null;
        }
    }
}
