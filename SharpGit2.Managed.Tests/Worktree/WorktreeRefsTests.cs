using SharpGit2.Managed.Worktree;

namespace SharpGit2.Managed.Tests.Worktree;

/// <summary>
/// Refs of linked worktrees.
/// </summary>
public class WorktreeRefsTests : WorktreeTestBase
{
    public WorktreeRefsTests()
    {
        this.SetupFixtureWorktree(nameof(WorktreeRefsTests));
    }

    private static List<string> ListReferences(GitRepository repo) => repo.References.Select(r => r.ReferenceName).Order().ToList();

    private static void DeleteBranch(GitRepository repo, string name)
    {
        ((GitBranch)repo.Branches.Lookup(name, GitBranchType.Local)).Delete();
    }

    [Fact]
    public void ListNoDifferenceInWorktree()
    {
        Assert.Equal(ListReferences(this.Repository!), ListReferences(this.Worktree!));
    }

    [Fact]
    public void ListWorktreeSpecific()
    {
        var oid = this.Repository!.References.Lookup("refs/heads/dir").DirectTarget;
        Assert.False(this.Repository.References.TryLookup("refs/bisect/a-bisect-ref", out _));
        this.Worktree!.References.Create("refs/bisect/a-bisect-ref", in oid, false, "test");

        Assert.False(this.Repository.References.TryLookup("refs/bisect/a-bisect-ref", out _));
        Assert.True(this.Worktree.References.TryLookup("refs/bisect/a-bisect-ref", out _));

        var refs = ListReferences(this.Repository);
        var wtrefs = ListReferences(this.Worktree);

        Assert.Equal(refs.Count + 1, wtrefs.Count);

        // Which reference is the extra one
        Assert.Equal(["refs/bisect/a-bisect-ref"], wtrefs.Except(refs));
    }

    [Fact]
    public void ListWorktreeSpecificHiddenInMainRepo()
    {
        var oid = this.Repository!.References.Lookup("refs/heads/dir").DirectTarget;
        Assert.False(this.Worktree!.References.TryLookup("refs/bisect/a-bisect-ref", out _));
        this.Repository.References.Create("refs/bisect/a-bisect-ref", in oid, false, "test");

        Assert.False(this.Worktree.References.TryLookup("refs/bisect/a-bisect-ref", out _));
        Assert.True(this.Repository.References.TryLookup("refs/bisect/a-bisect-ref", out _));

        var refs = ListReferences(this.Repository);
        var wtrefs = ListReferences(this.Worktree);

        Assert.Equal(wtrefs.Count + 1, refs.Count);

        // Which reference is the extra one
        Assert.Equal(["refs/bisect/a-bisect-ref"], refs.Except(wtrefs));
    }

    [Fact]
    public void ReadHead()
    {
        Assert.NotNull(this.Worktree!.GetHead());
    }

    [Fact]
    public void SetHeadFailsWhenWorktreeWantsLinkedReposHEAD()
    {
        var head = this.Repository!.GetHead()!;
        Assert.ThrowsAny<GitException>(() => this.Worktree!.SetHead(head.ReferenceName));
    }

    [Fact]
    public void SetHeadFailsWhenMainRepoWantsWorktreeHead()
    {
        var head = this.Worktree!.GetHead()!;
        Assert.ThrowsAny<GitException>(() => this.Repository!.SetHead(head.ReferenceName));
    }

    [Fact]
    public void SetHeadWorksForCurrentHEAD()
    {
        var head = this.Repository!.GetHead()!;
        this.Repository.SetHead(head.ReferenceName);
    }

    [Fact]
    public void SetHeadFailsWhenAlreadyCheckedOut()
    {
        Assert.ThrowsAny<GitException>(() => this.Repository!.SetHead("refs/heads/testrepo-worktree"));
    }

    [Fact]
    public void DeleteFailsForCheckedOutBranch()
    {
        Assert.ThrowsAny<GitException>(() => DeleteBranch(this.Repository!, "testrepo-worktree"));
    }

    [Fact]
    public void DeleteSucceedsAfterPruningWorktree()
    {
        var worktree = this.Repository!.Worktrees.Lookup(WorktreeRepo)!;
        worktree.Prune(GitWorktreePruneFlags.Valid);

        DeleteBranch(this.Repository, "testrepo-worktree");
    }

    [Fact]
    public void DeleteUnrelatedBranchOnWorktree()
    {
        DeleteBranch(this.Worktree!, "merge-conflict");
    }

    [Fact]
    public void DeleteUnrelatedBranchOnParent()
    {
        DeleteBranch(this.Repository!, "merge-conflict");
    }

    [Fact]
    public void RenamingReferenceUpdatesWorktreeHeads()
    {
        var branch = this.Repository!.Branches.Lookup("testrepo-worktree", GitBranchType.Local)!;
        branch.Rename("refs/heads/renamed", false);

        var head = this.Worktree!.References.Lookup("HEAD");
        Assert.Equal(GitReferenceType.Symbolic, head.ReferenceType);
        Assert.Equal("refs/heads/renamed", head.SymbolicTarget);
    }

    [Fact]
    public void CreatingRefsUsesCommondir()
    {
        string refpath = Path.Combine(this.Worktree!.CommonDirectory!, "refs/heads/testbranch");
        Assert.False(Path.Exists(refpath));

        var head = this.Worktree.GetHead()!;
        var commit = this.Worktree.Objects.LookupCommit(in head.DirectTarget);
        var branch = this.Worktree.Branches.Create("testbranch", commit, false);
        var lookup = this.Worktree.Branches.Lookup("testbranch", GitBranchType.Local)!;

        Assert.Equal(0, branch.CompareTo(lookup));

        if (RepositoryHasRefFormat(this.Worktree, "files"))
        {
            Assert.True(Path.Exists(refpath));
        }
    }
}
