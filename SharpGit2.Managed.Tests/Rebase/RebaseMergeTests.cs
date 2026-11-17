using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Merge;
using SharpGit2.Managed.Rebase;

namespace SharpGit2.Managed.Tests.Rebase;

/// <summary>
/// Merge-style rebases: <c>Next</c>, <c>Commit</c> and <c>Finish</c>, plus the parts the other rebase tests don't cover.
/// </summary>
public class RebaseMergeTests : RebaseTestBase
{
    public RebaseMergeTests()
    {
        this.Repo.Config.Set("core.autocrlf", false);
    }

    [Fact]
    public void Next()
    {
        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/master"), null);

        Assert.Equal("refs/heads/beef", rebase.OriginalHeadName);
        Assert.Equal(Id("b146bd7608eac53d9bf9e1a6963543588b555c64"), rebase.OriginalHeadId);

        Assert.Equal("master", rebase.OntoName);
        Assert.Equal(Id("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00"), rebase.OntoId);

        Assert.True(rebase.Next(out var operation));

        Assert.Equal(GitRebaseOperationType.Pick, operation.Type);
        Assert.Equal(Id("da9c51a23d02d931a486f45ad18cda05cf5d2b94"), operation.Id);
        this.AssertStateFile("da9c51a23d02d931a486f45ad18cda05cf5d2b94\n", "current");
        this.AssertStateFile("1\n", "msgnum");

        var status = this.Repo.GetStatus();
        var entry = Assert.Single(status);

        Assert.Equal("beef.txt", entry.HeadToIndex!.NewFile.Path);
        Assert.Equal(Id("8d95ea62e621f1d38d230d9e7d206e41096d76af"), entry.HeadToIndex.NewFile.Id);
    }

    [Fact]
    public void NextWithConflicts()
    {
        const string ExpectedMerge =
            "ASPARAGUS SOUP.\n" +
            "\n" +
            "<<<<<<< master\n" +
            "TAKE FOUR LARGE BUNCHES of asparagus, scrape it nicely, cut off one inch\n" +
            "OF THE TOPS, and lay them in water, chop the stalks and put them on the\n" +
            "FIRE WITH A PIECE OF BACON, a large onion cut up, and pepper and salt;\n" +
            "ADD TWO QUARTS OF WATER, boil them till the stalks are quite soft, then\n" +
            "PULP THEM THROUGH A SIEVE, and strain the water to it, which must be put\n" +
            "=======\n" +
            "Take four large bunches of asparagus, scrape it nicely, CUT OFF ONE INCH\n" +
            "of the tops, and lay them in water, chop the stalks and PUT THEM ON THE\n" +
            "fire with a piece of bacon, a large onion cut up, and pepper and salt;\n" +
            "add two quarts of water, boil them till the stalks are quite soft, then\n" +
            "pulp them through a sieve, and strain the water to it, which must be put\n" +
            ">>>>>>> Conflicting modification 1 to asparagus\n" +
            "back in the pot; put into it a chicken cut up, with the tops of\n" +
            "asparagus which had been laid by, boil it until these last articles are\n" +
            "sufficiently done, thicken with flour, butter and milk, and serve it up.\n";

        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/asparagus"), this.FromRef("refs/heads/master"), null);

        Assert.True(rebase.Next(out var operation));

        Assert.Equal(GitRebaseOperationType.Pick, operation.Type);
        Assert.Equal(Id("33f915f9e4dbd9f4b24430e48731a59b45b15500"), operation.Id);
        this.AssertStateFile("33f915f9e4dbd9f4b24430e48731a59b45b15500\n", "current");
        this.AssertStateFile("1\n", "msgnum");

        var entry = Assert.Single(this.Repo.GetStatus());

        Assert.Equal("asparagus.txt", entry.HeadToIndex!.NewFile.Path);

        Assert.Equal(ExpectedMerge, File.ReadAllText(this.WorkdirPath("asparagus.txt")));

        // The working directory is checked first, and the conflicted file differs from the index
        var e = Assert.Throws<GitUnmergedException>(() => rebase.Commit(Signature));
        Assert.Equal("unstaged changes exist in workdir", e.Message);
    }

