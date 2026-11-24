using SharpGit2.Managed.Describe;

namespace SharpGit2.Managed.Tests.Describe;

/// <summary>Helpers for the describe tests.</summary>
internal static class DescribeHelpers
{
    // The label must really match the expected pattern; a mismatch fails the test
    public static void AssertDescribe(string expectedOutput, string revparseSpec, GitRepository repo, GitDescribeOptions? options, GitDescribeFormatOptions? formatOptions)
    {
        var obj = repo.RevParseSingle(revparseSpec)!;
        string label = obj.Describe(options).Format(formatOptions);

        Assert.True(WildMatch.Match(expectedOutput, label, 0) == WildMatch.Result.Match, $"'{label}' doesn't match '{expectedOutput}'");
    }

    public static void AssertDescribeWorkDir(string expectedOutput, GitRepository repo, GitDescribeOptions? options, GitDescribeFormatOptions? formatOptions)
    {
        string label = repo.DescribeWorkDir(options).Format(formatOptions);

        Assert.True(WildMatch.Match(expectedOutput, label, 0) == WildMatch.Result.Match, $"'{label}' doesn't match '{expectedOutput}'");
    }
}

/// <summary>Tests for describing commits.</summary>
public sealed class DescribeTests : SharpGit2RepositoryTestBase
{
    [Fact]
    public void CanDescribeAgainstABareRepo()
    {
        using var repo = GitRepository.Open(Fixture("testrepo.git"));
        var options = new GitDescribeOptions();
        var formatOptions = new GitDescribeFormatOptions();

        DescribeHelpers.AssertDescribe("hard_tag", "HEAD", repo, options, formatOptions);

        options.ShowCommitOidAsFallback = true;
        DescribeHelpers.AssertDescribe("be3563a*", "HEAD^", repo, options, formatOptions);
    }

    [Fact]
    public void DescribeARepoWithNoRefs()
    {
        this.InitSandbox(nameof(DescribeTests), null, "testrepo.git");
        var repo = this.Repository;
        var obj = repo.RevParseSingle("HEAD")!;

        foreach (string name in repo.References.EnumerateReferenceNames().ToList())
        {
            repo.References.Lookup(name).Delete();
        }

        // Can't describe this commit without falling back to its object id
        Assert.Throws<GitDescribeException>(() => obj.Describe());

        // Try again with OID fallbacks
        var result = obj.Describe(new GitDescribeOptions { ShowCommitOidAsFallback = true });
        Assert.True(result.IsFallbackToId);
        Assert.StartsWith(result.Format(), obj.Oid.ToString(), StringComparison.Ordinal);
    }

    // The result's properties, the not-found errors and the format options' check
    [Fact]
    public void ResultAndErrors()
    {
        using var repo = GitRepository.Open(Fixture("testrepo.git"));
        var head = repo.RevParseSingle("HEAD")!;

        var exact = head.Describe();
        Assert.True(exact.IsExactMatch);
        Assert.False(exact.IsDirty);
        Assert.Equal(head.Peel(GitObjectType.Commit).Oid, exact.CommitId);
        Assert.Equal("hard_tag", exact.ToString());

        // Like git, --all shows an annotated tag as "tags/<name>"
        Assert.Equal("tags/hard_tag", head.Describe(new GitDescribeOptions { Strategy = GitDescribeStrategy.All }).Format());

        // HEAD^ has no annotated tag in its history
        var parent = repo.RevParseSingle("HEAD^")!;
        Assert.Throws<GitDescribeNotFoundException>(() => parent.Describe());
        Assert.Throws<GitDescribeNotFoundException>(() => parent.Describe(new GitDescribeOptions { MaxCandidatesTags = 0 }));

        Assert.Throws<GitDescribeException>(() => exact.Format(new GitDescribeFormatOptions { AlwaysUseLongFormat = true, AbbreviatedSize = 0 }));
    }
}

/// <summary>
/// Tests from git's t6120-describe.sh (at adfc185). The expectations are git 2.56's: its candidate search has
/// changed since, and it gives up as soon as it has its candidates. So --tags gives e for HEAD and HEAD^ where
/// older expectations say c, and --all gives tags/c-6 for HEAD^ rather than tags/e-7.
/// </summary>
public sealed class DescribeT6120Tests : SharpGit2RepositoryTestBase
{
    private readonly GitRepository repo;

    public DescribeT6120Tests()
    {
        this.InitSandbox(nameof(DescribeT6120Tests), null, "describe");
        this.repo = this.Repository;
    }

    private void AssertDescribe(string expected, string spec, GitDescribeOptions options, GitDescribeFormatOptions formatOptions) =>
        DescribeHelpers.AssertDescribe(expected, spec, this.repo, options, formatOptions);

