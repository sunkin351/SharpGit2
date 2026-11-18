using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests.References;

/// <summary>
/// Reflog messages written by the reference operations.
/// </summary>
public class ReflogMessagesTests : SharpGit2RepositoryTestBase
{
    private const string Email = "foo@example.com";
    private const string Head = "HEAD";
    private const string NewBranchName = "new-branch-on-the-block";

    public ReflogMessagesTests()
    {
        this.InitSandbox(nameof(ReflogMessagesTests), null, "testrepo.git");
        this.Repository!.SetIdentity("Foo Bar", Email);
    }

    private GitRepository Repo => this.Repository!;

    private void CheckEntry(string reflog, int index, string? oldSpec, string? newSpec, string? email, string? message)
        => ReflogHelpers.CheckEntry(this.Repo, reflog, index, oldSpec, newSpec, email, message);

    private GitObjectID CreateCommit(GitSignature signature, string message, GitTree tree, params GitObjectID[] parents)
        => this.Repo.CreateCommitInternal(Head, signature, signature, message, null, in tree.ObjectID, parents, true);

    [Fact]
    public void SettingHeadUpdatesReflog()
    {
        this.Repo.SetHead("refs/heads/haacked"); /* 4 */
        this.Repo.SetHead("refs/heads/unborn");
        var tag = this.Repo.RevParseSingle("tags/test")!;
        this.Repo.SetHeadDetached(in tag.ObjectID);          /* 3 */
        this.Repo.SetHead("refs/heads/haacked");             /* 2 */
        this.Repo.SetHead("refs/tags/test");                 /* 1 */
        this.Repo.SetHead("refs/remotes/test/master");       /* 0 */

        this.CheckEntry(Head, 4,
            null, "refs/heads/haacked",
            "foo@example.com",
            "checkout: moving from master to haacked");
        this.CheckEntry(Head, 3,
            null, "tags/test^{commit}",
            "foo@example.com",
            "checkout: moving from unborn to e90810b8df3e80c413d903f631643c716887138d");
        this.CheckEntry(Head, 2,
            "tags/test^{commit}", "refs/heads/haacked",
            "foo@example.com",
            "checkout: moving from e90810b8df3e80c413d903f631643c716887138d to haacked");
        this.CheckEntry(Head, 1,
            "refs/heads/haacked", "tags/test^{commit}",
            "foo@example.com",
            "checkout: moving from haacked to test");
        this.CheckEntry(Head, 0,
            "tags/test^{commit}", "refs/remotes/test/master",
            "foo@example.com",
            "checkout: moving from e90810b8df3e80c413d903f631643c716887138d to test/master");

        var annotated = this.Repo.GetAnnotatedCommitFromRevSpec("haacked~0");
        this.Repo.SetHeadDetached(annotated);

        this.CheckEntry(Head, 0,
            null, "refs/heads/haacked",
            "foo@example.com",
            "checkout: moving from be3563ae3f795b2b4353bcce3a527ad0a4f7f644 to haacked~0");
    }

    [Fact]
    public void SettingHeadToSameTargetIgnoresReflog()
    {
        int nentries = ReflogHelpers.EntryCount(this.Repo, Head);

        this.Repo.SetHead("refs/heads/haacked");
        this.Repo.SetHead("refs/heads/haacked");

        int nentriesAfter = ReflogHelpers.EntryCount(this.Repo, Head);

        Assert.Equal(nentries + 1, nentriesAfter);
    }

    [Fact]
    public void DetachingWritesReflog()
    {
        string msg = "checkout: moving from master to e90810b8df3e80c413d903f631643c716887138d";
        var id = GitObjectID.Parse("e90810b8df3e80c413d903f631643c716887138d", GitObjectIDType.SHA1);
        this.Repo.SetHeadDetached(in id);
        this.CheckEntry(Head, 0,
            "a65fedf39aefe402d3bb6e24df4d4f5fe4547750",
            "e90810b8df3e80c413d903f631643c716887138d",
            null, msg);

        msg = "checkout: moving from e90810b8df3e80c413d903f631643c716887138d to haacked";
        this.Repo.SetHead("refs/heads/haacked");
        this.CheckEntry(Head, 0,
            "e90810b8df3e80c413d903f631643c716887138d",
            "258f0e2a959a364e40ed6603d5d44fbb24765b10",
            null, msg);
    }