    [Fact]
    public void NextStopsWithIterover()
    {
        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/master"), null);

        for (int i = 0; i < 5; i++)
        {
            Assert.True(rebase.Next(out _));
            rebase.Commit(Signature);
        }

        Assert.False(rebase.Next(out var operation));
        Assert.Equal(default, operation);

        this.AssertStateFile("5\n", "end");
        this.AssertStateFile("5\n", "msgnum");
    }

    private void AssertFirstBeefCommit(GitObjectID commitId)
    {
        var commit = this.LookupCommit(in commitId);

        var parentId = Id("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00");
        Assert.Equal([parentId], commit.Parents);

        Assert.Equal(Id("4461379789c777d2a6c1f2ee0e9d6c86731b9992"), commit.GetTree().ObjectID);

        Assert.Null(commit.MessageEncoding);
        Assert.Equal("Modification 1 to beef\n", MessageOf(commit));

        var author = new GitSignature("Edward Thomson", "ethomson@edwardthomson.com",
            DateTimeOffset.FromUnixTimeSeconds(1405621769).ToOffset(TimeSpan.FromHours(-4)));
        AssertSignature(author, commit.Author);

        AssertSignature(Signature, commit.Committer);

        // Make sure the reflogs are updated appropriately
        var entry = this.Repo.ReferenceLogs.Read("HEAD")[0];
        Assert.Equal(parentId, entry.OldId);
        Assert.Equal(commitId, entry.NewId);
        Assert.Equal("rebase: Modification 1 to beef", entry.Message);
    }

    [Fact]
    public void Commit()
    {
        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/master"), null);

        Assert.True(rebase.Next(out _));
        var commitId = rebase.Commit(Signature);

        this.AssertFirstBeefCommit(commitId);
    }

    [Fact]
    public void CommitWithId()
    {
        var rebase = this.Repo.InitRebase(
            this.FromId("b146bd7608eac53d9bf9e1a6963543588b555c64"),
            this.FromId("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00"),
            null);

        Assert.True(rebase.Next(out _));
        var commitId = rebase.Commit(Signature);

        this.AssertFirstBeefCommit(commitId);
    }

    [Fact]
    public void BlockedWhenDirty()
    {
        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/master"), null);

        // Allow untracked files
        Assert.True(rebase.Next(out _));
        File.WriteAllText(this.WorkdirPath("untracked_file.txt"), "This is untracked\n");
        rebase.Commit(Signature);

        // Do not allow unstaged
        Assert.True(rebase.Next(out _));
        File.WriteAllText(this.WorkdirPath("veal.txt"), "This is an unstaged change\n");

        var e = Assert.Throws<GitUnmergedException>(() => rebase.Commit(Signature));
        Assert.Equal("unstaged changes exist in workdir", e.Message);
    }

    [Fact]
    public void CommitUpdatesRewritten()
    {
        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/master"), null);

        Assert.True(rebase.Next(out _));
        rebase.Commit(Signature);

        Assert.True(rebase.Next(out _));
        rebase.Commit(Signature);

        this.AssertStateFile(
            "da9c51a23d02d931a486f45ad18cda05cf5d2b94 776e4c48922799f903f03f5f6e51da8b01e4cce0\n" +
            "8d1f13f93c4995760ac07d129246ac1ff64c0be9 ba1f9b4fd5cf8151f7818be2111cc0869f1eb95a\n",
            "rewritten");
    }

    [Fact]
    public void CommitDropsAlreadyApplied()
    {
        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/green_pea"), null);

        Assert.True(rebase.Next(out _));

        var e = Assert.Throws<GitAppliedException>(() => rebase.Commit(Signature));
        Assert.Equal("this patch has already been applied", e.Message);

        Assert.True(rebase.Next(out _));
        rebase.Commit(Signature);

        this.AssertStateFile("8d1f13f93c4995760ac07d129246ac1ff64c0be9 2ac4fb7b74c1287f6c792acad759e1ec01e18dae\n", "rewritten");
    }