    [Fact]
    public void Default()
    {
        var options = new GitDescribeOptions();
        var formatOptions = new GitDescribeFormatOptions();

        this.AssertDescribe("A-*", "HEAD", options, formatOptions);
        this.AssertDescribe("A-*", "HEAD^", options, formatOptions);
        this.AssertDescribe("R-*", "HEAD^^", options, formatOptions);
        this.AssertDescribe("A-*", "HEAD^^2", options, formatOptions);
        this.AssertDescribe("B", "HEAD^^2^", options, formatOptions);
        this.AssertDescribe("R-*", "HEAD^^^", options, formatOptions);
    }

    [Fact]
    public void Tags()
    {
        var options = new GitDescribeOptions { Strategy = GitDescribeStrategy.Tags };
        var formatOptions = new GitDescribeFormatOptions();

        // Older expectations say c-* for HEAD and HEAD^; git 2.56 says e-8 and e-7
        this.AssertDescribe("e-*", "HEAD", options, formatOptions);
        this.AssertDescribe("e-*", "HEAD^", options, formatOptions);
        this.AssertDescribe("e-*", "HEAD^^", options, formatOptions);
        this.AssertDescribe("c-*", "HEAD^^2", options, formatOptions);
        this.AssertDescribe("B", "HEAD^^2^", options, formatOptions);
        this.AssertDescribe("e", "HEAD^^^", options, formatOptions);
    }

    [Fact]
    public void All()
    {
        var options = new GitDescribeOptions { Strategy = GitDescribeStrategy.All };
        var formatOptions = new GitDescribeFormatOptions();

        this.AssertDescribe("heads/master", "HEAD", options, formatOptions);
        this.AssertDescribe("tags/c-*", "HEAD^", options, formatOptions);
        this.AssertDescribe("tags/e", "HEAD^^^", options, formatOptions);
    }

    [Fact]
    public void LongFormat()
    {
        var options = new GitDescribeOptions();
        var formatOptions = new GitDescribeFormatOptions { AlwaysUseLongFormat = true };

        this.AssertDescribe("B-0-*", "HEAD^^2^", options, formatOptions);
        this.AssertDescribe("A-3-*", "HEAD^^2", options, formatOptions);
    }

    [Fact]
    public void FirstParent()
    {
        var options = new GitDescribeOptions { Strategy = GitDescribeStrategy.Tags };
        var formatOptions = new GitDescribeFormatOptions();

        // Older expectations say c-7-*; git 2.56 says e-8
        this.AssertDescribe("e-8-*", "HEAD", options, formatOptions);

        options.OnlyFollowFirstParent = true;
        this.AssertDescribe("e-3-*", "HEAD", options, formatOptions);
    }

    [Fact]
    public void WorkDir()
    {
        var options = new GitDescribeOptions();
        var formatOptions = new GitDescribeFormatOptions();

        DescribeHelpers.AssertDescribeWorkDir("A-*[0-9a-f]", this.repo, options, formatOptions);

        File.WriteAllText(Path.Combine(this.repo.WorkingDirectory!, "file"), "something different");

        formatOptions.DirtySuffix = "-dirty";
        DescribeHelpers.AssertDescribeWorkDir("A-*[0-9a-f]-dirty", this.repo, options, formatOptions);

        formatOptions.DirtySuffix = ".mod";
        DescribeHelpers.AssertDescribeWorkDir("A-*[0-9a-f].mod", this.repo, options, formatOptions);
    }

    // Every label git 2.56 gives for the fixture: git describe [--tags|--all] [--long] [--first-parent]
    [Theory]
    [InlineData("HEAD", GitDescribeStrategy.Default, "A-8-ga6095f8")]
    [InlineData("HEAD", GitDescribeStrategy.Tags, "e-8-ga6095f8")]
    [InlineData("HEAD", GitDescribeStrategy.All, "heads/master")]
    [InlineData("HEAD^", GitDescribeStrategy.Default, "A-7-g949b98e")]
    [InlineData("HEAD^", GitDescribeStrategy.Tags, "e-7-g949b98e")]
    [InlineData("HEAD^", GitDescribeStrategy.All, "tags/c-6-g949b98e")]
    [InlineData("HEAD^^", GitDescribeStrategy.Default, "R-2-ga9eb02a")]
    [InlineData("HEAD^^", GitDescribeStrategy.Tags, "e-1-ga9eb02a")]
    [InlineData("HEAD^^", GitDescribeStrategy.All, "tags/e-1-ga9eb02a")]
    [InlineData("HEAD^^2", GitDescribeStrategy.Default, "A-3-gce1c4f8")]
    [InlineData("HEAD^^2", GitDescribeStrategy.Tags, "c-2-gce1c4f8")]
    [InlineData("HEAD^^2", GitDescribeStrategy.All, "tags/c-2-gce1c4f8")]
    [InlineData("HEAD^^2^", GitDescribeStrategy.Default, "B")]
    [InlineData("HEAD^^2^", GitDescribeStrategy.Tags, "B")]
    [InlineData("HEAD^^2^", GitDescribeStrategy.All, "tags/B")]
    [InlineData("HEAD^^^", GitDescribeStrategy.Default, "R-1-g1e01643")]
    [InlineData("HEAD^^^", GitDescribeStrategy.Tags, "e")]
    [InlineData("HEAD^^^", GitDescribeStrategy.All, "tags/e")]
    public void MatchesGit(string spec, GitDescribeStrategy strategy, string expected)
    {
        var label = this.repo.RevParseSingle(spec)!.Describe(new GitDescribeOptions { Strategy = strategy }).Format();

        Assert.Equal(expected, label);
    }

