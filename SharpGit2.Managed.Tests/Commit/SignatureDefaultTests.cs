using SharpGit2.Managed.Config;
using SharpGit2.Managed.Tests.Config;

namespace SharpGit2.Managed.Tests.Commit;

/// <summary>
/// Tests the default signature, read from the configuration and the environment: through
/// <see cref="GitRepository.GetDefaultSignature"/>, the author-only and committer-only variants,
/// and the reflog signature fallback.
/// </summary>
/// <remarks>
/// Part of the search path collection: it fakes the global configuration (so the user's own <c>user.name</c> can't
/// leak in) and changes process wide environment variables, so it must not run in parallel with other tests.
/// </remarks>
[Collection(SearchPathCollection.Name)]
public class SignatureDefaultTests : SharpGit2RepositoryTestBase
{
    private static readonly string[] Variables =
    [
        "EMAIL",
        "GIT_AUTHOR_NAME", "GIT_AUTHOR_EMAIL", "GIT_AUTHOR_DATE",
        "GIT_COMMITTER_NAME", "GIT_COMMITTER_EMAIL", "GIT_COMMITTER_DATE",
    ];

    private readonly Dictionary<string, string?> originalEnvironment = [];
    private readonly FakeSearchPaths searchPaths;
    private readonly string home;

    public SignatureDefaultTests()
    {
        this.CreateSandbox(nameof(SignatureDefaultTests), null);

        this.home = Path.Combine(this.SandboxPath, "home");
        Directory.CreateDirectory(this.home);
        this.searchPaths = new FakeSearchPaths(this.home);

        this.InitSandbox("empty_standard_repo");

        foreach (string name in Variables)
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

        base.Dispose(disposing);

        if (Directory.Exists(this.home))
        {
            Directory.Delete(this.home, true);
        }
    }

    private void SetLocal(string name, string value)
    {
        // The repository owns its configuration, so only the level view is disposed
        using var local = this.Repository!.Config.OpenLevel(GitConfigLevel.Local);

        local.Set(name, value);
    }

    [Fact]
    public void FromEnv()
    {
        var repo = this.Repository!;

        // No configuration value is set and no environment variable
        Assert.Throws<GitConfigNotFoundException>(() => repo.GetDefaultSignaturesFromEnvironment());

        // The name is read from the configuration, and the email from the EMAIL environment variable
        this.SetLocal("user.name", "Name (config)");
        Environment.SetEnvironmentVariable("EMAIL", "email-envvar@example.com");

        var (author, committer) = repo.GetDefaultSignaturesFromEnvironment();
        Assert.Equal("Name (config)", author.Name);
        Assert.Equal("email-envvar@example.com", author.Email);
        Assert.Equal("Name (config)", committer.Name);
        Assert.Equal("email-envvar@example.com", committer.Email);
        Environment.SetEnvironmentVariable("EMAIL", null);

        // Environment variables have precedence over configuration
        this.SetLocal("user.email", "config@example.com");
        Environment.SetEnvironmentVariable("GIT_AUTHOR_NAME", "Author (envvar)");
        Environment.SetEnvironmentVariable("GIT_AUTHOR_EMAIL", "author-envvar@example.com");
        Environment.SetEnvironmentVariable("GIT_COMMITTER_NAME", "Committer (envvar)");
        Environment.SetEnvironmentVariable("GIT_COMMITTER_EMAIL", "committer-envvar@example.com");

        (author, committer) = repo.GetDefaultSignaturesFromEnvironment();
        Assert.Equal("Author (envvar)", author.Name);
        Assert.Equal("author-envvar@example.com", author.Email);
        Assert.Equal("Committer (envvar)", committer.Name);
        Assert.Equal("committer-envvar@example.com", committer.Email);

        // Without environment variables, the configuration is still read
        Environment.SetEnvironmentVariable("GIT_AUTHOR_NAME", null);
        Environment.SetEnvironmentVariable("GIT_AUTHOR_EMAIL", null);
        Environment.SetEnvironmentVariable("GIT_COMMITTER_NAME", null);
        Environment.SetEnvironmentVariable("GIT_COMMITTER_EMAIL", null);

        (author, committer) = repo.GetDefaultSignaturesFromEnvironment();
        Assert.Equal("Name (config)", author.Name);
        Assert.Equal("config@example.com", author.Email);
        Assert.Equal("Name (config)", committer.Name);
        Assert.Equal("config@example.com", committer.Email);

        // The timestamp can also be overridden with an environment variable
        Environment.SetEnvironmentVariable("GIT_AUTHOR_DATE", "1971-02-03 04:05:06+01");
        Environment.SetEnvironmentVariable("GIT_COMMITTER_DATE", "1988-09-10 11:12:13-01");

        (author, committer) = repo.GetDefaultSignaturesFromEnvironment();
        Assert.Equal(34398306, author.When.ToUnixTimeSeconds()); // 1971-02-03 03:05:06 UTC
        Assert.Equal(60, author.When.TotalOffsetMinutes);
        Assert.Equal(589896733, committer.When.ToUnixTimeSeconds()); // 1988-09-10 12:12:13 UTC
        Assert.Equal(-60, committer.When.TotalOffsetMinutes);
    }

