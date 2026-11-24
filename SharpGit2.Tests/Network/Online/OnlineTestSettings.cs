namespace SharpGit2.Managed.Tests.Network.Online;

/// <summary>
/// Settings for the tests that talk to a real git server (a local Forgejo/Gitea instance). Each value is read from
/// an environment variable of the same name, or else from <c>KEY=value</c> files: the file named by
/// <c>SHARPGIT2_TEST_ENV_FILE</c> if set, otherwise every <c>*.env</c> file in the repository's (git ignored)
/// <c>.test-settings</c> directory, read in name order so later files override earlier ones. Tests skip themselves
/// when what they need is not set.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><c>SHARPGIT2_TEST_URL</c>: the server's HTTP base URL, e.g. <c>http://localhost:3000</c>.</item>
/// <item><c>SHARPGIT2_TEST_USER</c>, <c>SHARPGIT2_TEST_PASSWORD</c>, <c>SHARPGIT2_TEST_TOKEN</c>: the test user,
/// its password and a personal access token with repository read/write scope.</item>
/// <item><c>SHARPGIT2_TEST_HTTPS_URL</c> (optional): the same server over HTTPS with a self-signed certificate. When
/// not set, the tests start their own HTTPS front end for <c>SHARPGIT2_TEST_URL</c> (see <see cref="TlsForwarder"/>).</item>
/// <item><c>SHARPGIT2_TEST_PUBLIC_REPO</c>, <c>SHARPGIT2_TEST_PRIVATE_REPO</c>, <c>SHARPGIT2_TEST_PUSH_REPO</c>,
/// <c>SHARPGIT2_TEST_SHA256_REPO</c> (optional): repository names under the test user; default <c>public-repo</c>,
/// <c>private-repo</c>, <c>push-target</c> and <c>sha256-repo</c>.</item>
/// </list>
/// The public and private repositories hold <c>TestingResources/testrepo.git</c> without its <c>haacked</c> branch
/// (Forgejo rejects that branch's malformed commit). The SHA-256 repository (created with the SHA-256 object format)
/// holds the branches and tags of <c>TestingResources/testrepo_256.git</c>, again without <c>haacked</c>.
/// </remarks>
internal static class OnlineTestSettings
{
    public const string Category = "Online";

    private static readonly Dictionary<string, string> FileValues = LoadFiles();

    public static string? Url => Get("SHARPGIT2_TEST_URL")?.TrimEnd('/');

    private static readonly Lazy<string?> LocalHttpsUrl = new(StartLocalHttps);

    public static string? HttpsUrl => Get("SHARPGIT2_TEST_HTTPS_URL")?.TrimEnd('/') ?? LocalHttpsUrl.Value;

    public static string? User => Get("SHARPGIT2_TEST_USER");

    public static string? Password => Get("SHARPGIT2_TEST_PASSWORD");

    public static string? Token => Get("SHARPGIT2_TEST_TOKEN");

    public static string PublicRepo => Get("SHARPGIT2_TEST_PUBLIC_REPO") ?? "public-repo";

    public static string PrivateRepo => Get("SHARPGIT2_TEST_PRIVATE_REPO") ?? "private-repo";

    public static string PushRepo => Get("SHARPGIT2_TEST_PUSH_REPO") ?? "push-target";

    public static string Sha256Repo => Get("SHARPGIT2_TEST_SHA256_REPO") ?? "sha256-repo";

    /// <summary>
    /// The HTTP URL of a repository under the test user.
    /// </summary>
    public static string RepoUrl(string repository) => $"{RequireUrl()}/{RequireUser()}/{repository}.git";

    /// <summary>
    /// The HTTPS URL of a repository under the test user.
    /// </summary>
    public static string HttpsRepoUrl(string repository)
    {
        string? url = HttpsUrl;

        Assert.SkipWhen(url == null, "SHARPGIT2_TEST_HTTPS_URL is not set");

        return $"{url}/{RequireUser()}/{repository}.git";
    }

    public static string RequireUrl()
    {
        string? url = Url;
        Assert.SkipWhen(url == null, "SHARPGIT2_TEST_URL is not set; see OnlineTestSettings");
        return url;
    }

    public static string RequireUser()
    {
        string? user = User;
        Assert.SkipWhen(user == null, "SHARPGIT2_TEST_USER is not set; see OnlineTestSettings");
        return user;
    }

    public static string RequirePassword()
    {
        string? password = Password;
        Assert.SkipWhen(password == null, "SHARPGIT2_TEST_PASSWORD is not set; see OnlineTestSettings");
        return password;
    }

    public static string RequireToken()
    {
        string? token = Token;
        Assert.SkipWhen(token == null, "SHARPGIT2_TEST_TOKEN is not set; see OnlineTestSettings");
        return token;
    }

    /// <summary>
    /// Puts a local HTTPS front end with a self-signed certificate in front of the HTTP server.
    /// </summary>
    private static string? StartLocalHttps()
    {
        return Uri.TryCreate(Url, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttp
            ? TlsForwarder.Start(url).Url
            : null;
    }

    private static string? Get(string name)
    {
        string? value = Environment.GetEnvironmentVariable(name);

        if (string.IsNullOrEmpty(value))
        {
            FileValues.TryGetValue(name, out value);
        }

        return string.IsNullOrEmpty(value) ? null : value;
    }

    private static Dictionary<string, string> LoadFiles()
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);

        string? file = Environment.GetEnvironmentVariable("SHARPGIT2_TEST_ENV_FILE");

        if (!string.IsNullOrEmpty(file))
        {
            if (File.Exists(file))
            {
                LoadFile(file, values);
            }

            return values;
        }

        // Same layout as the fixtures: the tests run in {repository}/SharpGit2.Managed.Tests/bin/{configuration}/{tfm}
        string directory = Path.GetFullPath("../../../../.test-settings", Environment.CurrentDirectory);

        if (Directory.Exists(directory))
        {
            string[] files = Directory.GetFiles(directory, "*.env");
            Array.Sort(files, StringComparer.Ordinal);

            foreach (string path in files)
            {
                LoadFile(path, values);
            }
        }

        return values;
    }

    private static void LoadFile(string path, Dictionary<string, string> values)
    {
        foreach (string rawLine in File.ReadLines(path))
        {
            string line = rawLine.Trim();

            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            if (line.StartsWith("export ", StringComparison.Ordinal))
            {
                line = line["export ".Length..].TrimStart();
            }

            int equals = line.IndexOf('=');

            if (equals <= 0)
            {
                continue;
            }

            string key = line[..equals].Trim();
            string value = line[(equals + 1)..].Trim();

            if (value.Length >= 2 && (value[0] == '"' || value[0] == '\'') && value[^1] == value[0])
            {
                value = value[1..^1];
            }

            values[key] = value;
        }
    }
}
