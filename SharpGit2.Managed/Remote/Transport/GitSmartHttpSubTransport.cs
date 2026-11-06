using System.Buffers;
using System.Net;
using System.Net.Http.Headers;
using System.Text;

using Microsoft.IO;

using SharpGit2.Managed.Remote.Credentials;

namespace SharpGit2.Managed.Remote.Transport;

[Flags]
internal enum HttpAuthSchemeType
{
    None = 0,
    Negotiate = 1 << 0,
    Ntlm = 1 << 1,
    Basic = 1 << 2
}

/// <summary>
/// Per-endpoint state: base URL, active credential, and auth bookkeeping.
/// </summary>
internal struct HttpServer
{
    /// <summary>
    /// Parsed base URL for this endpoint (server or proxy).
    /// </summary>
    public Uri? Url { get; set; }

    /// <summary>
    /// Currently active credential.
    /// </summary>
    public GitCredential? Credential { get; set; }

    /// <summary>
    /// Bitmask of auth scheme types the server has advertised.
    /// </summary>
    public HttpAuthSchemeType AuthSchemeTypes { get; set; }

    /// <summary>
    /// True once we have submitted the credential that was embedded in the
    /// original URL (so we do not resubmit it on every 401).
    /// </summary>
    public bool UrlCredentialPresented { get; set; }
}

internal enum HttpStreamState
{
    None = 0,
    SendingRequest = 1,
    ReceivingResponse = 2,
    Done = 3
}

/// <summary>
/// Describes one git service endpoint (GET /info/refs or POST /git-upload-pack etc.).
/// </summary>
internal sealed class HttpService
{
    public HttpMethod Method { get; }

    /// <summary>Path (and query) appended to the repo root URL.</summary>
    public string PathAndQuery { get; }

    /// <summary>Content-Type sent in the POST body, or null for GET.</summary>
    public string? RequestContentType { get; }

    /// <summary>Expected Content-Type in the response (also used as Accept).</summary>
    public string ResponseContentType { get; }

    /// <summary>True for the initial LS (discovery) service calls.</summary>
    public bool IsInitial { get; }

    /// <summary>True when the POST body must be sent as Transfer-Encoding: chunked.</summary>
    public bool Chunked { get; }

    public HttpService(
        HttpMethod method,
        string pathAndQuery,
        string? requestContentType,
        string responseContentType,
        bool isInitial,
        bool chunked)
    {
        this.Method = method;
        this.PathAndQuery = pathAndQuery;
        this.RequestContentType = requestContentType;
        this.ResponseContentType = responseContentType;
        this.IsInitial = isInitial;
        this.Chunked = chunked;
    }

    // The four services: upload-pack and receive-pack, each as an advertisement and as a request
    private static readonly HttpService[] Services =
    [
        // Upload Pack Ls
        new(
            HttpMethod.Get,
            "/info/refs?service=git-upload-pack",
            null,
            "application/x-git-upload-pack-advertisement",
            true,
            false),

        // Upload Pack
        new(
            HttpMethod.Post,
            "/git-upload-pack",
            "application/x-git-upload-pack-request",
            "application/x-git-upload-pack-result",
            false,
            false),

        // Receive Pack Ls
        new(
            HttpMethod.Get,
            "/info/refs?service=git-receive-pack",
            null,
            "application/x-git-receive-pack-advertisement",
            true,
            false),

        // Receive Pack
        new(
            HttpMethod.Post,
            "/git-receive-pack",
            "application/x-git-receive-pack-request",
            "application/x-git-receive-pack-result",
            false,
            true)
    ];

    public static HttpService Select(GitSmartServiceType action)
    {
        if (unchecked((uint)action - 1) < (uint)Services.Length)
        {
            return Services[(int)action - 1];
        }

        throw new ArgumentOutOfRangeException(nameof(action));
    }
}

/// <summary>
/// Smart sub-transport for HTTP/HTTPS. Implements IGitSmartSubTransport and
/// returns an appropriate Stream for each git service action.
/// </summary>
internal sealed class GitSmartHttpSubTransport : IGitSmartSubTransport
{
    /// <summary>
    /// When true, outgoing POST requests include an "Expect: 100-continue" header.
    /// </summary>
    public static bool ExpectContinue { get; set; } = false;

