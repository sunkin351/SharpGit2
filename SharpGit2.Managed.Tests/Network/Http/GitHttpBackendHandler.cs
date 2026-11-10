using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace SharpGit2.Managed.Tests.Network.Http;

/// <summary>
/// An in-process smart HTTP server: requests are answered by running <c>git http-backend</c> as a CGI program, so the
/// HTTP sub-transport can be tested without a network or a web server. <see cref="Intercept"/> can answer requests
/// itself first (authentication challenges, redirects, errors).
/// </summary>
internal sealed class GitHttpBackendHandler(string projectRoot) : HttpMessageHandler
{
    private readonly Lock requestsLock = new();
    private readonly List<RecordedRequest> requests = [];

    /// <summary>
    /// Answers a request instead of git, or returns null to let git answer it.
    /// </summary>
    public Func<HttpRequestMessage, HttpResponseMessage?>? Intercept { get; set; }

    /// <summary>
    /// Extra configuration for git (<c>GIT_CONFIG_COUNT</c>), e.g. <c>uploadpack.allowReachableSHA1InWant</c>.
    /// </summary>
    public Dictionary<string, string> GitConfig { get; } = [];

    public IReadOnlyList<RecordedRequest> Requests
    {
        get
        {
            lock (this.requestsLock)
            {
                return [.. this.requests];
            }
        }
    }

    public void ClearRequests()
    {
        lock (this.requestsLock)
        {
            this.requests.Clear();
        }
    }

    /// <summary>
    /// Whether <c>git</c> can be run; tests skip themselves otherwise.
    /// </summary>
    public static bool IsGitAvailable { get; } = CheckGit();

    private static bool CheckGit()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("git", "--version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            });

            process!.WaitForExit();
            return process.ExitCode == 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    // Each transport's HttpClient disposes its handler; this one is shared by the transports of a test
    protected override void Dispose(bool disposing)
    {
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        byte[] body = request.Content == null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);

        var headers = request.Headers
            .Concat(request.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
            .ToDictionary(h => h.Key, h => string.Join(", ", h.Value), StringComparer.OrdinalIgnoreCase);

        // Product tokens are separated by spaces on the wire
        if (request.Headers.UserAgent.Count > 0)
        {
            headers["User-Agent"] = request.Headers.UserAgent.ToString();
        }

        lock (this.requestsLock)
        {
            this.requests.Add(new RecordedRequest(request.Method, request.RequestUri!, headers, body.Length));
        }

        if (this.Intercept?.Invoke(request) is { } intercepted)
        {
            intercepted.RequestMessage = request;
            return intercepted;
        }

        return await this.RunBackendAsync(request, body, cancellationToken);
    }

    private async Task<HttpResponseMessage> RunBackendAsync(HttpRequestMessage request, byte[] body, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri!;

        var startInfo = new ProcessStartInfo("git", "http-backend")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };

        var environment = startInfo.Environment;
        environment["GIT_PROJECT_ROOT"] = projectRoot;
        environment["GIT_HTTP_EXPORT_ALL"] = "1";
        environment["GIT_CONFIG_NOSYSTEM"] = "1";
        environment["GIT_CONFIG_GLOBAL"] = OperatingSystem.IsWindows() ? "NUL" : "/dev/null";
        environment["REQUEST_METHOD"] = request.Method.Method;
        environment["PATH_INFO"] = Uri.UnescapeDataString(uri.AbsolutePath);
        environment["QUERY_STRING"] = uri.Query.TrimStart('?');
        environment["REMOTE_ADDR"] = "127.0.0.1";

        if (request.Content != null)
        {
            environment["CONTENT_TYPE"] = request.Content.Headers.ContentType?.ToString() ?? "";
            environment["CONTENT_LENGTH"] = body.Length.ToString();
        }

        int index = 0;
        foreach (var (key, value) in this.GitConfig)
        {
            environment[$"GIT_CONFIG_KEY_{index}"] = key;
            environment[$"GIT_CONFIG_VALUE_{index}"] = value;
            index++;
        }

        environment["GIT_CONFIG_COUNT"] = index.ToString();

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start git http-backend");

        var stdout = new MemoryStream();
        var readOutput = process.StandardOutput.BaseStream.CopyToAsync(stdout, cancellationToken);
        var readError = process.StandardError.ReadToEndAsync(cancellationToken);

        await process.StandardInput.BaseStream.WriteAsync(body, cancellationToken);
        process.StandardInput.Close();

        await readOutput;
        string error = await readError;
        await process.WaitForExitAsync(cancellationToken);

        return ParseCgiResponse(stdout.ToArray(), error);
    }

    private static HttpResponseMessage ParseCgiResponse(byte[] output, string error)
    {
        int headerEnd = output.AsSpan().IndexOf("\r\n\r\n"u8);
        int separatorLength = 4;

        if (headerEnd < 0)
        {
            headerEnd = output.AsSpan().IndexOf("\n\n"u8);
            separatorLength = 2;
        }

        if (headerEnd < 0)
        {
            throw new InvalidOperationException($"git http-backend gave no headers: {error}");
        }

        string headerText = Encoding.ASCII.GetString(output, 0, headerEnd);
        var content = new ByteArrayContent(output, headerEnd + separatorLength, output.Length - headerEnd - separatorLength);
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = content };

        foreach (string line in headerText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int colon = line.IndexOf(':');
            string name = line[..colon];
            string value = line[(colon + 1)..].Trim();

            if (name.Equals("Status", StringComparison.OrdinalIgnoreCase))
            {
                response.StatusCode = (HttpStatusCode)int.Parse(value.AsSpan(0, 3));
            }
            else if (name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
            {
                content.Headers.ContentType = MediaTypeHeaderValue.Parse(value);
            }
            else if (!response.Headers.TryAddWithoutValidation(name, value))
            {
                content.Headers.TryAddWithoutValidation(name, value);
            }
        }

        return response;
    }

    /// <summary>
    /// A 401 response with the given challenges ("Basic realm=\"test\"").
    /// </summary>
    public static HttpResponseMessage Unauthorized(params string[] challenges)
    {
        var response = new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new ByteArrayContent([]) };

        foreach (string challenge in challenges)
        {
            response.Headers.TryAddWithoutValidation("WWW-Authenticate", challenge);
        }

        return response;
    }

    /// <summary>
    /// A redirect to <paramref name="location"/>.
    /// </summary>
    public static HttpResponseMessage Redirect(string location, HttpStatusCode status = HttpStatusCode.MovedPermanently)
    {
        var response = new HttpResponseMessage(status) { Content = new ByteArrayContent([]) };
        response.Headers.TryAddWithoutValidation("Location", location);
        return response;
    }

    public static string BasicAuthorization(string username, string password)
    {
        return "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{username}:{password}"));
    }
}

internal sealed record RecordedRequest(HttpMethod Method, Uri Uri, IReadOnlyDictionary<string, string> Headers, int BodyLength)
{
    public string? Authorization => this.Headers.GetValueOrDefault("Authorization");
}