    [Fact]
    public void FromEnvUsesTheSameTimeForBoth()
    {
        this.SetLocal("user.name", "Name");
        this.SetLocal("user.email", "name@example.com");

        // Retry across a second boundary; one of two consecutive calls can't straddle two boundaries
        for (int i = 0; i < 2; ++i)
        {
            var (author, committer) = this.Repository!.GetDefaultSignaturesFromEnvironment();

            Assert.Equal(author.When, committer.When);
            Assert.Equal(0, author.When.Ticks % TimeSpan.TicksPerSecond);
        }
    }

    [Fact]
    public void FromEnvAuthorAndCommitterAreIndependent()
    {
        var repo = this.Repository!;

        // Only the committer is made, without an author
        Environment.SetEnvironmentVariable("GIT_COMMITTER_NAME", "Committer");
        Environment.SetEnvironmentVariable("GIT_COMMITTER_EMAIL", "committer@example.com");

        var committer = repo.GetDefaultCommitterFromEnvironment();
        Assert.Equal("Committer", committer.Name);
        Assert.Equal("committer@example.com", committer.Email);

        Assert.Throws<GitConfigNotFoundException>(() => repo.GetDefaultAuthorFromEnvironment());
        Assert.Throws<GitConfigNotFoundException>(() => repo.GetDefaultSignaturesFromEnvironment());

        Environment.SetEnvironmentVariable("GIT_AUTHOR_NAME", "Author");
        Environment.SetEnvironmentVariable("GIT_AUTHOR_EMAIL", "author@example.com");
        Environment.SetEnvironmentVariable("GIT_AUTHOR_DATE", "@12345 +0100");

        var author = repo.GetDefaultAuthorFromEnvironment();
        Assert.Equal("Author", author.Name);
        Assert.Equal(12345, author.When.ToUnixTimeSeconds());
        Assert.Equal(60, author.When.TotalOffsetMinutes);
    }

    [Theory]
    [InlineData("yesterday")]
    [InlineData("2 days ago")]
    [InlineData("garbage")]
    public void FromEnvRejectsApproximateOrInvalidDates(string date)
    {
        // git says "fatal: invalid date format" for this date, so it is refused here too
        Environment.SetEnvironmentVariable("GIT_AUTHOR_NAME", "Author");
        Environment.SetEnvironmentVariable("GIT_AUTHOR_EMAIL", "author@example.com");
        Environment.SetEnvironmentVariable("GIT_AUTHOR_DATE", date);

        Assert.Throws<GitException>(() => this.Repository!.GetDefaultAuthorFromEnvironment());
    }

