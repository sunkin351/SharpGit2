using SharpGit2.Managed.Rebase;

namespace SharpGit2.Managed.Tests.Rebase;

/// <summary>
/// Iterating over the operations of a rebase.
/// </summary>
public class RebaseIteratorTests : RebaseTestBase
{
    // The operations of a rebase
    private static void TestOperations(GitRebase rebase, int? expectedCurrent)
    {
        AssertOperations(rebase,
            "da9c51a23d02d931a486f45ad18cda05cf5d2b94",
            "8d1f13f93c4995760ac07d129246ac1ff64c0be9",
            "3069cc907e6294623e5917ef6de663928c1febfb",
            "588e5d2f04d49707fe4aab865e1deacaf7ef6787",
            "b146bd7608eac53d9bf9e1a6963543588b555c64");

        Assert.Equal(expectedCurrent, rebase.CurrentOperation);
    }

    // Iterating a rebase
    private void TestIterator(bool inMemory)
    {
        var options = new GitRebaseOptions { InMemory = inMemory };

        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/master"), null, options);
        TestOperations(rebase, null);

        if (!inMemory)
        {
            rebase = this.Repo.OpenRebase();
        }

        string[] expected =
        [
            "776e4c48922799f903f03f5f6e51da8b01e4cce0",
            "ba1f9b4fd5cf8151f7818be2111cc0869f1eb95a",
            "948b12fe18b84f756223a61bece4c307787cd5d4",
            "d9d5d59d72c9968687f9462578d79878cd80e781",
            "9cf383c0a125d89e742c5dec58ed277dd07588b3",
        ];

        for (int i = 0; i < expected.Length; i++)
        {
            Assert.True(rebase.Next(out _));
            var commitId = rebase.Commit(Signature);
            TestOperations(rebase, i);

            Assert.Equal(Id(expected[i]), commitId);

            if (i == 2 && !inMemory)
            {
                rebase = this.Repo.OpenRebase();
            }
        }

        Assert.False(rebase.Next(out _));
        TestOperations(rebase, 4);
    }

    [Fact]
    public void Iterates() => this.TestIterator(false);

    [Fact]
    public void IteratesInMemory() => this.TestIterator(true);
}
