namespace SharpGit2.Managed.Tests.Reset;

/// <summary>
/// Soft resets.
/// </summary>
public class ResetSoftTests : ResetTestBase
{
    public ResetSoftTests()
    {
        this.InitSandbox(nameof(ResetSoftTests), null, "testrepo.git");
    }

    // Asserts the result of a soft reset
    private void AssertResetSoft(bool shouldBeDetached)
    {
        Assert.NotEqual(GitObjectID.Parse(KnownCommitInBareRepo), this.Repo.References.NameToId("HEAD"));

        var target = this.RevParse(KnownCommitInBareRepo);

        Assert.Equal(shouldBeDetached, this.Repo.IsHeadDetached);

        this.Repo.Reset(target, GitResetType.Soft);

        Assert.Equal(shouldBeDetached, this.Repo.IsHeadDetached);

        Assert.Equal(GitObjectID.Parse(KnownCommitInBareRepo), this.Repo.References.NameToId("HEAD"));
    }

    [Fact]
    public void CanResetTheNonDetachedHeadToTheSpecifiedCommit()
    {
        this.AssertResetSoft(false);
    }

    [Fact]
    public void CanResetTheDetachedHeadToTheSpecifiedCommit()
    {
        this.Repo.DetachHead();

        this.AssertResetSoft(true);
    }

    [Fact]
    public void ResettingToTheCommitPointedAtByTheHeadDoesNotChangeTheTargetOfTheHead()
    {
        var oid = this.Repo.References.NameToId("HEAD");

        var target = this.RevParse(oid.ToString());

        this.Repo.Reset(target, GitResetType.Soft);

        Assert.Equal(oid, this.Repo.References.NameToId("HEAD"));
    }

    [Fact]
    public void ResettingToATagSetsTheHeadToThePeeledCommit()
    {
        // b25fa35 is a tag that points to another tag, which points to commit e90810b
        var target = this.RevParse("b25fa35");

        this.Repo.Reset(target, GitResetType.Soft);

        Assert.False(this.Repo.IsHeadDetached);
        Assert.Equal(GitObjectID.Parse(KnownCommitInBareRepo), this.Repo.References.NameToId("HEAD"));
    }

    [Fact]
    public void CannotResetToATagNotPointingAtACommit()
    {
        // 53fc32d is the tree of commit e90810b
        var target = this.RevParse("53fc32d");

        Assert.ThrowsAny<GitException>(() => this.Repo.Reset(target, GitResetType.Soft));

        // 521d87c is an annotated tag that points to a blob
        target = this.RevParse("521d87c");
        Assert.ThrowsAny<GitException>(() => this.Repo.Reset(target, GitResetType.Soft));
    }

    [Fact]
    public void ResettingAgainstAnUnbornHeadRepoMakesTheHeadNoLongerUnborn()
    {
        var target = this.RevParse(KnownCommitInBareRepo);

        // Makes HEAD unborn
        this.Repo.References.Create("HEAD", NonExistingHead, true);

        Assert.True(this.Repo.IsHeadUnborn);

        this.Repo.Reset(target, GitResetType.Soft);

        Assert.False(this.Repo.IsHeadUnborn);

        var head = this.Repo.References.Lookup(NonExistingHead);
        Assert.Equal(GitObjectID.Parse(KnownCommitInBareRepo), head.DirectTarget);
    }

    [Fact]
    public void FailsWhenMerging()
    {
        this.Repo.DetachHead();

        string mergeHeadPath = Path.Combine(this.Repo.RepositoryPath!, "MERGE_HEAD");
        File.WriteAllText(mergeHeadPath, "beefbeefbeefbeefbeefbeefbeefbeefbeefbeef\n");

        var target = this.RevParse(KnownCommitInBareRepo);

        Assert.Throws<GitUnmergedException>(() => this.Repo.Reset(target, GitResetType.Soft));
        File.Delete(mergeHeadPath);
    }

    [Fact]
    public void FailsWhenIndexContainsConflictsIndependentlyOfMergeHeadFileExistence()
    {
        this.CleanupSandbox();
        this.InitSandbox(nameof(ResetSoftTests), null, "mergedrepo");

        File.Delete(Path.Combine(this.Repo.RepositoryPath!, "MERGE_HEAD"));

        Assert.True(this.Repo.Index.HasConflicts());

        var target = this.Repo.GetHead()!.Peel(GitObjectType.Commit);

        Assert.Throws<GitUnmergedException>(() => this.Repo.Reset(target, GitResetType.Soft));
    }

    [Fact]
    public void ReflogIsCorrect()
    {
        string expectedMessage = "checkout: moving from br2 to master";
        const string masterMessage = "commit: checking in";

        this.ReflogCheck("HEAD", 7, expectedMessage);
        this.ReflogCheck("refs/heads/master", 2, masterMessage);

        // The branch doesn't move: no reflog entry
        this.Repo.Reset(this.RevParse("HEAD^{commit}"), GitResetType.Soft);
        this.ReflogCheck("HEAD", 7, expectedMessage);
        this.ReflogCheck("refs/heads/master", 2, masterMessage);

        // The branch moved: the id is in the message
        expectedMessage = "reset: moving to be3563ae3f795b2b4353bcce3a527ad0a4f7f644";
        this.Repo.Reset(this.RevParse("HEAD~^{commit}"), GitResetType.Soft);
        this.ReflogCheck("HEAD", 8, expectedMessage);
        this.ReflogCheck("refs/heads/master", 3, expectedMessage);

        // The branch moved: the annotated commit's revspec is in the message
        expectedMessage = "reset: moving to HEAD~^{commit}";
        var annotated = this.Repo.GetAnnotatedCommitFromRevSpec("HEAD~^{commit}");
        this.Repo.Reset(annotated, GitResetType.Soft);
        this.ReflogCheck("HEAD", 9, expectedMessage);
        this.ReflogCheck("refs/heads/master", 4, expectedMessage);
    }
}