    [Fact]
    public void FromEnvRejectsDatesBeforeTheEpoch()
    {
        Environment.SetEnvironmentVariable("GIT_AUTHOR_NAME", "Author");
        Environment.SetEnvironmentVariable("GIT_AUTHOR_EMAIL", "author@example.com");
        Environment.SetEnvironmentVariable("GIT_AUTHOR_DATE", "1960-01-01 00:00:00 +0000");

        Assert.Throws<GitException>(() => this.Repository!.GetDefaultAuthorFromEnvironment());
    }

    [Fact]
    public void FromEnvReportsInvalidValuesBySource()
    {
        var repo = this.Repository!;

        // An invalid environment variable is a plain GitException
        Environment.SetEnvironmentVariable("GIT_AUTHOR_NAME", "<bad>");
        Environment.SetEnvironmentVariable("GIT_AUTHOR_EMAIL", "author@example.com");

        var ex = Assert.Throws<GitException>(() => repo.GetDefaultAuthorFromEnvironment());
        Assert.IsNotType<GitConfigException>(ex);
        Assert.Contains("GIT_AUTHOR_NAME", ex.Message);

        // An invalid configuration value is a GitConfigException
        Environment.SetEnvironmentVariable("GIT_AUTHOR_NAME", null);
        this.SetLocal("user.name", "  ");

        var configEx = Assert.Throws<GitConfigException>(() => repo.GetDefaultAuthorFromEnvironment());
        Assert.Contains("user.name", configEx.Message);
    }

    [Fact]
    public void DefaultReadsOnlyConfiguration()
    {
        var repo = this.Repository!;

        Environment.SetEnvironmentVariable("GIT_AUTHOR_NAME", "Author");
        Environment.SetEnvironmentVariable("GIT_AUTHOR_EMAIL", "author@example.com");
        Environment.SetEnvironmentVariable("EMAIL", "email@example.com");

        Assert.False(repo.TryGetDefaultSignature(out _));
        Assert.Throws<GitConfigNotFoundException>(() => repo.GetDefaultSignature());

        this.SetLocal("user.name", "Name");
        Assert.False(repo.TryGetDefaultSignature(out _));

        this.SetLocal("user.email", "name@example.com");
        Assert.True(repo.TryGetDefaultSignature(out var signature));
        Assert.Equal("Name", signature.Name);
        Assert.Equal("name@example.com", signature.Email);
        Assert.Equal(0, signature.When.Ticks % TimeSpan.TicksPerSecond);

        Assert.Equal(signature.Name, repo.GetDefaultSignature().Name);
    }

    [Fact]
    public void DefaultRejectsInvalidConfiguration()
    {
        this.SetLocal("user.name", "Name <with brackets>");
        this.SetLocal("user.email", "name@example.com");

        Assert.Throws<GitConfigException>(() => this.Repository!.TryGetDefaultSignature(out _));
        Assert.Throws<GitConfigException>(() => this.Repository!.GetDefaultSignature());
    }

    [Fact]
    public void LogSignatureFallsBackOnAnyFailure()
    {
        var repo = this.Repository!;

        // Nothing configured
        var signature = repo.GetLogSignature();
        Assert.Equal("unknown", signature.Name);
        Assert.Equal("unknown", signature.Email);

        // An invalid configuration also falls through to the next source
        this.SetLocal("user.name", "<bad>");
        this.SetLocal("user.email", "name@example.com");
        Assert.Equal("unknown", repo.GetLogSignature().Name);

        this.SetLocal("user.name", "Name");
        Assert.Equal("Name", repo.GetLogSignature().Name);

        // The configured identity has precedence, unless it's invalid
        repo.SetIdentity("Identity", "identity@example.com");
        Assert.Equal("Identity", repo.GetLogSignature().Name);

        repo.SetIdentity("", "identity@example.com");
        Assert.Equal("Name", repo.GetLogSignature().Name);
    }

    [Fact]
    public void NowIsTruncatedToWholeSeconds()
    {
        var signature = GitSignature.Now("Name", "name@example.com");

        Assert.Equal(0, signature.When.Ticks % TimeSpan.TicksPerSecond);
        Assert.Equal(DateTimeOffset.Now.Offset, signature.When.Offset);
    }
}
