using System.Diagnostics;

using SharpGit2.Managed.Attributes;
using SharpGit2.Managed.Tests.Config;
using SharpGit2.Managed.Tests.Network.Http;

namespace SharpGit2.Managed.Tests.Ignore;

/// <summary>
/// Tests of the pattern parser shared by pathspecs and ignore files.
/// </summary>
public class FNMatchParseTests
{
    private static (bool Found, GitAttributeFNMatch Match, string Remaining) Parse(string input, GitAttributeFNMatchFlags flags, string? context = null)
    {
        ReadOnlySpan<char> span = input;
        bool found = GitAttributeFNMatch.TryParse(ref span, flags, context, out var match);

        return (found, match, span.ToString());
    }

    [Fact]
    public void ThePatternCanEndTheInput()
    {
        // Pathspecs are single strings without a newline
        var (found, match, rest) = Parse("src/main.c", GitAttributeFNMatchFlags.AllowSpace);

        Assert.True(found);
        Assert.Equal("src/main.c", match.Pattern);
        // The incoming flags stay
        Assert.Equal(GitAttributeFNMatchFlags.FullPath | GitAttributeFNMatchFlags.AllowSpace, match.Flags);
        Assert.Equal("", rest);
    }

    [Theory]
    [InlineData("*")]
    [InlineData(".")]
    public void SingleStarOrDotMatchesAll(string input)
    {
        var (found, match, _) = Parse(input, GitAttributeFNMatchFlags.AllowSpace | GitAttributeFNMatchFlags.AllowNegation);

        Assert.True(found);
        Assert.Equal(GitAttributeFNMatchFlags.MatchAll, match.Flags);
    }

    [Theory]
    [InlineData("")]
    [InlineData("# comment\nnext")]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("!")]
    [InlineData("/")]
    public void NoPattern(string input)
    {
        Assert.False(Parse(input, GitAttributeFNMatchFlags.AllowNegation).Found);
    }

    [Fact]
    public void CommentsSkipToTheNextLine()
    {
        Assert.Equal("next", Parse("# comment\nnext", 0).Remaining);
    }

    [Fact]
    public void FlagsFromThePattern()
    {
        var (_, match, _) = Parse("!/build/*.o", GitAttributeFNMatchFlags.AllowNegation);

        Assert.Equal("build/*.o", match.Pattern);
        Assert.Equal(
            GitAttributeFNMatchFlags.AllowNegation | GitAttributeFNMatchFlags.Negate | GitAttributeFNMatchFlags.FullPath | GitAttributeFNMatchFlags.HasWild,
            match.Flags);

        (_, match, _) = Parse("logs/", 0);

        Assert.Equal("logs", match.Pattern);
        Assert.Equal(GitAttributeFNMatchFlags.Directory, match.Flags);

        (_, match, _) = Parse("a/b/", 0);

        Assert.Equal(GitAttributeFNMatchFlags.Directory | GitAttributeFNMatchFlags.FullPath, match.Flags);
    }

    [Fact]
    public void WhitespaceEndsThePatternUnlessAllowed()
    {
        Assert.Equal("foo", Parse("foo bar", 0).Match.Pattern);
        Assert.Equal("foo bar", Parse("foo bar", GitAttributeFNMatchFlags.AllowSpace).Match.Pattern);

        // Escaped spaces are kept, without the backslash; other escapes keep theirs
        Assert.Equal("foo ", Parse("foo\\ ", GitAttributeFNMatchFlags.AllowSpace).Match.Pattern);
        Assert.Equal("\\*", Parse("\\*", GitAttributeFNMatchFlags.AllowSpace).Match.Pattern);
    }

    [Fact]
    public void CrLfLines()
    {
        var (found, match, rest) = Parse("foo\r\nbar", GitAttributeFNMatchFlags.AllowSpace);

        Assert.True(found);
        Assert.Equal("foo", match.Pattern);
        Assert.Equal("\nbar", rest);
    }

    [Fact]
    public void TheContextLimitsTheDirectory()
    {
        var (_, match, _) = Parse("*.o", 0, "sub/dir/.gitignore");

        Assert.Equal("sub/dir/", match.ContainingDir);
    }
}

/// <summary>
/// Tests of <see cref="GitPathspec"/> matching.
/// </summary>
public class PathspecTests
{
    [Fact]
    public void AnEmptyPathspecMatchesEverything()
    {
        Assert.True(new GitPathspec().MatchesPath("anything/at/all"));
        Assert.True(new GitPathspec("", "").MatchesPath("anything"));
        Assert.True(new GitPathspec().IsEmpty);
    }

