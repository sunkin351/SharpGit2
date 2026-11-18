using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Tests.Branches;

/// <summary>
/// Tests moving branches.
/// </summary>
public class BranchMoveTests : SharpGit2RepositoryTestBase
{
    private const string NewBranchName = "new-branch-on-the-block";

    public BranchMoveTests()
    {
        this.InitSandbox(nameof(BranchMoveTests), null, "testrepo.git");
    }

    private GitRepository Repo => this.Repository!;

    private GitLocalBranch Branch(string referenceName) => (GitLocalBranch)this.Repo.References.Lookup(referenceName);

    private void AssertConfigEntryExistence(string name, bool expected)
    {
        Assert.Equal(expected, this.Repo.Config.TryGetEntry(name, out _));
    }

    [Fact]
    public void CanMoveALocalBranch()
    {
        var originalRef = this.Branch("refs/heads/br2");

        var newRef = originalRef.Move(NewBranchName, false);
        Assert.Equal("refs/heads/" + NewBranchName, newRef.ReferenceName);
    }

    [Fact]
    public void CanMoveALocalBranchToADifferentNamespace()
    {
        var originalRef = this.Branch("refs/heads/br2");

        // Downward
        var newRef = originalRef.Move("somewhere/" + NewBranchName, false);

        // Upward
        var newerRef = newRef.Move("br2", false);
        Assert.Equal("refs/heads/br2", newerRef.ReferenceName);
    }

    [Fact]
    public void CanMoveALocalBranchToAPartiallyCollidingNamespace()
    {
        var originalRef = this.Branch("refs/heads/br2");

        // Downward
        var newRef = originalRef.Move("br2/" + NewBranchName, false);

        // Upward
        var newerRef = newRef.Move("br2", false);
        Assert.Equal("refs/heads/br2", newerRef.ReferenceName);
    }

    [Fact]
    public void CanNotMoveABranchIfItsDestinationNameCollidesWithAnExistingOne()
    {
        string? originalRemote = this.Repo.Config.GetString("branch.master.remote");
        string? originalMerge = this.Repo.Config.GetString("branch.master.merge");
        Assert.NotNull(originalRemote);
        Assert.NotNull(originalMerge);

        var originalRef = this.Branch("refs/heads/br2");

        var e = Assert.Throws<GitBranchExistsException>(() => originalRef.Move("master", false));
        Assert.False(string.IsNullOrEmpty(e.Message));

        Assert.Equal(originalRemote, this.Repo.Config.GetString("branch.master.remote"));
        Assert.Equal(originalMerge, this.Repo.Config.GetString("branch.master.merge"));

        e = Assert.Throws<GitBranchExistsException>(() => originalRef.Move("cannot-fetch", false));
        Assert.False(string.IsNullOrEmpty(e.Message));

        Assert.Equal(originalRemote, this.Repo.Config.GetString("branch.master.remote"));
        Assert.Equal(originalMerge, this.Repo.Config.GetString("branch.master.merge"));

        originalRef = this.Branch("refs/heads/track-local");

        e = Assert.Throws<GitBranchExistsException>(() => originalRef.Move("master", false));
        Assert.False(string.IsNullOrEmpty(e.Message));

        Assert.Equal(originalRemote, this.Repo.Config.GetString("branch.master.remote"));
        Assert.Equal(originalMerge, this.Repo.Config.GetString("branch.master.merge"));
    }

    [Fact]
    public void MovingABranchWithAnInvalidNameThrowsInvalidSpec()
    {
        var originalRef = this.Branch("refs/heads/br2");

        Assert.Throws<GitInvalidReferenceNameException>(() => originalRef.Move("Inv@{id", false));
    }

    [Fact]
    public void CanNotMoveANonBranch()
    {
        // A tag is not a GitLocalBranch, so it has no Move method
        var tag = this.Repo.References.Lookup("refs/tags/e90810b");

        Assert.IsNotAssignableFrom<GitBranch>(tag);
    }

