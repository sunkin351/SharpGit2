namespace SharpGit2.Managed.Tests.Rebase;

/// <summary>
/// Aborting a rebase, plus tests of opening broken or unsupported rebase states.
/// </summary>
public class RebaseAbortTests : RebaseTestBase
{
    private void EnsureAborted(GitAnnotatedCommit branch, GitAnnotatedCommit onto)
    {
        Assert.Equal(GitRepositoryState.None, this.Repo.State);

        // Make sure the refs are updated appropriately
        var head = this.Repo.References.Lookup("HEAD");

        if (branch.ReferenceName == null)
        {
            Assert.Equal(branch.Id, head.DirectTarget);
        }
        else
        {
            Assert.Equal("refs/heads/beef", head.SymbolicTarget);
            Assert.Equal(branch.Id, this.Repo.References.Lookup(head.SymbolicTarget!).DirectTarget);
        }

        Assert.Empty(this.Repo.GetStatus());

        // Make sure the reflogs are updated appropriately
        var entry = this.Repo.ReferenceLogs.Read("HEAD")[0];

        Assert.Equal(onto.Id, entry.OldId);
        Assert.Equal(branch.Id, entry.NewId);
        Assert.Equal("rebase: aborting", entry.Message);
    }

    // Aborting a rebase
    private void TestAbort(GitAnnotatedCommit branch, GitAnnotatedCommit onto)
    {
        var rebase = this.Repo.OpenRebase();
        rebase.Abort();

        this.EnsureAborted(branch, onto);
    }

    [Fact]
    public void Merge()
    {
        var branch = this.FromRef("refs/heads/beef");
        var onto = this.FromRef("refs/heads/master");

        this.Repo.InitRebase(branch, null, onto);
        Assert.Equal(GitRepositoryState.RebaseMerge, this.Repo.State);

        this.TestAbort(branch, onto);
    }

    [Fact]
    public void MergeImmediatelyAfterInit()
    {
        var branch = this.FromRef("refs/heads/beef");
        var onto = this.FromRef("refs/heads/master");

        var rebase = this.Repo.InitRebase(branch, null, onto);
        Assert.Equal(GitRepositoryState.RebaseMerge, this.Repo.State);

        rebase.Abort();
        this.EnsureAborted(branch, onto);
    }

    [Fact]
    public void MergeById()
    {
        var branch = this.FromId("b146bd7608eac53d9bf9e1a6963543588b555c64");
        var onto = this.FromId("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00");

        this.Repo.InitRebase(branch, null, onto);
        Assert.Equal(GitRepositoryState.RebaseMerge, this.Repo.State);

        this.TestAbort(branch, onto);
    }

    [Fact]
    public void MergeByRevspec()
    {
        var branch = this.Repo.GetAnnotatedCommitFromRevSpec("b146bd7");
        var onto = this.Repo.GetAnnotatedCommitFromRevSpec("efad0b1");

        this.Repo.InitRebase(branch, null, onto);
        Assert.Equal(GitRepositoryState.RebaseMerge, this.Repo.State);

        this.TestAbort(branch, onto);
    }

    [Fact]
    public void MergeByIdImmediatelyAfterInit()
    {
        var branch = this.FromId("b146bd7608eac53d9bf9e1a6963543588b555c64");
        var onto = this.FromId("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00");

        var rebase = this.Repo.InitRebase(branch, null, onto);
        Assert.Equal(GitRepositoryState.RebaseMerge, this.Repo.State);

        rebase.Abort();
        this.EnsureAborted(branch, onto);
    }

    [Fact]
    public void DetachedHead()
    {
        var branch = this.FromId("b146bd7608eac53d9bf9e1a6963543588b555c64");
        var onto = this.FromId("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00");

        this.Repo.InitRebase(branch, null, onto);
        Assert.Equal(GitRepositoryState.RebaseMerge, this.Repo.State);

        this.TestAbort(branch, onto);
    }

    // An old-style 'head' file: this test renames the real one, so the abort reads it.
    [Fact]
    public void OldStyleHeadFile()
    {
        var branch = this.FromRef("refs/heads/beef");
        var onto = this.FromRef("refs/heads/master");

        this.Repo.InitRebase(branch, null, onto);
        Assert.Equal(GitRepositoryState.RebaseMerge, this.Repo.State);

        File.Move(this.StatePath("orig-head"), this.StatePath("head"));

        this.TestAbort(branch, onto);
    }

