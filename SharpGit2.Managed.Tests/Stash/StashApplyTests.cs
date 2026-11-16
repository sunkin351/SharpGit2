using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Stash;
using SharpGit2.Managed.Status;

namespace SharpGit2.Managed.Tests.Stash;

/// <summary>
/// Stash apply tests.
/// </summary>
/// <remarks>
/// The error mapping: a checkout conflict is <see cref="GitCheckoutConflictException"/>, uncommitted changes are
/// <see cref="GitUncommittedException"/>, a missing reference is <see cref="GitReferenceNotFoundException"/>, and an
/// error from a progress callback is a <see langword="false"/> result.
/// </remarks>
public class StashApplyTests : StashTestBase
{
    private readonly GitIndex repoIndex;

    public StashApplyTests()
    {
        this.Repository = this.Init("stash");
        this.repoIndex = this.Repo.Index;

        this.MakeFile("stash/what", "hello\n");
        this.MakeFile("stash/how", "small\n");
        this.MakeFile("stash/who", "world\n");
        this.MakeFile("stash/where", "meh\n");

        this.repoIndex.AddByPath("what");
        this.repoIndex.AddByPath("how");
        this.repoIndex.AddByPath("who");

        CommitFromIndex(this.Repo, Signature, "Initial commit");

        this.MakeFile("stash/what", "goodbye\n");
        this.MakeFile("stash/who", "funky world\n");
        this.MakeFile("stash/when", "tomorrow\n");
        this.MakeFile("stash/why", "would anybody use stash?\n");
        this.MakeFile("stash/where", "????\n");

        this.repoIndex.AddByPath("who");
        this.repoIndex.AddByPath("why");
        this.repoIndex.AddByPath("where");
        this.repoIndex.Write();

        this.MakeFile("stash/where", "....\n");

        // Pre-stash state
        AssertStatus(this.Repo, "what", GitStatusFlags.WorkTreeModified);
        AssertStatus(this.Repo, "how", GitStatusFlags.Current);
        AssertStatus(this.Repo, "who", GitStatusFlags.IndexModified);
        AssertStatus(this.Repo, "when", GitStatusFlags.WorkTreeNew);
        AssertStatus(this.Repo, "why", GitStatusFlags.IndexNew);
        AssertStatus(this.Repo, "where", GitStatusFlags.IndexNew | GitStatusFlags.WorkTreeModified);

        this.Repo.Stashes.Save(Signature, null, GitStashFlags.IncludeUntracked);

        // Post-stash state
        AssertStatus(this.Repo, "what", GitStatusFlags.Current);
        AssertStatus(this.Repo, "how", GitStatusFlags.Current);
        AssertStatus(this.Repo, "who", GitStatusFlags.Current);
        AssertStatus(this.Repo, "when", GitStatusFlags.NotFound);
        AssertStatus(this.Repo, "why", GitStatusFlags.NotFound);
        AssertStatus(this.Repo, "where", GitStatusFlags.NotFound);
    }

    private static GitStashApplyOptions ReinstateIndex => new() { Flags = GitStashApplyFlags.ReinstateIndex };

    private void AssertHasConflict(string path) => Assert.True(this.repoIndex.TryGetConflict(path, out _), $"'{path}' isn't unmerged");

    [Fact]
    public void WithDefault()
    {
        Assert.True(this.Repo.Stashes.Apply(0));

        Assert.False(this.repoIndex.HasConflicts());
        AssertStatus(this.Repo, "what", GitStatusFlags.WorkTreeModified);
        AssertStatus(this.Repo, "how", GitStatusFlags.Current);
        AssertStatus(this.Repo, "who", GitStatusFlags.WorkTreeModified);
        AssertStatus(this.Repo, "when", GitStatusFlags.WorkTreeNew);
        AssertStatus(this.Repo, "why", GitStatusFlags.IndexNew);
        AssertStatus(this.Repo, "where", GitStatusFlags.IndexNew);

        Assert.Equal("....\n", File.ReadAllText(this.P("stash/where")));
    }

