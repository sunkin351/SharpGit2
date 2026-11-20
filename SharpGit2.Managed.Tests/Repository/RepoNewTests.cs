using SharpGit2.Managed.Config;
using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests.Repo;

/// <summary>
/// Repositories created without a git directory.
/// </summary>
public sealed class RepoNewTests : SharpGit2RepositoryTestBase
{
    [Fact]
    public void HasNothing()
    {
        using var repo = GitRepository.CreateInMemory(GitObjectIDType.SHA1);

        Assert.True(repo.IsBare);
        Assert.Null(repo.RepositoryPath);
        Assert.Null(repo.WorkingDirectory);
    }

    [Fact]
    public void IsBareUntilWorkdirSet()
    {
        using var repo = GitRepository.CreateInMemory(GitObjectIDType.SHA1);
        Assert.True(repo.IsBare);

        this.CreateSandbox(nameof(RepoNewTests), null);
        repo.SetWorkingDirectory(this.SandboxPath, false);

        Assert.False(repo.IsBare);
    }

    [Fact]
    public void Sha1()
    {
        using var repo = GitRepository.CreateInMemory(GitObjectIDType.SHA1);

        Assert.Equal(GitObjectIDType.SHA1, repo.ObjectIdType);
    }

    [Fact]
    public void Sha256()
    {
        using var repo = GitRepository.CreateInMemory(GitObjectIDType.SHA256);

        Assert.Equal(GitObjectIDType.SHA256, repo.ObjectIdType);
    }
}

/// <summary>
/// What a repository without a git directory has, and what it refuses.
/// </summary>
public sealed class InMemoryRepositoryTests : SharpGit2RepositoryTestBase
{
    [Fact]
    public void DefaultsToSha1()
    {
        using var repo = GitRepository.CreateInMemory();

        Assert.Equal(GitObjectIDType.SHA1, repo.ObjectIdType);
    }

    [Fact]
    public void HasNoObjectDatabaseOrIndexUntilSet()
    {
        using var repo = GitRepository.CreateInMemory();

        Assert.Throws<GitException>(() => repo.ObjectDatabase);
        Assert.Throws<GitException>(() => repo.Index);
    }

    [Fact]
    public void HasNoReferences()
    {
        using var repo = GitRepository.CreateInMemory();

        Assert.Empty(repo.References.EnumerateReferenceNames());
        Assert.False(repo.References.TryLookup("HEAD", out _));
        Assert.Throws<GitReferenceNotFoundException>(() => repo.GetHead()); // not found
        Assert.Equal(GitRepositoryState.None, repo.State);

        // Creating one needs its target in the object database first, then has nowhere to go
        var odb = new GitObjectDatabase(GitObjectIDType.SHA1);
        odb.AddBackend(GitObjectDatabase.MempackBackend(), 999);
        repo.SetObjectDatabase(odb, repositoryOwns: true);
        var id = repo.CreateBlob("target\n"u8);

        var e = Assert.Throws<GitReferenceException>(() => repo.References.Create("refs/heads/main", in id, false));
        Assert.Contains("no git directory", e.Message);
    }

    [Fact]
    public void RefusesWhatNeedsTheGitDirectory()
    {
        using var repo = GitRepository.CreateInMemory();

        Assert.Throws<GitException>(() => GitFetchHead.Read(repo));

        this.CreateSandbox(nameof(InMemoryRepositoryTests), null);
        Assert.Throws<GitException>(() => repo.SetWorkingDirectory(this.SandboxPath, true));
        Assert.False(File.Exists(Path.Combine(this.SandboxPath, ".git")));
        Assert.True(repo.IsBare);
    }

    // The documented use: an in-memory object database, objects written to and read from it
    [Fact]
    public void WorksWithAMempack()
    {
        using var repo = GitRepository.CreateInMemory();
        var odb = new GitObjectDatabase(GitObjectIDType.SHA1);
        var mempack = GitObjectDatabase.MempackBackend();
        odb.AddBackend(mempack, 999);
        repo.SetObjectDatabase(odb, repositoryOwns: true);
        repo.SetConfig(new GitConfig(), repositoryOwns: true);

        var blob = repo.CreateBlob("in memory\n"u8);
        var builder = new GitTree.Builder(repo);
        builder.Insert("file.txt", in blob, GitFileMode.Blob);
        var tree = repo.Objects.LookupTree(builder.Write());

        var signature = new GitSignature("Memory", "memory@example.com", DateTimeOffset.FromUnixTimeSeconds(1700000000));
        var commitId = repo.Commits.Create(signature, signature, "in memory\n", tree);

        var commit = repo.Objects.LookupCommit(in commitId);
        Assert.Equal(tree.Oid, commit.GetTree().Oid);
        Assert.Equal(3, mempack.ObjectCount);
    }

    // Wrapping an object database: the caller keeps or hands over the object database
    [Fact]
    public void WrapObjectDatabaseOwnership()
    {
        var kept = new GitObjectDatabase(GitObjectIDType.SHA256);
        kept.AddBackend(GitObjectDatabase.MempackBackend(), 999);
        using (var repo = GitRepository.WrapObjectDatabase(kept, repositoryOwns: false))
        {
            Assert.Equal(GitObjectIDType.SHA256, repo.ObjectIdType);
            Assert.Same(kept, repo.ObjectDatabase);
            Assert.Null(repo.RepositoryPath);
        }

        // Still usable after the repository is gone
        var id = kept.Write("kept\n"u8, GitObjectType.Blob);
        Assert.False(id.IsZero);
        kept.Dispose();

        using var other = GitRepository.CreateInMemory();
        var owned = new GitObjectDatabase(GitObjectIDType.SHA1);
        other.SetObjectDatabase(owned, repositoryOwns: true);
        Assert.Throws<ArgumentException>(() => GitRepository.WrapObjectDatabase(owned, repositoryOwns: false));
    }
}
