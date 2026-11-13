using SharpGit2.Managed.Status;
using SharpGit2.Managed.Tests.Checkout;

namespace SharpGit2.Managed.Tests.Reset;

/// <summary>
/// Mixed resets.
/// </summary>
public class ResetMixedTests : CheckoutTestBase
{
    public ResetMixedTests()
    {
        this.InitSandbox(nameof(ResetMixedTests), null, "attr");
    }

    [Fact]
    public void CannotResetInABareRepository()
    {
        using var bare = GitRepository.Open(Fixture("testrepo.git"));
        Assert.True(bare.IsBare);

        var target = bare.RevParseSingle("e90810b8df3e80c413d903f631643c716887138d")!;

        Assert.Throws<GitBareRepositoryException>(() => bare.Reset(target, GitResetType.Mixed));
    }

    [Fact]
    public void ResettingRefreshesTheIndexToTheCommitTree()
    {
        Assert.Equal(GitStatusFlags.Current, this.Repo.GetFileStatus("macro_bad"));

        this.Repo.Reset(this.RevParse("605812a"), GitResetType.Mixed);

        Assert.Equal(GitStatusFlags.WorkTreeNew, this.Repo.GetFileStatus("macro_bad"));
    }

    [Fact]
    public void ReflogIsCorrect()
    {
        string expectedMessage = "commit: Updating test data so we can test inter-hunk-context";

        this.ReflogCheck("HEAD", 9, expectedMessage);
        this.ReflogCheck("refs/heads/master", 9, expectedMessage);

        // The branch doesn't move: no reflog entry
        this.Repo.Reset(this.RevParse("HEAD^{commit}"), GitResetType.Mixed);
        this.ReflogCheck("HEAD", 9, expectedMessage);
        this.ReflogCheck("refs/heads/master", 9, expectedMessage);

        // The branch moved: the id is in the message
        var target = this.RevParse("HEAD~^{commit}");
        expectedMessage = $"reset: moving to {target.ObjectID}";
        this.Repo.Reset(target, GitResetType.Mixed);
        this.ReflogCheck("HEAD", 10, expectedMessage);
        this.ReflogCheck("refs/heads/master", 10, expectedMessage);

        // The branch moved: the revspec is in the message
        expectedMessage = "reset: moving to HEAD~^{commit}";
        var annotated = this.Repo.GetAnnotatedCommitFromRevSpec("HEAD~^{commit}");
        this.Repo.Reset(annotated, GitResetType.Mixed);
        this.ReflogCheck("HEAD", 11, expectedMessage);
        this.ReflogCheck("refs/heads/master", 11, expectedMessage);
    }

    // Checks the reflog
    private void ReflogCheck(string referenceName, int expectedCount, string expectedMessage)
    {
        var log = this.Repo.ReferenceLogs.Read(referenceName);

        Assert.Equal(expectedCount, log.Entries.Count);
        Assert.Equal(expectedMessage, log.Entries[^1].Message);
    }
}