    [Fact]
    public void OpenReadsTheState()
    {
        this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/master"), null);

        var rebase = this.Repo.OpenRebase();

        Assert.Equal("refs/heads/beef", rebase.OriginalHeadName);
        Assert.Equal(Id("b146bd7608eac53d9bf9e1a6963543588b555c64"), rebase.OriginalHeadId);
        Assert.Equal("master", rebase.OntoName);
        Assert.Equal(Id("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00"), rebase.OntoId);
        Assert.False(rebase.IsInMemory);
        Assert.Null(rebase.CurrentOperation);
        AssertOperations(rebase,
            "da9c51a23d02d931a486f45ad18cda05cf5d2b94",
            "8d1f13f93c4995760ac07d129246ac1ff64c0be9",
            "3069cc907e6294623e5917ef6de663928c1febfb",
            "588e5d2f04d49707fe4aab865e1deacaf7ef6787",
            "b146bd7608eac53d9bf9e1a6963543588b555c64");
    }

    // msgnum is the 1-based number of the step being applied
    [Fact]
    public void OpenReadsTheCurrentStep()
    {
        this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/master"), null);

        File.WriteAllText(this.StatePath("msgnum"), "2\n");

        Assert.Equal(1, this.Repo.OpenRebase().CurrentOperation);

        File.WriteAllText(this.StatePath("msgnum"), "0\n");

        Assert.Null(this.Repo.OpenRebase().CurrentOperation);
    }

    [Fact]
    public void OpenWithoutARebaseThrowsNotFound()
    {
        var e = Assert.Throws<GitRebaseNotFoundException>(() => this.Repo.OpenRebase());
        Assert.Equal("there is no rebase in progress", e.Message);
    }

    [Fact]
    public void OpenRefusesInteractiveAndApplyRebases()
    {
        this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/master"), null);

        File.WriteAllText(this.StatePath("interactive"), "");

        Assert.Equal("interactive rebase is not supported", Assert.Throws<GitRebaseException>(() => this.Repo.OpenRebase()).Message);

        File.Delete(this.StatePath("interactive"));
        Directory.Move(this.StatePath(""), Path.Join(this.Repo.RepositoryPath, "rebase-apply"));

        Assert.Equal("patch application rebase is not supported", Assert.Throws<GitRebaseException>(() => this.Repo.OpenRebase()).Message);
    }

    [Theory]
    [InlineData("end", "x\n", "the file 'end' contains an invalid numeric value")]
    [InlineData("end", "-1\n", "the file 'end' contains an invalid numeric value")]
    [InlineData("msgnum", "1a\n", "the file 'msgnum' contains an invalid numeric value")]
    [InlineData("onto", "efad0b1\n", "the file 'onto' contains an invalid object ID")]
    [InlineData("cmt.3", "not an id at all, but just as long as one..\n", "the file 'cmt.3' contains an invalid object ID")]
    [InlineData("current", "zz\n", "the file 'current' contains an invalid object ID")]
    // A msgnum past the end of the operations is rejected, rather than read past them
    [InlineData("msgnum", "6\n", "the file 'msgnum' contains an invalid numeric value")]
    public void OpenRejectsInvalidStateFiles(string file, string contents, string message)
    {
        this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/master"), null);

        File.WriteAllText(this.StatePath(file), contents);

        Assert.Equal(message, Assert.Throws<GitRebaseException>(() => this.Repo.OpenRebase()).Message);
    }

    [Theory]
    [InlineData("head-name")]
    [InlineData("onto")]
    [InlineData("end")]
    [InlineData("cmt.5")]
    [InlineData("onto_name")]
    public void OpenRejectsMissingStateFiles(string file)
    {
        this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/master"), null);

        File.Delete(this.StatePath(file));

        var e = Assert.Throws<GitRebaseException>(() => this.Repo.OpenRebase());
        Assert.IsNotType<GitRebaseNotFoundException>(e);
    }

    // Whitespace around the numbers is allowed
    [Fact]
    public void OpenAllowsWhitespaceAroundNumbers()
    {
        this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/master"), null);

        File.WriteAllText(this.StatePath("end"), " 5 \n\n");
        File.WriteAllText(this.StatePath("msgnum"), "+3\r\n");

        var rebase = this.Repo.OpenRebase();

        Assert.Equal(5, rebase.Operations.Count);
        Assert.Equal(2, rebase.CurrentOperation);
    }

    [Fact]
    public void AbortReturnsToTheBranchAndRemovesTheState()
    {
        File.WriteAllText(this.WorkdirPath("untracked.txt"), "untracked\n");

        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/master"), null);

        rebase.Abort();

        Assert.False(Directory.Exists(this.StatePath("")));
        Assert.Equal("refs/heads/beef", this.Repo.References.Lookup("HEAD").SymbolicTarget);
        Assert.Equal(Id("b146bd7608eac53d9bf9e1a6963543588b555c64"), this.HeadId);

        // A hard reset keeps untracked files
        Assert.True(File.Exists(this.WorkdirPath("untracked.txt")));
        Assert.Throws<GitRebaseNotFoundException>(() => this.Repo.OpenRebase());
    }
}
