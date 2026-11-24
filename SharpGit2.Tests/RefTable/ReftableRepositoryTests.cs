using System.Collections.Concurrent;

using SharpGit2.Managed.ReferenceDB;
using SharpGit2.Managed.ReferenceDB.RefTable;

using static SharpGit2.Managed.Tests.RefTable.ReftableTestHelpers;

namespace SharpGit2.Managed.Tests.RefTable;

/// <summary>
/// Repositories using reftables: opening, initializing (with a reference database type) and worktrees with
/// their own stacks, checked against the git CLI.
/// </summary>
public class ReftableRepositoryTests : ReftableDirectoryTestBase
{
    private string Path(string name) => System.IO.Path.Combine(this.Directory, name);

    private static GitRepository Init(string path, bool bare = false, string? initialHead = "main") => GitRepository.InitRepository(path,
        new GitRepositoryInitOptions
        {
            Flags = GitRepositoryInitFlags.MakePath | (bare ? GitRepositoryInitFlags.Bare : 0),
            InitialHead = initialHead,
            ReferenceDatabaseType = GitReferenceDatabaseType.Reftable,
        });

    private static string GitOut(string directory, params string[] arguments) => Git(directory, arguments).TrimEnd('\n');

    #region Initialization

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InitCreatesAReftableRepository(bool bare)
    {
        string path = this.Path(bare ? "bare.git" : "work");
        string gitDir = bare ? path : System.IO.Path.Combine(path, ".git");

        using (var repository = Init(path, bare))
        {
            Assert.Equal(GitReferenceDatabaseType.Reftable, repository.ReferenceDatabaseType);
            Assert.IsType<GitReferenceDatabaseReftableBackend>(repository.ReferenceDatabase.Backend);
            Assert.Equal("refs/heads/main", repository.References.Lookup("HEAD").SymbolicTarget);
        }

        // The stub HEAD and refs/ that make it a git directory; HEAD itself is in the table
        Assert.Equal("ref: refs/heads/.invalid", File.ReadAllText(System.IO.Path.Combine(gitDir, "HEAD")));
        Assert.True(System.IO.Directory.Exists(System.IO.Path.Combine(gitDir, "refs")));
        Assert.True(File.Exists(System.IO.Path.Combine(gitDir, "reftable", "tables.list")));

        Assert.Equal("1", GitOut(path, "config", "core.repositoryformatversion"));
        Assert.Equal("reftable", GitOut(path, "config", "extensions.refStorage"));
        Assert.Equal("refs/heads/main", GitOut(path, "symbolic-ref", "HEAD"));
        Assert.Equal(0, RunGit(path, "refs", "verify").ExitCode);
    }

    [Fact]
    public void GitWorksInAnInitializedRepository()
    {
        string path = this.Path("work");

        using (Init(path))
        {
        }

        Git(path, "commit", "-q", "--allow-empty", "-m", "first");
        Git(path, "branch", "other");

        using var repository = GitRepository.Open(path);

        Assert.Equal(GitOut(path, "rev-parse", "HEAD"), repository.References.Lookup("refs/heads/main").DirectTarget.ToString());
        Assert.Equal(["refs/heads/main", "refs/heads/other"], repository.References.EnumerateReferenceNames());
    }

    [Fact]
    public void ReinitializingResetsHeadOnlyWhenAsked()
    {
        string path = this.Path("work");

        using (Init(path))
        {
        }

        // No new HEAD given: it stays
        using (GitRepository.InitRepository(path, new GitRepositoryInitOptions { ReferenceDatabaseType = GitReferenceDatabaseType.Reftable }))
        {
        }

        Assert.Equal("refs/heads/main", GitOut(path, "symbolic-ref", "HEAD"));

        using (Init(path, initialHead: "trunk"))
        {
        }

        Assert.Equal("refs/heads/trunk", GitOut(path, "symbolic-ref", "HEAD"));
    }

    [Fact]
    public void FilesRepositoryInitIsUnchanged()
    {
        string path = this.Path("files");

        using (var repository = GitRepository.InitRepository(path, new GitRepositoryInitOptions
        {
            Flags = GitRepositoryInitFlags.MakePath,
            InitialHead = "main",
        }))
        {
            Assert.Equal(GitReferenceDatabaseType.Files, repository.ReferenceDatabaseType);
        }

        Assert.Equal("ref: refs/heads/main\n", File.ReadAllText(System.IO.Path.Combine(path, ".git", "HEAD")));
        Assert.True(System.IO.Directory.Exists(System.IO.Path.Combine(path, ".git", "refs", "heads")));
        Assert.False(System.IO.Directory.Exists(System.IO.Path.Combine(path, ".git", "reftable")));
        Assert.Equal(1, RunGit(path, "config", "extensions.refStorage").ExitCode);
    }

    #endregion

    #region Concurrency

