namespace SharpGit2.Managed.Tests;

public class RepositoryTests : SharpGit2RepositoryTestBase
{
    public RepositoryTests(ITestOutputHelper output)
    {
        this.InitSandbox(nameof(RepositoryTests), GetTestName(output), "testrepo");
    }

    [Fact]
    public void ReferenceEnumerationEquality()
    {
        var repository = this.Repository!;

        HashSet<string> names = [];
        HashSet<string> names2 = [];

        foreach (string referenceName in repository.References.EnumerateReferenceNames())
        {
            Assert.True(names.Add(referenceName)); // All enumerated names are unique
        }

        foreach (var reference in repository.References)
        {
            Assert.True(names2.Add(reference.ReferenceName)); // All enumerated names are unique
        }

        // Assert that the same names are returned by both methods
        Assert.All(names, name => Assert.Contains(name, names2));
        Assert.All(names2, name => Assert.Contains(name, names));
    }
}