    // git 2.56's --long and --first-parent labels
    [Fact]
    public void LongAndFirstParentMatchGit()
    {
        var longFormat = new GitDescribeFormatOptions { AlwaysUseLongFormat = true };

        Assert.Equal("B-0-g31fc913", this.repo.RevParseSingle("HEAD^^2^")!.Describe().Format(longFormat));
        Assert.Equal("A-3-gce1c4f8", this.repo.RevParseSingle("HEAD^^2")!.Describe().Format(longFormat));
        Assert.Equal("e-3-ga6095f8", this.repo.RevParseSingle("HEAD")!.Describe(new GitDescribeOptions { Strategy = GitDescribeStrategy.Tags, OnlyFollowFirstParent = true }).Format());
    }

    // Like git, a tag whose embedded name isn't its reference's name shows that name and the suffix,
    // even for an exact match ("tag 'renamed' is externally known as 'A'")
    [Fact]
    public void MisnamedTagShowsSuffix()
    {
        var tagA = this.repo.References.Lookup("refs/tags/A");
        var head = this.repo.RevParseSingle("HEAD")!;
        this.repo.References.Create("refs/tags/renamed", tagA.DirectTarget, false);
        tagA.Delete();

        Assert.Equal("A-8-ga6095f8", head.Describe().Format());

        var exact = this.repo.RevParseSingle("refs/tags/renamed")!.Describe();
        Assert.Equal("A-0-g" + exact.CommitId.ToString()[..7], exact.Format());
        Assert.Equal("A-0-g" + exact.CommitId, exact.Format(new GitDescribeFormatOptions { AbbreviatedSize = 0 }));
    }

    // Like git, with --all a pattern can match branches (without "refs/heads/") too
    [Fact]
    public void AllPatternMatchesBranches()
    {
        var head = this.repo.RevParseSingle("HEAD")!;

        Assert.Equal("heads/master", head.Describe(new GitDescribeOptions { Strategy = GitDescribeStrategy.All, Pattern = "mast*" }).Format());
        // git: "No names found, cannot describe anything."
        Assert.Throws<GitDescribeException>(() => head.Describe(new GitDescribeOptions { Strategy = GitDescribeStrategy.Tags, Pattern = "mast*" }));
    }

    private void CommitAndTag(ref long time, string message, string? tagName)
    {
        File.AppendAllText(Path.Combine(this.repo.WorkingDirectory!, "file"), "\n");

        var index = this.repo.Index;
        index.AddByPath("file");
        index.Write();

        time += 10;

        // Commits the current index with the given message
        var treeId = index.WriteTree();
        var signature = new GitSignature("Libgit2 Tester", "libgit2-test@github.com", DateTimeOffset.FromUnixTimeSeconds(time));
        GitObjectID[] parents = [this.repo.GetHead()!.Peel(GitObjectType.Commit).Oid];
        var commitId = this.repo.CreateCommitInternal("HEAD", signature, signature, message, null, in treeId, parents, true);

        if (tagName != null)
        {
            this.repo.References.Create(tagName, in commitId, false);
        }
    }

    [Fact]
    public void Pattern()
    {
        var options = new GitDescribeOptions();
        var formatOptions = new GitDescribeFormatOptions();

        // set-up matching pattern tests
        var head = this.repo.RevParseSingle("HEAD")!;
        long time = 1380553019;
        var tagger = new GitSignature("tagger", "tagger@libgit2.org", DateTimeOffset.FromUnixTimeSeconds(time));
        this.repo.Tags.Create("test-annotated", head, tagger, "test-annotated", false);

        this.CommitAndTag(ref time, "one more", "refs/tags/test1-lightweight");
        this.CommitAndTag(ref time, "yet another", "refs/tags/test2-lightweight");
        this.CommitAndTag(ref time, "even more", null);

        // Exercise
        options.Pattern = "test-*";
        this.AssertDescribe("test-annotated-*", "HEAD", options, formatOptions);

        options.Strategy = GitDescribeStrategy.Tags;
        options.Pattern = "test1-*";
        this.AssertDescribe("test1-lightweight-*", "HEAD", options, formatOptions);

        options.Pattern = "test2-*";
        this.AssertDescribe("test2-lightweight-*", "HEAD", options, formatOptions);

        formatOptions.AlwaysUseLongFormat = true;
        this.AssertDescribe("test2-lightweight-*", "HEAD^", options, formatOptions);
    }
}
