using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;

using Microsoft.IO;

namespace SharpGit2.Managed.Remote.Transport;

/// <summary>
/// Authentication schemes a server offered in its challenge.
/// </summary>
[Flags]
internal enum HttpAuthSchemeType
{
    None = 0,
    Negotiate = 1 << 0,
    Ntlm = 1 << 1,
    Basic = 1 << 2,
    Digest = 1 << 3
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

    /// <summary>Expected Content-Type in the response (also used as Accept for POST).</summary>
    public string ResponseContentType { get; }

    /// <summary>True for the initial LS (discovery) service calls.</summary>
    public bool IsInitial { get; }

    /// <summary>True when the POST body is sent with Transfer-Encoding: chunked.</summary>
    public bool Chunked { get; }

    /// <summary>The git service ("git-upload-pack" or "git-receive-pack"), for tracing.</summary>
    public string ServiceName
    {
        get
        {
            const string ServiceQuery = "service=";
            int query = this.PathAndQuery.IndexOf(ServiceQuery, StringComparison.Ordinal);

            return query >= 0 ? this.PathAndQuery[(query + ServiceQuery.Length)..] : this.PathAndQuery.TrimStart('/');
        }
    }

    private HttpService(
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
        new(HttpMethod.Get, "/info/refs?service=git-upload-pack", null, "application/x-git-upload-pack-advertisement", true, false),

        // Upload Pack
        new(HttpMethod.Post, "/git-upload-pack", "application/x-git-upload-pack-request", "application/x-git-upload-pack-result", false, false),

        // Receive Pack Ls
        new(HttpMethod.Get, "/info/refs?service=git-receive-pack", null, "application/x-git-receive-pack-advertisement", true, false),

        // Receive Pack
        new(HttpMethod.Post, "/git-receive-pack", "application/x-git-receive-pack-request", "application/x-git-receive-pack-result", false, true)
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
/// Smart sub-transport for HTTP/HTTPS, built on <see cref="SocketsHttpHandler"/>.
/// </summary>
/// <remarks>
/// <para>
/// This class keeps its own replay loop for redirects and authentication challenges (401/407), asking the
/// credential callbacks with the credential types the challenge allows. Basic credentials are sent as an
/// Authorization header by this class. Connection-based schemes (NTLM, Negotiate) and Digest are performed by
/// <see cref="SocketsHttpHandler"/>, which reads the chosen credential through an <see cref="ICredentials"/>
/// adapter.
/// </para>
/// <para>
/// Request bodies are buffered before they are sent, so a POST can be resent after a redirect or an
/// authentication challenge; no separate "probe" request is needed for NTLM or Negotiate.
/// </para>
/// </remarks>
internal sealed class GitSmartHttpSubTransport : IGitSmartSubTransport
{
    /// <summary>
    /// When true, outgoing POST requests include an "Expect: 100-continue" header.
    /// </summary>
    public static bool ExpectContinue { get; set; } = false;

    /// <summary>
    /// Maximum number of redirects or auth replays per request.
    /// </summary>
    private const int ReplayMax = 15;

    private readonly GitSmartTransport owner;
    private readonly Func<SocketsHttpHandler, HttpMessageHandler>? handlerFactory;

    // Server and proxy endpoint state
    private readonly HttpServer server = new(GitCredentialTarget.Remote);
    private readonly HttpServer proxy = new(GitCredentialTarget.Proxy);

    /// <summary>
    /// The proxy for the next request, without user info, or null to connect directly. Set by
    /// <see cref="LookupProxy"/> before each request and read by <see cref="GitHttpProxy"/>.
    /// </summary>
    private Uri? currentProxy;

    private HttpClient? httpClient;
    private int httpClientOptionsVersion;

    /// <summary>
    /// Why the last TLS handshake failed, as decided by <see cref="ValidateCertificate"/>.
    /// </summary>
    private Exception? certificateFailure;

    public GitSmartHttpSubTransport(GitSmartTransport owner)
        : this(owner, null)
    {
    }

    /// <param name="owner">The smart transport this sub-transport serves.</param>
    /// <param name="handlerFactory">
    /// Wraps or replaces the configured handler; used by tests to substitute a fake server.
    /// </param>
    internal GitSmartHttpSubTransport(GitSmartTransport owner, Func<SocketsHttpHandler, HttpMessageHandler>? handlerFactory)
    {
        ArgumentNullException.ThrowIfNull(owner);

        this.owner = owner;
        this.handlerFactory = handlerFactory;
    }

    /// <summary>
    /// The HTTP client for the current connect options; rebuilt when they change, since the proxy, credential
    /// adapters and certificate callback live on the handler.
    /// </summary>
    internal HttpClient HttpClient
    {
        get
        {
            var client = this.httpClient;

            if (client == null || this.httpClientOptionsVersion != this.owner.connectOptionsVersion)
            {
                client?.Dispose();

                client = new HttpClient(this.CreateHandler(), true)
                {
                    // No timeout by default, so a request waits as long as the server takes
                    Timeout = Timeout.InfiniteTimeSpan
                };

                this.httpClient = client;
                this.httpClientOptionsVersion = this.owner.connectOptionsVersion;
            }

            return client;
        }
    }

    /// <summary>
    /// Opens a connection like the default <see cref="SocketsHttpHandler.ConnectCallback"/> does, recording it on the
    /// request's activity first.
    /// </summary>
    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        GitTrace.Connecting(context.InitialRequestMessage, context.DnsEndPoint.Host, context.DnsEndPoint.Port);

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };

        try
        {
            await socket.ConnectAsync(context.DnsEndPoint, cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private HttpMessageHandler CreateHandler()
    {
        var proxyType = this.owner.connectOptions.ProxyOptions?.ProxyType ?? GitProxyType.None;

        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            PreAuthenticate = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.None,
            Credentials = new CredentialAdapter(this.server),
            UseProxy = proxyType != GitProxyType.None,
            Proxy = proxyType != GitProxyType.None ? new GitHttpProxy(this) : null,
            SslOptions = new SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = this.ValidateCertificate
            },
            ConnectCallback = ConnectAsync
        };

        return this.handlerFactory?.Invoke(handler) ?? handler;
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

        return new HttpStream(this, HttpService.Select(action));
    }

    /// <summary>
    /// Drops credentials and resets URL state so the next Action() call starts fresh.
    /// </summary>
    public void Close()
    {
        this.server.Reset();
        this.proxy.Reset();
        this.currentProxy = null;
    }

    public void Dispose()
    {
        this.Close();
        this.httpClient?.Dispose();
        this.httpClient = null;
    }

    // ---------------------------------------------------------------------
    // Sending requests and reading responses
    // ---------------------------------------------------------------------

    /// <summary>
    /// Sends a request for <paramref name="service"/>, following redirects and answering authentication challenges,
    /// until the server sends the expected response.
    /// </summary>
    /// <returns>The successful response; the caller disposes it.</returns>
    private async ValueTask<HttpResponseMessage> SendAsync(HttpService service, ReadOnlyMemory<byte> body, CancellationToken cancellationToken)
    {
        for (int replay = 0; replay < ReplayMax; ++replay)
        {
            HttpResponseMessage response;

            // Each request (redirects and authentication replays included) is an activity, from sending it until its
            // response was looked at; the body is read after that
            Activity? requestActivity = null;

            try
            {
                using (var request = this.BuildRequest(service, body))
                {
                    requestActivity = GitTrace.StartHttpRequest(request, service.ServiceName, this.currentProxy, body.Length);
                    Volatile.Write(ref this.certificateFailure, null);

                    try
                    {
                        response = await this.HttpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    catch (HttpRequestException e) when (Volatile.Read(ref this.certificateFailure) is { } failure)
                    {
                        if (failure is GitNetCertificateException)
                        {
                            throw new GitNetCertificateException(failure.Message, e);
                        }

                        // The certificate callback threw; surface its exception
                        ExceptionDispatchInfo.Throw(failure);
                        throw;
                    }

                    GitTrace.HttpResponse(requestActivity, response);
                }

                bool complete = false;

                try
                {
                    complete = await this.HandleResponseAsync(response, service, cancellationToken).ConfigureAwait(false);

                    if (complete)
                    {
                        return response;
                    }
                }
                finally
                {
                    if (!complete)
                    {
                        response.Dispose();
                    }
                }
            }
            catch (Exception e)
            {
                GitTrace.Failed(requestActivity, e);
                throw;
            }
            finally
            {
                requestActivity?.Dispose();
            }
        }

        throw new GitNetException("too many redirects or authentication replays");
    }

    /// <summary>
    /// Constructs an HttpRequestMessage for the given service, with a buffered body.
    /// </summary>
    private HttpRequestMessage BuildRequest(HttpService service, ReadOnlyMemory<byte> body)
    {
        var url = GitNetUrl.JoinPath(this.server.Url ?? throw new InvalidOperationException("Server URL not set."), service.PathAndQuery);

        this.LookupProxy();

        var request = new HttpRequestMessage(service.Method, url)
        {
            Version = HttpVersion.Version11,
            VersionPolicy = HttpVersionPolicy.RequestVersionOrLower
        };

        if (UserAgent is { } userAgent)
        {
            request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
        }

        if (service.Method == HttpMethod.Post)
        {
            var content = new ReadOnlyMemoryContent(body);
            content.Headers.ContentType = new MediaTypeHeaderValue(service.RequestContentType!);

            request.Content = content;
            request.Headers.Accept.ParseAdd(service.ResponseContentType);

            if (service.Chunked)
            {
                request.Headers.TransferEncodingChunked = true;
            }

            if (ExpectContinue)
            {
                request.Headers.ExpectContinue = true;
            }
        }
        else
        {
            request.Headers.Accept.ParseAdd("*/*");
        }

        // Basic is sent by us; other schemes are performed by the handler through CredentialAdapter
        if (this.server.Credential is GitUserPassCredential userPass && (this.server.AuthSchemes & HttpAuthSchemeType.Basic) != 0)
        {
            string token = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{userPass.Username}:{userPass.Password}"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", token);
        }

        if (this.owner.connectOptions.CustomHeaders is { IsDefaultOrEmpty: false } customHeaders)
        {
            foreach (string header in customHeaders)
            {
                // Validated when the options were normalized: "Name: value"
                int colon = header.IndexOf(':');
                request.Headers.TryAddWithoutValidation(header[..colon].Trim(), header[(colon + 1)..].Trim());
            }
        }

        return request;
    }

    /// <summary>
    /// The User-Agent header value.
    /// </summary>
    internal static string? UserAgent
    {
        get
        {
            string product = GitOptions.UserAgentProduct ?? "git/2.0";
            string comment = GitOptions.UserAgent ?? "SharpGit2";

            if (product.Length == 0)
            {
                return null;
            }

            return comment.Length > 0 ? $"{product} ({comment})" : product;
        }
    }

    // ---------------------------------------------------------------------
    // Proxy resolution
    // ---------------------------------------------------------------------

    private void LookupProxy()
    {
        this.currentProxy = null;
        this.proxy.Url = null;

        var options = this.owner.connectOptions.ProxyOptions;

        string? proxyUrl;

        switch (options?.ProxyType)
        {
            case GitProxyType.Specified:
                proxyUrl = options.Url;
                break;

            case GitProxyType.Auto:
                proxyUrl = this.owner.Owner.GetHttpProxy(this.server.Url!);
                break;

            default:
                return;
        }

        if (string.IsNullOrEmpty(proxyUrl))
        {
            return;
        }

        // A proxy without a scheme ("host:port") is an http proxy
        string withScheme = proxyUrl.Contains("://", StringComparison.Ordinal) ? proxyUrl : "http://" + proxyUrl;

        if (!GitNetUrl.TryParseHttpUrl(withScheme, out var parsed) || parsed.Host.Length == 0)
        {
            throw new GitNetException($"invalid URL: '{proxyUrl}'");
        }

        this.proxy.Url = parsed;
        this.currentProxy = new Uri(parsed.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped), UriKind.Absolute);
    }

