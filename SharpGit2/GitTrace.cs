using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;

namespace SharpGit2.Managed;

/// <summary>
/// Tracing of what the library does, through <see cref="System.Diagnostics.Activity"/> instead of a trace callback.
/// Listen to the <see cref="ActivitySourceName"/> source with an <see cref="ActivityListener"/> (or OpenTelemetry's
/// <c>AddSource("SharpGit2")</c>).
/// </summary>
/// <remarks>
/// <para>
/// The operations are activities that nest: <see cref="ActivityNames.Clone"/>, <see cref="ActivityNames.Fetch"/> and
/// <see cref="ActivityNames.Push"/> contain <see cref="ActivityNames.Connect"/>, <see cref="ActivityNames.Negotiate"/>,
/// <see cref="ActivityNames.DownloadPack"/> (tagged with the indexer's counts), <see cref="ActivityNames.Upload"/>,
/// <see cref="ActivityNames.UpdateTips"/> and <see cref="ActivityNames.Prune"/>; a clone's checkout is a
/// <see cref="ActivityNames.Checkout"/> (tagged with what it did), as is every other checkout. A failed operation has
/// the <see cref="ActivityStatusCode.Error"/> status and an "exception" event.
/// </para>
/// <para>
/// Under them is the HTTP transport: every HTTP request is an <see cref="ActivityNames.HttpRequest"/> activity,
/// with the standard OpenTelemetry HTTP client tags. Opening a connection is a <see cref="EventNames.Connect"/>
/// event on it. The request and response headers are <see cref="EventNames.RequestHeaders"/> and
/// <see cref="EventNames.ResponseHeaders"/> events, which are only recorded when the listener asks for all data
/// (<see cref="ActivitySamplingResult.AllData"/>).
/// </para>
/// <para>
/// Credentials aren't traced: authorization headers are redacted and URLs lose their user info. Bodies (pack data)
/// aren't traced either, only their size.
/// </para>
/// </remarks>
public static class GitTrace
{
    /// <summary>The name of the <see cref="ActivitySource"/> the library's activities come from.</summary>
    public const string ActivitySourceName = "SharpGit2";

    internal static readonly ActivitySource Source = new(ActivitySourceName, typeof(GitTrace).Assembly.GetName().Version?.ToString());

    /// <summary>The names of the library's activities.</summary>
    public static class ActivityNames
    {
        /// <summary>One HTTP request of the smart HTTP transport (each redirect or authentication replay is its own).</summary>
        public const string HttpRequest = "git.http.request";

        /// <summary>A clone (<see cref="GitRepository.CloneAsync"/>), from creating the repository to the checkout.</summary>
        public const string Clone = "git.clone";

        /// <summary>Connecting to a remote (<see cref="Remote.GitRemote.ConnectAsync"/>), with the reference advertisement.</summary>
        public const string Connect = "git.remote.connect";

        /// <summary>A fetch (<see cref="Remote.GitRemote.FetchAsync"/>) or download (<see cref="Remote.GitRemote.DownloadAsync"/>).</summary>
        public const string Fetch = "git.fetch";

        /// <summary>Choosing what to fetch and negotiating it with the remote.</summary>
        public const string Negotiate = "git.fetch.negotiate";

        /// <summary>Receiving and indexing the pack.</summary>
        public const string DownloadPack = "git.fetch.download_pack";

        /// <summary>Updating the remote-tracking references (and FETCH_HEAD) after a fetch or push.</summary>
        public const string UpdateTips = "git.fetch.update_tips";

        /// <summary>Removing the remote-tracking references the remote no longer has.</summary>
        public const string Prune = "git.fetch.prune";

        /// <summary>A push (<see cref="Remote.GitRemote.PushAsync"/>).</summary>
        public const string Push = "git.push";

        /// <summary>Sending the pack and reference updates of a push (<see cref="Remote.GitRemote.UploadAsync"/>).</summary>
        public const string Upload = "git.push.upload";

        /// <summary>A checkout (of HEAD, the index or a tree).</summary>
        public const string Checkout = "git.checkout";
    }

    /// <summary>The names of the events the library adds to its activities.</summary>
    public static class EventNames
    {
        /// <summary>A connection is opened for the request; tagged with the host, the port and whether it's a proxy.</summary>
        public const string Connect = "git.http.connect";

        /// <summary>A git:// connection is opened; tagged with the host and the port.</summary>
        public const string GitConnect = "git.git.connect";

        /// <summary>The request line and headers that are sent (with all data only).</summary>
        public const string RequestHeaders = "git.http.request.headers";

        /// <summary>The status line and headers that were received (with all data only).</summary>
        public const string ResponseHeaders = "git.http.response.headers";
    }

    /// <summary>The names of the tags the library sets that aren't OpenTelemetry semantic conventions.</summary>
    public static class TagNames
    {
        /// <summary>The git service of an HTTP request ("git-upload-pack", "git-receive-pack").</summary>
        public const string Service = "git.service";

