using SharpGit2.Managed.Index;
using SharpGit2.Managed.Merge;

using static SharpGit2.Managed.Tests.Merge.MergeHelpers;

namespace SharpGit2.Managed.Tests.Merge.Trees;

/// <summary>
/// Tests of trivial tree merges.
/// </summary>
public class MergeTreesTrivialTests : SharpGit2RepositoryTestBase
{
    public MergeTreesTrivialTests()
    {
        this.InitSandbox(nameof(MergeTreesTrivialTests), null, "merge-resolve");
    }

    private GitIndex MergeTrivial(string ours, string theirs)
    {
        var repo = this.Repository!;
        var ourCommit = repo.Objects.LookupCommit(repo.References.Lookup("refs/heads/" + ours).Peel(GitObjectType.Commit).Oid);
        var theirCommit = repo.Objects.LookupCommit(repo.References.Lookup("refs/heads/" + theirs).Peel(GitObjectType.Commit).Oid);

        Assert.True(repo.TryFindMergeBase(ourCommit.Oid, theirCommit.Oid, out var ancestorId));
        var ancestorCommit = repo.Objects.LookupCommit(in ancestorId);

        return repo.MergeTrees(ancestorCommit.GetTree(), ourCommit.GetTree(), theirCommit.GetTree(), new GitMergeOptions());
    }

    // Case 2ALT. ancestor: (empty)+, head: *empty*, remote: remote => result: remote
    [Fact]
    public void Trivial2Alt()
    {
        var result = this.MergeTrivial("trivial-2alt", "trivial-2alt-branch");

        Assert.True(result.TryGetByPath("new-in-branch.txt", 0, out _));
        Assert.Equal(0, result.ReucEntryCount);
        Assert.Equal(0, ConflictEntryCount(result));
    }

    // Case 3ALT. ancestor: (empty)+, head: head, remote: *empty* => result: head
    [Fact]
    public void Trivial3Alt()
    {
        var result = this.MergeTrivial("trivial-3alt", "trivial-3alt-branch");

        Assert.True(result.TryGetByPath("new-in-3alt.txt", 0, out _));
        Assert.Equal(0, result.ReucEntryCount);
        Assert.Equal(0, ConflictEntryCount(result));
    }

    // Case 4. ancestor: (empty)^, head: head, remote: remote => result: no merge
    [Fact]
    public void Trivial4()
    {
        var result = this.MergeTrivial("trivial-4", "trivial-4-branch");

        Assert.False(result.TryGetByPath("new-and-different.txt", 0, out _));
        Assert.Equal(0, result.ReucEntryCount);

        Assert.Equal(2, ConflictEntryCount(result));
        Assert.True(result.TryGetByPath("new-and-different.txt", 2, out _));
        Assert.True(result.TryGetByPath("new-and-different.txt", 3, out _));
    }

    // Case 5ALT. ancestor: *, head: head, remote: head => result: head
    [Fact]
    public void Trivial5Alt_1()
    {
        var result = this.MergeTrivial("trivial-5alt-1", "trivial-5alt-1-branch");

        Assert.True(result.TryGetByPath("new-and-same.txt", 0, out _));
        Assert.Equal(0, result.ReucEntryCount);
        Assert.Equal(0, ConflictEntryCount(result));
    }

    // Case 5ALT. ancestor: *, head: head, remote: head => result: head
    [Fact]
    public void Trivial5Alt_2()
    {
        var result = this.MergeTrivial("trivial-5alt-2", "trivial-5alt-2-branch");

        Assert.True(result.TryGetByPath("modified-to-same.txt", 0, out _));
        Assert.Equal(0, result.ReucEntryCount);
        Assert.Equal(0, ConflictEntryCount(result));
    }

    // Case 6. ancestor: ancestor+, head: (empty), remote: (empty) => result: no merge
    [Fact]
    public void Trivial6()
    {
        var result = this.MergeTrivial("trivial-6", "trivial-6-branch");

        Assert.False(result.TryGetByPath("removed-in-both.txt", 0, out _));
        Assert.Equal(1, result.ReucEntryCount);
        Assert.NotNull(result.GetReucEntry("removed-in-both.txt"));

        Assert.Equal(0, ConflictEntryCount(result));
    }