    [Fact]
    public void WithExistingFile()
    {
        this.MakeFile("stash/where", "oops!\n");

        Assert.Throws<GitCheckoutConflictException>(() => this.Repo.Stashes.Apply(0));
    }

    [Fact]
    public void MergesNewFile()
    {
        this.MakeFile("stash/where", "committed before stash\n");
        this.repoIndex.AddByPath("where");
        CommitFromIndex(this.Repo, Signature, "Other commit");

        Assert.True(this.Repo.Stashes.Apply(0));

        Assert.True(this.repoIndex.HasConflicts());
        AssertStatus(this.Repo, "what", GitStatusFlags.IndexModified);
        this.AssertHasConflict("where");
        AssertStatus(this.Repo, "who", GitStatusFlags.IndexModified);
        AssertStatus(this.Repo, "when", GitStatusFlags.WorkTreeNew);
        AssertStatus(this.Repo, "why", GitStatusFlags.IndexNew);
    }

    [Fact]
    public void WithReinstateIndex()
    {
        Assert.True(this.Repo.Stashes.Apply(0, ReinstateIndex));

        Assert.False(this.repoIndex.HasConflicts());
        AssertStatus(this.Repo, "what", GitStatusFlags.WorkTreeModified);
        AssertStatus(this.Repo, "how", GitStatusFlags.Current);
        AssertStatus(this.Repo, "who", GitStatusFlags.IndexModified);
        AssertStatus(this.Repo, "when", GitStatusFlags.WorkTreeNew);
        AssertStatus(this.Repo, "why", GitStatusFlags.IndexNew);
        AssertStatus(this.Repo, "where", GitStatusFlags.IndexNew | GitStatusFlags.WorkTreeModified);

        Assert.Equal("....\n", File.ReadAllText(this.P("stash/where")));
    }

    [Fact]
    public void ConflictIndexWithDefault()
    {
        this.MakeFile("stash/who", "nothing\n");
        this.repoIndex.AddByPath("who");
        this.repoIndex.Write();
        CommitFromIndex(this.Repo, Signature, "Other commit");

        Assert.True(this.Repo.Stashes.Apply(0));

        Assert.True(this.repoIndex.HasConflicts());
        AssertStatus(this.Repo, "what", GitStatusFlags.IndexModified);
        AssertStatus(this.Repo, "how", GitStatusFlags.Current);
        this.AssertHasConflict("who");
        AssertStatus(this.Repo, "when", GitStatusFlags.WorkTreeNew);
        AssertStatus(this.Repo, "why", GitStatusFlags.IndexNew);
    }

    [Fact]
    public void ConflictIndexWithReinstateIndex()
    {
        this.MakeFile("stash/who", "nothing\n");
        this.repoIndex.AddByPath("who");
        this.repoIndex.Write();
        CommitFromIndex(this.Repo, Signature, "Other commit");

        Assert.Throws<GitCheckoutConflictException>(() => this.Repo.Stashes.Apply(0, ReinstateIndex));

        Assert.False(this.repoIndex.HasConflicts());
        AssertStatus(this.Repo, "what", GitStatusFlags.Current);
        AssertStatus(this.Repo, "how", GitStatusFlags.Current);
        AssertStatus(this.Repo, "who", GitStatusFlags.Current);
        AssertStatus(this.Repo, "when", GitStatusFlags.NotFound);
        AssertStatus(this.Repo, "why", GitStatusFlags.NotFound);
    }

    [Fact]
    public void ConflictUntrackedWithDefault()
    {
        this.MakeFile("stash/when", "nothing\n");

        Assert.Throws<GitCheckoutConflictException>(() => this.Repo.Stashes.Apply(0, new GitStashApplyOptions()));

        Assert.False(this.repoIndex.HasConflicts());
        AssertStatus(this.Repo, "what", GitStatusFlags.Current);
        AssertStatus(this.Repo, "how", GitStatusFlags.Current);
        AssertStatus(this.Repo, "who", GitStatusFlags.Current);
        AssertStatus(this.Repo, "when", GitStatusFlags.WorkTreeNew);
        AssertStatus(this.Repo, "why", GitStatusFlags.NotFound);
    }

