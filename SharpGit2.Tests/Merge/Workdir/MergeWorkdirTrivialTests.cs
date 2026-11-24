using SharpGit2.Managed.Checkout;

using static SharpGit2.Managed.Tests.Merge.MergeHelpers;

namespace SharpGit2.Managed.Tests.Merge.Workdir;

/// <summary>
/// Trivial merges in a working directory (the merge-resolve fixture): cases where only one side changed,
/// so the result needs no conflict resolution.
/// </summary>
public class MergeWorkdirTrivialTests : MergeWorkdirTestBase
{
    public MergeWorkdirTrivialTests() : base(nameof(MergeWorkdirTrivialTests), "merge-resolve")
    {
    }

    private void MergeTrivial(string ours, string theirs)
    {
        var repo = this.Repository!;

        repo.References.Create("HEAD", "refs/heads/" + ours, true);
        repo.CheckoutHead(new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force });

        var theirHead = repo.GetAnnotatedCommit(repo.References.Lookup("refs/heads/" + theirs));

        repo.Merge([theirHead]);
    }

    // Case 2ALT. ancestor: (empty)+, head: *empty*, remote: remote => result: remote
    [Fact]
    public void Trivial2Alt()
    {
        this.MergeTrivial("trivial-2alt", "trivial-2alt-branch");

        Assert.True(this.RepoIndex.TryGetByPath("new-in-branch.txt", 0, out _));
        Assert.Equal(0, this.RepoIndex.ReucEntryCount);
        Assert.Equal(0, ConflictEntryCount(this.RepoIndex));
    }

    // Case 3ALT. ancestor: (empty)+, head: head, remote: *empty* => result: head
    [Fact]
    public void Trivial3Alt()
    {
        this.MergeTrivial("trivial-3alt", "trivial-3alt-branch");

        Assert.True(this.RepoIndex.TryGetByPath("new-in-3alt.txt", 0, out _));
        Assert.Equal(0, this.RepoIndex.ReucEntryCount);
        Assert.Equal(0, ConflictEntryCount(this.RepoIndex));
    }

    // Case 4. ancestor: (empty)^, head: head, remote: remote => result: no merge
    [Fact]
    public void Trivial4()
    {
        this.MergeTrivial("trivial-4", "trivial-4-branch");

        Assert.False(this.RepoIndex.TryGetByPath("new-and-different.txt", 0, out _));
        Assert.Equal(0, this.RepoIndex.ReucEntryCount);

        Assert.Equal(2, ConflictEntryCount(this.RepoIndex));
        Assert.True(this.RepoIndex.TryGetByPath("new-and-different.txt", 2, out _));
        Assert.True(this.RepoIndex.TryGetByPath("new-and-different.txt", 3, out _));
    }

    // Case 5ALT. ancestor: *, head: head, remote: head => result: head
    [Fact]
    public void Trivial5Alt1()
    {
        this.MergeTrivial("trivial-5alt-1", "trivial-5alt-1-branch");

        Assert.True(this.RepoIndex.TryGetByPath("new-and-same.txt", 0, out _));
        Assert.Equal(0, this.RepoIndex.ReucEntryCount);
        Assert.Equal(0, ConflictEntryCount(this.RepoIndex));
    }

    // Case 5ALT. ancestor: *, head: head, remote: head => result: head
    [Fact]
    public void Trivial5Alt2()
    {
        this.MergeTrivial("trivial-5alt-2", "trivial-5alt-2-branch");

        Assert.True(this.RepoIndex.TryGetByPath("modified-to-same.txt", 0, out _));
        Assert.Equal(0, this.RepoIndex.ReucEntryCount);
        Assert.Equal(0, ConflictEntryCount(this.RepoIndex));
    }

    // Case 6. ancestor: ancestor+, head: (empty), remote: (empty) => result: no merge
    [Fact]
    public void Trivial6()
    {
        this.MergeTrivial("trivial-6", "trivial-6-branch");

        Assert.False(this.RepoIndex.TryGetByPath("removed-in-both.txt", 0, out _));
        Assert.Equal(1, this.RepoIndex.ReucEntryCount);
        Assert.NotNull(this.RepoIndex.GetReucEntry("removed-in-both.txt"));

        Assert.Equal(0, ConflictEntryCount(this.RepoIndex));
    }

    // Case 8. ancestor: ancestor^, head: (empty), remote: ancestor => result: no merge
    [Fact]
    public void Trivial8()
    {
        this.MergeTrivial("trivial-8", "trivial-8-branch");

        Assert.False(this.RepoIndex.TryGetByPath("removed-in-8.txt", 0, out _));

        Assert.Equal(1, this.RepoIndex.ReucEntryCount);
        Assert.NotNull(this.RepoIndex.GetReucEntry("removed-in-8.txt"));

        Assert.Equal(0, ConflictEntryCount(this.RepoIndex));
    }

    // Case 7. ancestor: ancestor+, head: (empty), remote: remote => result: no merge
    [Fact]
    public void Trivial7()
    {
        this.MergeTrivial("trivial-7", "trivial-7-branch");

        Assert.False(this.RepoIndex.TryGetByPath("removed-in-7.txt", 0, out _));
        Assert.Equal(0, this.RepoIndex.ReucEntryCount);

        Assert.Equal(2, ConflictEntryCount(this.RepoIndex));
        Assert.True(this.RepoIndex.TryGetByPath("removed-in-7.txt", 1, out _));
        Assert.True(this.RepoIndex.TryGetByPath("removed-in-7.txt", 3, out _));
    }

    // Case 10. ancestor: ancestor^, head: ancestor, remote: (empty) => result: no merge
    [Fact]
    public void Trivial10()
    {
        this.MergeTrivial("trivial-10", "trivial-10-branch");

        Assert.False(this.RepoIndex.TryGetByPath("removed-in-10-branch.txt", 0, out _));

        Assert.Equal(1, this.RepoIndex.ReucEntryCount);
        Assert.NotNull(this.RepoIndex.GetReucEntry("removed-in-10-branch.txt"));

        Assert.Equal(0, ConflictEntryCount(this.RepoIndex));
    }

    // Case 9. ancestor: ancestor+, head: head, remote: (empty) => result: no merge
    [Fact]
    public void Trivial9()
    {
        this.MergeTrivial("trivial-9", "trivial-9-branch");

        Assert.False(this.RepoIndex.TryGetByPath("removed-in-9-branch.txt", 0, out _));
        Assert.Equal(0, this.RepoIndex.ReucEntryCount);

        Assert.Equal(2, ConflictEntryCount(this.RepoIndex));
        Assert.True(this.RepoIndex.TryGetByPath("removed-in-9-branch.txt", 1, out _));
        Assert.True(this.RepoIndex.TryGetByPath("removed-in-9-branch.txt", 2, out _));
    }

    // Case 13. ancestor: ancestor+, head: head, remote: ancestor => result: head
    [Fact]
    public void Trivial13()
    {
        this.MergeTrivial("trivial-13", "trivial-13-branch");

        Assert.True(this.RepoIndex.TryGetByPath("modified-in-13.txt", 0, out var entry));
        Assert.Equal(GitObjectID.Parse("1cff9ec6a47a537380dedfdd17c9e76d74259a2b", GitObjectIDType.SHA1), entry.Id);

        Assert.Equal(0, this.RepoIndex.ReucEntryCount);
        Assert.Equal(0, ConflictEntryCount(this.RepoIndex));
    }

    // Case 14. ancestor: ancestor+, head: ancestor, remote: remote => result: remote
    [Fact]
    public void Trivial14()
    {
        this.MergeTrivial("trivial-14", "trivial-14-branch");

        Assert.True(this.RepoIndex.TryGetByPath("modified-in-14-branch.txt", 0, out var entry));
        Assert.Equal(GitObjectID.Parse("26153a3ff3649b6c2bb652d3f06878c6e0a172f9", GitObjectIDType.SHA1), entry.Id);

        Assert.Equal(0, this.RepoIndex.ReucEntryCount);
        Assert.Equal(0, ConflictEntryCount(this.RepoIndex));
    }

    // Case 11. ancestor: ancestor+, head: head, remote: remote => result: no merge
    [Fact]
    public void Trivial11()
    {
        this.MergeTrivial("trivial-11", "trivial-11-branch");

        Assert.False(this.RepoIndex.TryGetByPath("modified-in-both.txt", 0, out _));
        Assert.Equal(0, this.RepoIndex.ReucEntryCount);

        Assert.Equal(3, ConflictEntryCount(this.RepoIndex));
        Assert.True(this.RepoIndex.TryGetByPath("modified-in-both.txt", 1, out _));
        Assert.True(this.RepoIndex.TryGetByPath("modified-in-both.txt", 2, out _));
        Assert.True(this.RepoIndex.TryGetByPath("modified-in-both.txt", 3, out _));
    }
}