    // ---------------------------------------------------------------------
    // Certificates
    // ---------------------------------------------------------------------

    /// <summary>
    /// Asks the certificate check callback about the server's certificate.
    /// </summary>
    private bool ValidateCertificate(object sender, X509Certificate? certificate, X509Chain? chain, SslPolicyErrors errors)
    {
        bool valid = errors == SslPolicyErrors.None;
        string host = (sender as HttpRequestMessage)?.RequestUri?.Host ?? this.server.Url?.Host ?? "";

        if (this.owner.connectOptions.Callbacks == null || certificate == null)
        {
            if (!valid)
            {
                Volatile.Write(ref this.certificateFailure, new GitNetCertificateException($"the SSL certificate is invalid for {host}: {errors}"));
            }

            return valid;
        }

        GitCertificateCheckResult result;

        var certificate2 = certificate as X509Certificate2;
        bool ownsCertificate = certificate2 == null;

        try
        {
            certificate2 ??= X509CertificateLoader.LoadCertificate(certificate.GetRawCertData());

            result = this.owner.CertificateCheck(new GitCertificateX509(certificate2, chain, errors), valid, host);
        }
        catch (Exception e)
        {
            Volatile.Write(ref this.certificateFailure, e);
            return false;
        }
        finally
        {
            if (ownsCertificate)
            {
                certificate2?.Dispose();
            }
        }

        switch (result)
        {
            case GitCertificateCheckResult.Accept:
                return true;

            case GitCertificateCheckResult.Reject:
                Volatile.Write(ref this.certificateFailure, new GitNetCertificateException($"user rejected certificate for {host}"));
                return false;

            default:
                if (!valid)
                {
                    Volatile.Write(ref this.certificateFailure, new GitNetCertificateException($"the SSL certificate is invalid for {host}: {errors}"));
                }

                return valid;
        }
    }

