using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Worktree;

namespace SharpGit2.Managed.Tests.Worktree;

/// <summary>
/// Creating, locking, pruning and looking up linked worktrees.
/// </summary>
public class WorktreeTests : WorktreeTestBase
{
    public WorktreeTests()
    {
        this.SetupFixtureWorktree(nameof(WorktreeTests));
    }

    private string RelativeToWorkdir(string path) => Path.Combine(this.Repository!.WorkingDirectory!, path);

    private GitWorktree LookupFixtureWorktree() => this.Repository!.Worktrees.Lookup(WorktreeRepo)!;

    [Fact]
    public void List()
    {
        Assert.Equal([WorktreeRepo], this.Repository!.Worktrees.EnumerateNames());
    }

    [Theory]
    [InlineData("gitdir", "commondir")]
    [InlineData("gitdir", "HEAD")]
    [InlineData("HEAD", "commondir")]
    public void ListWithInvalidWorktreeDirs(string file1, string file2)
    {
        string path = Path.Combine(this.Repository!.RepositoryPath, "worktrees", "invalid");
        Directory.CreateDirectory(path);
        File.WriteAllBytes(Path.Combine(path, file1), []);
        File.WriteAllBytes(Path.Combine(path, file2), []);

        Assert.Equal([WorktreeRepo], this.Worktree!.Worktrees.EnumerateNames());
    }

    [Fact]
    public void ListInWorktreeRepo()
    {
        Assert.Equal([WorktreeRepo], this.Worktree!.Worktrees.EnumerateNames());
    }

    [Fact]
    public void ListWithoutWorktrees()
    {
        this.CleanupFixtureWorktree();
        this.SetupFixtureWorktree(nameof(WorktreeTests), "testrepo2", null);

        Assert.Empty(this.Repository!.Worktrees.EnumerateNames());
    }

    [Fact]
    public void Lookup()
    {
        var wt = this.LookupFixtureWorktree();

        Assert.Equal(this.Repository!.CommonDirectory + "worktrees/testrepo-worktree/", wt.GitDirectoryPath);
        Assert.Equal(this.Repository.WorkingDirectory, wt.ParentPath);
        Assert.Equal(this.Worktree!.GitLink, wt.GitLinkPath);
        Assert.Equal(this.Repository.RepositoryPath, wt.CommonDirectoryPath);
        Assert.Equal(this.Repository.CommonDirectory, wt.CommonDirectoryPath);
    }

    [Fact]
    public void LookupNonexistentWorktree()
    {
        Assert.Null(this.Repository!.Worktrees.Lookup("nonexistent"));
    }

    [Fact]
    public void Open()
    {
        var wt = this.LookupFixtureWorktree();

        using var repo = GitRepository.OpenFromWorktree(wt);
        Assert.Equal(this.Worktree!.WorkingDirectory, repo.WorkingDirectory);
    }

    [Fact]
    public void OpenInvalidCommondir()
    {
        File.WriteAllText(Path.Combine(this.Repository!.CommonDirectory!, "worktrees/testrepo-worktree/commondir"), "/path/to/nonexistent/commondir");

        var wt = this.LookupFixtureWorktree();
        Assert.ThrowsAny<GitException>(() => GitRepository.OpenFromWorktree(wt));
    }

    [Fact]
    public void OpenInvalidGitdir()
    {
        File.WriteAllText(Path.Combine(this.Repository!.CommonDirectory!, "worktrees/testrepo-worktree/gitdir"), "/path/to/nonexistent/gitdir");

        var wt = this.LookupFixtureWorktree();
        Assert.ThrowsAny<GitException>(() => GitRepository.OpenFromWorktree(wt));
    }

    [Fact]
    public void OpenInvalidParent()
    {
        File.WriteAllText(this.Worktree!.GitLink!, "/path/to/nonexistent/gitdir");

        var wt = this.LookupFixtureWorktree();
        Assert.ThrowsAny<GitException>(() => GitRepository.OpenFromWorktree(wt));
    }