    [Fact]
    public void CanForceMoveOverAnExistingBranch()
    {
        var originalRef = this.Branch("refs/heads/br2");

        var newRef = originalRef.Move("master", true);
        Assert.Equal("refs/heads/master", newRef.ReferenceName);
        Assert.Equal(originalRef.DirectTarget, newRef.DirectTarget);
    }

    [Fact]
    public void MovingABranchMovesRelatedConfigurationData()
    {
        var branch = this.Repo.Branches.Lookup("track-local");

        this.AssertConfigEntryExistence("branch.track-local.remote", true);
        this.AssertConfigEntryExistence("branch.track-local.merge", true);
        this.AssertConfigEntryExistence("branch.moved.remote", false);
        this.AssertConfigEntryExistence("branch.moved.merge", false);

        branch.Move("moved", false);

        this.AssertConfigEntryExistence("branch.track-local.remote", false);
        this.AssertConfigEntryExistence("branch.track-local.merge", false);
        this.AssertConfigEntryExistence("branch.moved.remote", true);
        this.AssertConfigEntryExistence("branch.moved.merge", true);
    }

    [Fact]
    public void MovingTheBranchPointedAtByHeadUpdatesHead()
    {
        var branch = this.Branch("refs/heads/master");
        branch.Move("master2", false);

        var head = this.Repo.GetHead();
        Assert.NotNull(head);
        Assert.Equal("refs/heads/master2", head.ReferenceName);
    }

    [Fact]
    public void CanMoveWithUnicode()
    {
        const string newBranchName = "Åström";

        var originalRef = this.Branch("refs/heads/br2");
        var newRef = originalRef.Move(newBranchName, false);

        // core.precomposeunicode is only honored on Apple platforms
        if (GitPath.PrecomposeUnicodeSupported && this.Repo.Config.GetBoolean("core.precomposeunicode") == true)
        {
            Assert.Equal("refs/heads/Åström", newRef.ReferenceName);
        }
        else
        {
            Assert.Equal("refs/heads/" + newBranchName, newRef.ReferenceName);
        }
    }

    [Fact]
    public void MovesReflogCorrectly()
    {
        var originalRef = this.Branch("refs/heads/br2");

        var originalReflog = this.Repo.ReferenceLogs.Read("refs/heads/br2");
        Assert.Equal(2, originalReflog.Count);

        var newRef = originalRef.Move(NewBranchName, false);
        Assert.Equal("refs/heads/" + NewBranchName, newRef.ReferenceName);

        var newReflog = this.Repo.ReferenceLogs.Read("refs/heads/" + NewBranchName);
        Assert.Equal(3, newReflog.Count);
    }

    [Fact]
    public void FailedMoveRestoresReflog()
    {
        var originalRef = this.Branch("refs/heads/br2");

        Assert.Throws<GitInvalidReferenceNameException>(() => originalRef.Move("Inv@{id", false));

        var recoveredReflog = this.Repo.ReferenceLogs.Read("refs/heads/br2");
        Assert.Equal(2, recoveredReflog.Count);
    }

    // Deleting a reflog only prunes the empty directories above it. Deleting the path recursively would also remove the
    // reflogs below it, which the files backend does not do.
    [Fact]
    public void DeletingTheReflogOfANameThatBecameADirectoryKeepsTheReflogsBelowIt()
    {
        var newRef = this.Branch("refs/heads/br2").Move("br2/" + NewBranchName, false);
        Assert.Equal(3, this.Repo.ReferenceLogs.Read(newRef.ReferenceName).Count);

        // logs/refs/heads/br2 is now a directory holding the moved reflog
        this.Repo.ReferenceLogs.Delete("refs/heads/br2");

        Assert.Equal(3, this.Repo.ReferenceLogs.Read(newRef.ReferenceName).Count);
    }
}
