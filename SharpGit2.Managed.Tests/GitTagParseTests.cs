using System.Text;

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