    [Fact]
    public void OrphanBranchDoesNotCount()
    {
        // Have something known
        string msg = "checkout: moving from master to e90810b8df3e80c413d903f631643c716887138d";
        var id = GitObjectID.Parse("e90810b8df3e80c413d903f631643c716887138d", GitObjectIDType.SHA1);
        this.Repo.SetHeadDetached(in id);
        this.CheckEntry(Head, 0,
            "a65fedf39aefe402d3bb6e24df4d4f5fe4547750",
            "e90810b8df3e80c413d903f631643c716887138d",
            null, msg);

        // Switching to an orphan branch doesn't write to the reflog
        this.Repo.SetHead("refs/heads/orphan");
        this.CheckEntry(Head, 0,
            "a65fedf39aefe402d3bb6e24df4d4f5fe4547750",
            "e90810b8df3e80c413d903f631643c716887138d",
            null, msg);

        // Coming back sets the source to zero
        msg = "checkout: moving from orphan to haacked";
        this.Repo.SetHead("refs/heads/haacked");
        this.CheckEntry(Head, 0,
            "0000000000000000000000000000000000000000",
            "258f0e2a959a364e40ed6603d5d44fbb24765b10",
            null, msg);
    }

    [Fact]
    public void BranchBirth()
    {
        int nentries = ReflogHelpers.EntryCount(this.Repo, Head);

        var sig = GitSignature.Now("me", "foo@example.com");

        var head = this.Repo.GetHead()!;
        var tree = (GitTree)head.Peel(GitObjectType.Tree);

        this.Repo.SetHead("refs/heads/orphan");

        int nentriesAfter = ReflogHelpers.EntryCount(this.Repo, Head);

        Assert.Equal(nentries, nentriesAfter);

        this.CreateCommit(sig, "message 2", tree);

        Assert.Equal(1, ReflogHelpers.EntryCount(this.Repo, "refs/heads/orphan"));

        nentriesAfter = ReflogHelpers.EntryCount(this.Repo, Head);

        Assert.Equal(nentries + 1, nentriesAfter);
    }

    [Fact]
    public void CommitOnSymbolicRefUpdatesHeadReflog()
    {
        int nentriesHead = ReflogHelpers.EntryCount(this.Repo, Head);

        var sig = GitSignature.Now("me", "foo@example.com");

        var head = this.Repo.GetHead()!;
        var tree = (GitTree)head.Peel(GitObjectType.Tree);

        int nentriesMaster = ReflogHelpers.EntryCount(this.Repo, "refs/heads/master");

        this.Repo.References.Create("refs/heads/master", "refs/heads/foo", true, "message 1");

        Assert.Equal(0, ReflogHelpers.EntryCount(this.Repo, "refs/heads/foo"));
        Assert.Equal(nentriesHead, ReflogHelpers.EntryCount(this.Repo, Head));
        Assert.Equal(nentriesMaster, ReflogHelpers.EntryCount(this.Repo, "refs/heads/master"));

        this.CreateCommit(sig, "message 2", tree);

        Assert.Equal(1, ReflogHelpers.EntryCount(this.Repo, "refs/heads/foo"));
        Assert.Equal(nentriesHead + 1, ReflogHelpers.EntryCount(this.Repo, Head));
        Assert.Equal(nentriesMaster, ReflogHelpers.EntryCount(this.Repo, "refs/heads/master"));
    }

    [Fact]
    public void ShowMergeForMergeCommits()
    {
        var s = GitSignature.Now("alice", "alice@example.com");

        var b1Oid = this.Repo.References.NameToId(Head);
        var b2Oid = this.Repo.References.NameToId("refs/heads/test");

        var b1Commit = this.Repo.Objects.LookupCommit(in b1Oid);
        _ = this.Repo.Objects.LookupCommit(in b2Oid);

        var tree = b1Commit.GetTree();

        var mergeCommitOid = this.CreateCommit(s, "Merge commit", tree, b1Oid, b2Oid);

        this.CheckEntry(Head, 0,
            null,
            mergeCommitOid.ToString(),
            null, "commit (merge): Merge commit");
    }

    // The commit reflog message is the commit's summary, not its whole message
    [Fact]
    public void CommitMessageIsTheSummary()
    {
        var s = GitSignature.Now("alice", "alice@example.com");
        var head = this.Repo.GetHead()!;
        var tree = (GitTree)head.Peel(GitObjectType.Tree);

        this.CreateCommit(s, "first line\nsecond line\n\nbody\n", tree, head.DirectTarget);

        this.CheckEntry(Head, 0, null, null, null, "commit: first line second line");
    }

