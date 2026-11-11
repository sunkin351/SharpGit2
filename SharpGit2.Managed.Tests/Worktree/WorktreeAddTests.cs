using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Worktree;

namespace SharpGit2.Managed.Tests.Worktree;

/// <summary>
/// Tests of adding a linked worktree, checking the checkout of the new worktree: a new branch, an existing
/// branch, an explicit branch, and no checkout.
/// </summary>
public class WorktreeAddTests : SharpGit2RepositoryTestBase
{
    private readonly string root;

    public WorktreeAddTests()
    {
        this.InitSandbox(nameof(WorktreeAddTests), null, "testrepo");

        // The worktrees go next to the repository, as "../worktree-new" does
        this.root = Path.GetDirectoryName(this.SandboxPath)!;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (Directory.Exists(this.root))
        {
            Directory.Delete(this.root, true);
        }
    }

    private string WorktreePath(string name) => Path.Combine(this.root, name);

    [Fact]
    public void Init()
    {
        string path = this.WorktreePath("worktree-new");
        this.Repository!.Worktrees.Add("worktree-new", path, default);

        // Open and verify created repo
        using var repo = GitRepository.Open(path);
        Assert.EndsWith("worktree-new/", repo.WorkingDirectory);
        Assert.NotNull(repo.Branches.Lookup("worktree-new", GitBranchType.Local));

        // The worktree has HEAD's files, and an index with them
        Assert.True(File.Exists(Path.Combine(path, "README")));
        Assert.True(File.Exists(Path.Combine(path, "new.txt")));
        Assert.True(repo.Index.TryGetByPath("README", 0, out _));
        Assert.True(repo.Index.TryGetByPath("new.txt", 0, out _));
    }

    [Fact]
    public void InitExistingBranch()
    {
        var head = this.Repository!.GetHead()!;
        var commit = this.Repository.Objects.LookupCommit(in head.DirectTarget);
        this.Repository.Branches.Create("worktree-new-exist", commit, false);

        string path = this.WorktreePath("worktree-new-exist");

        // Adding the worktree again with default options fails
        Assert.ThrowsAny<GitException>(() => this.Repository.Worktrees.Add("worktree-new-exist", path, default));

        // Adding it again succeeds when checking out existing branches is allowed
        var options = new GitWorktreeAddOptions { CheckoutExisting = true };
        this.Repository.Worktrees.Add("worktree-new-exist", path, in options);
    }

    [Fact]
    public void AddWithExplicitBranch()
    {
        var head = this.Repository!.GetHead()!;
        var commit = this.Repository.Objects.LookupCommit(in head.DirectTarget);
        var branch = this.Repository.Branches.Create("worktree-with-ref", commit, false);

        var options = new GitWorktreeAddOptions { Reference = branch };

        string path = this.WorktreePath("worktree-with-different-name");
        var worktree = this.Repository.Worktrees.Add("worktree-with-different-name", path, in options);

        using var repo = GitRepository.OpenFromWorktree(worktree);
        Assert.Equal("refs/heads/worktree-with-ref", repo.GetHead()!.ReferenceName);
    }

    [Fact]
    public void AddNoCheckout()
    {
        var options = new GitWorktreeAddOptions
        {
            CheckoutOptions = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.None }
        };

        string path = this.WorktreePath("worktree-no-checkout");
        this.Repository!.Worktrees.Add("worktree-no-checkout", path, in options);

        using var repo = GitRepository.Open(path);
        Assert.Equal(0, repo.Index.EntryCount);

        // Deleting a remote-tracking branch keeps the config of the local branch with the same name
        Assert.False(File.Exists(Path.Combine(path, "README")));
    }

    [Fact]
    public void CanCancelInCheckout()
    {
        // Like clone, a canceled checkout fails the add
        var options = new GitWorktreeAddOptions
        {
            CheckoutOptions = new GitCheckoutOptions
            {
                NotifyFlags = GitCheckoutNotifyFlags.Updated,
                Notify = (_, path, _, _, _) => path != "README",
            }
        };

        string path = this.WorktreePath("worktree-canceled");
        Assert.Throws<OperationCanceledException>(() => this.Repository!.Worktrees.Add("worktree-canceled", path, in options));

        Assert.False(File.Exists(Path.Combine(path, "README")));
    }
}
