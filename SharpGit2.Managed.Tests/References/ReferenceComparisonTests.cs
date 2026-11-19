namespace SharpGit2.Managed.Tests.References;

/// <summary>
/// Comparing references.
/// </summary>
public class ReferenceComparisonTests : SharpGit2RepositoryTestBase
{
    public ReferenceComparisonTests()
    {
        this.InitSandbox(nameof(ReferenceComparisonTests), null, "testrepo2");
    }

    [Fact]
    public void CompareSymbolic()
    {
        var references = this.Repository!.References;
        var one = references.Lookup("refs/heads/symbolic-one");
        var two = references.Lookup("refs/heads/symbolic-two");

        Assert.NotNull(one);
        Assert.NotNull(two);
        Assert.NotEqual(0, one.CompareTo(two));
    }
}