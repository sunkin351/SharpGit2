using SharpGit2.Managed.Diff;

using static SharpGit2.Managed.Tests.Diff.DiffHelpers;

namespace SharpGit2.Managed.Tests.Diff;

/// <summary>
/// Tests of diff drivers and of the patterns of the built-in drivers.
/// </summary>
public class DiffDriversTests : SharpGit2RepositoryTestBase
{
    private GitRepository Sandbox(string fixture)
    {
        this.InitSandbox(nameof(DiffDriversTests), null, fixture);
        return this.Repository;
    }

    private string Sandboxed(string path) => Path.Combine(this.SandboxPath, path);

    private static void AssertPatch(string expected, GitPatch patch)
    {
        Assert.Equal(expected, OverwriteFileMode(expected, patch.ToText()));
    }

    // Replaces the file mode with the expected one (where the expectation has 100644), for file systems
    // without the executable bit
    private static string OverwriteFileMode(string expected, string actual)
    {
        int offset = expected.IndexOf("100644", StringComparison.Ordinal);

        if (offset < 0 || actual.Length < offset + 6)
        {
            return actual;
        }

        return string.Concat(actual.AsSpan(0, offset), "100644", actual.AsSpan(offset + 6));
    }

    [Fact]
    public void Patterns()
    {
        const string expected0 = "diff --git a/untimely.txt b/untimely.txt\nindex 9a69d96..57fd0cf 100644\n--- a/untimely.txt\n+++ b/untimely.txt\n@@ -22,3 +22,5 @@ Comes through the blood of the vanguards who\n   dreamed--too soon--it had sounded.\r\n \r\n                 -- Rudyard Kipling\r\n+\r\n+Some new stuff\r\n";
        const string expected1 = "diff --git a/untimely.txt b/untimely.txt\nindex 9a69d96..57fd0cf 100644\nBinary files a/untimely.txt and b/untimely.txt differ\n";
        const string expected2 = "diff --git a/untimely.txt b/untimely.txt\nindex 9a69d96..57fd0cf 100644\n--- a/untimely.txt\n+++ b/untimely.txt\n@@ -22,3 +22,5 @@ Heaven delivers on earth the Hour that cannot be\n   dreamed--too soon--it had sounded.\r\n \r\n                 -- Rudyard Kipling\r\n+\r\n+Some new stuff\r\n";

        var repo = this.Sandbox("renames");
        var one = ResolveCommitToTree(repo, "19dd32dfb1520a64e5bbaae8dce6ef423dfa2f13");

        // No diff
        Assert.Empty(GitDiff.TreeToWorkDir(repo, one));

        // The default diff
        File.AppendAllText(this.Sandboxed("untimely.txt"), "\r\nSome new stuff\r\n");

        var diff = GitDiff.TreeToWorkDir(repo, one);
        Assert.Single(diff);
        AssertPatch(expected0, diff.GetPatch(0)!);

        // The diff attribute set to false
        File.WriteAllText(this.Sandboxed(".gitattributes"), "untimely.txt -diff\n");

        diff = GitDiff.TreeToWorkDir(repo, one);
        Assert.Single(diff);
        AssertPatch(expected1, diff.GetPatch(0)!);

        // The diff attribute set to an unconfigured value (the default is used)
        File.WriteAllText(this.Sandboxed(".gitattributes"), "untimely.txt diff=kipling0\n");

        diff = GitDiff.TreeToWorkDir(repo, one);
        Assert.Single(diff);
        AssertPatch(expected0, diff.GetPatch(0)!);

        // Define that driver
        repo.Config.Set("diff.kipling0.binary", true);

        diff = GitDiff.TreeToWorkDir(repo, one);
        Assert.Single(diff);
        AssertPatch(expected1, diff.GetPatch(0)!);

        // A real driver with some regular expressions
        GitDiffDriver.ClearRegistry(repo);

        repo.Config.Set("diff.kipling0.binary", false);
        repo.Config.Set("diff.kipling0.xfuncname", "^H.*$");

        diff = GitDiff.TreeToWorkDir(repo, one);
        Assert.Single(diff);
        AssertPatch(expected2, diff.GetPatch(0)!);
    }