    // ---------------------------------------------------------------------
    // Response handling
    // ---------------------------------------------------------------------

    /// <summary>
    /// Decides whether the response is the one we want (true), or whether a redirect or authentication challenge
    /// was handled and the request should be sent again (false). Throws on errors.
    /// </summary>
    /// <remarks>
    /// Bodies are buffered before they are sent, so every request can be replayed.
    /// </remarks>
    private async ValueTask<bool> HandleResponseAsync(HttpResponseMessage response, HttpService service, CancellationToken cancellationToken)
    {
        var status = response.StatusCode;

        if (IsRedirect(status))
        {
            var location = response.Headers.Location ?? throw new GitNetException("redirect without location");

            var previous = this.server.Url!;

            this.server.Url = GitNetUrl.ApplyRedirect(previous, location.OriginalString, this.AllowRedirect(service), service.PathAndQuery);

            // Credentials belong to the server that asked for them; a redirect to another server starts over
            if (Uri.Compare(previous, this.server.Url, UriComponents.SchemeAndServer, UriFormat.UriEscaped, StringComparison.OrdinalIgnoreCase) != 0)
            {
                this.server.ResetCredential();
            }

            return false;
        }

        switch (status)
        {
            case HttpStatusCode.Unauthorized:
                await this.HandleAuthAsync(this.server, response.Headers.WwwAuthenticate, cancellationToken).ConfigureAwait(false);
                return false;

            case HttpStatusCode.ProxyAuthenticationRequired:
                await this.HandleAuthAsync(this.proxy, response.Headers.ProxyAuthenticate, cancellationToken).ConfigureAwait(false);
                return false;

            case HttpStatusCode.OK:
                break;

            default:
                throw new GitNetException($"unexpected http status code: {(int)status}");
        }

        // The response must have a Content-Type that matches the service's expected type
        string? contentType = response.Content.Headers.ContentType?.MediaType;

        if (string.IsNullOrEmpty(contentType))
        {
            throw new GitNetException("no content-type header in response");
        }

        if (!string.Equals(contentType, service.ResponseContentType, StringComparison.OrdinalIgnoreCase))
        {
            throw new GitNetException($"invalid content-type: '{contentType}'");
        }

        return true;
    }