    [Theory]
    [InlineData("README", "README", true)]
    [InlineData("README", "README.md", false)]
    [InlineData("src", "src/main.c", true)]   // a directory prefix
    [InlineData("src", "srcs/main.c", false)]
    [InlineData("*.c", "main.c", true)]
    [InlineData("*.c", "src/deep/main.c", true)] // '*' also matches '/'
    [InlineData("src/*.c", "src/a/b.c", true)]
    [InlineData("s?c/main.c", "src/main.c", true)]
    [InlineData("[ab]*", "beta", true)]
    [InlineData("[ab]*", "gamma", false)]
    [InlineData("src*", "src/main.c", true)]
    public void Matches(string pattern, string path, bool expected)
    {
        Assert.Equal(expected, new GitPathspec(pattern).MatchesPath(path));
    }

    [Fact]
    public void NegativePatternsExcludeTheFirstMatchWins()
    {
        var pathspec = new GitPathspec("!src/generated", "src");

        Assert.True(pathspec.MatchesPath("src/main.c"));
        Assert.False(pathspec.MatchesPath("src/generated"));
        Assert.False(pathspec.MatchesPath("src/generated/file.c"));

        // A path literally starting with '!'
        Assert.True(new GitPathspec("!weird").MatchesPath("!weird"));
    }

    [Fact]
    public void Flags()
    {
        var pathspec = new GitPathspec("*.C");

        Assert.False(pathspec.MatchesPath("main.c"));
        Assert.True(pathspec.MatchesPath("main.c", GitPathspecFlags.IgnoreCase));

        // NoGlob: only literal matches and directory prefixes
        Assert.False(new GitPathspec("*.c").MatchesPath("main.c", GitPathspecFlags.NoGlob));
        Assert.True(new GitPathspec("*.c").MatchesPath("*.c", GitPathspecFlags.NoGlob));
    }

    [Theory]
    [InlineData(new[] { "src/main.c", "src/main.h" }, "src/main.")]
    [InlineData(new[] { "src/*.c", "src/*.h" }, "src/")]
    [InlineData(new[] { "*.c" }, null)]
    [InlineData(new[] { "a\\*b" }, "a*b")]
    [InlineData(new[] { "abc", "xyz" }, null)]
    public void Prefix(string[] paths, string? expected)
    {
        Assert.Equal(expected, new GitPathspec(paths).Prefix);
    }
}

/// <summary>
/// Compares the ignore rules with <c>git check-ignore</c>.
/// </summary>
[Collection(SearchPathCollection.Name)]
public class IgnoreGitComparisonTests : SharpGit2RepositoryTestBase
{
    [Fact]
    public void GitIgnoresTheSamePaths()
    {
        Assert.SkipUnless(GitHttpBackendHandler.IsGitAvailable, "git is not available");

        this.CreateSandbox(nameof(IgnoreGitComparisonTests), null);
        string home = Path.Combine(this.SandboxPath, "home");
        Directory.CreateDirectory(home);
        using var searchPaths = new FakeSearchPaths(home);

        var repo = this.Repository = GitRepository.InitRepository(Path.Combine(this.SandboxPath, "repo"), false);
        string workDir = repo.WorkingDirectory!;

        File.WriteAllText(Path.Combine(workDir, ".gitignore"), "*.o\n!keep.o\n/build/\nlogs/*\n!logs/important\n**/tmp\ndoc/**/*.html\nspace\\ name\n");
        Directory.CreateDirectory(Path.Combine(workDir, "sub"));
        File.WriteAllText(Path.Combine(workDir, "sub/.gitignore"), "local\n/rooted\n*.c\n!main.c\n");
        Directory.CreateDirectory(Path.Combine(workDir, "build"));
        Directory.CreateDirectory(Path.Combine(workDir, "sub/build"));
        Directory.CreateDirectory(Path.Combine(workDir, "logs"));

        string[] paths =
        [
            "a.o", "keep.o", "sub/a.o", "build", "build/x", "sub/build", "sub/build/x", "logs/a", "logs/important",
            "tmp", "x/y/tmp", "x/tmp/z", "doc/a.html", "doc/x/y/a.html", "a.html", "space name", "space",
            "sub/local", "local", "sub/rooted", "sub/x/rooted", "rooted", "sub/a.c", "sub/main.c", "main.c", "plain"
        ];

        foreach (string path in paths)
        {
            bool expected = GitCheckIgnore(workDir, path);

            Assert.True(expected == repo.IsPathIgnored(path), $"'{path}': git says {(expected ? "ignored" : "not ignored")}");
        }
    }

    private static bool GitCheckIgnore(string workDir, string path)
    {
        var info = new ProcessStartInfo("git", ["check-ignore", "-q", "--no-index", "--", path])
        {
            WorkingDirectory = workDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };

        info.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        info.Environment["GIT_CONFIG_GLOBAL"] = "/dev/null";
        info.Environment["XDG_CONFIG_HOME"] = "/nonexistent";

        using var process = Process.Start(info)!;
        process.WaitForExit();

        Assert.True(process.ExitCode is 0 or 1, process.StandardError.ReadToEnd());
        return process.ExitCode == 0;
    }
}
