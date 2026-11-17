using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Rebase;

namespace SharpGit2.Managed.Tests.Rebase;

/// <summary>
/// Rebase setup (<c>InitRebase</c>), plus tests of the cases the other rebase tests don't cover.
/// </summary>
public class RebaseSetupTests : RebaseTestBase
{
    private void CheckoutBeef()
    {
        this.Repo.SetHead("refs/heads/beef");
        this.Repo.CheckoutHead(new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force });
    }

    // Equivalent to: git checkout beef, then git rebase --merge master
    // Starting a rebase while another one is in progress is blocked
    [Fact]
    public void BlockedWhenInProgress()
    {
        Assert.Equal(GitRepositoryState.None, this.Repo.State);

        var branch = this.FromRef("refs/heads/beef");
        var upstream = this.FromRef("refs/heads/master");

        this.Repo.InitRebase(branch, upstream, null);

        Assert.Equal(GitRepositoryState.RebaseMerge, this.Repo.State);

        var e = Assert.Throws<GitRebaseException>(() => this.Repo.InitRebase(branch, upstream, null));
        Assert.Equal("there is an existing rebase in progress", e.Message);

        // The rebase in progress is untouched
        this.AssertBeefOntoMasterState();
    }

    // Equivalent to: git checkout beef, then git rebase --merge master
    [Fact]
    public void Merge()
    {
        Assert.Equal(GitRepositoryState.None, this.Repo.State);

        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/master"), null);

        Assert.Equal(GitRepositoryState.RebaseMerge, this.Repo.State);

        Assert.Equal(Id("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00"), this.HeadId);
        this.AssertRef("b146bd7608eac53d9bf9e1a6963543588b555c64", "ORIG_HEAD");

        this.AssertBeefOntoMasterState();

        // The accessors of the rebase state: the orig head and onto names and ids, and the operation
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

        // The other state files, and the reflog of HEAD
        this.AssertStateFile("refs/heads/beef\n", "head-name");
        this.AssertStateFile("\n", "quiet");

        var entry = this.Repo.ReferenceLogs.Read("HEAD")[0];
        Assert.Equal(Id("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00"), entry.NewId);
        Assert.Equal("rebase: checkout master", entry.Message);

        // HEAD is detached, and the working directory is master's
        Assert.True(this.Repo.IsHeadDetached);
        Assert.Empty(this.Repo.GetStatus());
    }

    // Equivalent to: git checkout beef, then git rebase --merge --root --onto master
    [Fact]
    public void MergeRoot()
    {
        Assert.Equal(GitRepositoryState.None, this.Repo.State);

        this.Repo.InitRebase(this.FromRef("refs/heads/beef"), null, this.FromRef("refs/heads/master"));

        Assert.Equal(Id("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00"), this.HeadId);
        this.AssertRef("b146bd7608eac53d9bf9e1a6963543588b555c64", "ORIG_HEAD");

        Assert.Equal(GitRepositoryState.RebaseMerge, this.Repo.State);

        this.AssertBeefOntoMasterState();
    }

    // Equivalent to: git checkout gravy, then git rebase --merge --onto master veal
    [Fact]
    public void MergeOntoAndUpstream()
    {
        Assert.Equal(GitRepositoryState.None, this.Repo.State);

        this.Repo.InitRebase(this.FromRef("refs/heads/gravy"), this.FromRef("refs/heads/veal"), this.FromRef("refs/heads/master"));

        Assert.Equal(Id("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00"), this.HeadId);
        this.AssertRef("d616d97082eb7bb2dc6f180a7cca940993b7a56f", "ORIG_HEAD");

        Assert.Equal(GitRepositoryState.RebaseMerge, this.Repo.State);

        this.AssertStateFile("d616d97082eb7bb2dc6f180a7cca940993b7a56f\n", "cmt.1");
        this.AssertStateFile("1\n", "end");
        this.AssertStateFile("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00\n", "onto");
        this.AssertStateFile("master\n", "onto_name");
        this.AssertStateFile("d616d97082eb7bb2dc6f180a7cca940993b7a56f\n", "orig-head");
    }

    // Equivalent to: git checkout beef, then git rebase --merge --onto master gravy veal
    [Fact]
    public void MergeOntoUpstreamAndBranch()
    {
        Assert.Equal(GitRepositoryState.None, this.Repo.State);

        this.CheckoutBeef();

        this.Repo.InitRebase(this.FromRef("refs/heads/veal"), this.FromRef("refs/heads/gravy"), this.FromRef("refs/heads/master"));

        Assert.Equal(Id("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00"), this.HeadId);
        this.AssertRef("f87d14a4a236582a0278a916340a793714256864", "ORIG_HEAD");

        Assert.Equal(GitRepositoryState.RebaseMerge, this.Repo.State);

        this.AssertStateFile("3e8989b5a16d5258c935d998ef0e6bb139cc4757\n", "cmt.1");
        this.AssertStateFile("4cacc6f6e740a5bc64faa33e04b8ef0733d8a127\n", "cmt.2");
        this.AssertStateFile("f87d14a4a236582a0278a916340a793714256864\n", "cmt.3");
        this.AssertStateFile("3\n", "end");
        this.AssertStateFile("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00\n", "onto");
        this.AssertStateFile("master\n", "onto_name");
        this.AssertStateFile("f87d14a4a236582a0278a916340a793714256864\n", "orig-head");
    }

    // Equivalent to: git checkout beef, then git rebase --merge --onto <id of master> <id of veal> <id of gravy>
    [Fact]
    public void MergeOntoUpstreamAndBranchById()
    {
        Assert.Equal(GitRepositoryState.None, this.Repo.State);

        this.CheckoutBeef();

        this.Repo.InitRebase(
            this.FromId("d616d97082eb7bb2dc6f180a7cca940993b7a56f"),
            this.FromId("f87d14a4a236582a0278a916340a793714256864"),
            this.FromId("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00"));

        Assert.Equal(Id("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00"), this.HeadId);
        this.AssertRef("d616d97082eb7bb2dc6f180a7cca940993b7a56f", "ORIG_HEAD");

        Assert.Equal(GitRepositoryState.RebaseMerge, this.Repo.State);

        this.AssertStateFile("d616d97082eb7bb2dc6f180a7cca940993b7a56f\n", "cmt.1");
        this.AssertStateFile("1\n", "end");
        this.AssertStateFile("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00\n", "onto");
        this.AssertStateFile("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00\n", "onto_name");
        this.AssertStateFile("d616d97082eb7bb2dc6f180a7cca940993b7a56f\n", "orig-head");

        // A branch looked up by id is a detached head
        this.AssertStateFile("detached HEAD\n", "head-name");
    }

    // Merge commits are dropped in a rebase
    // Equivalent to: git checkout veal, then git rebase --merge master
    [Fact]
    public void BranchWithMerges()
    {
        Assert.Equal(GitRepositoryState.None, this.Repo.State);

        this.Repo.InitRebase(this.FromRef("refs/heads/veal"), this.FromRef("refs/heads/master"), null);

        Assert.Equal(GitRepositoryState.RebaseMerge, this.Repo.State);

        Assert.Equal(Id("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00"), this.HeadId);
        this.AssertRef("f87d14a4a236582a0278a916340a793714256864", "ORIG_HEAD");

        this.AssertStateFile("4bed71df7017283cac61bbf726197ad6a5a18b84\n", "cmt.1");
        this.AssertStateFile("2aa3ce842094e08ebac152b3d6d5b0fff39f9c6e\n", "cmt.2");
        this.AssertStateFile("3e8989b5a16d5258c935d998ef0e6bb139cc4757\n", "cmt.3");
        this.AssertStateFile("4cacc6f6e740a5bc64faa33e04b8ef0733d8a127\n", "cmt.4");
        this.AssertStateFile("f87d14a4a236582a0278a916340a793714256864\n", "cmt.5");
        this.AssertStateFile("5\n", "end");
        this.AssertStateFile("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00\n", "onto");
        this.AssertStateFile("master\n", "onto_name");
        this.AssertStateFile("f87d14a4a236582a0278a916340a793714256864\n", "orig-head");
    }

    // Equivalent to: git checkout barley, then git rebase --merge master
    // Rebasing an orphan branch
    [Fact]
    public void OrphanBranch()
    {
        Assert.Equal(GitRepositoryState.None, this.Repo.State);

        this.Repo.InitRebase(this.FromRef("refs/heads/barley"), this.FromRef("refs/heads/master"), null);

        Assert.Equal(GitRepositoryState.RebaseMerge, this.Repo.State);

        Assert.Equal(Id("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00"), this.HeadId);
        this.AssertRef("12c084412b952396962eb420716df01022b847cc", "ORIG_HEAD");

        this.AssertStateFile("aa4c42aecdfc7cd989bbc3209934ea7cda3f4d88\n", "cmt.1");
        this.AssertStateFile("e4f809f826c1a9fc929874bc0e4644dd2f2a1af4\n", "cmt.2");
        this.AssertStateFile("9539b2cc291d6a6b1b266df8474d31fdd344dd79\n", "cmt.3");
        this.AssertStateFile("013cc32d341bab0e6f039f50f153c18986f16c58\n", "cmt.4");
        this.AssertStateFile("12c084412b952396962eb420716df01022b847cc\n", "cmt.5");
        this.AssertStateFile("5\n", "end");
        this.AssertStateFile("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00\n", "onto");
        this.AssertStateFile("master\n", "onto_name");
        this.AssertStateFile("12c084412b952396962eb420716df01022b847cc\n", "orig-head");
    }

    // Equivalent to: git checkout beef, then git rebase --merge master
    // A null branch argument uses HEAD
    [Fact]
    public void MergeNullBranchUsesHEAD()
    {
        Assert.Equal(GitRepositoryState.None, this.Repo.State);

        this.CheckoutBeef();

        var rebase = this.Repo.InitRebase(null, this.FromRef("refs/heads/master"), null);

        Assert.Equal(GitRepositoryState.RebaseMerge, this.Repo.State);

        Assert.Equal(Id("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00"), this.HeadId);
        this.AssertRef("b146bd7608eac53d9bf9e1a6963543588b555c64", "ORIG_HEAD");

        this.AssertBeefOntoMasterState();

        // HEAD was the beef branch
        Assert.Equal("refs/heads/beef", rebase.OriginalHeadName);
    }

    // Equivalent to: git checkout b146bd7608eac53d9bf9e1a6963543588b555c64, then git rebase --merge master
    // Rebasing from a detached HEAD
    [Fact]
    public void MergeFromDetached()
    {
        Assert.Equal(GitRepositoryState.None, this.Repo.State);

        var rebase = this.Repo.InitRebase(this.FromId("b146bd7608eac53d9bf9e1a6963543588b555c64"), this.FromRef("refs/heads/master"), null);

        Assert.Equal(GitRepositoryState.RebaseMerge, this.Repo.State);

        Assert.Equal(Id("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00"), this.HeadId);
        this.AssertRef("b146bd7608eac53d9bf9e1a6963543588b555c64", "ORIG_HEAD");

        this.AssertBeefOntoMasterState();

        Assert.Null(rebase.OriginalHeadName);
        this.AssertStateFile("detached HEAD\n", "head-name");
    }

    // Equivalent to: git checkout beef, then git rebase --merge efad0b11c47cb2f0220cbd6f5b0f93bb99064b00
    // The upstream is given as an id
    [Fact]
    public void MergeBranchById()
    {
        Assert.Equal(GitRepositoryState.None, this.Repo.State);

        this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromId("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00"), null);

        Assert.Equal(GitRepositoryState.RebaseMerge, this.Repo.State);

        Assert.Equal(Id("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00"), this.HeadId);
        this.AssertRef("b146bd7608eac53d9bf9e1a6963543588b555c64", "ORIG_HEAD");

        this.AssertBeefOntoMasterState("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00");
    }

    private void RebaseIsBlocked()
    {
        Assert.Equal(GitRepositoryState.None, this.Repo.State);

        Assert.Throws<GitRebaseException>(() =>
            this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/master"), null));

        // Nothing changed
        Assert.Equal(GitRepositoryState.None, this.Repo.State);
        Assert.False(Directory.Exists(this.StatePath("")));
    }

    [Fact]
    public void BlockedForStagedChange()
    {
        File.WriteAllText(this.WorkdirPath("newfile.txt"), "Stage an add");
        this.Repo.Index.AddByPath("newfile.txt");

        this.RebaseIsBlocked();
    }

    [Fact]
    public void BlockedForUnstagedChange()
    {
        File.WriteAllText(this.WorkdirPath("asparagus.txt"), "Unstaged change");

        this.RebaseIsBlocked();
    }

    [Fact]
    public void NotBlockedForUntrackedAdd()
    {
        File.WriteAllText(this.WorkdirPath("newfile.txt"), "Untracked file");

        this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/master"), null);

        Assert.Equal(GitRepositoryState.RebaseMerge, this.Repo.State);
    }

    [Fact]
    public void UpstreamOrOntoIsRequired()
    {
        Assert.Throws<ArgumentException>(() => this.Repo.InitRebase(this.FromRef("refs/heads/beef"), null, null));
    }

    [Fact]
    public void QuietIsRecorded()
    {
        this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/master"), null, new GitRebaseOptions { Quiet = true });

        this.AssertStateFile("t\n", "quiet");
    }

    [Fact]
    public void BareRepositoriesAreRefused()
    {
        using var bare = GitRepository.Open(this.Repo.RepositoryPath, GitRepositoryOpenFlags.Bare);

        Assert.Throws<GitBareRepositoryException>(() =>
            bare.InitRebase(bare.GetAnnotatedCommit(Id("b146bd7608eac53d9bf9e1a6963543588b555c64")),
                bare.GetAnnotatedCommit(Id("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00")), null));
    }

    [Fact]
    public void CommitsOfAnotherRepositoryAreRejected()
    {
        using var other = GitRepository.Open(this.Repo.RepositoryPath, GitRepositoryOpenFlags.Bare);
        var foreign = other.GetAnnotatedCommit(Id("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00"));

        Assert.Throws<ArgumentException>(() => this.Repo.InitRebase(null, foreign, null));
    }

    // A canceled checkout fails the rebase, and the rebase state is removed
    [Fact]
    public void CanceledCheckoutRemovesTheState()
    {
        var options = new GitRebaseOptions
        {
            CheckoutOptions = new GitCheckoutOptions
            {
                NotifyFlags = GitCheckoutNotifyFlags.Updated,
                Notify = (_, _, _, _, _) => false,
            },
        };

        // HEAD is at master already: rebase onto gravy, so that the checkout updates files
        Assert.Throws<OperationCanceledException>(() =>
            this.Repo.InitRebase(this.FromRef("refs/heads/beef"), null, this.FromRef("refs/heads/gravy"), options));

        Assert.False(Directory.Exists(this.StatePath("")));
        Assert.Equal(GitRepositoryState.None, this.Repo.State);

        // HEAD isn't moved (it's moved after the checkout), but ORIG_HEAD was already written
        Assert.Equal("refs/heads/master", this.Repo.References.Lookup("HEAD").SymbolicTarget);
        this.AssertRef("b146bd7608eac53d9bf9e1a6963543588b555c64", "ORIG_HEAD");
    }

    // An in-memory rebase computes the operations without touching the repository
    [Fact]
    public void InMemoryLeavesTheRepositoryAlone()
    {
        File.WriteAllText(this.WorkdirPath("asparagus.txt"), "Unstaged change");

        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/master"), null, new GitRebaseOptions { InMemory = true });

        Assert.True(rebase.IsInMemory);
        Assert.Equal(5, rebase.Operations.Count);
        Assert.Null(rebase.OriginalHeadName);
        Assert.Null(rebase.OntoName);

        Assert.Equal(GitRepositoryState.None, this.Repo.State);
        Assert.False(this.Repo.References.TryLookup("ORIG_HEAD", out _));
        Assert.Equal("refs/heads/master", this.Repo.References.Lookup("HEAD").SymbolicTarget);

        // Aborting does nothing
        rebase.Abort();
        Assert.Equal("Unstaged change", File.ReadAllText(this.WorkdirPath("asparagus.txt")));
    }
}
