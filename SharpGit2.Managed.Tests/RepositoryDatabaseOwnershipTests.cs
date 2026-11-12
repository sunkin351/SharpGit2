using System.Collections.Immutable;

using SharpGit2.Managed.Config;
using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.ReferenceDB;

namespace SharpGit2.Managed.Tests;

/// <summary>
/// <see cref="GitRepository.SetObjectDatabase"/>, <see cref="GitRepository.SetReferenceDatabase"/> and
/// <see cref="GitRepository.SetConfig"/>: the repository disposes what it owns, never what the caller kept.
/// </summary>
public class RepositoryDatabaseOwnershipTests : SharpGit2RepositoryTestBase
{
    private static readonly GitObjectID FakeId = GitObjectID.Parse("1385f264afb75a56a5bec74243be9b367ba4ca08", GitObjectIDType.SHA1);

    private static GitRepository InMemoryRepository() => new(GitObjectIDType.SHA1);

    private static (GitObjectDatabase Database, FakeBackend Backend) FakeDatabase(GitObjectIDType type = GitObjectIDType.SHA1)
    {
        var backend = (FakeBackend)BuildFakeBackend([new KeyValuePair<GitObjectID, ImmutableArray<byte>>(FakeId, [])], false);
        var database = new GitObjectDatabase(type);

        database.AddBackend(backend, 0);

        return (database, backend);
    }

