namespace SharpGit2.Managed.Tests.RevWalk;

/// <summary>
/// Revision walk tests with a hide callback.
/// </summary>
public class HideCallbackTests : SharpGit2RepositoryTestBase
{
    // The branch history of testrepo.git, as git log --graph shows it:
    // *   a4a7dce [0] Merge branch 'master' into br2
    // |\
    // | * 9fd738e [1] a fourth commit
    // | * 4a202b3 [2] a third commit
    // * | c47800c [3] branch commit one
    // |/
    // * 5b5b025 [5] another commit
    // * 8496071 [4] testing
    private static readonly GitObjectID HeadId = Oid("a4a7dce85cf63874e984719f4fdd239f5145052f");

    private static readonly GitObjectID[] CommitIds =
    [
        Oid("a4a7dce85cf63874e984719f4fdd239f5145052f"), // 0
        Oid("9fd738e8f7967c078dceed8190330fc8648ee56a"), // 1
        Oid("4a202b346bb0fb0db7eff3cffeb3c70babbd2045"), // 2
        Oid("c47800c7266a2be04c571c04d5a6614691ea99bd"), // 3
        Oid("8496071c1b46c854b31185ea97743be6a8774479"), // 4
        Oid("5b5b025afb0b4c913b4c338a42934a3863bf3644"), // 5
    ];

    private static GitObjectID Oid(string hex) => GitObjectID.Parse(hex, GitObjectIDType.SHA1);

    public HideCallbackTests()
    {
        this.InitSandbox(nameof(HideCallbackTests), null, "testrepo.git");
    }

    // Hide all commits
    private static bool HideEveryCommit(in GitObjectID id) => true;

    // Do not hide anything
    private static bool HideNone(in GitObjectID id) => false;

    // Hide some commits
    private static bool HideCommit(in GitObjectID id) => id == CommitIds[5];

    private static int CountWalk(GitRevWalk walk)
    {
        int i = 0;
        while (walk.Next(out _))
        {
            i++;
        }

        return i;
    }

    [Fact]
    public void HideAllCallback()
    {
        var walk = new GitRevWalk(this.Repository!);
        walk.SetHideCallback(HideEveryCommit);
        walk.Push(in HeadId);

        // The first call to Next should end the walk
        Assert.False(walk.Next(out _));
    }

    [Fact]
    public void HideNoneCallback()
    {
        var walk = new GitRevWalk(this.Repository!);
        walk.SetHideCallback(HideNone);
        walk.Push(in HeadId);

        // It should return all 6 commits
        Assert.Equal(6, CountWalk(walk));
    }

    [Fact]
    public void UnsetCallbackBeforeWalk()
    {
        var walk = new GitRevWalk(this.Repository!);
        walk.SetHideCallback(HideEveryCommit);
        walk.SetHideCallback(null);
        walk.Push(in HeadId);

        // It should return all 6 commits
        Assert.Equal(6, CountWalk(walk));
    }

    [Fact]
    public void ChangeCallbackBeforeWalk()
    {
        var walk = new GitRevWalk(this.Repository!);
        walk.SetHideCallback(HideNone);
        walk.SetHideCallback(HideEveryCommit);
        walk.Push(in HeadId);

        // The first call to Next should end the walk
        Assert.False(walk.Next(out _));
    }

    [Fact]
    public void AddHideCallbackDuringWalking()
    {
        var walk = new GitRevWalk(this.Repository!);
        walk.Push(in HeadId);

        // Start walking without adding hide callback
        Assert.True(walk.Next(out _));

        // Now add hide callback
        walk.SetHideCallback(HideNone);

        // The walk should be reset
        Assert.False(walk.Next(out _));
    }

    [Fact]
    public void HideSomeCommits()
    {
        var walk = new GitRevWalk(this.Repository!);
        walk.Push(in HeadId);
        walk.Sorting(GitRevWalk.SortType.Topological);

        // Add hide callback
        walk.SetHideCallback(HideCommit);

        int i = 0;
        while (walk.Next(out var id))
        {
            Assert.Equal(CommitIds[i], id);
            i++;
        }

        Assert.Equal(4, i);
    }

    [Fact]
    public void TestPayload()
    {
        var walk = new GitRevWalk(this.Repository!);
        walk.Push(in HeadId);
        walk.Sorting(GitRevWalk.SortType.Topological);

        // The parent of the initial commit is captured by a closure here, instead of being passed as payload
        var hideCommitId = CommitIds[5];
        walk.SetHideCallback((in GitObjectID id) => id == hideCommitId);

        int i = 0;
        while (walk.Next(out var id))
        {
            Assert.Equal(CommitIds[i], id);
            i++;
        }

        // The walker should return four commits
        Assert.Equal(4, i);
    }
}