        /// <summary>The size of the request body, in bytes.</summary>
        public const string RequestBodySize = "http.request.body.size";

        /// <summary>The proxy a request goes through, if any.</summary>
        public const string Proxy = "git.http.proxy";

        /// <summary>On a <see cref="EventNames.Connect"/> event: whether the connection is to the proxy.</summary>
        public const string IsProxy = "git.http.connect.proxy";

        /// <summary>On the header events: the request or status line and headers, as text.</summary>
        public const string Headers = "git.http.headers";

        /// <summary>The name of the remote, when it has one.</summary>
        public const string RemoteName = "git.remote.name";

        /// <summary>The URL of the remote (without user info).</summary>
        public const string RemoteUrl = "git.remote.url";

        /// <summary>On a connect: "fetch" or "push".</summary>
        public const string Direction = "git.remote.direction";

        /// <summary>The refspecs given to a fetch or push (none: the configured ones).</summary>
        public const string RefSpecs = "git.refspecs";

        /// <summary>The depth of a shallow fetch (0: not shallow).</summary>
        public const string Depth = "git.fetch.depth";

        /// <summary>On a negotiation: how many remote references are wanted, and whether a pack is needed.</summary>
        public const string Wants = "git.fetch.wants";

        /// <inheritdoc cref="Wants"/>
        public const string NeedPack = "git.fetch.need_pack";

        /// <summary>On a pack download: the indexer's counts (<see cref="ObjectDB.GitIndexerProgress"/>).</summary>
        public const string TotalObjects = "git.pack.total_objects";

        /// <inheritdoc cref="TotalObjects"/>
        public const string ReceivedObjects = "git.pack.received_objects";

        /// <inheritdoc cref="TotalObjects"/>
        public const string LocalObjects = "git.pack.local_objects";

        /// <inheritdoc cref="TotalObjects"/>
        public const string TotalDeltas = "git.pack.total_deltas";

        /// <inheritdoc cref="TotalObjects"/>
        public const string ReceivedBytes = "git.pack.received_bytes";

        /// <summary>On a push upload: how many references were updated, and how many of them the remote rejected.</summary>
        public const string PushedReferences = "git.push.references";

        /// <inheritdoc cref="PushedReferences"/>
        public const string RejectedReferences = "git.push.rejected";

        /// <summary>On a clone: whether it's bare, and whether it copies a local repository.</summary>
        public const string Bare = "git.clone.bare";

        /// <inheritdoc cref="Bare"/>
        public const string Local = "git.clone.local";

        /// <summary>On a checkout: the strategy.</summary>
        public const string Strategy = "git.checkout.strategy";

        /// <summary>On a checkout: how many files were removed, written, and how many submodules and conflicts were.</summary>
        public const string Removed = "git.checkout.removed";

        /// <inheritdoc cref="Removed"/>
        public const string Updated = "git.checkout.updated";

        /// <inheritdoc cref="Removed"/>
        public const string Submodules = "git.checkout.submodules";

        /// <inheritdoc cref="Removed"/>
        public const string Conflicts = "git.checkout.conflicts";

        /// <summary>On a checkout: whether the notify callback canceled it.</summary>
        public const string Canceled = "git.checkout.canceled";
    }

    /// <summary>Where a request's activity is kept, so that the connection callback can find it.</summary>
    internal static readonly HttpRequestOptionsKey<Activity> RequestActivityKey = new("SharpGit2.Activity");