    [Fact]
    public void ConflictUntrackedWithReinstateIndex()
    {
        this.MakeFile("stash/when", "nothing\n");

        Assert.Throws<GitCheckoutConflictException>(() => this.Repo.Stashes.Apply(0, ReinstateIndex));

        Assert.False(this.repoIndex.HasConflicts());
        AssertStatus(this.Repo, "what", GitStatusFlags.Current);
        AssertStatus(this.Repo, "how", GitStatusFlags.Current);
        AssertStatus(this.Repo, "who", GitStatusFlags.Current);
        AssertStatus(this.Repo, "when", GitStatusFlags.WorkTreeNew);
        AssertStatus(this.Repo, "why", GitStatusFlags.NotFound);
    }

    [Fact]
    public void ConflictWorkdirWithDefault()
    {
        this.MakeFile("stash/what", "ciao\n");

        Assert.Throws<GitCheckoutConflictException>(() => this.Repo.Stashes.Apply(0));

        Assert.False(this.repoIndex.HasConflicts());
        AssertStatus(this.Repo, "what", GitStatusFlags.WorkTreeModified);
        AssertStatus(this.Repo, "how", GitStatusFlags.Current);
        AssertStatus(this.Repo, "who", GitStatusFlags.Current);
        AssertStatus(this.Repo, "when", GitStatusFlags.WorkTreeNew);
        AssertStatus(this.Repo, "why", GitStatusFlags.NotFound);
    }

    [Fact]
    public void ConflictWorkdirWithReinstateIndex()
    {
        this.MakeFile("stash/what", "ciao\n");

        Assert.Throws<GitCheckoutConflictException>(() => this.Repo.Stashes.Apply(0, ReinstateIndex));

        Assert.False(this.repoIndex.HasConflicts());
        AssertStatus(this.Repo, "what", GitStatusFlags.WorkTreeModified);
        AssertStatus(this.Repo, "how", GitStatusFlags.Current);
        AssertStatus(this.Repo, "who", GitStatusFlags.Current);
        AssertStatus(this.Repo, "when", GitStatusFlags.WorkTreeNew);
        AssertStatus(this.Repo, "why", GitStatusFlags.NotFound);
    }

    [Fact]
    public void ConflictCommitWithDefault()
    {
        this.MakeFile("stash/what", "ciao\n");
        this.repoIndex.AddByPath("what");
        CommitFromIndex(this.Repo, Signature, "Other commit");

        Assert.True(this.Repo.Stashes.Apply(0));

        Assert.True(this.repoIndex.HasConflicts());
        this.AssertHasConflict("what");
        AssertStatus(this.Repo, "how", GitStatusFlags.Current);
        AssertStatus(this.Repo, "who", GitStatusFlags.IndexModified);
        AssertStatus(this.Repo, "when", GitStatusFlags.WorkTreeNew);
        AssertStatus(this.Repo, "why", GitStatusFlags.IndexNew);
    }

    [Fact]
    public void ConflictCommitWithReinstateIndex()
    {
        this.MakeFile("stash/what", "ciao\n");
        this.repoIndex.AddByPath("what");
        CommitFromIndex(this.Repo, Signature, "Other commit");

        Assert.True(this.Repo.Stashes.Apply(0, ReinstateIndex));

        Assert.True(this.repoIndex.HasConflicts());
        this.AssertHasConflict("what");
        AssertStatus(this.Repo, "how", GitStatusFlags.Current);
        AssertStatus(this.Repo, "who", GitStatusFlags.IndexModified);
        AssertStatus(this.Repo, "when", GitStatusFlags.WorkTreeNew);
        AssertStatus(this.Repo, "why", GitStatusFlags.IndexNew);
    }

    [Fact]
    public void FailsWithUncommittedChangesInIndex()
    {
        this.MakeFile("stash/who", "nothing\n");
        this.repoIndex.AddByPath("who");
        this.repoIndex.Write();

        Assert.Throws<GitUncommittedException>(() => this.Repo.Stashes.Apply(0));

        Assert.False(this.repoIndex.HasConflicts());
        AssertStatus(this.Repo, "what", GitStatusFlags.Current);
        AssertStatus(this.Repo, "how", GitStatusFlags.Current);
        AssertStatus(this.Repo, "who", GitStatusFlags.IndexModified);
        AssertStatus(this.Repo, "when", GitStatusFlags.NotFound);
        AssertStatus(this.Repo, "why", GitStatusFlags.NotFound);
    }