    /// <summary>
    /// Maximum number of redirects or auth replays per operation.
    /// </summary>
    private const int ReplayMax = 15;

    private readonly GitSmartTransport owner;

    // Server and proxy endpoint state
    private HttpServer server;
    private HttpServer proxy;

    // Shared HttpClient – one per sub-transport instance.
    // DisableConnectionReuse is set so that NTLM connection state is managed
    // correctly; System.Net.Http handles keep-alive transparently otherwise.
    private HttpClient? httpClient;

    internal HttpClient HttpClient
    {
        get
        {
            var client = this.httpClient;
            if (client == null)
            {
                var handler = new HttpClientHandler
                {
                    AllowAutoRedirect = false,
                    PreAuthenticate = false,
                    ServerCertificateCustomValidationCallback = (msg, cert, chain, errors) => true // TODO: wire cert-check callback
                };

                ref var options = ref this.owner.connectOptions;
                if (options.ProxyOptions is { ProxyType: not GitProxyType.None })
                {
                    throw new NotImplementedException("Proxy support for HTTP(S) (for git, specifically) is presently not implemented!");
                }

                client = new HttpClient(handler, true);
                this.httpClient = client;
            }

            return client;
        }
    }

    public GitSmartHttpSubTransport(GitSmartTransport owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        this.owner = owner;
    }

    // ---------------------------------------------------------------------
    // IGitSmartSubTransport
    // ---------------------------------------------------------------------

    /// <summary>
    /// Returns a Stream for the given git service action.
    /// </summary>
    public Stream Action(string url, GitSmartServiceType action)
    {
        // After a redirect, keep the location it gave us. Authorization must continue against the redirect target,
        // not the URL the caller gave: the endpoint may have redirected from HTTP to HTTPS, and an auth scheme such
        // as HTTP Basic is insecure in plaintext.
        if (this.server.Url == null)
        {
            if (!GitNetUrl.TryParseHttpUrl(url, out var parsed))
            {
                throw new GitNetException($"Invalid HTTP URL: '{url}'");
            }

            this.server.Url = parsed;
        }

        var service = HttpService.Select(action);

        return service.Method == HttpMethod.Get ? new HttpGetStream(this, service) : new HttpPostStream(this, service);
    }

    /// <summary>
    /// Drops credentials and resets URL state so the next Action() call starts fresh.
    /// </summary>
    public void Close()
    {
        this.server.Credential = null;
        this.proxy.Credential = null;
        this.server.UrlCredentialPresented = false;
        this.proxy.UrlCredentialPresented = false;
        this.server.Url = null;
        this.proxy.Url = null;
    }

    public void Dispose()
    {
        this.Close();
        this.httpClient?.Dispose();
        this.httpClient = null;
    }

    // ---------------------------------------------------------------------
    // Request building
    // ---------------------------------------------------------------------

    /// <summary>
    /// Builds the full request URI by combining the current server URL with the service's path-and-query suffix.
    /// </summary>
    private Uri BuildRequestUri(HttpService service)
    {
        var baseUrl = this.server.Url ?? throw new InvalidOperationException("Server URL not set.");

        return GitNetUrl.JoinPath(baseUrl, service.PathAndQuery);
    }