    private static readonly HashSet<string> RedactedHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Authorization", "Proxy-Authorization", "Cookie", "Set-Cookie"
    };

    /// <summary>Starts the activity of an operation, or returns null when nobody listens.</summary>
    internal static Activity? StartOperation(string name) => Source.StartActivity(name, ActivityKind.Internal);

    /// <summary>
    /// A remote URL without its user info, for tags. Remote URLs aren't all URIs (scp-like "user@host:path" and local
    /// paths aren't); those can't hold a password, and are kept as they are.
    /// </summary>
    internal static string SafeRemoteUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.UserInfo) ? SafeUrl(uri) : url;

    /// <summary>Tags an activity with a remote's name and URL.</summary>
    internal static void TagRemote(Activity? activity, string? name, string? url)
    {
        if (activity == null)
        {
            return;
        }

        if (name != null)
        {
            activity.SetTag(TagNames.RemoteName, name);
        }

        if (url != null)
        {
            activity.SetTag(TagNames.RemoteUrl, SafeRemoteUrl(url));
        }
    }

    /// <summary>A URL without its user info, for tags.</summary>
    internal static string SafeUrl(Uri url) =>
        url.GetComponents(UriComponents.SchemeAndServer | UriComponents.PathAndQuery | UriComponents.Fragment, UriFormat.UriEscaped);

    /// <summary>Starts the activity of an HTTP request, or returns null when nobody listens.</summary>
    internal static Activity? StartHttpRequest(HttpRequestMessage request, string service, Uri? proxy, int bodySize)
    {
        var url = request.RequestUri!;
        var activity = Source.StartActivity(ActivityNames.HttpRequest, ActivityKind.Client);

        if (activity == null)
        {
            return null;
        }

        // OpenTelemetry's HTTP client span name: the method, and nothing high-cardinality
        activity.DisplayName = request.Method.Method;

        activity.SetTag("http.request.method", request.Method.Method);
        activity.SetTag("url.full", SafeUrl(url));
        activity.SetTag("server.address", url.Host);
        activity.SetTag("server.port", url.Port);
        activity.SetTag("network.protocol.version", request.Version.ToString(2));
        activity.SetTag(TagNames.Service, service);
        activity.SetTag(TagNames.RequestBodySize, bodySize);

        if (proxy != null)
        {
            activity.SetTag(TagNames.Proxy, SafeUrl(proxy));
        }

        request.Options.Set(RequestActivityKey, activity);

        if (activity.IsAllDataRequested)
        {
            var text = new StringBuilder()
                .Append(request.Method.Method).Append(' ').Append(url.PathAndQuery).Append(" HTTP/").Append(request.Version.ToString(2)).Append('\n')
                .Append("Host: ").Append(url.Authority).Append('\n');

            AppendHeaders(text, request.Headers);

            if (request.Content != null)
            {
                AppendHeaders(text, request.Content.Headers);
            }

            activity.AddEvent(new ActivityEvent(EventNames.RequestHeaders, tags: new ActivityTagsCollection { [TagNames.Headers] = text.ToString() }));
        }

        return activity;
    }

    /// <summary>Records the response (its status, and its headers with all data) on a request's activity.</summary>
    internal static void HttpResponse(Activity? activity, HttpResponseMessage response)
    {
        if (activity == null)
        {
            return;
        }

        int status = (int)response.StatusCode;
        activity.SetTag("http.response.status_code", status);

        if (status >= 400)
        {
            activity.SetStatus(ActivityStatusCode.Error);
            activity.SetTag("error.type", status.ToString(CultureInfo.InvariantCulture));
        }

        if (activity.IsAllDataRequested)
        {
            var text = new StringBuilder()
                .Append("HTTP/").Append(response.Version.ToString(2)).Append(' ').Append(status).Append(' ').Append(response.ReasonPhrase).Append('\n');

            AppendHeaders(text, response.Headers);
            AppendHeaders(text, response.Content.Headers);

            activity.AddEvent(new ActivityEvent(EventNames.ResponseHeaders, tags: new ActivityTagsCollection { [TagNames.Headers] = text.ToString() }));
        }
    }

    /// <summary>Records that a request failed.</summary>
    internal static void Failed(Activity? activity, Exception exception)
    {
        if (activity == null)
        {
            return;
        }

        activity.SetStatus(ActivityStatusCode.Error, exception.Message);
        activity.SetTag("error.type", exception.GetType().FullName);
        activity.AddException(exception);
    }

    /// <summary>Records on the request's activity that a connection is being opened (to the server, or a proxy).</summary>
    internal static void Connecting(HttpRequestMessage request, string host, int port)
    {
        if (!request.Options.TryGetValue(RequestActivityKey, out var activity))
        {
            return;
        }

        var url = request.RequestUri;
        bool isProxy = url != null && (!string.Equals(url.Host, host, StringComparison.OrdinalIgnoreCase) || url.Port != port);

        activity.AddEvent(new ActivityEvent(EventNames.Connect, tags: new ActivityTagsCollection
        {
            ["server.address"] = host,
            ["server.port"] = port,
            [TagNames.IsProxy] = isProxy
        }));
    }

    /// <summary>
    /// Records on the current activity (the operation's, like <see cref="ActivityNames.Connect"/>) that a connection
    /// is being opened by a transport without requests of its own (git://).
    /// </summary>
    internal static void Connecting(string host, int port)
    {
        if (Activity.Current is not { } activity || activity.Source != Source)
        {
            return;
        }

        activity.AddEvent(new ActivityEvent(EventNames.GitConnect, tags: new ActivityTagsCollection
        {
            ["server.address"] = host,
            ["server.port"] = port
        }));
    }

    private static void AppendHeaders(StringBuilder text, HttpHeaders headers)
    {
        foreach (var (name, values) in headers.NonValidated)
        {
            text.Append(name).Append(": ");

            if (RedactedHeaders.Contains(name))
            {
                text.Append("<redacted>");
            }
            else
            {
                bool first = true;

                foreach (string value in values)
                {
                    if (!first)
                    {
                        text.Append(", ");
                    }

                    text.Append(value);
                    first = false;
                }
            }

            text.Append('\n');
        }
    }
}
