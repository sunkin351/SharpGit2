using SharpGit2.Managed.ReferenceDB;

namespace SharpGit2.Managed.Tests.Worktree;

/// <summary>
/// Reflogs of linked worktrees. The reflog entries are read through internals.
/// </summary>
public class WorktreeReflogTests : WorktreeTestBase
{
    private const string Reflog = "refs/heads/testrepo-worktree";
    private const string ReflogMessage = "reflog message";

    public WorktreeReflogTests()
    {
        this.SetupFixtureWorktree(nameof(WorktreeReflogTests));
    }

    // Index 0 is the newest reflog entry
    private static GitReferenceLogEntry EntryByIndex(GitReferenceLog reflog, int index) => reflog.Entries[^(index + 1)];

    [Fact]
    public void ReadWorktreeHEAD()
    {
        var reflog = this.Worktree!.ReferenceLogs.Read("HEAD");
        Assert.Single(reflog.Entries);

        var entry = EntryByIndex(reflog, 0);
        Assert.Equal("checkout: moving from 099fabac3a9ea935598528c27f866e34089c2eff to testrepo-worktree", entry.Message);
    }

    [Fact]
    public void ReadParentHEAD()
    {
        var reflog = this.Repository!.ReferenceLogs.Read("HEAD");
        // The parent repo has no logs/HEAD file
        Assert.Empty(reflog.Entries);
    }

    [Fact]
    public void Read()
    {
        var reflog = this.Worktree!.ReferenceLogs.Read(Reflog);
        Assert.Single(reflog.Entries);

        var entry = EntryByIndex(reflog, 0);
        Assert.Equal("branch: Created from HEAD", entry.Message);
    }

    [Fact]
    public void AppendThenRead()
    {
        var head = this.Worktree!.GetHead()!;
        var oid = head.DirectTarget;
        var sig = GitSignature.Now("foo", "foo@bar");

        var reflog = this.Worktree.ReferenceLogs.Read(Reflog);
        reflog.Append(in oid, sig, ReflogMessage);
        this.Worktree.ReferenceDatabase.WriteReferenceLog(reflog);

        var parentReflog = this.Repository!.ReferenceLogs.Read(Reflog);
        var entry = EntryByIndex(parentReflog, 0);
        Assert.Equal(oid, entry.ObjectID_Old);
        Assert.Equal(oid, entry.ObjectID_Current);

        // Deleting a remote-tracking branch keeps the config of the local branch with the same name
        Assert.Equal(ReflogMessage, entry.Message);
        Assert.Equal(2, parentReflog.Entries.Count);
    }
}