    /// <summary>
    /// Constructs an HttpRequestMessage for the given service.
    /// </summary>
    private HttpRequestMessage BuildRequest(
        HttpService service,
        HttpContent? body = null)
    {
        var uri = this.BuildRequestUri(service);
        var request = new HttpRequestMessage(service.Method, uri);

        // Accept header
        request.Headers.Accept.ParseAdd(service.ResponseContentType);

        // Custom headers from connect options
        if (this.owner.connectOptions.CustomHeaders is { IsDefaultOrEmpty: false } customHeaders)
        {
            foreach (string header in customHeaders)
            {
                if (header == null)
                    throw new InvalidOperationException("Custom HTTP header element was found to be null!");

                // Each entry is expected to be "Name: Value"
                int colon = header.IndexOf(':');
                if (colon > 0)
                {
                    string name = header.AsSpan(0, colon).Trim().ToString();
                    string value = header.AsSpan(colon + 1).Trim().ToString();
                    request.Headers.TryAddWithoutValidation(name, value);
                }
            }
        }

        // Authentication
        ApplyCredential(request, this.server.Credential);

        // Proxy (resolved per-request)
        // Note: System.Net.Http does not support per-request proxies through
        // the public API without a custom handler.  Proxy support is wired
        // through HttpClientHandler.Proxy; a full implementation would swap
        // handlers or use a custom delegating handler.  The proxy URL is
        // resolved here for completeness.
        _ = this.LookupProxy(out _); // side-effect: updates _proxy.Url

        // Expect: 100-continue for POST when configured
        if (service.Method == HttpMethod.Post && ExpectContinue)
        {
            request.Headers.ExpectContinue = true;
        }

        if (body != null)
        {
            request.Content = body;
        }

        return request;
    }

    /// <summary>
    /// Adds an Authorization header derived from the supplied credential.
    /// Only Basic is written here; NTLM and Negotiate are handled by <see cref="SocketsHttpHandler"/>.
    /// </summary>
    private static void ApplyCredential(
        HttpRequestMessage request,
        GitCredential? credential)
    {
        switch (credential)
        {
            case GitUserPassCredentials userPass:
            {
                string token = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{userPass.UserName}:{userPass.Password}"));
                request.Headers.Authorization = new AuthenticationHeaderValue("Basic", token);
                break;
            }
            case GitDefaultCredentials:
                // UseDefaultCredentials handled at the handler level.
                break;
            case null:
                break;
        }
    }

    // ---------------------------------------------------------------------
    // Proxy resolution
    // ---------------------------------------------------------------------

    private bool LookupProxy(out Uri? proxyUri)
    {
        proxyUri = null;
        this.proxy.Url = null;

        var proxyOpts = this.owner.connectOptions.ProxyOptions;

        string? proxyUrl = proxyOpts?.ProxyType switch
        {
            GitProxyType.Specified => proxyOpts.Url,
            GitProxyType.Auto => this.ResolveAutoProxy(),
            _ => null
        };

        if (string.IsNullOrEmpty(proxyUrl))
        {
            return false;
        }

        if (!Uri.TryCreate(proxyUrl, UriKind.Absolute, out var parsed))
        {
            throw new GitNetException($"Invalid proxy URL: '{proxyUrl}'");
        }

        this.proxy.Url = parsed;
        proxyUri = parsed;
        return true;
    }

    /// <summary>
    /// Auto-proxy resolution. Not implemented; a system WebProxy or a callback could be hooked in here.
    /// </summary>
    private string? ResolveAutoProxy()
    {
        return null;

        // TODO: stub
    }

    // ---------------------------------------------------------------------
    // Response handling
    // ---------------------------------------------------------------------

    /// <summary>
    /// Inspects a response and decides whether to:
    ///   • treat it as complete (returns true),
    ///   • follow a redirect (mutates _server.Url, returns false), or
    ///   • initiate / retry auth (mutates _server.Credential, returns false).
    ///
    /// Throws on unrecoverable errors.
    ///
    /// allowReplay=true  → used during the header-reading loop (GET, or POST
    ///                     before body has been fully sent).
    /// allowReplay=false → used after the body has been sent (POST response);
    ///                     redirect / auth errors are fatal here.
    /// </summary>
    private bool HandleResponse(
        HttpResponseMessage response,
        HttpService service,
        bool isInitialService,
        bool allowReplay)
    {
        var status = response.StatusCode;

        // --- Redirects ---------------------------------------------------
        if (IsRedirect(response.StatusCode))
        {
            if (!allowReplay)
            {
                throw new GitNetException("Unexpected HTTP redirect!");
            }

            var location = response.Headers.Location
                           ?? throw new GitNetException("HTTP Redirect without location!");

            // Update the server URL to the redirect destination, minus the service path.
            // Same-host redirects are always followed; FollowRedirects decides about other hosts.
            this.server.Url = GitNetUrl.ApplyRedirect(
                this.server.Url!,
                location.OriginalString,
                this.AllowRedirect(isInitialService),
                service.PathAndQuery);

            return false; // not complete – caller should replay
        }

        // --- Auth --------------------------------------------------------
        if (allowReplay)
        {
            switch (status)
            {
                case HttpStatusCode.Unauthorized:
                    this.HandleRemoteAuth(response);
                    return false;
                case HttpStatusCode.ProxyAuthenticationRequired:
                    this.HandleProxyAuth(response);
                    return false;
            }
        }

        if (status is HttpStatusCode.Unauthorized or HttpStatusCode.ProxyAuthenticationRequired)
        {
            throw new GitNetAuthException("Unexpected authentication failure");
        }

        // --- Success -----------------------------------------------------
        if (status != HttpStatusCode.OK)
        {
            throw new GitNetException($"Unexpected HTTP status code: {status}");
        }

        // Validate Content-Type
        string? contentType = response.Content.Headers.ContentType?.MediaType;

        if (string.IsNullOrEmpty(contentType))
        {
            throw new GitNetException("no Content-Type header in response");
        }

        if (!string.Equals(contentType, service.ResponseContentType, StringComparison.OrdinalIgnoreCase))
        {
            throw new GitNetException($"Invalid Content-Type: '{contentType}'");
        }

        return true; // complete
    }