    [Fact]
    public void LongLines()
    {
        const string baseText = "Lorem ipsum dolor sit amet, consectetur adipiscing elit. Sed non nisi ligula. Ut viverra enim sed lobortis suscipit.\nPhasellus eget erat odio. Praesent at est iaculis, ultricies augue vel, dignissim risus. Suspendisse at nisi quis turpis fringilla rutrum id sit amet nulla.\nNam eget dolor fermentum, aliquet nisl at, convallis tellus. Pellentesque rhoncus erat enim, id porttitor elit euismod quis.\nMauris sollicitudin magna odio, non egestas libero vehicula ut. Etiam et quam velit. Fusce eget libero rhoncus, ultricies felis sit amet, egestas purus.\nAliquam in semper tellus. Pellentesque adipiscing rutrum velit, quis malesuada lacus consequat eget.\n";
        const string expected = "diff --git a/longlines.txt b/longlines.txt\nindex c1ce6ef..0134431 100644\n--- a/longlines.txt\n+++ b/longlines.txt\n@@ -3,3 +3,5 @@ Phasellus eget erat odio. Praesent at est iaculis, ultricies augue vel, dignissi\n Nam eget dolor fermentum, aliquet nisl at, convallis tellus. Pellentesque rhoncus erat enim, id porttitor elit euismod quis.\n Mauris sollicitudin magna odio, non egestas libero vehicula ut. Etiam et quam velit. Fusce eget libero rhoncus, ultricies felis sit amet, egestas purus.\n Aliquam in semper tellus. Pellentesque adipiscing rutrum velit, quis malesuada lacus consequat eget.\n+newline\n+newline\n";

        var repo = this.Sandbox("empty_standard_repo");

        File.WriteAllText(this.Sandboxed("longlines.txt"), baseText);

        var index = repo.Index;
        index.AddByPath("longlines.txt");
        index.Write();

        File.AppendAllText(this.Sandboxed("longlines.txt"), "newline\nnewline\n");

        var diff = GitDiff.IndexToWorkDir(repo);
        Assert.Single(diff);

        // The function name in the header is cut to 80 characters
        AssertPatch(expected, diff.GetPatch(0)!);
    }

    [Fact]
    public void Builtins()
    {
        var repo = this.Sandbox("userdiff");

        var options = new GitDiffOptions { InterhunkLines = 1, ContextLines = 1 };

        var files = Directory.GetFiles(this.Sandboxed("files"))
            .Select(Path.GetFileName)
            .Where(n => n!.StartsWith("file.", StringComparison.Ordinal))
            .ToArray();

        Assert.NotEmpty(files);

        foreach (string? name in files)
        {
            string path = "files/" + name;
            string extension = name!["file.".Length..];

            options.Pathspec = [path];

            // The diff with no special driver
            File.Delete(this.Sandboxed(".gitattributes"));

            var diff = GitDiff.IndexToWorkDir(repo, null, options);
            Assert.Single(diff);
            AssertPatch(File.ReadAllText(this.Sandboxed("expected/nodriver/diff." + extension)), diff.GetPatch(0)!);

            // The diff with the driver
            File.WriteAllText(this.Sandboxed(".gitattributes"), $"*.{extension} diff={extension}\n");

            diff = GitDiff.IndexToWorkDir(repo, null, options);
            Assert.Single(diff);
            AssertPatch(File.ReadAllText(this.Sandboxed("expected/driver/diff." + extension)), diff.GetPatch(0)!);
        }
    }

    [Fact]
    public void InvalidPattern()
    {
        var repo = this.Sandbox("userdiff");

        File.WriteAllText(this.Sandboxed(".gitattributes"), "*.storyboard diff=storyboard\n");
        repo.Config.Set("diff.storyboard.xfuncname", "<!--(.*?)-->");

        File.WriteAllText(this.Sandboxed("dummy.storyboard"), "");

        var index = repo.Index;
        index.AddByPath("dummy.storyboard");

        File.WriteAllText(this.Sandboxed("dummy.storyboard"), "some content\n");

        var diff = GitDiff.IndexToWorkDir(repo);
        Assert.NotNull(diff.GetPatch(0));
    }

    [Fact]
    public void BadPatternsAreSkipped()
    {
        var repo = this.Sandbox("userdiff");

        File.WriteAllText(this.Sandboxed(".gitattributes"), "*.txt diff=broken\n");
        repo.Config.Set("diff.broken.xfuncname", "([unclosed");

        File.WriteAllText(this.Sandboxed("dummy.txt"), "a\nb\nc\n");
        repo.Index.AddByPath("dummy.txt");
        File.WriteAllText(this.Sandboxed("dummy.txt"), "a\nb\nd\n");

        var patch = GitDiff.IndexToWorkDir(repo).GetPatch(0)!;

        // No usable pattern: no function name in the header
        Assert.Equal("@@ -1,3 +1,3 @@\n", Assert.Single(patch.Hunks).Header);
    }

    [Fact]
    public void CompileUserDiffRegexps()
    {
        // The function patterns (as a whole) and the word patterns of the built-in drivers compile
        foreach (var definition in GitUserDiff.Builtins)
        {
            Assert.NotNull(GitDiffDriver.Compile(definition.FunctionPatterns, definition.IgnoreCase));
            Assert.NotNull(GitDiffDriver.Compile(definition.WordPattern, false));
        }
    }

    [Theory]
    [InlineData("[[:alpha:]_'][[:alnum:]_']*", "[a-zA-Z_'][a-zA-Z0-9_']*")]
    [InlineData("[^[:space:]]", @"[^\t\n\v\f\r ]")]
    [InlineData("[][<>@.~_[:alnum:]]+", @"[\]\[<>@.~_a-zA-Z0-9]+")]
    [InlineData(@"\[[:alpha:]", @"\[[:alpha:]")]
    [InlineData("no classes", "no classes")]
    public void TranslatesPosixClasses(string pattern, string expected)
    {
        Assert.Equal(expected, GitDiffDriver.TranslatePosixClasses(pattern));
    }
}