    [Fact]
    public void Init()
    {
        string path = this.RelativeToWorkdir("../worktree-new");
        this.Repository!.Worktrees.Add("worktree-new", path);

        // Open and verify created repo
        using var repo = GitRepository.Open(path);
        Assert.EndsWith("worktree-new/", repo.WorkingDirectory);
        Assert.NotNull(repo.Branches.Lookup("worktree-new", GitBranchType.Local));

        // It's a worktree with HEAD's files, an index with them, and git's ref skeleton
        Assert.True(repo.IsWorktree);
        Assert.False(repo.IsBare);
        Assert.True(File.Exists(Path.Combine(path, "README")));
        Assert.True(File.Exists(Path.Combine(path, "new.txt")));
        Assert.True(repo.Index.TryGetByPath("README", 0, out _));
        Assert.True(repo.Index.TryGetByPath("new.txt", 0, out _));
        Assert.True(Directory.Exists(Path.Combine(repo.RepositoryPath, "refs")));
    }

    [Fact]
    public void AddRemoveAdd()
    {
        // Add the worktree
        string path = this.RelativeToWorkdir("../worktree-add-remove-add");
        var wt = this.Repository!.Worktrees.Add("worktree-add-remove-add", path);

        // Open and verify created repo
        using (var repo = GitRepository.Open(path))
        {
            Assert.EndsWith("worktree-add-remove-add/", repo.WorkingDirectory);
            Assert.NotNull(repo.Branches.Lookup("worktree-add-remove-add", GitBranchType.Local));
        }

        // Prune the worktree
        wt.Prune(GitWorktreePruneFlags.Valid | GitWorktreePruneFlags.WorkingTree);
        Assert.False(Path.Exists(wt.GitDirectoryPath));
        Assert.False(Path.Exists(wt.GitLinkPath));

        // Adding the worktree again with default options fails
        Assert.ThrowsAny<GitException>(() => this.Repository.Worktrees.Add("worktree-add-remove-add", path));

        // Adding it again succeeds when checking out existing branches is allowed
        var options = new GitWorktreeAddOptions { CheckoutExisting = true };
        this.Repository.Worktrees.Add("worktree-add-remove-add", path, options);

        // Open and verify created repo
        using (var repo = GitRepository.Open(path))
        {
            Assert.EndsWith("worktree-add-remove-add/", repo.WorkingDirectory);
            Assert.NotNull(repo.Branches.Lookup("worktree-add-remove-add", GitBranchType.Local));
        }
    }

    [Fact]
    public void AddLocked()
    {
        var options = new GitWorktreeAddOptions { Lock = true };

        string path = this.RelativeToWorkdir("../worktree-locked");
        var wt = this.Repository!.Worktrees.Add("worktree-locked", path, options);

        // Open and verify created repo
        Assert.True(wt.IsLocked());
        using var repo = GitRepository.Open(path);
        Assert.EndsWith("worktree-locked/", repo.WorkingDirectory);
        Assert.NotNull(repo.Branches.Lookup("worktree-locked", GitBranchType.Local));
    }

    [Fact]
    public void InitExistingBranch()
    {
        var head = this.Repository!.GetHead()!;
        var commit = this.Repository.Objects.LookupCommit(in head.DirectTarget);
        this.Repository.Branches.Create("worktree-new-exist", commit, false);

        string path = this.RelativeToWorkdir("../worktree-new-exist");

        // Adding the worktree again with default options fails
        Assert.ThrowsAny<GitException>(() => this.Repository.Worktrees.Add("worktree-new-exist", path));

        // Adding it again succeeds when checking out existing branches is allowed
        var options = new GitWorktreeAddOptions { CheckoutExisting = true };
        this.Repository.Worktrees.Add("worktree-new-exist", path, options);
    }

    [Fact]
    public void AddWithExplicitBranch()
    {
        var head = this.Repository!.GetHead()!;
        var commit = this.Repository.Objects.LookupCommit(in head.DirectTarget);
        var branch = this.Repository.Branches.Create("worktree-with-ref", commit, false);

        var options = new GitWorktreeAddOptions { Reference = branch };

        string path = this.RelativeToWorkdir("../worktree-with-different-name");
        var wt = this.Repository.Worktrees.Add("worktree-with-different-name", path, options);

        using var wtrepo = GitRepository.OpenFromWorktree(wt);
        Assert.Equal("refs/heads/worktree-with-ref", wtrepo.GetHead()!.ReferenceName);
    }

    [Fact]
    public void AddNoCheckout()
    {
        var options = new GitWorktreeAddOptions
        {
            CheckoutOptions = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.None }
        };

        string path = this.RelativeToWorkdir("../worktree-no-checkout");
        this.Repository!.Worktrees.Add("worktree-no-checkout", path, options);

        using var wtrepo = GitRepository.Open(path);
        Assert.Equal(0, wtrepo.Index.EntryCount);