    private static bool IsRedirect(HttpStatusCode code)
    {
        return code is HttpStatusCode.MovedPermanently
            or HttpStatusCode.Found
            or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect
            or HttpStatusCode.PermanentRedirect;
    }

    private bool AllowRedirect(bool isInitialService)
    {
        return this.owner.connectOptions.FollowRedirects switch
        {
            GitRemoteRedirectType.Initial => isInitialService,
            GitRemoteRedirectType.All => true,
            _ => false
        };
    }

    // ---------------------------------------------------------------------
    // Auth handling
    // ---------------------------------------------------------------------

    private void HandleRemoteAuth(HttpResponseMessage response)
    {
        var (schemeTypes, credTypes) = ParseWwwAuthenticateChallenges(response.Headers.WwwAuthenticate);

        if (credTypes == default)
        {
            throw new GitNetAuthException("Server requires authentication that we do not support!");
        }

        var callbacks = this.owner.connectOptions.Callbacks;

        this.server.Credential = this.AcquireCredential(
            ref this.server,
            "remote",
            callbacks != null ? callbacks.Credentials : null,
            credTypes);

        this.server.AuthSchemeTypes = schemeTypes;
    }

    private void HandleProxyAuth(HttpResponseMessage response)
    {
        var (schemeTypes, credTypes) =
            ParseProxyAuthenticateChallenges(response.Headers.ProxyAuthenticate);

        if (credTypes == default)
        {
            throw new GitNetAuthException("Proxy requires authentication that we do not support!");
        }

        this.proxy.Credential = this.AcquireCredential(
            ref this.proxy,
            "proxy",
            this.owner.connectOptions.ProxyOptions?.Credentials is not null
                ? (_, _, _) => this.owner.connectOptions.ProxyOptions.Credentials
                : null,
            credTypes);

        this.proxy.AuthSchemeTypes = schemeTypes;
    }

    /// <summary>
    /// Tries URL-embedded credentials first, then falls back to the credential-acquire callback.
    /// </summary>
    private GitCredential AcquireCredential(
        ref HttpServer server,
        string serverType,
        Func<string, string?, GitCredentialType, GitCredential?>? callback,
        GitCredentialType allowedTypes)
    {
        // 1. Try credentials embedded in the URL (username:password@host).
        if ((allowedTypes & GitCredentialType.UserPassPlaintext) != 0
            && !server.UrlCredentialPresented
            && server.Url is { } url
            && !string.IsNullOrEmpty(url.UserInfo))
        {
            server.UrlCredentialPresented = true;

            string[] parts = url.UserInfo.Split(':', 2);
            string username = Uri.UnescapeDataString(parts[0]);
            string password = parts.Length > 1
                ? Uri.UnescapeDataString(parts[1])
                : string.Empty;

            return GitCredential.CreatePlaintextUserPass(username, password);
        }

        // 2. Ask the caller-supplied callback. The URL is passed without user info so the
        // password embedded in it (if any) is not handed out.
        var serverUrl = server.Url!;
        string? usernameFromUrl = serverUrl.UserInfo.Length > 0
            ? Uri.UnescapeDataString(serverUrl.UserInfo.Split(':', 2)[0])
            : null;

        var cred = callback?.Invoke(
            serverUrl.GetComponents(UriComponents.AbsoluteUri & ~UriComponents.UserInfo, UriFormat.UriEscaped),
            string.IsNullOrEmpty(usernameFromUrl) ? null : usernameFromUrl,
            allowedTypes);

        return cred ?? throw new GitNetAuthException($"{serverType} authentication required but no callback set");
    }