    [Fact]
    public void Pop()
    {
        Assert.True(this.Repo.Stashes.Pop(0));

        Assert.Throws<GitReferenceNotFoundException>(() => this.Repo.Stashes.Pop(0));
    }

    [Fact]
    public void ExecutesNotifyCb()
    {
        bool what = false, how = false, who = false, when = false;

        var options = new GitStashApplyOptions
        {
            CheckoutOptions = new GitCheckoutOptions
            {
                NotifyFlags = GitCheckoutNotifyFlags.All,
                Notify = (_, path, _, _, _) =>
                {
                    switch (path)
                    {
                        case "what": what = true; break;
                        case "how": how = true; break;
                        case "who": who = true; break;
                        case "when": when = true; break;
                    }

                    return true;
                },
            },
        };

        Assert.True(this.Repo.Stashes.Apply(0, options));

        Assert.False(this.repoIndex.HasConflicts());
        AssertStatus(this.Repo, "what", GitStatusFlags.WorkTreeModified);
        AssertStatus(this.Repo, "how", GitStatusFlags.Current);
        AssertStatus(this.Repo, "who", GitStatusFlags.WorkTreeModified);
        AssertStatus(this.Repo, "when", GitStatusFlags.WorkTreeNew);
        AssertStatus(this.Repo, "why", GitStatusFlags.IndexNew);
        AssertStatus(this.Repo, "where", GitStatusFlags.IndexNew);

        Assert.True(what);
        Assert.False(how);
        Assert.True(who);
        Assert.True(when);
    }

    [Fact]
    public void CallsProgressCb()
    {
        var progress = GitStashApplyProgress.None;

        var options = new GitStashApplyOptions
        {
            Progress = step =>
            {
                Assert.Equal(progress + 1, step);
                progress = step;
                return true;
            },
        };

        Assert.True(this.Repo.Stashes.Apply(0, options));
        Assert.Equal(GitStashApplyProgress.Done, progress);
    }

    [Fact]
    public void ProgressCbCanAbort()
    {
        var options = new GitStashApplyOptions
        {
            Progress = step => step != GitStashApplyProgress.AnalyzeModified,
        };

        Assert.False(this.Repo.Stashes.Apply(0, options));
    }

    [Fact]
    public void UsesReflogLikeIndices1()
    {
        this.MakeFile("stash/untracked", "untracked\n");
        this.Repo.Stashes.Save(Signature, null, GitStashFlags.IncludeUntracked);
        AssertStatus(this.Repo, "untracked", GitStatusFlags.NotFound);

        // stash@{1} is the oldest stash made by the test
        Assert.True(this.Repo.Stashes.Apply(1));
        Assert.False(this.repoIndex.HasConflicts());
        AssertStatus(this.Repo, "what", GitStatusFlags.WorkTreeModified);
        AssertStatus(this.Repo, "how", GitStatusFlags.Current);
        AssertStatus(this.Repo, "who", GitStatusFlags.WorkTreeModified);
        AssertStatus(this.Repo, "when", GitStatusFlags.WorkTreeNew);
        AssertStatus(this.Repo, "why", GitStatusFlags.IndexNew);
        AssertStatus(this.Repo, "where", GitStatusFlags.IndexNew);
    }

    [Fact]
    public void UsesReflogLikeIndices2()
    {
        this.MakeFile("stash/untracked", "untracked\n");
        this.Repo.Stashes.Save(Signature, null, GitStashFlags.IncludeUntracked);
        AssertStatus(this.Repo, "untracked", GitStatusFlags.NotFound);

        // stash@{0} is the most recent stash, made just before this point
        Assert.True(this.Repo.Stashes.Apply(0));

        Assert.False(this.repoIndex.HasConflicts());
        AssertStatus(this.Repo, "untracked", GitStatusFlags.WorkTreeNew);
    }

