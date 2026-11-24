using SharpGit2.Managed.Config;
using SharpGit2.Managed.Remote;
using SharpGit2.Managed.Tests.Config;

namespace SharpGit2.Managed.Tests.Network.Remote;

/// <summary>
/// HTTP proxy selection: from the configuration, the environment, and the NO_PROXY patterns.
/// </summary>
/// <remarks>
/// Part of the search path collection: it fakes the global configuration and changes process wide environment
/// variables, so it must not run in parallel with other tests.
/// </remarks>
[Collection(SearchPathCollection.Name)]
public class HttpProxyTests : SharpGit2RepositoryTestBase
{
    private static readonly string[] ProxyVariables = ["HTTP_PROXY", "HTTPS_PROXY", "NO_PROXY", "http_proxy", "https_proxy", "no_proxy"];

    private static readonly Uri Url = new("https://github.com/libgit2/libgit2");

    private readonly Dictionary<string, string?> originalEnvironment = [];
    private readonly FakeSearchPaths searchPaths;

    public HttpProxyTests()
    {
        // The fake global configuration has to be in place before the repository (and its configuration) is opened
        this.CreateSandbox(nameof(HttpProxyTests), null);

        string home = Path.Combine(this.SandboxPath, "home");
        Directory.CreateDirectory(home);
        this.searchPaths = new FakeSearchPaths(home);

        this.InitSandbox("testrepo");

        this.Repository.Remotes.Create("lg2", "https://github.com/libgit2/libgit2").Dispose();

        // Clear everything for a fresh start. The lower case variables are read first, so they are cleared too.
        foreach (string name in ProxyVariables)
        {
            this.originalEnvironment[name] = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    protected override void Dispose(bool disposing)
    {
        foreach (var (name, value) in this.originalEnvironment)
        {
            Environment.SetEnvironmentVariable(name, value);
        }

        this.searchPaths.Dispose();

        string home = Path.GetFullPath(Path.Combine(this.SandboxPath, "..", "home"));

        base.Dispose(disposing);

        if (Directory.Exists(home))
        {
            Directory.Delete(home, true);
        }
    }

    private void AssertProxyIs(string? expected)
    {
        using var remote = this.Repository!.Remotes.Lookup("lg2");

        Assert.Equal(expected, remote.GetHttpProxy(Url));
    }

    private void AssertConfigMatch(string? config, string? expected)
    {
        if (config != null)
        {
            this.Repository!.Config.Set(config, expected!);
        }

        this.AssertProxyIs(expected);
    }

    [Fact]
    public void ConfigOverrides()
    {
        // http.proxy applies first, then http.<url>.proxy in increasing specificity of the URL. remote.<name>.proxy is the
        // most specific.
        this.AssertConfigMatch(null, null);
        this.AssertConfigMatch("http.proxy", "http://localhost:1/");
        this.AssertConfigMatch("http.https://github.com.proxy", "http://localhost:2/");
        this.AssertConfigMatch("http.https://github.com/.proxy", "http://localhost:3/");
        this.AssertConfigMatch("http.https://github.com/libgit2.proxy", "http://localhost:4/");
        this.AssertConfigMatch("http.https://github.com/libgit2/.proxy", "http://localhost:5/");
        this.AssertConfigMatch("http.https://github.com/libgit2/libgit2.proxy", "http://localhost:6/");
        this.AssertConfigMatch("remote.lg2.proxy", "http://localhost:7/");
    }

    [Fact]
    public void ConfigEmptyOverrides()
    {
        // A more specific empty config entry overrides a set one.
        this.AssertConfigMatch("http.proxy", "http://localhost:1/");
        this.AssertConfigMatch("http.https://github.com.proxy", "");
        this.AssertConfigMatch("http.https://github.com/libgit2/libgit2.proxy", "http://localhost:2/");
        this.AssertConfigMatch("remote.lg2.proxy", "");
    }

    private void AssertGlobalConfigMatch(string? config, string? expected)
    {
        if (config != null)
        {
            string global = GitConfig.FindGlobal() ?? Path.Combine(this.SandboxPath, "..", "home", ".gitconfig");

            if (!File.Exists(global))
            {
                File.WriteAllText(global, "");
            }

            GitConfig.OpenOnDisk(global).Set(config, expected!);
        }

        using var remote = GitRemote.CreateDetached("https://github.com/libgit2/libgit2");

        Assert.Equal(expected, remote.GetHttpProxy(Url));
    }

    [Fact]
    public void ConfigOverridesDetachedRemote()
    {
        this.AssertGlobalConfigMatch(null, null);
        this.AssertGlobalConfigMatch("http.proxy", "http://localhost:1/");
        this.AssertGlobalConfigMatch("http.https://github.com.proxy", "http://localhost:2/");
        this.AssertGlobalConfigMatch("http.https://github.com/.proxy", "http://localhost:3/");
        this.AssertGlobalConfigMatch("http.https://github.com/libgit2.proxy", "http://localhost:4/");
        this.AssertGlobalConfigMatch("http.https://github.com/libgit2/.proxy", "http://localhost:5/");
        this.AssertGlobalConfigMatch("http.https://github.com/libgit2/libgit2.proxy", "http://localhost:6/");
    }

    [Fact]
    public void Env()
    {
        // HTTP proxy is ignored for HTTPS
        Environment.SetEnvironmentVariable("HTTP_PROXY", "http://localhost:9/");
        this.AssertProxyIs(null);

        // HTTPS proxy is honored for HTTPS
        Environment.SetEnvironmentVariable("HTTPS_PROXY", "http://localhost:10/");
        this.AssertProxyIs("http://localhost:10/");

        // NO_PROXY is honored
        Environment.SetEnvironmentVariable("NO_PROXY", "github.com:443");
        this.AssertProxyIs(null);

        Environment.SetEnvironmentVariable("NO_PROXY", "github.com:80");
        this.AssertProxyIs("http://localhost:10/");

        Environment.SetEnvironmentVariable("NO_PROXY", "github.com");
        this.AssertProxyIs(null);

        Environment.SetEnvironmentVariable("NO_PROXY", "github.dev,github.com,github.foo");
        this.AssertProxyIs(null);

        // Setting a variable to "" removes it in .NET.
        Environment.SetEnvironmentVariable("HTTPS_PROXY", "");
        this.AssertProxyIs(null);

        // configuration overrides environment variables
        Environment.SetEnvironmentVariable("HTTPS_PROXY", "http://localhost:10/");
        Environment.SetEnvironmentVariable("NO_PROXY", "github.none");
        this.AssertConfigMatch("http.https://github.com.proxy", "http://localhost:11/");
    }

    [Fact]
    public void LowerCaseEnvironmentVariablesComeFirst()
    {
        Environment.SetEnvironmentVariable("HTTPS_PROXY", "http://upper/");
        Environment.SetEnvironmentVariable("https_proxy", "http://lower/");

        this.AssertProxyIs("http://lower/");
    }

    [Theory]
    [InlineData("*", true)]
    [InlineData("github.com", true)]
    [InlineData("GitHub.com", true)]
    [InlineData("github.com:443", true)]
    [InlineData("github.com:80", false)]
    [InlineData(".github.com", true)]
    [InlineData("*.github.com", true)]
    [InlineData("hub.com", false)]
    [InlineData(".hub.com", false)]
    [InlineData("*.com", true)]
    [InlineData("", false)]
    [InlineData("gitlab.com,github.com", true)]
    [InlineData("gitlab.com,,bitbucket.org", false)]
    public void NoProxyPatterns(string patterns, bool matches)
    {
        Assert.Equal(matches, GitNetUrl.MatchesPatternList(Url, patterns));
    }

    [Fact]
    public void WildcardPatternsMatchSubdomains()
    {
        var api = new Uri("https://api.github.com/x");

        Assert.True(GitNetUrl.MatchesPattern(api, ".github.com"));
        Assert.True(GitNetUrl.MatchesPattern(api, "*.github.com"));
        Assert.False(GitNetUrl.MatchesPattern(api, "github.com"));
        Assert.False(GitNetUrl.MatchesPattern(new Uri("https://notgithub.com/"), ".github.com"));
    }
}