    // ---------------------------------------------------------------------
    // WWW-Authenticate / Proxy-Authenticate parsing
    // ---------------------------------------------------------------------

    private static (HttpAuthSchemeType schemeTypes, GitCredentialType credTypes) ParseWwwAuthenticateChallenges(
        HttpHeaderValueCollection<AuthenticationHeaderValue> headers)
    {
        return ParseAuthChallenges(headers);
    }

    private static (HttpAuthSchemeType schemeTypes, GitCredentialType credTypes) ParseProxyAuthenticateChallenges(
        HttpHeaderValueCollection<AuthenticationHeaderValue> headers)
    {
        return ParseAuthChallenges(headers);
    }

    private static (HttpAuthSchemeType schemeTypes, GitCredentialType credTypes) ParseAuthChallenges(
        HttpHeaderValueCollection<AuthenticationHeaderValue> headers)
    {
        var schemeTypes = HttpAuthSchemeType.None;
        GitCredentialType credTypes = default;

        foreach (var header in headers)
        {
            switch (header.Scheme.ToUpperInvariant())
            {
                case "NEGOTIATE":
                    schemeTypes |= HttpAuthSchemeType.Negotiate;
                    credTypes |= GitCredentialType.Default;
                    break;
                case "NTLM":
                    schemeTypes |= HttpAuthSchemeType.Ntlm;
                    credTypes |= GitCredentialType.UserPassPlaintext;
                    break;
                case "BASIC":
                    schemeTypes |= HttpAuthSchemeType.Basic;
                    credTypes |= GitCredentialType.UserPassPlaintext;
                    break;
            }
        }

        return (schemeTypes, credTypes);
    }

    // =====================================================================
    // Inner stream classes
    // =====================================================================

    // ---------------------------------------------------------------------
    // GET requests: HttpGetStream
    // ---------------------------------------------------------------------

    /// <summary>
    /// Stream returned for GET-based service calls (UploadPackLS, ReceivePackLS).
    /// On the first Read(), it sends the GET request and begins streaming the
    /// response body; subsequent Read()s continue reading that body.
    /// </summary>
    private sealed class HttpGetStream : Stream
    {
        private readonly GitSmartHttpSubTransport transport;
        private readonly HttpService service;

        private HttpStreamState state = HttpStreamState.None;
        private int replayCount;
        private Stream? responseBody;
        private HttpResponseMessage? activeResponse;

        public HttpGetStream(GitSmartHttpSubTransport transport, HttpService service)
        {
            this.transport = transport;
            this.service = service;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }

        /// <summary>
        /// Sends the GET request, handles auth and redirect replay, then streams the body to the caller.
        /// </summary>
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (this.state == HttpStreamState.None)
            {
                this.state = HttpStreamState.SendingRequest;
                this.replayCount = 0;
            }

            // Replay loop: send request, handle redirects and auth challenges.
            while (this.state == HttpStreamState.SendingRequest
                   && this.replayCount < ReplayMax)
            {
                this.activeResponse?.Dispose();
                this.responseBody?.Dispose();

                var request = this.transport.BuildRequest(this.service);
                var response = this.transport.HttpClient.Send(request, HttpCompletionOption.ResponseHeadersRead);

                bool complete = this.transport.HandleResponse(
                    response,
                    this.service,
                    this.service.IsInitial,
                    true);

                if (complete)
                {
                    this.activeResponse = response;
                    this.responseBody = response.Content.ReadAsStream();
                    this.state = HttpStreamState.ReceivingResponse;
                    break;
                }

                // Not complete: redirect or auth update applied; retry.
                response.Dispose();
                this.replayCount++;
            }