    private static bool IsRedirect(HttpStatusCode code)
    {
        return code is HttpStatusCode.MovedPermanently
            or HttpStatusCode.Found
            or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect
            or HttpStatusCode.PermanentRedirect;
    }

    /// <summary>
    /// Whether the redirect may go to another host.
    /// </summary>
    private bool AllowRedirect(HttpService service)
    {
        return this.owner.connectOptions.FollowRedirects switch
        {
            GitRemoteRedirectType.Initial => service.IsInitial,
            GitRemoteRedirectType.All => true,
            _ => false
        };
    }

    // ---------------------------------------------------------------------
    // Authentication
    // ---------------------------------------------------------------------

    private async ValueTask HandleAuthAsync(
        HttpServer target,
        HttpHeaderValueCollection<AuthenticationHeaderValue> challenges,
        CancellationToken cancellationToken)
    {
        var (schemes, allowedTypes) = ParseAuthChallenges(challenges);
        string targetName = target.Target == GitCredentialTarget.Remote ? "remote" : "proxy";

        if (allowedTypes == 0)
        {
            // Some servers (Forgejo, Gitea) leave out the challenge when they reject a credential, to stop clients
            // from asking again, so a rejected credential is reported as failed authentication here.
            if (target.Credential != null)
            {
                throw new GitNetAuthException($"{targetName} authentication failed: the credentials were rejected");
            }

            throw new GitNetAuthException(
                target.Target == GitCredentialTarget.Remote
                    ? "server requires authentication that we do not support"
                    : "proxy requires authentication that we do not support");
        }

        // A challenge after we sent a credential means it was rejected
        var rejected = target.Credential;
        target.Credential = null;

        var url = target.Url ?? throw new InvalidOperationException($"No {targetName} URL to authenticate against.");
        string? userInfo = url.UserInfo.Length > 0 ? url.UserInfo : null;

        // Try credentials given in the URL first, if there are any and the allowed types accept them
        if ((allowedTypes & GitCredentialType.UserPassPlaintext) != 0 && !target.UrlCredentialPresented && userInfo != null)
        {
            target.UrlCredentialPresented = true;

            if (ApplyUrlCredentials(allowedTypes, userInfo) is { } urlCredential)
            {
                target.Credential = urlCredential;
                target.AuthSchemes = schemes;
                return;
            }
        }

        GitCredentialAcquireCallback? callback = target.Target == GitCredentialTarget.Remote
            ? this.owner.connectOptions.Callbacks is { } callbacks ? callbacks.GetCredentialsAsync : null
            : this.owner.connectOptions.ProxyOptions?.Credentials;

        if (callback == null)
        {
            throw new GitNetAuthException(rejected == null
                ? $"{targetName} authentication required but no callback set"
                : $"{targetName} authentication failed: the credentials in the URL were rejected and no callback is set");
        }

        target.Attempt++;

        var request = new GitCredentialRequest(
            url.GetComponents(UriComponents.AbsoluteUri & ~UriComponents.UserInfo, UriFormat.UriEscaped),
            userInfo != null ? Uri.UnescapeDataString(userInfo.Split(':', 2)[0]) : null,
            allowedTypes,
            target.Target,
            target.Attempt,
            rejected);

        var credential = await callback(request, cancellationToken).ConfigureAwait(false);

        if (credential == null)
        {
            throw new GitNetAuthException(rejected == null
                ? $"{targetName} authentication required but no credentials were given"
                : $"{targetName} authentication failed: the credentials were rejected");
        }

        if (!credential.IsAllowed(allowedTypes))
        {
            throw new GitNetAuthException(
                $"the credential callback returned a {credential.Type} credential, but the {targetName} accepts {allowedTypes}");
        }

        target.Credential = credential;
        target.AuthSchemes = schemes;
    }