    [Fact]
    public void Finish()
    {
        var branch = this.FromRef("refs/heads/gravy");
        var rebase = this.Repo.InitRebase(branch, this.FromRef("refs/heads/veal"), null);

        Assert.True(rebase.Next(out _));
        var commitId = rebase.Commit(Signature);

        Assert.False(rebase.Next(out _));

        rebase.Finish(Signature);

        Assert.Equal(GitRepositoryState.None, this.Repo.State);

        var head = this.Repo.References.Lookup("HEAD");
        Assert.Equal(GitReferenceType.Symbolic, head.ReferenceType);
        Assert.Equal("refs/heads/gravy", head.SymbolicTarget);

        // Make sure the reflogs are updated appropriately
        var entry = this.Repo.ReferenceLogs.Read("HEAD")[0];
        Assert.Equal(commitId, entry.OldId);
        Assert.Equal(commitId, entry.NewId);
        Assert.Equal("rebase finished: returning to refs/heads/gravy", entry.Message);

        entry = this.Repo.ReferenceLogs.Read("refs/heads/gravy")[0];
        Assert.Equal(branch.Id, entry.OldId);
        Assert.Equal(commitId, entry.NewId);
        Assert.Equal("rebase finished: refs/heads/gravy onto f87d14a4a236582a0278a916340a793714256864", entry.Message);
    }

    [Fact]
    public void DetachedFinish()
    {
        var branch = this.FromRef("refs/heads/gravy");
        var upstream = this.FromRef("refs/heads/veal");

        this.Repo.SetHeadDetached(branch);
        this.Repo.CheckoutHead(new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force });

        var rebase = this.Repo.InitRebase(null, upstream, null);

        Assert.True(rebase.Next(out _));
        var commitId = rebase.Commit(Signature);

        Assert.False(rebase.Next(out _));

        rebase.Finish(Signature);

        Assert.Equal(GitRepositoryState.None, this.Repo.State);

        var head = this.Repo.References.Lookup("HEAD");
        Assert.Equal(GitReferenceType.Direct, head.ReferenceType);

