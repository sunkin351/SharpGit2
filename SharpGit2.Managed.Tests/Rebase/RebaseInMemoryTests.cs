using SharpGit2.Managed.Index;
using SharpGit2.Managed.Rebase;

namespace SharpGit2.Managed.Tests.Rebase;

/// <summary>
/// In-memory rebases, plus tests of further behaviour.
/// </summary>
public class RebaseInMemoryTests : RebaseTestBase
{
    private static GitRebaseOptions InMemory => new() { InMemory = true };

    [Fact]
    public void NotInRebaseState()
    {
        this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/master"), null, InMemory);

        Assert.Equal(GitRepositoryState.None, this.Repo.State);
    }

    [Fact]
    public void CanResolveConflicts()
    {
        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/asparagus"), this.FromRef("refs/heads/master"), null, InMemory);

        Assert.True(rebase.Next(out var operation));

        Assert.Equal(GitRebaseOperationType.Pick, operation.Type);
        Assert.Equal(Id("33f915f9e4dbd9f4b24430e48731a59b45b15500"), operation.Id);

        // The working directory and the repository index are untouched
        Assert.False(this.Repo.Index.HasConflicts());
        Assert.Empty(this.Repo.GetStatus());

        // The index the rebase returns does have conflicts
        var rebaseIndex = rebase.InMemoryIndex;
        Assert.True(rebaseIndex.HasConflicts());

        var e = Assert.Throws<GitUnmergedException>(() => rebase.Commit(Signature));
        Assert.Equal("conflicts have not been resolved", e.Message);

        // The in-memory index can be used to resolve the conflict
        var resolution = new GitIndexEntry
        {
            Path = "asparagus.txt",
            Mode = (uint)GitFileMode.Blob,
            Id = Id("414dfc71ead79c07acd4ea47fecf91f289afc4b9"),
        };

        Assert.True(rebaseIndex.RemoveConflict("asparagus.txt"));
        rebaseIndex.Add(in resolution);

        // Then a commit is created for the resolved operation
        var commitId = rebase.Commit(Signature);

        Assert.Equal(Id("db7af47222181e548810da2ab5fec0e9357c5637"), commitId);
    }

    [Fact]
    public void NoCommonAncestor()
    {
        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/barley"), this.FromRef("refs/heads/master"), null, InMemory);

        GitObjectID commitId = default;

        for (int i = 0; i < 5; i++)
        {
            Assert.True(rebase.Next(out _));
            commitId = rebase.Commit(Signature);
        }

        rebase.Finish(Signature);

        Assert.Equal(Id("71e7ee8d4fe7d8bf0d107355197e0a953dfdb7f3"), commitId);
    }

    [Fact]
    public void WithDirectories()
    {
        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/deep_gravy"), this.FromRef("refs/heads/veal"), null, InMemory);

        Assert.True(rebase.Next(out _));
        rebase.Commit(Signature);

        Assert.True(rebase.Next(out _));
        var commitId = rebase.Commit(Signature);

        Assert.False(rebase.Next(out _));

        Assert.Equal(Id("a4d6d9c3d57308fd8e320cf2525bae8f1adafa57"), this.LookupCommit(in commitId).GetTree().ObjectID);
    }

    // Asking for the in-memory index before the first Next throws
    [Fact]
    public void InMemoryIndexBeforeNextThrows()
    {
        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/master"), null, InMemory);

        Assert.Throws<InvalidOperationException>(() => rebase.InMemoryIndex);
    }

    // Asking for the in-memory index before the first Next throws
    [Fact]
    public void InMemoryIndexOfAMergeRebaseThrows()
    {
        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/master"), null);

        Assert.True(rebase.Next(out _));

        Assert.Throws<InvalidOperationException>(() => rebase.InMemoryIndex);
    }

    // Committing before the first Next throws
    [Fact]
    public void CommitBeforeNextThrows()
    {
        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/master"), null, InMemory);

        Assert.Throws<InvalidOperationException>(() => rebase.Commit(Signature));
    }

    // Each Next refills the same index object
    [Fact]
    public void InMemoryIndexIsTheSameObject()
    {
        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/master"), null, InMemory);

        Assert.True(rebase.Next(out _));
        var index = rebase.InMemoryIndex;
        var firstTree = index.WriteTree(this.Repo);
        rebase.Commit(Signature);

        Assert.True(rebase.Next(out _));
        Assert.Same(index, rebase.InMemoryIndex);
        Assert.NotEqual(firstTree, index.WriteTree(this.Repo));
    }

    [Fact]
    public void LeavesTheRepositoryAlone()
    {
        File.WriteAllText(this.WorkdirPath("asparagus.txt"), "Unstaged change");

        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/master"), null, InMemory);

        var commitId = CommitAll(rebase);
        rebase.Finish(Signature);

        // The same commits as the merge rebase
        Assert.Equal(Id("9cf383c0a125d89e742c5dec58ed277dd07588b3"), commitId);

        Assert.Equal("refs/heads/master", this.Repo.References.Lookup("HEAD").SymbolicTarget);
        Assert.Equal(Id("b146bd7608eac53d9bf9e1a6963543588b555c64"), this.Repo.References.Lookup("refs/heads/beef").DirectTarget);
        Assert.Equal(GitRepositoryState.None, this.Repo.State);
        Assert.Equal("Unstaged change", File.ReadAllText(this.WorkdirPath("asparagus.txt")));
    }

    [Fact]
    public void WorksInABareRepository()
    {
        using var bare = GitRepository.Open(this.Repo.RepositoryPath, GitRepositoryOpenFlags.Bare);

        var rebase = bare.InitRebase(
            bare.GetAnnotatedCommit(Id("b146bd7608eac53d9bf9e1a6963543588b555c64")),
            bare.GetAnnotatedCommit(Id("efad0b11c47cb2f0220cbd6f5b0f93bb99064b00")),
            null,
            InMemory);

        GitObjectID commitId = default;

        while (rebase.Next(out _))
        {
            commitId = rebase.Commit(Signature);
        }

        Assert.Equal(Id("9cf383c0a125d89e742c5dec58ed277dd07588b3"), commitId);
    }

    [Fact]
    public void AlreadyAppliedCommitsCanBeSkipped()
    {
        var rebase = this.Repo.InitRebase(this.FromRef("refs/heads/beef"), this.FromRef("refs/heads/green_pea"), null, InMemory);

        Assert.True(rebase.Next(out _));
        Assert.Throws<GitAppliedException>(() => rebase.Commit(Signature));

        Assert.True(rebase.Next(out _));
        Assert.Equal(Id("2ac4fb7b74c1287f6c792acad759e1ec01e18dae"), rebase.Commit(Signature));
    }
}