    /// <summary>
    /// Builds a credential from the user info of a URL, if the allowed types accept it.
    /// </summary>
    private static GitCredential? ApplyUrlCredentials(GitCredentialType allowedTypes, string userInfo)
    {
        string[] parts = userInfo.Split(':', 2);
        string username = Uri.UnescapeDataString(parts[0]);
        string password = parts.Length > 1 ? Uri.UnescapeDataString(parts[1]) : "";

        if ((allowedTypes & GitCredentialType.UserPassPlaintext) != 0)
        {
            return new GitUserPassCredential(username, password);
        }

        if ((allowedTypes & GitCredentialType.Default) != 0 && username.Length == 0 && password.Length == 0)
        {
            return new GitDefaultCredential();
        }

        return null;
    }

    /// <summary>
    /// Works out which credential types the offered schemes accept.
    /// </summary>
    internal static (HttpAuthSchemeType schemeTypes, GitCredentialType credTypes) ParseAuthChallenges(
        IEnumerable<AuthenticationHeaderValue> challenges)
    {
        var schemeTypes = HttpAuthSchemeType.None;
        GitCredentialType credTypes = 0;

        foreach (var challenge in challenges)
        {
            switch (challenge.Scheme.ToUpperInvariant())
            {
                case "BASIC":
                    schemeTypes |= HttpAuthSchemeType.Basic;
                    credTypes |= GitCredentialType.UserPassPlaintext;
                    break;

                case "DIGEST":
                    // Not handled here; .NET performs Digest authentication
                    schemeTypes |= HttpAuthSchemeType.Digest;
                    credTypes |= GitCredentialType.UserPassPlaintext;
                    break;

                case "NTLM":
                    schemeTypes |= HttpAuthSchemeType.Ntlm;
                    credTypes |= GitCredentialType.UserPassPlaintext | GitCredentialType.Default;
                    break;

                case "NEGOTIATE":
                    schemeTypes |= HttpAuthSchemeType.Negotiate;
                    credTypes |= GitCredentialType.UserPassPlaintext | GitCredentialType.Default;
                    break;
            }
        }

        return (schemeTypes, credTypes);
    }

    // =====================================================================
    // Helper types
    // =====================================================================