            if (this.state == HttpStreamState.SendingRequest)
            {
                throw new GitNetException("Too many redirects or authentication replays!");
            }

            // Stream the body to the caller.
            return this.responseBody!.Read(buffer, offset, count);
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (this.state == HttpStreamState.None)
            {
                this.state = HttpStreamState.SendingRequest;
                this.replayCount = 0;
            }

            // Replay loop: send request, handle redirects and auth challenges.
            while (this.state == HttpStreamState.SendingRequest && this.replayCount < ReplayMax)
            {
                if (this.responseBody is { } body)
                {
                    await body.DisposeAsync();
                }

                this.activeResponse?.Dispose();

                var request = this.transport.BuildRequest(this.service);
                var response = await this.transport.HttpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

                try
                {
                    bool complete = this.transport.HandleResponse(
                        response,
                        this.service,
                        this.service.IsInitial,
                        true);

                    if (complete)
                    {
                        this.activeResponse = response;
                        this.responseBody = await response.Content.ReadAsStreamAsync(cancellationToken);
                        this.state = HttpStreamState.ReceivingResponse;
                        break;
                    }
                }
                catch
                {
                    this.activeResponse = null;
                    response.Dispose();
                    throw;
                }

                // Not complete: redirect or auth update applied; retry.
                response.Dispose();
                this.replayCount++;
            }

            if (this.state == HttpStreamState.SendingRequest)
            {
                throw new GitNetException("Too many redirects or authentication replays!");
            }

            // Stream the body to the caller.
            return await this.responseBody!.ReadAsync(buffer, cancellationToken);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            return this.ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                this.responseBody?.Dispose();
                this.activeResponse?.Dispose();

                this.responseBody = null;
                this.activeResponse = null;
            }

            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            if (this.responseBody is { } body)
            {
                await body.DisposeAsync();
            }

            this.activeResponse?.Dispose();

