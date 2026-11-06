namespace SharpGit2.Managed.Tests;

/// <summary>
/// Range revision specs, such as A..B.
/// </summary>
public class RevParseRangeTests : SharpGit2RepositoryTestBase
{
    public RevParseRangeTests()
    {
        this.InitSandbox(nameof(RevParseRangeTests), null, "testrepo.git");
    }

    private void TestId(string spec, string expectedLeft, string? expectedRight, GitRevSpecFlags expectedFlags)
    {
        var revSpec = GitRevParse.Parse(this.Repository!, spec);

        Assert.Equal(expectedFlags, revSpec.Flags);
        Assert.Equal(expectedLeft, revSpec.From.ObjectID.ToString());
        Assert.Equal(expectedRight, revSpec.To?.ObjectID.ToString());
    }

    [Fact]
    public void Range()
    {
        // A range is not a single revision
        Assert.ThrowsAny<GitException>(() => GitRevParse.RevParseSingle(this.Repository!, "be3563a^1..be3563a"));

        this.TestId("be3563a^1..be3563a",
            "9fd738e8f7967c078dceed8190330fc8648ee56a",
            "be3563ae3f795b2b4353bcce3a527ad0a4f7f644",
            GitRevSpecFlags.Range);

        this.TestId("be3563a^1...be3563a",
            "9fd738e8f7967c078dceed8190330fc8648ee56a",
            "be3563ae3f795b2b4353bcce3a527ad0a4f7f644",
            GitRevSpecFlags.Range | GitRevSpecFlags.MergeBase);

        Assert.ThrowsAny<GitException>(() => GitRevParse.Parse(this.Repository!, "be3563a^1.be3563a"));
    }

    [Fact]
    public void ParsesRangeOperator()
    {
        const string Head = "a65fedf39aefe402d3bb6e24df4d4f5fe4547750";
        const string HeadTilde3 = "4a202b346bb0fb0db7eff3cffeb3c70babbd2045";

        this.TestId("HEAD", Head, null, GitRevSpecFlags.Single);
        this.TestId("HEAD~3..HEAD", HeadTilde3, Head, GitRevSpecFlags.Range);
        this.TestId("HEAD~3...HEAD", HeadTilde3, Head, GitRevSpecFlags.Range | GitRevSpecFlags.MergeBase);
        this.TestId("HEAD~3..", HeadTilde3, Head, GitRevSpecFlags.Range);
        this.TestId("HEAD~3...", HeadTilde3, Head, GitRevSpecFlags.Range | GitRevSpecFlags.MergeBase);
        this.TestId("..HEAD~3", Head, HeadTilde3, GitRevSpecFlags.Range);
        this.TestId("...HEAD~3", Head, HeadTilde3, GitRevSpecFlags.Range | GitRevSpecFlags.MergeBase);
        this.TestId("...", Head, Head, GitRevSpecFlags.Range | GitRevSpecFlags.MergeBase);

        Assert.Throws<GitInvalidRevSpecException>(() => GitRevParse.Parse(this.Repository!, ".."));
    }
}