    [Fact]
    public void ConcurrentWritersFromSeparateRepositoryInstances()
    {
        var (main, first) = this.GitRepositoryWithCommits();
        var id = GitObjectID.Parse(first);
        const int Threads = 6, RefsPerThread = 15;
        var errors = new ConcurrentQueue<Exception>();

        // Each thread has its own repository and retries a held lock
        var threads = Enumerable.Range(0, Threads).Select(t => new Thread(() =>
        {
            try
            {
                using var repository = GitRepository.Open(main);

                for (int i = 0; i < RefsPerThread; i++)
                {
                    while (true)
                    {
                        try
                        {
                            repository.References.Create($"refs/heads/thread-{t:D3}-{i:D2}", in id, force: false);
                            break;
                        }
                        catch (GitReferenceLockedException)
                        {
                            // Locked by another writer
                        }
                    }

                    if (t == 0 && i == RefsPerThread / 2)
                    {
                        while (true)
                        {
                            try
                            {
                                repository.ReferenceDatabase.Compress();
                                break;
                            }
                            catch (GitReferenceLockedException)
                            {
                                // Locked
                            }
                            catch (GitReferenceModifiedException)
                            {
                                // The stack changed while compacting
                            }
                        }
                    }
                }
            }
            catch (Exception e)
            {
                errors.Enqueue(e);
            }
        })).ToList();

        threads.ForEach(thread => thread.Start());
        threads.ForEach(thread => thread.Join());

        Assert.Empty(errors);

        using (var repository = GitRepository.Open(main))
        {
            Assert.Equal(Threads * RefsPerThread, repository.References.EnumerateReferenceNames("refs/heads/thread-*").Count());
        }

        Assert.Equal(Threads * RefsPerThread, GitOut(main, "for-each-ref", "refs/heads/thread-*").Split('\n').Length);
        Assert.Equal(0, RunGit(main, "refs", "verify").ExitCode);
    }

    #endregion

    #region Worktrees

    private (string Main, string FirstCommit) GitRepositoryWithCommits()
    {
        string main = this.Path("main");

        Git(this.Directory, "init", "-q", "--ref-format=reftable", "-b", "main", main);
        Git(main, "commit", "-q", "--allow-empty", "-m", "first");
        Git(main, "commit", "-q", "--allow-empty", "-m", "second");

        return (main, GitOut(main, "rev-parse", "HEAD~1"));
    }

    [Fact]
    public void AddedWorktreeGetsItsOwnStack()
    {
        var (main, _) = this.GitRepositoryWithCommits();
        string worktreePath = this.Path("wt");

        using (var repository = GitRepository.Open(main))
        {
            repository.Worktrees.Add("wt", worktreePath);
        }

        string gitDir = System.IO.Path.Combine(main, ".git", "worktrees", "wt");

        Assert.Equal("ref: refs/heads/.invalid", File.ReadAllText(System.IO.Path.Combine(gitDir, "HEAD")));
        Assert.True(File.Exists(System.IO.Path.Combine(gitDir, "reftable", "tables.list")));

        // git sees the worktree's HEAD and the shared branch it made
        Assert.Equal("refs/heads/wt", GitOut(worktreePath, "symbolic-ref", "HEAD"));
        Assert.Equal(GitOut(main, "rev-parse", "main"), GitOut(main, "rev-parse", "refs/heads/wt"));
        Assert.Equal("refs/heads/main", GitOut(main, "symbolic-ref", "HEAD"));
        Assert.Equal(0, RunGit(worktreePath, "refs", "verify").ExitCode);
    }

    [Fact]
    public void PerWorktreeReferencesStayInTheWorktree()
    {
        var (main, first) = this.GitRepositoryWithCommits();
        string worktreePath = this.Path("wt");

        Git(main, "worktree", "add", "-q", worktreePath);

        using (var worktree = GitRepository.Open(worktreePath))
        {
            Assert.True(worktree.IsWorktree);
            Assert.Equal("refs/heads/wt", worktree.References.Lookup("HEAD").SymbolicTarget);

            worktree.References.Create("refs/bisect/bad", GitObjectID.Parse(first), force: false);
            worktree.References.Create("refs/heads/shared", GitObjectID.Parse(first), force: false);

            // A worktree lists the shared references and its own
            Assert.Contains("refs/bisect/bad", worktree.References.EnumerateReferenceNames());
            Assert.Contains("refs/heads/main", worktree.References.EnumerateReferenceNames());
        }

        Assert.Equal(first, GitOut(worktreePath, "rev-parse", "refs/bisect/bad"));
        Assert.Equal(first, GitOut(main, "rev-parse", "refs/heads/shared"));
        Assert.Equal(1, RunGit(main, "rev-parse", "--verify", "-q", "refs/bisect/bad").ExitCode);

        using var repository = GitRepository.Open(main);

        Assert.DoesNotContain("refs/bisect/bad", repository.References.EnumerateReferenceNames());
        Assert.False(repository.References.Exists("refs/bisect/bad"));
        Assert.Equal("refs/heads/main", repository.References.Lookup("HEAD").SymbolicTarget);
    }

    [Fact]
    public void RenamingABranchUpdatesTheWorktreeHead()
    {
        var (main, _) = this.GitRepositoryWithCommits();
        string worktreePath = this.Path("wt");

        Git(main, "worktree", "add", "-q", worktreePath);

        using (var repository = GitRepository.Open(main))
        {
            repository.References.Lookup("refs/heads/wt").Rename("refs/heads/moved", false, "rename");
        }

        Assert.Equal("refs/heads/moved", GitOut(worktreePath, "symbolic-ref", "HEAD"));
        Assert.Equal(1, RunGit(main, "rev-parse", "--verify", "-q", "refs/heads/wt").ExitCode);
    }

    #endregion
}