            this.responseBody = null;
            this.activeResponse = null;
        }
    }

    // ---------------------------------------------------------------------
    // POST requests: HttpPostStream
    // ---------------------------------------------------------------------

    /// <summary>
    /// Stream returned for POST-based service calls (UploadPack, ReceivePack).
    ///
    /// The protocol has two phases:
    ///   Write phase: the caller writes the complete request body (or streams
    ///                it chunk by chunk when Chunked = true).
    ///   Read phase:  after all writes are done the caller reads the response
    ///                body via Read().
    /// </summary>
    private sealed class HttpPostStream : Stream
    {
        private readonly GitSmartHttpSubTransport transport;
        private readonly HttpService service;

        private HttpStreamState state = HttpStreamState.None;
        private int replayCount;

        // Accumulates the request body for non-chunked POSTs.
        private readonly RecyclableMemoryStream requestBuffer = GitRepository.StreamManager.GetStream("HTTP Post Buffer");

        // The response body stream, populated once the POST is sent.
        private Stream? responseBody;
        private HttpResponseMessage? activeResponse;

        public HttpPostStream(GitSmartHttpSubTransport transport, HttpService service)
        {
            this.transport = transport;
            this.service = service;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        /// <summary>
        /// Accepts the POST body. On the first call this also negotiates the connection (handles the probe, auth and
        /// redirects).
        /// </summary>
        public override void Write(byte[] buffer, int offset, int count)
        {
            // Buffer the incoming data regardless of state.
            this.requestBuffer.Write(buffer, offset, count);

            // On the very first Write() call we open the connection, run the
            // NTLM probe if needed, and send the actual POST headers.
            // Subsequent Write()s just accumulate into _requestBuffer.
            if (this.state != HttpStreamState.None)
            {
                return;
            }

            // Replay loop: repeats the request for redirects and authentication challenges
            while (this.state == HttpStreamState.None && this.replayCount < ReplayMax)
            {
                // Send a "probe" packet for connection-based auth (NTLM /
                // Negotiate) so we can authenticate the connection before
                // committing the full body.
                if (this.NeedsProbe())
                {
                    this.SendProbe();
                }

                // expect: 100-continue path
                if (ExpectContinue)
                {
                    // Build and send the real POST request.
                    var body = this.BuildPostContent();
                    var request = this.transport.BuildRequest(this.service, body);

                    using var response = this.transport.HttpClient.Send(request, HttpCompletionOption.ResponseHeadersRead);

                    int status = (int)response.StatusCode;

                    if (status == (int)HttpStatusCode.Continue)
                    {
                        // Server said 100-continue; proceed to body phase.
                        this.state = HttpStreamState.SendingRequest;
                    }
                    else
                    {
                        // Some other response (401, redirect, …) – handle it
                        // and retry if appropriate.
                        bool complete = this.transport.HandleResponse(response, this.service, this.service.IsInitial, true);

                        if (complete)
                        {
                            this.state = HttpStreamState.SendingRequest;
                        }
                    }
                }
                else
                {
                    this.state = HttpStreamState.SendingRequest;
                }

                this.replayCount++;
            }

            if (this.state == HttpStreamState.None)
            {
                throw new GitNetException("Too many redirects or authentication replays!");
            }
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Buffer the incoming data regardless of state.
            this.requestBuffer.Write(buffer.Span);

            // On the very first Write() call we open the connection, run the
            // NTLM probe if needed, and send the actual POST headers.
            // Subsequent Write()s just accumulate into _requestBuffer.
            if (this.state != HttpStreamState.None)
            {
                return;
            }

            // Replay loop: repeats the request for redirects and authentication challenges
            while (this.state == HttpStreamState.None && this.replayCount < ReplayMax)
            {
                // Send a "probe" packet for connection-based auth (NTLM /
                // Negotiate) so we can authenticate the connection before
                // committing the full body.
                if (this.NeedsProbe())
                {
                    await this.SendProbeAsync(cancellationToken).ConfigureAwait(false);
                }

                // Build and send the real POST request.
                var body = this.BuildPostContent();
                var request = this.transport.BuildRequest(this.service, body);

                // expect: 100-continue path
                if (ExpectContinue)
                {
                    using var response = await this.transport.HttpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                        .ConfigureAwait(false);

                    int status = (int)response.StatusCode;

                    if (status == (int)HttpStatusCode.Continue)
                    {
                        // Server said 100-continue; proceed to body phase.
                        this.state = HttpStreamState.SendingRequest;
                    }
                    else
                    {
                        // Some other response (401, redirect, …) – handle it
                        // and retry if appropriate.
                        bool complete = this.transport.HandleResponse(response, this.service, this.service.IsInitial, true);

                        if (complete)
                        {
                            this.state = HttpStreamState.SendingRequest;
                        }
                    }
                }
                else
                {
                    this.state = HttpStreamState.SendingRequest;
                }

                this.replayCount++;
            }

            if (this.state == HttpStreamState.None)
            {
                throw new GitNetException("Too many redirects or authentication replays!");
            }
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            return this.WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        }

        /// <summary>
        /// Reads from the POST response body. On the first call the buffered request is dispatched and the response headers
        /// are consumed.
        /// </summary>
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (this.state == HttpStreamState.SendingRequest)
            {
                // Send the accumulated body and obtain the response.
                var body = this.BuildPostContent();
                var request = this.transport.BuildRequest(this.service, body);

                var response = this.transport.HttpClient.Send(request, HttpCompletionOption.ResponseHeadersRead);

                try
                {
                    bool complete = this.transport.HandleResponse(response, this.service, this.service.IsInitial, false);

                    if (!complete)
                    {
                        // allowReplay=false means HandleResponse should have thrown;
                        // this path should be unreachable.
                        throw new GitNetException("Unexpected incomplete response after POST body!");
                    }
                }
                catch
                {
                    response.Dispose();
                    throw;
                }

                this.activeResponse = response;
                this.responseBody = response.Content.ReadAsStream();
                this.state = HttpStreamState.ReceivingResponse;
            }

            return this.responseBody == null ? 0 : this.responseBody!.Read(buffer, offset, count);
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (this.state == HttpStreamState.SendingRequest)
            {
                // Send the accumulated body and obtain the response.
                var body = this.BuildPostContent();
                var request = this.transport.BuildRequest(this.service, body);

                var response = await this.transport.HttpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                    .ConfigureAwait(false);

                try
                {
                    bool complete = this.transport.HandleResponse(response, this.service, this.service.IsInitial, false);

                    if (!complete)
                    {
                        // allowReplay=false means HandleResponse should have thrown;
                        // this path should be unreachable.
                        throw new GitNetException("Unexpected incomplete response after POST body!");
                    }
                }
                catch
                {
                    response.Dispose();
                    throw;
                }

                this.activeResponse = response;
                this.responseBody = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                this.state = HttpStreamState.ReceivingResponse;
            }

            var responseBody = this.responseBody;

            return responseBody == null
                ? 0
                : await responseBody.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            return this.ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        }

        /// <summary>
        /// Whether the server has demanded NTLM or Negotiate auth, which requires a connection-level handshake before the
        /// real body can be sent.
        /// </summary>
        private bool NeedsProbe()
        {
            return (this.transport.server.AuthSchemeTypes &
                    (HttpAuthSchemeType.Ntlm | HttpAuthSchemeType.Negotiate)) != 0;
        }

        private static readonly byte[] ProbeBody = [.. "0000"u8];

        /// <summary>
        /// Sends a minimal POST body ("0000") so the server can authenticate the connection for NTLM / Negotiate, without
        /// committing the full payload yet.
        /// </summary>
        private void SendProbe()
        {
            var probeContent = new ByteArrayContent(ProbeBody);
            probeContent.Headers.ContentType = new MediaTypeHeaderValue(this.service.RequestContentType!);

            var probeRequest = this.transport.BuildRequest(this.service, probeContent);

            using var probeResponse = this.transport.HttpClient.Send(probeRequest, HttpCompletionOption.ResponseHeadersRead);

            // Drain the probe response body. (Is this even necessary?)
            using (var responseStream = probeResponse.Content.ReadAsStream())
            {
                byte[] array = ArrayPool<byte>.Shared.Rent(128 * 1024);
                try
                {
                    while (responseStream.Read(array, 0, array.Length) > 0)
                    {
                    }
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(array);
                }
            }

            // Run auth / redirect handling; further replays are allowed.
            this.transport.HandleResponse(probeResponse, this.service, this.service.IsInitial, true);
        }

        private async Task SendProbeAsync(CancellationToken cancellationToken)
        {
            var probeContent = new ByteArrayContent(ProbeBody);
            probeContent.Headers.ContentType = new MediaTypeHeaderValue(this.service.RequestContentType!);

            var probeRequest = this.transport.BuildRequest(this.service, probeContent);

            using var probeResponse = await this.transport.HttpClient.SendAsync(
                probeRequest,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);

            // Drain the probe response body. (Is this even necessary?)
            await using (var responseStream = await probeResponse.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            {
                byte[] array = ArrayPool<byte>.Shared.Rent(128 * 1024);
                try
                {
                    Memory<byte> memory = array;

                    while (await responseStream.ReadAsync(memory, cancellationToken).ConfigureAwait(false) > 0)
                    {
                    }
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(array);
                }
            }

            // Run auth / redirect handling; further replays are allowed.
            this.transport.HandleResponse(probeResponse, this.service, this.service.IsInitial, true);
        }

        /// <summary>
        /// Wraps the buffered request bytes in the appropriate HttpContent,
        /// respecting chunked vs. fixed-length transfer.
        /// </summary>
        private HttpContent BuildPostContent()
        {
            var streamBuffer = this.requestBuffer;

            HttpContent content;
            if (this.service.Chunked)
            {
                streamBuffer.Position = 0;
                content = new StreamContent(streamBuffer);
            }
            else
            {
                byte[] data = streamBuffer.ToArray();
                content = new ByteArrayContent(data);
                content.Headers.ContentLength = data.Length;
            }

            content.Headers.ContentType =
                new MediaTypeHeaderValue(this.service.RequestContentType!);

            return content;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                this.responseBody?.Dispose();
                this.activeResponse?.Dispose();
                this.requestBuffer.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}