    // Adds an empty App level (a missing file) to a config that isn't disposed; enumerators don't check the config
    private static bool IsDisposed(GitConfig config)
    {
        try
        {
            config.AddFileOnDisk(Path.Combine(TemporaryDirectory, "no-such-config-file"), GitConfigLevel.App, null, force: true);
            return false;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
    }

    // Only for a reference database without a backend: setting none doesn't change it
    private static bool IsDisposed(GitReferenceDatabase referenceDatabase)
    {
        try
        {
            referenceDatabase.Backend = null;
            return false;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
    }

    #region Object database

    [Fact]
    public void OwnedObjectDatabaseIsDisposedWhenReplaced()
    {
        using var repo = InMemoryRepository();
        var (first, firstBackend) = FakeDatabase();
        var (second, secondBackend) = FakeDatabase();

        repo.SetObjectDatabase(first, repositoryOwns: true);
        repo.SetObjectDatabase(second, repositoryOwns: true);

        Assert.True(firstBackend.Disposed);
        Assert.False(secondBackend.Disposed);
        Assert.Same(second, repo.ObjectDatabase);
        Assert.True(repo.ObjectDatabase.Exists(in FakeId));
    }

    [Fact]
    public void OwnedObjectDatabaseIsDisposedWithTheRepository()
    {
        var repo = InMemoryRepository();
        var (database, backend) = FakeDatabase();

        repo.SetObjectDatabase(database, repositoryOwns: true);
        repo.Dispose();

        Assert.True(backend.Disposed);
    }

    [Fact]
    public void BorrowedObjectDatabaseIsNeverDisposed()
    {
        var repo = InMemoryRepository();
        var (first, firstBackend) = FakeDatabase();
        var (second, secondBackend) = FakeDatabase();

        repo.SetObjectDatabase(first, repositoryOwns: false);
        repo.SetObjectDatabase(second, repositoryOwns: false);
        repo.Dispose();

        Assert.False(firstBackend.Disposed);
        Assert.False(secondBackend.Disposed);

        // The caller's to dispose, and usable on its own
        Assert.True(first.Exists(in FakeId));
        first.Dispose();
        second.Dispose();
    }

    [Fact]
    public void SettingTheSameObjectDatabaseOnlyChangesOwnership()
    {
        var repo = InMemoryRepository();
        var (database, backend) = FakeDatabase();

        repo.SetObjectDatabase(database, repositoryOwns: false);
        repo.SetObjectDatabase(database, repositoryOwns: true);

        Assert.False(backend.Disposed);

        repo.Dispose();

        Assert.True(backend.Disposed);
    }

    [Fact]
    public void ObjectDatabaseOwnerIsSetAndCleared()
    {
        using var repo = InMemoryRepository();
        var (first, _) = FakeDatabase();
        var (second, _) = FakeDatabase();

        repo.SetObjectDatabase(first, repositoryOwns: false);
        Assert.Same(repo, first.Repository);

        repo.SetObjectDatabase(second, repositoryOwns: true);
        Assert.Null(first.Repository);
        Assert.Same(repo, second.Repository);

        // Released, so another repository may use it
        using var other = InMemoryRepository();
        other.SetObjectDatabase(first, repositoryOwns: true);
        Assert.Same(other, first.Repository);
    }

    [Fact]
    public void ObjectDatabaseOfAnotherRepositoryIsRejected()
    {
        using var repo = InMemoryRepository();
        using var other = InMemoryRepository();
        var (database, _) = FakeDatabase();

        other.SetObjectDatabase(database, repositoryOwns: true);

        Assert.Throws<ArgumentException>(() => repo.SetObjectDatabase(database, repositoryOwns: false));
        Assert.Same(other, database.Repository);
    }

    [Fact]
    public void ObjectDatabaseWithAnotherObjectIdTypeIsRejected()
    {
        using var repo = InMemoryRepository();
        var (database, backend) = FakeDatabase(GitObjectIDType.SHA256);

        Assert.Throws<ArgumentException>(() => repo.SetObjectDatabase(database, repositoryOwns: true));
        Assert.Null(database.Repository);

        database.Dispose();
        Assert.True(backend.Disposed);
    }

    [Fact]
    public void LazilyCreatedObjectDatabaseIsOwned()
    {
        this.InitSandbox(nameof(RepositoryDatabaseOwnershipTests), nameof(this.LazilyCreatedObjectDatabaseIsOwned), "testrepo.git");

        var lazy = this.Repository!.ObjectDatabase;
        var lazyBackend = (FakeBackend)BuildFakeBackend([], false);
        lazy.AddBackend(lazyBackend, 10);

        var (replacement, _) = FakeDatabase();
        this.Repository.SetObjectDatabase(replacement, repositoryOwns: true);

        Assert.True(lazyBackend.Disposed);
        Assert.Null(lazy.Repository);
    }

    #endregion

    #region Reference database

    [Fact]
    public void OwnedReferenceDatabaseIsDisposed()
    {
        var repo = InMemoryRepository();
        var first = new GitReferenceDatabase(repo);
        var second = new GitReferenceDatabase(repo);

        repo.SetReferenceDatabase(first, repositoryOwns: true);
        repo.SetReferenceDatabase(second, repositoryOwns: true);

        Assert.True(IsDisposed(first));
        Assert.False(IsDisposed(second));
        Assert.Same(second, repo.ReferenceDatabase);

        repo.Dispose();

        Assert.True(IsDisposed(second));
    }

    [Fact]
    public void BorrowedReferenceDatabaseIsNeverDisposed()
    {
        var repo = InMemoryRepository();
        var first = new GitReferenceDatabase(repo);
        var second = new GitReferenceDatabase(repo);

        repo.SetReferenceDatabase(first, repositoryOwns: false);
        repo.SetReferenceDatabase(second, repositoryOwns: false);
        repo.Dispose();

        Assert.False(IsDisposed(first));
        Assert.False(IsDisposed(second));

        first.Dispose();
        second.Dispose();
    }

    [Fact]
    public void ReferenceDatabaseOfAnotherRepositoryIsRejected()
    {
        using var repo = InMemoryRepository();
        using var other = InMemoryRepository();
        using var database = new GitReferenceDatabase(other);

        Assert.Throws<ArgumentException>(() => repo.SetReferenceDatabase(database, repositoryOwns: false));
    }

    #endregion

    #region Configuration

    [Fact]
    public void OwnedConfigIsDisposed()
    {
        var repo = InMemoryRepository();
        var first = new GitConfig();
        var second = new GitConfig();

        repo.SetConfig(first, repositoryOwns: true);
        repo.SetConfig(second, repositoryOwns: true);

        Assert.True(IsDisposed(first));
        Assert.False(IsDisposed(second));
        Assert.Same(second, repo.Config);

        repo.Dispose();

        Assert.True(IsDisposed(second));
    }

    [Fact]
    public void BorrowedConfigIsNeverDisposed()
    {
        var repo = InMemoryRepository();
        var first = new GitConfig();
        var second = new GitConfig();

        repo.SetConfig(first, repositoryOwns: false);
        repo.SetConfig(second, repositoryOwns: false);
        repo.Dispose();

        Assert.False(IsDisposed(first));
        Assert.False(IsDisposed(second));
        Assert.Null(first.ParentRepository);
        Assert.Null(second.ParentRepository);

        first.Dispose();
        second.Dispose();
    }

    [Fact]
    public void ConfigParentIsSetAndCleared()
    {
        using var repo = InMemoryRepository();
        using var first = new GitConfig();

        repo.SetConfig(first, repositoryOwns: false);
        Assert.Same(repo, first.ParentRepository);

        repo.SetConfig(new GitConfig(), repositoryOwns: true);
        Assert.Null(first.ParentRepository);
    }

    [Fact]
    public void ConfigOfAnotherRepositoryIsRejected()
    {
        using var repo = InMemoryRepository();
        using var other = InMemoryRepository();
        var config = new GitConfig();

        other.SetConfig(config, repositoryOwns: true);

        Assert.Throws<ArgumentException>(() => repo.SetConfig(config, repositoryOwns: false));
    }

    [Fact]
    public void LazilyLoadedConfigBelongsToTheRepository()
    {
        this.InitSandbox(nameof(RepositoryDatabaseOwnershipTests), nameof(this.LazilyLoadedConfigBelongsToTheRepository), "testrepo.git");

        var config = this.Repository!.Config;

        Assert.Same(this.Repository, config.ParentRepository);

        // Writing clears the repository's cached lookups (used to be a NotImplementedException once a parent was set)
        config.Set("sharpgit2.test", "value");
        Assert.Equal("value", config.GetString("sharpgit2.test"));
    }

    #endregion

    #region Argument and state checks

    [Fact]
    public void NullIsRejected()
    {
        using var repo = InMemoryRepository();

        Assert.Throws<ArgumentNullException>(() => repo.SetObjectDatabase(null!, repositoryOwns: true));
        Assert.Throws<ArgumentNullException>(() => repo.SetReferenceDatabase(null!, repositoryOwns: true));
        Assert.Throws<ArgumentNullException>(() => repo.SetConfig(null!, repositoryOwns: true));
    }

    [Fact]
    public void DisposedRepositoryIsRejected()
    {
        var repo = InMemoryRepository();
        var (database, _) = FakeDatabase();
        var referenceDatabase = new GitReferenceDatabase(repo);
        using var config = new GitConfig();

        repo.Dispose();

        Assert.Throws<ObjectDisposedException>(() => repo.SetObjectDatabase(database, repositoryOwns: true));
        Assert.Throws<ObjectDisposedException>(() => repo.SetReferenceDatabase(referenceDatabase, repositoryOwns: true));
        Assert.Throws<ObjectDisposedException>(() => repo.SetConfig(config, repositoryOwns: true));

        database.Dispose();
        referenceDatabase.Dispose();
    }

    #endregion
}