    // Case 8. ancestor: ancestor^, head: (empty), remote: ancestor => result: no merge
    [Fact]
    public void Trivial8()
    {
        var result = this.MergeTrivial("trivial-8", "trivial-8-branch");

        Assert.False(result.TryGetByPath("removed-in-8.txt", 0, out _));

        Assert.Equal(1, result.ReucEntryCount);
        Assert.NotNull(result.GetReucEntry("removed-in-8.txt"));

        Assert.Equal(0, ConflictEntryCount(result));
    }

    // Case 7. ancestor: ancestor+, head: (empty), remote: remote => result: no merge
    [Fact]
    public void Trivial7()
    {
        var result = this.MergeTrivial("trivial-7", "trivial-7-branch");

        Assert.False(result.TryGetByPath("removed-in-7.txt", 0, out _));
        Assert.Equal(0, result.ReucEntryCount);

        Assert.Equal(2, ConflictEntryCount(result));
        Assert.True(result.TryGetByPath("removed-in-7.txt", 1, out _));
        Assert.True(result.TryGetByPath("removed-in-7.txt", 3, out _));
    }

    // Case 10. ancestor: ancestor^, head: ancestor, remote: (empty) => result: no merge
    [Fact]
    public void Trivial10()
    {
        var result = this.MergeTrivial("trivial-10", "trivial-10-branch");

        Assert.False(result.TryGetByPath("removed-in-10-branch.txt", 0, out _));

        Assert.Equal(1, result.ReucEntryCount);
        Assert.NotNull(result.GetReucEntry("removed-in-10-branch.txt"));

        Assert.Equal(0, ConflictEntryCount(result));
    }

    // Case 9. ancestor: ancestor+, head: head, remote: (empty) => result: no merge
    [Fact]
    public void Trivial9()
    {
        var result = this.MergeTrivial("trivial-9", "trivial-9-branch");

        Assert.False(result.TryGetByPath("removed-in-9-branch.txt", 0, out _));
        Assert.Equal(0, result.ReucEntryCount);

        Assert.Equal(2, ConflictEntryCount(result));
        Assert.True(result.TryGetByPath("removed-in-9-branch.txt", 1, out _));
        Assert.True(result.TryGetByPath("removed-in-9-branch.txt", 2, out _));
    }

    // Case 13. ancestor: ancestor+, head: head, remote: ancestor => result: head
    [Fact]
    public void Trivial13()
    {
        var result = this.MergeTrivial("trivial-13", "trivial-13-branch");

        Assert.True(result.TryGetByPath("modified-in-13.txt", 0, out var entry));
        Assert.Equal(GitObjectID.Parse("1cff9ec6a47a537380dedfdd17c9e76d74259a2b", GitObjectIDType.SHA1), entry.Id);

        Assert.Equal(0, result.ReucEntryCount);
        Assert.Equal(0, ConflictEntryCount(result));
    }

    // Case 14. ancestor: ancestor+, head: ancestor, remote: remote => result: remote
    [Fact]
    public void Trivial14()
    {
        var result = this.MergeTrivial("trivial-14", "trivial-14-branch");

        Assert.True(result.TryGetByPath("modified-in-14-branch.txt", 0, out var entry));
        Assert.Equal(GitObjectID.Parse("26153a3ff3649b6c2bb652d3f06878c6e0a172f9", GitObjectIDType.SHA1), entry.Id);

        Assert.Equal(0, result.ReucEntryCount);
        Assert.Equal(0, ConflictEntryCount(result));
    }

    // Case 11. ancestor: ancestor+, head: head, remote: remote => result: no merge
    [Fact]
    public void Trivial11()
    {
        var result = this.MergeTrivial("trivial-11", "trivial-11-branch");

        Assert.False(result.TryGetByPath("modified-in-both.txt", 0, out _));
        Assert.Equal(0, result.ReucEntryCount);

        Assert.Equal(3, ConflictEntryCount(result));
        Assert.True(result.TryGetByPath("modified-in-both.txt", 1, out _));
        Assert.True(result.TryGetByPath("modified-in-both.txt", 2, out _));
        Assert.True(result.TryGetByPath("modified-in-both.txt", 3, out _));
    }
}
