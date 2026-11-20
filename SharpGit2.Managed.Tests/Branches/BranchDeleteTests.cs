namespace SharpGit2.Managed.Tests.Branches;

/// <summary>
/// Tests deleting branches.
/// </summary>
public class BranchDeleteTests : SharpGit2RepositoryTestBase
{
    private const string NonExistingHead = "refs/heads/hide/and/seek";

    public BranchDeleteTests()
    {
        this.InitSandbox(nameof(BranchDeleteTests), null, "testrepo.git");

        var id = GitObjectID.Parse("be3563ae3f795b2b4353bcce3a527ad0a4f7f644", GitObjectIDType.SHA1);
        this.Repo.References.Create("refs/remotes/nulltoken/master", in id, false, null);
    }

    private static readonly GitObjectID ZeroId = GitObjectID.Parse(new string('0', 40), GitObjectIDType.SHA1);

    private GitRepository Repo => this.Repository!;

    private void AssertConfigEntryExistence(string name, bool expected)
    {
        Assert.Equal(expected, this.Repo.Config.TryGetEntry(name, out _));
    }

    [Fact]
    public void CanNotDeleteABranchPointedAtByHead()
    {
        // Ensure HEAD targets the local master branch
        var head = this.Repo.References.Lookup("HEAD");
        Assert.Equal("refs/heads/master", head.SymbolicTarget);

        var branch = this.Repo.Branches.Lookup("master");
        Assert.Throws<GitReferenceException>(branch.DeleteBranch);
        Assert.True(this.Repo.Branches.TryLookup("master", out _));
    }

    [Fact]
    public void CanDeleteABranchEvenIfHeadIsMissing()
    {
        // Deleting HEAD: GitReference.Delete refuses it, so this goes through the reference database
        this.Repo.ReferenceDatabase.Delete("HEAD");

        var branch = this.Repo.Branches.Lookup("br2");
        branch.DeleteBranch();
    }

    [Fact]
    public void CanDeleteABranchWhenHeadIsUnborn()
    {
        this.Repo.References.Create("HEAD", NonExistingHead, true, null);

        var branch = this.Repo.Branches.Lookup("br2");
        branch.DeleteBranch();
    }

    [Fact]
    public void CanDeleteABranchPointedAtByDetachedHead()
    {
        var head = this.Repo.References.Lookup("HEAD");
        Assert.Equal(GitReferenceType.Symbolic, head.ReferenceType);
        Assert.Equal("refs/heads/master", head.SymbolicTarget);

        // Detach HEAD onto the commit that "master" points to
        this.Repo.DetachHead();

        var branch = this.Repo.Branches.Lookup("master");
        branch.DeleteBranch();
    }

    [Fact]
    public void CanDeleteALocalBranch()
    {
        var branch = this.Repo.Branches.Lookup("br2");
        branch.DeleteBranch();

        Assert.False(this.Repo.Branches.TryLookup("br2", out _));
    }

    [Fact]
    public void CanDeleteALocalBranchWithMultivar()
    {
        this.Repo.Config.SetMultiVar("branch.br2.gitpublishto", "^$", "example1@example.com");
        this.Repo.Config.SetMultiVar("branch.br2.gitpublishto", "^$", "example2@example.com");

        var branch = this.Repo.Branches.Lookup("br2");
        branch.DeleteBranch();

        this.AssertConfigEntryExistence("branch.br2.gitpublishto", false);
    }

    [Fact]
    public void CanDeleteARemoteBranch()
    {
        var branch = this.Repo.Branches.LookupRemote("nulltoken/master");
        branch.DeleteBranch();

        Assert.False(this.Repo.Branches.TryLookupRemote("nulltoken/master", out _));
    }

    [Fact]
    public void DeletingABranchRemovesRelatedConfigurationData()
    {
        this.AssertConfigEntryExistence("branch.track-local.remote", true);
        this.AssertConfigEntryExistence("branch.track-local.merge", true);

        var branch = this.Repo.Branches.Lookup("track-local");
        branch.DeleteBranch();

        this.AssertConfigEntryExistence("branch.track-local.remote", false);
        this.AssertConfigEntryExistence("branch.track-local.merge", false);
    }

    [Fact]
    public void RemovesReflog()
    {
        // Make sure the reflog has at least one entry
        var signature = new GitSignature("Me", "user@example.com", DateTimeOffset.Now);
        var log = this.Repo.ReferenceLogs.Read("refs/heads/track-local");
        log.Append(ZeroId, signature, "message");
        log.Write();
        Assert.True(log.Count > 0);

        var branch = this.Repo.Branches.Lookup("track-local");
        branch.DeleteBranch();

        Assert.False(this.Repo.References.HasLog("refs/heads/track-local"));

        // Reading a reflog that does not exist creates it, and the new reflog is empty
        log = this.Repo.ReferenceLogs.Read("refs/heads/track-local");
        Assert.Empty(log);
    }

    [Fact]
    public void RemovesEmptyFolders()
    {
        Assert.SkipUnless(RepositoryHasRefFormat(this.Repo, "files"), "Only the files backend has folders");

        string commonDirectory = this.Repo.CommonDirectory ?? this.Repo.RepositoryPath!;

        // Create a branch with a nested name
        var commit = this.Repo.Objects.LookupCommit(GitObjectID.Parse("a65fedf39aefe402d3bb6e24df4d4f5fe4547750", GitObjectIDType.SHA1));
        var branch = this.Repo.Branches.Create("some/deep/ref", commit, false);

        // Make sure the reflog has at least one entry
        var signature = new GitSignature("Me", "user@example.com", DateTimeOffset.Now);
        var log = this.Repo.ReferenceLogs.Read("refs/heads/some/deep/ref");
        log.Append(ZeroId, signature, "message");
        log.Write();
        Assert.True(log.Count > 0);

        string refFolder = Path.Combine(commonDirectory, "refs/heads/some/deep");
        string reflogFolder = Path.Combine(commonDirectory, "logs/refs/heads/some/deep");

        Assert.True(Path.Exists(refFolder));
        Assert.True(Path.Exists(reflogFolder));

        branch.DeleteBranch();

        Assert.False(Path.Exists(refFolder));
        Assert.False(Path.Exists(reflogFolder));
    }

    // Deleting a remote-tracking branch keeps the config of the local branch with the same name

    [Fact]
    public void DeletingARemoteBranchLeavesTheConfigOfALocalBranchWithTheSameName()
    {
        // Finding the config section of a remote-tracking branch must not hit the local branch "nulltoken/master"
        var commit = this.Repo.Objects.LookupCommit(GitObjectID.Parse("be3563ae3f795b2b4353bcce3a527ad0a4f7f644", GitObjectIDType.SHA1));
        this.Repo.Branches.Create("nulltoken/master", commit, false);
        this.Repo.Config.Set("branch.nulltoken/master.remote", ".");

        this.Repo.Branches.LookupRemote("nulltoken/master").DeleteBranch();

        this.AssertConfigEntryExistence("branch.nulltoken/master.remote", true);
        Assert.True(this.Repo.Branches.TryLookup("nulltoken/master", out _));
    }

    [Fact]
    public void ReferenceDeleteStaysAPlainReferenceDeletion()
    {
        // GitReference.Delete does no HEAD check and no configuration cleanup
        var branch = this.Repo.Branches.Lookup("track-local");
        ((GitReference)branch).Delete();

        Assert.False(this.Repo.Branches.TryLookup("track-local", out _));
        this.AssertConfigEntryExistence("branch.track-local.remote", true);
    }
}
