using SharpGit2.Managed.Stash;

namespace SharpGit2.Managed.Tests.Stash;

/// <summary>
/// Stash drop tests. A missing stash is a <see cref="GitReferenceNotFoundException"/>.
/// </summary>
public class StashDropTests : StashTestBase
{
    private const string StashRef = "refs/stash";

    public StashDropTests()
    {
        this.Repository = this.Init("stash");
    }

    [Fact]
    public void CannotDropFromAnEmptyStash()
    {
        Assert.Throws<GitReferenceNotFoundException>(() => this.Repo.Stashes.Drop(0));
    }

    // Pushes three stashes, one for each state
    private void PushThreeStates()
    {
        this.MakeFile("stash/zero.txt", "content\n");
        this.Repo.Index.AddByPath("zero.txt");
        CommitFromIndex(this.Repo, Signature, "Initial commit");
        Assert.True(File.Exists(this.P("stash/zero.txt")));

        this.MakeFile("stash/one.txt", "content\n");
        this.Repo.Stashes.Save(Signature, "First", GitStashFlags.IncludeUntracked);
        Assert.False(File.Exists(this.P("stash/one.txt")));
        Assert.True(File.Exists(this.P("stash/zero.txt")));

        this.MakeFile("stash/two.txt", "content\n");
        this.Repo.Stashes.Save(Signature, "Second", GitStashFlags.IncludeUntracked);
        Assert.False(File.Exists(this.P("stash/two.txt")));
        Assert.True(File.Exists(this.P("stash/zero.txt")));

        this.MakeFile("stash/three.txt", "content\n");
        this.Repo.Stashes.Save(Signature, "Third", GitStashFlags.IncludeUntracked);
        Assert.False(File.Exists(this.P("stash/three.txt")));
        Assert.True(File.Exists(this.P("stash/zero.txt")));
    }

    [Fact]
    public void CannotDropANonExistingStashedState()
    {
        this.PushThreeStates();

        Assert.Throws<GitReferenceNotFoundException>(() => this.Repo.Stashes.Drop(666));
        Assert.Throws<GitReferenceNotFoundException>(() => this.Repo.Stashes.Drop(42));
        Assert.Throws<GitReferenceNotFoundException>(() => this.Repo.Stashes.Drop(3));
    }

    [Fact]
    public void CanPurgeTheStashFromTheTop()
    {
        this.PushThreeStates();

        this.Repo.Stashes.Drop(0);
        this.Repo.Stashes.Drop(0);
        this.Repo.Stashes.Drop(0);

        Assert.Throws<GitReferenceNotFoundException>(() => this.Repo.Stashes.Drop(0));
    }

    [Fact]
    public void CanPurgeTheStashFromTheBottom()
    {
        this.PushThreeStates();

        this.Repo.Stashes.Drop(2);
        this.Repo.Stashes.Drop(1);
        this.Repo.Stashes.Drop(0);

        Assert.Throws<GitReferenceNotFoundException>(() => this.Repo.Stashes.Drop(0));
    }

    [Fact]
    public void DroppingAnEntryRewritesReflogHistory()
    {
        this.PushThreeStates();

        Assert.True(this.Repo.References.TryLookup(StashRef, out _));

        var reflog = this.Repo.ReferenceLogs.Read(StashRef);
        var oldId = reflog[1].OldId;
        int count = reflog.Count;

        this.Repo.Stashes.Drop(1);

        reflog = this.Repo.ReferenceLogs.Read(StashRef);

        Assert.Equal(oldId, reflog[0].OldId);
        Assert.Equal(count - 1, reflog.Count);
    }

    [Fact]
    public void DroppingTheLastEntryRemovesTheStash()
    {
        this.PushThreeStates();

        Assert.True(this.Repo.References.TryLookup(StashRef, out _));

        this.Repo.Stashes.Drop(0);
        this.Repo.Stashes.Drop(0);
        this.Repo.Stashes.Drop(0);

        Assert.Throws<GitReferenceNotFoundException>(() => this.Repo.References.Lookup(StashRef));
    }

    // Reads the id of the top stash
    private GitObjectID RetrieveTopStashId()
    {
        var topStash = this.Repo.RevParseSingle("stash@{0}")!;
        var id = this.Repo.References.Lookup(StashRef).DirectTarget;

        Assert.Equal(id, topStash.ObjectID);

        return id;
    }

    [Fact]
    public void DroppingTheTopStashUpdatesTheStashReference()
    {
        this.PushThreeStates();

        var id = this.RetrieveTopStashId();

        var nextTopStash = this.Repo.RevParseSingle("stash@{1}")!;
        Assert.NotEqual(id, nextTopStash.ObjectID);

        this.Repo.Stashes.Drop(0);

        id = this.RetrieveTopStashId();

        Assert.Equal(nextTopStash.ObjectID, id);
    }

    // Deleting a remote-tracking branch keeps the config of the local branch with the same name

    /// <summary>Dropping the top stash moves the reference without adding a reflog entry (the reflog is rewritten).</summary>
    [Fact]
    public void DroppingTheTopStashKeepsTheOtherEntries()
    {
        this.PushThreeStates();

        var before = this.Repo.Stashes.ToArray();

        this.Repo.Stashes.Drop(0);

        Assert.Equal(
            [before[1] with { Index = 0 }, before[2] with { Index = 1 }],
            this.Repo.Stashes.ToArray());
        Assert.Equal(["On master: Second", "On master: First"], this.Repo.Stashes.Select(e => e.Message));
    }

    [Fact]
    public void DroppingAMiddleStashKeepsTheOthers()
    {
        this.PushThreeStates();

        var before = this.Repo.Stashes.ToArray();

        this.Repo.Stashes.Drop(1);

        Assert.Equal([before[0], before[2] with { Index = 1 }], this.Repo.Stashes.ToArray());
        Assert.Equal(before[0].Id, this.Repo.References.Lookup(StashRef).DirectTarget);
    }

    [Fact]
    public void NegativeIndexThrows()
    {
        this.PushThreeStates();

        Assert.Throws<GitReferenceNotFoundException>(() => this.Repo.Stashes.Drop(-1));
        Assert.Equal(3, this.Repo.Stashes.Count());
    }
}