    /// <summary>
    /// Per-endpoint state, for the server or the proxy.
    /// </summary>
    private sealed class HttpServer(GitCredentialTarget target)
    {
        public GitCredentialTarget Target { get; } = target;

        /// <summary>The endpoint's URL, including any user info.</summary>
        public Uri? Url { get; set; }

        /// <summary>The credential to authenticate with, if a challenge asked for one.</summary>
        public GitCredential? Credential { get; set; }

        /// <summary>The schemes offered by the last challenge.</summary>
        public HttpAuthSchemeType AuthSchemes { get; set; }

        /// <summary>
        /// True once the credentials embedded in the URL were tried, so they are not resubmitted on every challenge.
        /// </summary>
        public bool UrlCredentialPresented { get; set; }

        /// <summary>How many times the credential callback was asked.</summary>
        public int Attempt { get; set; }

        public void ResetCredential()
        {
            this.Credential = null;
            this.AuthSchemes = HttpAuthSchemeType.None;
            this.Attempt = 0;
        }

        public void Reset()
        {
            this.ResetCredential();
            this.UrlCredentialPresented = false;
            this.Url = null;
        }
    }

    /// <summary>
    /// Gives the handler the chosen credential for the schemes it performs itself (NTLM, Negotiate, Digest; and
    /// everything for proxies and <see cref="GitNetworkCredential"/>).
    /// </summary>
    private sealed class CredentialAdapter(HttpServer server) : ICredentials
    {
        public NetworkCredential? GetCredential(Uri uri, string authType)
        {
            bool isBasic = string.Equals(authType, "Basic", StringComparison.OrdinalIgnoreCase);
            bool isConnectionBased = string.Equals(authType, "NTLM", StringComparison.OrdinalIgnoreCase)
                                     || string.Equals(authType, "Negotiate", StringComparison.OrdinalIgnoreCase);

            return server.Credential switch
            {
                GitNetworkCredential network => network.Credentials.GetCredential(uri, authType),

                // Basic for the git server is sent by BuildRequest
                GitUserPassCredential userPass when !(isBasic && server.Target == GitCredentialTarget.Remote)
                    => new NetworkCredential(userPass.Username, userPass.Password),

                GitDefaultCredential when isConnectionBased => CredentialCache.DefaultNetworkCredentials,

                _ => null
            };
        }
    }

    /// <summary>
    /// Routes each request through the proxy chosen by <see cref="LookupProxy"/>.
    /// </summary>
    private sealed class GitHttpProxy(GitSmartHttpSubTransport transport) : IWebProxy
    {
        private readonly CredentialAdapter credentials = new(transport.proxy);

        public ICredentials? Credentials
        {
            get => this.credentials;
            set => throw new NotSupportedException();
        }

        public Uri? GetProxy(Uri destination) => transport.currentProxy;

        public bool IsBypassed(Uri host) => transport.currentProxy == null;
    }

    /// <summary>
    /// The stream returned for each service call. For POST services the request body is written first and buffered;
    /// the first read sends the request (GET or POST) and then streams the response body.
    /// </summary>
    private sealed class HttpStream(GitSmartHttpSubTransport transport, HttpService service) : Stream
    {
        private RecyclableMemoryStream? requestBuffer;
        private HttpResponseMessage? response;
        private Stream? responseBody;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Flush()
        {
        }

        public override void Write(byte[] buffer, int offset, int count) => this.Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (service.Method != HttpMethod.Post)
            {
                throw new NotSupportedException($"The {service.PathAndQuery} service does not take a request body.");
            }

            if (this.response != null)
            {
                throw new InvalidOperationException("The request was already sent.");
            }

            this.requestBuffer ??= GitRepository.StreamManager.GetStream("HTTP Post Buffer");
            this.requestBuffer.Write(buffer);
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            this.Write(buffer.Span);

            return ValueTask.CompletedTask;
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            return this.WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            return this.ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (this.responseBody == null)
            {
                ReadOnlyMemory<byte> body = default;

                if (this.requestBuffer is { } requestBuffer)
                {
                    body = requestBuffer.GetBuffer().AsMemory(0, checked((int)requestBuffer.Length));
                }

                this.response = await transport.SendAsync(service, body, cancellationToken).ConfigureAwait(false);
                this.responseBody = await this.response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            }

            return await this.responseBody.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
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
                this.response?.Dispose();
                this.requestBuffer?.Dispose();

                this.responseBody = null;
                this.response = null;
                this.requestBuffer = null;
            }

            base.Dispose(disposing);
        }
    }
}