        // Make sure the reflogs are updated appropriately
        var entry = this.Repo.ReferenceLogs.Read("HEAD")[0];
        Assert.Equal(upstream.Id, entry.OldId);
        Assert.Equal(commitId, entry.NewId);
    }

    [Fact]
    public void FinishWithIds()
    {
        var rebase = this.Repo.InitRebase(
            this.FromId("d616d97082eb7bb2dc6f180a7cca940993b7a56f"),
            this.FromId("f87d14a4a236582a0278a916340a793714256864"),
            null);

        Assert.True(rebase.Next(out _));
        var commitId = rebase.Commit(Signature);

        Assert.False(rebase.Next(out _));

        rebase.Finish(Signature);

        Assert.Equal(GitRepositoryState.None, this.Repo.State);

        var head = this.Repo.References.Lookup("HEAD");
        Assert.Equal(GitReferenceType.Direct, head.ReferenceType);
        Assert.Equal(commitId, head.DirectTarget);

        // Reflogs aren't updated the way they are for a proper branch.
        // The last reflog entry is the rebase.
        var entry = this.Repo.ReferenceLogs.Read("HEAD")[0];
        Assert.Equal(commitId, entry.NewId);
        Assert.Equal("rebase: Modification 3 to gravy", entry.Message);
    }

    [Fact]
    public void NoCommonAncestor()
    {
        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/barley"), this.FromRef("refs/heads/master"), null);

        GitObjectID commitId = default;

        for (int i = 0; i < 5; i++)
        {
            Assert.True(rebase.Next(out _));
            commitId = rebase.Commit(Signature);
        }

        rebase.Finish(Signature);

        Assert.Equal(Id("71e7ee8d4fe7d8bf0d107355197e0a953dfdb7f3"), commitId);
    }

    private void TestCopyNote(GitRebaseOptions? options, bool shouldExist)
    {
        var branchRef = this.Repo.References.Lookup("refs/heads/gravy");
        var branch = this.Repo.GetAnnotatedCommit(branchRef);
        var upstream = this.FromRef("refs/heads/veal");

        var branchCommit = (GitCommit)branchRef.Peel(GitObjectType.Commit);

        // Add a note to a commit
        this.Repo.Notes.Create(branchCommit.Author, branchCommit.Committer, in branchCommit.ObjectID,
            "This is a commit note.", false, "refs/notes/test");

        var rebase = this.Repo.InitRebase(branch, upstream, null, options);

        Assert.True(rebase.Next(out _));
        var commitId = rebase.Commit(Signature);

        rebase.Finish(Signature);

        Assert.Equal(GitRepositoryState.None, this.Repo.State);

        if (shouldExist)
        {
            var note = this.Repo.Notes.Read(in commitId, "refs/notes/test");
            Assert.Equal("This is a commit note.", note.Message is string text ? text : null);
        }
        else
        {
            Assert.Throws<GitNoteNotFoundException>(() => this.Repo.Notes.Read(in commitId, "refs/notes/test"));
        }
    }

    [Fact]
    public void CopyNotesOffByDefault() => this.TestCopyNote(null, false);

    [Fact]
    public void CopyNotesSpecifiedInOptions() => this.TestCopyNote(new GitRebaseOptions { RewriteNotesRef = "refs/notes/test" }, true);

    [Fact]
    public void CopyNotesSpecifiedInConfig()
    {
        this.Repo.Config.Set("notes.rewriteRef", "refs/notes/test");

        this.TestCopyNote(null, true);
    }

    [Fact]
    public void CopyNotesDisabledInConfig()
    {
        this.Repo.Config.Set("notes.rewrite.rebase", false);
        this.Repo.Config.Set("notes.rewriteRef", "refs/notes/test");

        this.TestCopyNote(null, false);
    }

    [Fact]
    public void CustomCheckoutOptions()
    {
        bool called = false;

        var options = new GitRebaseOptions
        {
            CheckoutOptions = new GitCheckoutOptions { Progress = (_, _, _) => called = true },
        };

        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/master"), null, options);
        Assert.True(called);

        called = false;
        Assert.True(rebase.Next(out _));
        Assert.True(called);

        called = false;
        rebase.Abort();
        Assert.True(called);
    }

    [Fact]
    public void CustomMergeOptions()
    {
        var options = new GitRebaseOptions
        {
            MergeOptions = new GitMergeOptions { Flags = GitMergeFlags.FindRenames | GitMergeFlags.FailOnConflict | GitMergeFlags.SkipReuc },
        };

        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/asparagus"), this.FromRef("refs/heads/master"), null, options);

        Assert.Throws<GitMergeConflictException>(() => rebase.Next(out _));
    }

    [Fact]
    public void WithDirectories()
    {
        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/deep_gravy"), this.FromRef("refs/heads/veal"), null);

        Assert.True(rebase.Next(out _));
        rebase.Commit(Signature);

        Assert.True(rebase.Next(out _));
        var commitId = rebase.Commit(Signature);

        Assert.False(rebase.Next(out _));

        Assert.Equal(Id("a4d6d9c3d57308fd8e320cf2525bae8f1adafa57"), this.LookupCommit(in commitId).GetTree().ObjectID);
    }
    // Committing before Next has been called throws
    [Fact]
    public void CommitBeforeNextThrows()
    {
        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/master"), null);

        Assert.Throws<InvalidOperationException>(() => rebase.Commit(Signature));
        Assert.Equal(Id("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00"), this.HeadId);
    }

    [Fact]
    public void FinishRemovesTheState()
    {
        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/master"), null);

        var commitId = CommitAll(rebase);
        rebase.Finish(Signature);

        Assert.False(Directory.Exists(this.StatePath("")));
        Assert.Throws<GitRebaseNotFoundException>(() => this.Repo.OpenRebase());
        Assert.Equal(commitId, this.Repo.References.Lookup("refs/heads/beef").DirectTarget);
        Assert.Equal(Id("9cf383c0a125d89e742c5dec58ed277dd07588b3"), commitId);
        Assert.Empty(this.Repo.GetStatus());
    }

    // Finishing without a 'rewritten' file, when no commit was made, succeeds and removes the state
    [Fact]
    public void FinishWithoutCommitsAndNotesRewriting()
    {
        var options = new GitRebaseOptions { RewriteNotesRef = "refs/notes/test" };
        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/green_pea"), null, options);

        Assert.True(rebase.Next(out _));
        Assert.Throws<GitAppliedException>(() => rebase.Commit(Signature));

        // Leave the rebase without committing anything
        Assert.False(File.Exists(this.StatePath("rewritten")));

        rebase.Finish(Signature);

        Assert.Equal(GitRepositoryState.None, this.Repo.State);
        Assert.Equal("refs/heads/beef", this.Repo.References.Lookup("HEAD").SymbolicTarget);
    }

    [Theory]
    [InlineData("da9c51a23d02d931a486f45ad18cda05cf5d2b94 776e4c48922799f903f03f5f6e51da8b01e4cce0", 1)]
    [InlineData("da9c51a23d02d931a486f45ad18cda05cf5d2b94776e4c48922799f903f03f5f6e51da8b01e4cce0\n", 1)]
    [InlineData("da9c51a23d02d931a486f45ad18cda05cf5d2b94 776e4c48\n", 1)]
    [InlineData("da9c51a23d02d931a486f45ad18cda05cf5d2b94 776e4c48922799f903f03f5f6e51da8b01e4cce0\nzz 776e4c48922799f903f03f5f6e51da8b01e4cce0\n", 2)]
    public void FinishRejectsABrokenRewrittenFile(string rewritten, int line)
    {
        var options = new GitRebaseOptions { RewriteNotesRef = "refs/notes/test" };
        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/master"), null, options);

        CommitAll(rebase);
        File.WriteAllText(this.StatePath("rewritten"), rewritten);

        var e = Assert.Throws<GitRebaseException>(() => rebase.Finish(Signature));
        Assert.Equal($"invalid rewritten file at line {line}", e.Message);

        // The branch was already moved, so the state is kept
        Assert.True(Directory.Exists(this.StatePath("")));
    }

    // The branch is moved only if it still points at the original commit
    [Fact]
    public void FinishFailsWhenTheBranchMoved()
    {
        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/gravy"), this.FromRef("refs/heads/veal"), null);

        CommitAll(rebase);

        this.Repo.References.Create("refs/heads/gravy", Id("f87d14a4a236582a0278a916340a793714256864"), true);

        Assert.ThrowsAny<GitReferenceException>(() => rebase.Finish(Signature));

        Assert.Equal(Id("f87d14a4a236582a0278a916340a793714256864"), this.Repo.References.Lookup("refs/heads/gravy").DirectTarget);
        Assert.True(Directory.Exists(this.StatePath("")));
    }

    [Fact]
    public void FinishCopiesNotesWithTheDefaultSignature()
    {
        this.Repo.Config.Set("user.name", "Config User");
        this.Repo.Config.Set("user.email", "config@example.com");

        var branchCommit = this.Repo.Objects.LookupCommit(Id("d616d97082eb7bb2dc6f180a7cca940993b7a56f"));

        this.Repo.Notes.Create(branchCommit.Author, branchCommit.Committer, in branchCommit.ObjectID, "A note.", false, "refs/notes/test");

        var options = new GitRebaseOptions { RewriteNotesRef = "refs/notes/test" };
        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/gravy"), this.FromRef("refs/heads/veal"), null, options);

        var commitId = CommitAll(rebase);
        rebase.Finish(null);

        var note = this.Repo.Notes.Read(in commitId, "refs/notes/test");

        Assert.Equal("A note.", note.Message is string text ? text : null);
        AssertSignature(branchCommit.Author, note.Author);
        Assert.Equal("Config User", note.Committer.Name);
        Assert.Equal("config@example.com", note.Committer.Email);

        // The original note is kept
        Assert.True(this.Repo.Notes.TryRead(in branchCommit.ObjectID, out _, "refs/notes/test"));
    }

    [Fact]
    public void NextCanceledByNotify()
    {
        var options = new GitRebaseOptions
        {
            CheckoutOptions = new GitCheckoutOptions
            {
                NotifyFlags = GitCheckoutNotifyFlags.Updated,
                Notify = (_, _, _, _, _) => false,
            },
        };

        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/master"), null, options);

        Assert.Throws<OperationCanceledException>(() => rebase.Next(out _));

        // The step was started, and the index wasn't written
        Assert.Equal(0, rebase.CurrentOperation);
        Assert.Empty(this.Repo.GetStatus());
    }

    [Fact]
    public void NextRefusesToOverwriteChanges()
    {
        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/master"), null);

        // The first operation adds beef.txt
        File.WriteAllText(this.WorkdirPath("beef.txt"), "In the way\n");

        Assert.Throws<GitCheckoutConflictException>(() => rebase.Next(out _));

        Assert.Equal("In the way\n", File.ReadAllText(this.WorkdirPath("beef.txt")));
    }
}
