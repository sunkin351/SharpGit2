using System.Text;

using CommunityToolkit.HighPerformance.Buffers;

namespace SharpGit2.Managed.Tests;

public class GitTagParseTests : SharpGit2RepositoryTestBase
{
    private const string TargetId = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    public GitTagParseTests()
    {
        this.InitSandbox(nameof(GitTagParseTests), null, "testrepo.git");
    }

    private GitObjectID Write(string rawTag)
    {
        return this.Repository!.ObjectDatabase.Write(Encoding.UTF8.GetBytes(rawTag), GitObjectType.Tag);
    }

    [Fact(DisplayName = "Tag: a well-formed tag parses, even when its target does not exist")]
    public void WellFormedTagParses()
    {
        var id = this.Write(
            $"object {TargetId}\ntype commit\ntag v1.0\ntagger A U Thor <author@example.com> 1700000000 +0000\n\nrelease\n");

        var tag = this.Repository!.Objects.LookupTag(in id);

        Assert.Equal(TargetId, tag.TargetId.ToString());
        Assert.Equal(GitObjectType.Commit, tag.TargetType);
        Assert.Equal("v1.0", tag.Name);
        Assert.Equal("A U Thor", tag.Tagger?.Name);
        Assert.Equal("release\n", tag.Message);
    }

    [Theory(DisplayName = "Tag: names that git and libgit2 refuse for new tags are invalid")]
    [InlineData("HEAD", false)]
    [InlineData("-dash", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("head", true)] // only the exact, upper-case name is refused
    [InlineData("HEAD2", true)]
    [InlineData("release/HEAD", true)]
    [InlineData("v1.0", true)]
    public void TagNameValidity(string? name, bool expected)
    {
        Assert.Equal(expected, GitTag.IsValidTagName(name));
    }

    [Fact(DisplayName = "Tag: creating a tag named HEAD is rejected")]
    public void CreatingTagNamedHeadIsRejected()
    {
        var repo = this.Repository!;
        var commit = repo.Objects.LookupCommit(GitObjectID.Parse("258f0e2a959a364e40ed6603d5d44fbb24765b10", GitObjectIDType.SHA1));
        var tagger = new GitSignature("A U Thor", "author@example.com", DateTimeOffset.FromUnixTimeSeconds(1700000000));

        Assert.Throws<ArgumentException>(() => repo.Tags.Create("HEAD", commit, tagger, "message", false));
        Assert.Throws<ArgumentException>(() => repo.Tags.CreateLightweight("HEAD", commit, tagger, false));
        Assert.False(repo.ReferenceExists("refs/tags/HEAD"));
    }

    [Fact(DisplayName = "Tag: an annotation created by the repository has the exact native layout and is valid")]
    public void CreatedAnnotationIsWellFormed()
    {
        var repo = this.Repository!;
        var commitId = GitObjectID.Parse("258f0e2a959a364e40ed6603d5d44fbb24765b10", GitObjectIDType.SHA1);
        var commit = repo.Objects.LookupCommit(in commitId);
        var tagger = new GitSignature("A U Thor", "author@example.com", DateTimeOffset.FromUnixTimeSeconds(1700000000));

        var reference = repo.Tags.Create("created-v1", commit, tagger, "release notes\n", false);

        var tagId = reference.DirectTarget;
        var odb = repo.ObjectDatabase;

        using var buffer = new ArrayPoolBufferWriter<byte>();
        Assert.True(odb.TryRead(in tagId, buffer, out var type));
        Assert.Equal(GitObjectType.Tag, type);

        Assert.Equal(
            $"object {commitId}\ntype commit\ntag created-v1\ntagger A U Thor <author@example.com> 1700000000 +0000\n\nrelease notes\n",
            Encoding.UTF8.GetString(buffer.WrittenSpan));

        Assert.True(GitObject.IsRawContentValid(buffer.WrittenSpan, GitObjectType.Tag, GitObjectIDType.SHA1));

        var tag = repo.Objects.LookupTag(in tagId);
        Assert.Equal("created-v1", tag.Name);
        Assert.Equal(commitId, tag.TargetId);
        Assert.Equal("author@example.com", tag.Tagger?.Email);
    }

    [Theory(DisplayName = "Tag: truncated or malformed object headers are reported as invalid objects")]
    [InlineData("object")]
    [InlineData("object ")]
    [InlineData("object abc")]
    [InlineData("object aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")] // no newline
    [InlineData("object aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\ntype commit\ntag v1\n\n")] // 39 digits
    [InlineData("object zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz\ntype commit\ntag v1\n\n")]
    [InlineData("type commit\ntag v1\n\n")]
    public void MalformedObjectHeadersAreRejected(string rawTag)
    {
        var id = this.Write(rawTag);

        Assert.Throws<GitInvalidObjectException>(() => this.Repository!.Objects.LookupTag(in id));
    }
}