    [Fact]
    public void CreatingADirectReference()
    {
        const string Name = "refs/heads/new-head";
        const string Message = "You've been logged, mate!";

        var id = this.Repo.References.NameToId(Head);

        this.Repo.References.Create(Name, in id, false, Message);

        var reflog = this.Repo.ReferenceLogs.Read(Name);
        Assert.Single(reflog);

        var entry = reflog[0];
        Assert.True(entry.OldId.IsZero);
        Assert.Equal(id, entry.NewId);
        Assert.Equal(Message, entry.Message);
    }

    [Fact]
    public void NewlineGetsReplaced()
    {
        var signature = GitSignature.Now("me", "foo@example.com");
        var oid = GitObjectID.Parse("a65fedf39aefe402d3bb6e24df4d4f5fe4547750", GitObjectIDType.SHA1);

        var reflog = this.Repo.ReferenceLogs.Read(Head);
        Assert.Equal(7, reflog.Count);
        reflog.Append(in oid, signature, "inner\nnewline");
        Assert.Equal(8, reflog.Count);

        Assert.Equal("inner newline", reflog[0].Message);
    }

    [Fact]
    public void RenamingRef()
    {
        var reference = this.Repo.References.Lookup("refs/heads/master");
        var newRef = reference.Rename("refs/heads/renamed", false, "message");

        this.CheckEntry(newRef.ReferenceName, 0,
            "a65fedf39aefe402d3bb6e24df4d4f5fe4547750",
            "a65fedf39aefe402d3bb6e24df4d4f5fe4547750",
            "foo@example.com", "message");
    }

    [Fact]
    public void UpdatingADirectReference()
    {
        const string Message = "You've been logged, mate!";

        var targetId = this.Repo.References.NameToId("refs/heads/haacked");
        _ = this.Repo.References.Lookup("refs/heads/haacked");

        var reference = this.Repo.References.Lookup("refs/heads/master");

        reference.SetTarget(in targetId, Message);

        this.CheckEntry("refs/heads/master", 0,
            "a65fedf39aefe402d3bb6e24df4d4f5fe4547750",
            "258f0e2a959a364e40ed6603d5d44fbb24765b10",
            null, Message);
    }

    [Fact]
    public void CreatingBranchesDefaultMessages()
    {
        var obj = this.Repo.RevParseSingle("e90810b8df3")!;
        var target = this.Repo.Objects.LookupCommit(in obj.ObjectID);

        this.Repo.Branches.Create(NewBranchName, target, false);

        this.CheckEntry("refs/heads/" + NewBranchName, 0,
            "0000000000000000000000000000000000000000",
            target.ObjectID.ToString(),
            Email, $"branch: Created from {target.ObjectID}");

        this.Repo.References.Remove("refs/heads/" + NewBranchName);

        var annotated = this.Repo.GetAnnotatedCommitFromRevSpec("e90810b8df3");
        this.Repo.Branches.Create(NewBranchName, annotated, true);

        this.CheckEntry("refs/heads/" + NewBranchName, 0,
            "0000000000000000000000000000000000000000",
            target.ObjectID.ToString(),
            Email, "branch: Created from e90810b8df3");
    }

    [Fact]
    public void MovingBranchDefaultMessage()
    {
        var branch = this.Repo.References.Lookup("refs/heads/master");
        GitReference newBranch = ((GitLocalBranch)branch).Move("master2", false);

        this.CheckEntry(newBranch.ReferenceName, 0,
            "a65fedf39aefe402d3bb6e24df4d4f5fe4547750",
            "a65fedf39aefe402d3bb6e24df4d4f5fe4547750",
            Email,
            "branch: renamed refs/heads/master to refs/heads/master2");
    }

    [Fact]
    public void DetachingHeadDefaultMessage()
    {
        Assert.False(this.Repo.IsHeadDetached);

        this.Repo.DetachHead();
        this.CheckEntry(Head, 0,
            "a65fedf39aefe402d3bb6e24df4d4f5fe4547750",
            "a65fedf39aefe402d3bb6e24df4d4f5fe4547750",
            null, "checkout: moving from master to a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        Assert.True(this.Repo.IsHeadDetached);

        // Restore the repository to its original state
        this.Repo.References.Create(Head, "refs/heads/master", true, "REATTACH");

        this.CheckEntry(Head, 0,
            "a65fedf39aefe402d3bb6e24df4d4f5fe4547750",
            "a65fedf39aefe402d3bb6e24df4d4f5fe4547750",
            null, "REATTACH");

        Assert.False(this.Repo.IsHeadDetached);
    }
}