    // Deleting a remote-tracking branch keeps the config of the local branch with the same name

    [Fact]
    public void ApplyKeepsTheStashAndPopRemovesIt()
    {
        Assert.True(this.Repo.Stashes.Apply());
        Assert.Single(this.Repo.Stashes);

        this.Repo.Reset(this.Repo.GetHead()!.Peel(GitObjectType.Commit), GitResetType.Hard);
        File.Delete(this.P("stash/when"));

        Assert.True(this.Repo.Stashes.Pop());
        Assert.Empty(this.Repo.Stashes);
        Assert.False(this.Repo.References.TryLookup("refs/stash", out _));
    }

    [Fact]
    public void MissingStashThrows()
    {
        Assert.Throws<GitReferenceNotFoundException>(() => this.Repo.Stashes.Apply(1));
        Assert.Throws<GitReferenceNotFoundException>(() => this.Repo.Stashes.Apply(-1));
    }

    [Fact]
    public void PopStoppedByProgressKeepsTheStash()
    {
        var options = new GitStashApplyOptions { Progress = step => step != GitStashApplyProgress.Done };

        Assert.False(this.Repo.Stashes.Pop(0, options));
        Assert.Single(this.Repo.Stashes);
    }

    [Fact]
    public void PopCanceledByNotifyKeepsTheStash()
    {
        var options = new GitStashApplyOptions
        {
            CheckoutOptions = new GitCheckoutOptions
            {
                NotifyFlags = GitCheckoutNotifyFlags.All,
                Notify = (_, _, _, _, _) => false,
            },
        };

        Assert.False(this.Repo.Stashes.Pop(0, options));
        Assert.Single(this.Repo.Stashes);
    }

    [Fact]
    public void GivenCheckoutOptionsAreNotChanged()
    {
        var checkout = new GitCheckoutOptions();

        Assert.True(this.Repo.Stashes.Apply(0, new GitStashApplyOptions { CheckoutOptions = checkout }));

        Assert.Equal(GitCheckoutStrategy.Safe, checkout.Strategy);
        Assert.Null(checkout.OurLabel);
        Assert.Null(checkout.TheirLabel);
        Assert.Null(checkout.Baseline);
    }

    /// <summary>
    /// A stash of some paths leaves the staged changes of the other files, so (like any stash) it can't be applied
    /// until they're committed. Its index commit is the whole index, so reinstating it also brings back those staged
    /// changes; as they're committed by then, that merges cleanly.
    /// </summary>
    [Fact]
    public void PathsStashWithReinstateIndex()
    {
        // Back to the state before the stash of the setup
        Assert.True(this.Repo.Stashes.Pop(0, ReinstateIndex));

        this.Repo.Stashes.Save(new GitStashSaveOptions { Paths = ["who", "where"], Stasher = Signature });

        AssertStatus(this.Repo, "what", GitStatusFlags.WorkTreeModified);
        AssertStatus(this.Repo, "who", GitStatusFlags.Current);
        AssertStatus(this.Repo, "where", GitStatusFlags.NotFound);
        AssertStatus(this.Repo, "why", GitStatusFlags.IndexNew);

        Assert.Throws<GitUncommittedException>(() => this.Repo.Stashes.Apply(0, ReinstateIndex));

        CommitFromIndex(this.Repo, Signature, "Commit why");

        Assert.True(this.Repo.Stashes.Apply(0, ReinstateIndex));

        Assert.False(this.repoIndex.HasConflicts());
        AssertStatus(this.Repo, "what", GitStatusFlags.WorkTreeModified);
        AssertStatus(this.Repo, "who", GitStatusFlags.IndexModified);
        AssertStatus(this.Repo, "where", GitStatusFlags.IndexNew | GitStatusFlags.WorkTreeModified);
        AssertStatus(this.Repo, "why", GitStatusFlags.Current);
        AssertStatus(this.Repo, "when", GitStatusFlags.WorkTreeNew);
        Assert.Equal("....\n", File.ReadAllText(this.P("stash/where")));
    }
}
