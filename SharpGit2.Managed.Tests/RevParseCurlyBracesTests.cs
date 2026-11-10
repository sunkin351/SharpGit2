using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests;

/// <summary>
/// The <c>^{...}</c> suffixes after a revision (the brace content used to be cut at the wrong place).
/// </summary>
public class RevParseCurlyBracesTests : SharpGit2RepositoryTestBase
{
    [Theory]
    [InlineData("HEAD^{tree}")]
    [InlineData("HEAD~1^{tree}")]
    [InlineData("master^{tree}")]
    public void PeelsToTheTree(string spec)
    {
        this.InitSandbox(nameof(RevParseCurlyBracesTests), null, "testrepo.git");

        var obj = this.Repository.RevParseSingle(spec);

        Assert.IsType<GitTree>(obj);
    }

    [Fact]
    public void PeelsToTheCommit()
    {
        this.InitSandbox(nameof(RevParseCurlyBracesTests), null, "testrepo.git");

        Assert.IsType<GitCommit>(this.Repository.RevParseSingle("HEAD~1^{commit}"));
    }
}