        // Deleting a remote-tracking branch keeps the config of the local branch with the same name
        Assert.False(File.Exists(Path.Combine(path, "README")));
    }

    [Fact]
    public void AddCanBeCanceledInCheckout()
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

        string path = this.RelativeToWorkdir("../worktree-canceled");
        Assert.Throws<OperationCanceledException>(() => this.Repository!.Worktrees.Add("worktree-canceled", path, options));

        Assert.False(File.Exists(Path.Combine(path, "README")));

        // Like git, the failed add removes what it created
        Assert.False(Path.Exists(path));
        Assert.False(Path.Exists(Path.Combine(this.Repository!.CommonDirectory!, "worktrees", "worktree-canceled")));
        Assert.Null(this.Repository.Worktrees.Lookup("worktree-canceled"));
    }

    [Fact]
    public void InitExistingWorktree()
    {
        string path = this.RelativeToWorkdir("../worktree-new");
        Assert.ThrowsAny<GitException>(() => this.Repository!.Worktrees.Add(WorktreeRepo, path));

        var wt = this.LookupFixtureWorktree();
        Assert.Equal(this.Worktree!.GitLink, wt.GitLinkPath);
    }

    [Fact]
    public void InitExistingPath()
    {
        string[] wtfiles = ["HEAD", "commondir", "gitdir", "index"];

        // Delete the files, to verify the init call doesn't create them
        foreach (string file in wtfiles)
        {
            File.Delete(Path.Combine(this.Worktree!.RepositoryPath, file));
        }

        string path = this.RelativeToWorkdir("../testrepo-worktree");
        Assert.ThrowsAny<Exception>(() => this.Repository!.Worktrees.Add("worktree-new", path));

        // Verify files have not been re-created
        foreach (string file in wtfiles)
        {
            Assert.False(Path.Exists(Path.Combine(this.Worktree!.RepositoryPath, file)));
        }
    }

    [Fact]
    public void AddToExistingPathCanBeRetriedWithAnotherPath()
    {
        // Like git, the failed add removes the worktree's git directory and leaves the existing path alone
        string existing = this.RelativeToWorkdir("../worktree-existing");
        Directory.CreateDirectory(existing);
        File.WriteAllText(Path.Combine(existing, "keep"), "keep");

        Assert.ThrowsAny<Exception>(() => this.Repository!.Worktrees.Add("worktree-retry", existing));

        Assert.False(Path.Exists(Path.Combine(this.Repository!.CommonDirectory!, "worktrees", "worktree-retry")));
        Assert.True(File.Exists(Path.Combine(existing, "keep")));

        string path = this.RelativeToWorkdir("../worktree-retry");
        var wt = this.Repository.Worktrees.Add("worktree-retry", path,
            new GitWorktreeAddOptions { CheckoutExisting = true });

        wt.Validate();
        Assert.True(File.Exists(Path.Combine(path, "README")));
    }

    [Fact]
    public void InitSubmodule()
    {
        this.CleanupFixtureWorktree();

        // Sets up the second submodule fixture, with only the renames this test needs (the submodules' URLs aren't used)
        this.SetupFixtureWorktree(nameof(WorktreeTests), "submod2", "submod2_target");
        FileSystemRename(this.P("submod2", "sm_unchanged", ".gitted"), this.P("submod2", "sm_unchanged", ".git"));

        string path = Path.Combine(this.Repository!.WorkingDirectory!, "sm_unchanged");
        using var sm = GitRepository.Open(path);

        path = Path.Combine(this.Repository.WorkingDirectory!, "../worktree/");
        var worktree = sm.Worktrees.Add("repo-worktree", path);
        using var wt = GitRepository.OpenFromWorktree(worktree);

        Assert.Equal(Path.GetFullPath(path), wt.WorkingDirectory);
        Assert.Equal(sm.CommonDirectory, wt.CommonDirectory);
        Assert.Equal(sm.RepositoryPath + "worktrees/repo-worktree/", wt.RepositoryPath);
    }

    [Fact]
    public void Validate()
    {
        this.LookupFixtureWorktree().Validate();
    }

    [Fact]
    public void Name()
    {
        Assert.Equal(WorktreeRepo, this.LookupFixtureWorktree().Name);
    }

    [Fact]
    public void WorktreePath()
    {
        Assert.Equal(this.P(WorktreeRepo), this.LookupFixtureWorktree().WorktreePath);
    }

    [Fact]
    public void ValidateInvalidCommondir()
    {
        var wt = this.LookupFixtureWorktree();
        wt.CommonDirectoryPath = "/path/to/invalid/commondir";

        Assert.Throws<GitWorktreeException>(wt.Validate);
    }

    [Fact]
    public void ValidateInvalidGitdir()
    {
        var wt = this.LookupFixtureWorktree();
        wt.GitDirectoryPath = "/path/to/invalid/gitdir";

        Assert.Throws<GitWorktreeException>(wt.Validate);
    }

    [Fact]
    public void ValidateInvalidParent()
    {
        var wt = this.LookupFixtureWorktree();
        wt.ParentPath = "/path/to/invalid/parent";

        Assert.Throws<GitWorktreeException>(wt.Validate);
    }

    [Fact]
    public void LockWithReason()
    {
        var wt = this.LookupFixtureWorktree();

        Assert.False(wt.IsLocked());
        Assert.True(wt.Lock("because"));
        Assert.True(wt.IsLocked(out string? reason));
        Assert.Equal("because", reason);
        Assert.True(wt.Locked);
    }

    [Fact]
    public void LockWithoutReason()
    {
        var wt = this.LookupFixtureWorktree();

        Assert.False(wt.IsLocked());
        Assert.True(wt.Lock(null));
        Assert.True(wt.IsLocked(out string? reason));
        Assert.Empty(reason);
        Assert.True(wt.Locked);
    }

    [Fact]
    public void LockLockedWorktree()
    {
        // A second lock fails, and the first reason is kept
        var wt = this.LookupFixtureWorktree();

        Assert.True(wt.Lock("first"));
        Assert.False(wt.Lock("second"));
        Assert.True(wt.IsLocked(out string? reason));
        Assert.Equal("first", reason);
    }

    [Fact]
    public void UnlockUnlockedWorktree()
    {
        var wt = this.LookupFixtureWorktree();

        Assert.False(wt.IsLocked());
        Assert.False(wt.Unlock());
        Assert.False(wt.Locked);
    }

    [Fact]
    public void UnlockLockedWorktree()
    {
        var wt = this.LookupFixtureWorktree();

        Assert.True(wt.Lock(null));
        Assert.True(wt.IsLocked());
        Assert.True(wt.Unlock());
        Assert.False(wt.Locked);
    }

    [Fact]
    public void PruneWithoutOptsFails()
    {
        var wt = this.LookupFixtureWorktree();
        Assert.Throws<GitWorktreeException>(() => wt.Prune(GitWorktreePruneFlags.None));

        // Assert the repository is still valid
        using var repo = GitRepository.OpenFromWorktree(wt);
    }

    [Fact]
    public void PruneValid()
    {
        var wt = this.LookupFixtureWorktree();
        wt.Prune(GitWorktreePruneFlags.Valid);

        // Assert the repository is not valid anymore
        Assert.ThrowsAny<GitException>(() => GitRepository.OpenFromWorktree(wt));
    }

    [Fact]
    public void PruneLocked()
    {
        var wt = this.LookupFixtureWorktree();
        Assert.True(wt.Lock(null));

        Assert.Throws<GitWorktreeException>(() => wt.Prune(GitWorktreePruneFlags.Valid));

        // Assert the repository is still valid
        using (GitRepository.OpenFromWorktree(wt))
        {
        }

        wt.Prune(GitWorktreePruneFlags.Valid | GitWorktreePruneFlags.Locked);
    }

    [Fact]
    public void PruneGitdirOnly()
    {
        var wt = this.LookupFixtureWorktree();
        wt.Prune(GitWorktreePruneFlags.Valid);

        Assert.False(Path.Exists(wt.GitDirectoryPath));
        Assert.True(Path.Exists(wt.GitLinkPath));
    }

    [Fact]
    public void PruneWorktree()
    {
        var wt = this.LookupFixtureWorktree();
        wt.Prune(GitWorktreePruneFlags.Valid | GitWorktreePruneFlags.WorkingTree);

        Assert.False(Path.Exists(wt.GitDirectoryPath));
        Assert.False(Path.Exists(wt.GitLinkPath));
    }

    [Fact]
    public void ForeachWorktreeListsAllWorktrees()
    {
        int counter = 0;

        foreach (var worktree in this.Repository!.EnumerateWorktreesInternal())
        {
            switch (counter)
            {
                case 0:
                    Assert.Equal(this.Repository.RepositoryPath, worktree.RepositoryPath);
                    Assert.False(worktree.IsWorktree);
                    break;
                case 1:
                    Assert.Equal(this.Worktree!.RepositoryPath, worktree.RepositoryPath);
                    Assert.True(worktree.IsWorktree);
                    break;
                default:
                    Assert.Fail("more worktrees found than expected");
                    break;
            }

            counter++;
        }

        // Checks that the callback is called
        Assert.Equal(2, counter);
    }

    [Fact]
    public void ValidateInvalidWorktreedir()
    {
        var wt = this.LookupFixtureWorktree();

        FileSystemRename(this.P(WorktreeRepo), this.P("testrepo-worktree-tmp"));
        Assert.Throws<GitWorktreeException>(wt.Validate);
        FileSystemRename(this.P("testrepo-worktree-tmp"), this.P(WorktreeRepo));
    }

    [Fact]
    public void IsPrunableMissingRepo()
    {
        var wt = this.LookupFixtureWorktree();

        FileSystemRename(this.P(CommonRepo), this.P("testrepo-tmp"));
        // Not prunable, since the repository was moved
        Assert.False(wt.IsPrunable(GitWorktreePruneFlags.None));
        FileSystemRename(this.P("testrepo-tmp"), this.P(CommonRepo));
    }

    [Fact]
    public void LinkedWorktreeIsWorktree()
    {
        // Regression test: the worktree check used to be inverted
        Assert.False(this.Repository!.IsWorktree);
        Assert.True(this.Worktree!.IsWorktree);
        Assert.False(this.Worktree.IsBare);

        var worktree = GitWorktree.OpenFromRepository(this.Worktree);
        Assert.Equal(WorktreeRepo, worktree.Name);
        Assert.Equal(this.Repository.WorkingDirectory, worktree.ParentPath);
        Assert.Equal(this.P(WorktreeRepo), worktree.WorktreePath);
        worktree.Validate();
    }

    [Fact]
    public void LookupInvalidWorktreeDirectoryFails()
    {
        // Like a worktree lookup, a directory that isn't a worktree is an error, not "not found"
        Directory.CreateDirectory(Path.Combine(this.Repository!.RepositoryPath, "worktrees", "invalid"));

        Assert.Throws<GitWorktreeException>(() => this.Repository.Worktrees.Lookup("invalid"));
    }

    [Fact]
    public void RenamingABranchIgnoresInvalidWorktreeDirectories()
    {
        // An invalid directory in "worktrees/" used to fail the rename after the refdb had renamed the branch
        Directory.CreateDirectory(Path.Combine(this.Repository!.RepositoryPath, "worktrees", "invalid"));

        var branch = this.Repository.Branches.Lookup(WorktreeRepo, GitBranchType.Local)!;
        branch.Rename("refs/heads/testrepo-worktree-moved", false);

        using var repo = GitRepository.Open(this.P(WorktreeRepo));
        Assert.Equal("refs/heads/testrepo-worktree-moved", repo.References.Lookup("HEAD")!.SymbolicTarget);
    }

    [Theory]
    [InlineData("../escaped")]
    [InlineData("nested/name")]
    [InlineData("nested\\name")]
    [InlineData(".hidden")]
    [InlineData("..")]
    [InlineData("bad:name")]
    public void InvalidWorktreeNamesAreRejected(string name)
    {
        // The name must be a single path component, since it's joined to ".git/worktrees/" as it is
        string path = this.RelativeToWorkdir("../worktree-invalid-name");
        Assert.Throws<ArgumentException>(() => this.Repository!.Worktrees.Add(name, path));
        Assert.Throws<ArgumentException>(() => this.Repository!.Worktrees.Lookup(name));

        Assert.False(Path.Exists(path));
        Assert.False(Path.Exists(Path.Combine(this.Repository!.RepositoryPath, "escaped")));
    }

    [Fact]
    public void PruneWorktreeWithReadOnlyFiles()
    {
        // Read-only files don't stop the prune
        string readOnly = this.P(WorktreeRepo, "read-only.txt");
        File.WriteAllText(readOnly, "read-only");
        File.SetAttributes(readOnly, FileAttributes.ReadOnly);

        var wt = this.LookupFixtureWorktree();
        wt.Prune(GitWorktreePruneFlags.Valid | GitWorktreePruneFlags.WorkingTree);

        Assert.False(Path.Exists(this.P(WorktreeRepo)));
    }
}
