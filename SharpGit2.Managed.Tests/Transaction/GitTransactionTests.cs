using SharpGit2.Managed.Config;
using SharpGit2.Managed.Transaction;

namespace SharpGit2.Managed.Tests.Transaction;

/// <summary>
/// Tests of reference transactions. Disposing a transaction without committing it rolls it back.
/// </summary>
public class GitTransactionTests : SharpGit2RepositoryTestBase
{
    // Differs from what refs/heads/master points at in the test repository.
    private const string NewId = "be3563ae3f795b2b4353bcce3a527ad0a4f7f644";

    private static GitObjectID Oid(string hex) => GitObjectID.Parse(hex, GitObjectIDType.SHA1);

    public GitTransactionTests()
    {
        this.InitSandbox(nameof(GitTransactionTests), null, "testrepo.git");
    }

    private GitReference? Lookup(string name) => this.Repository!.References.Lookup(name);

    [Fact(DisplayName = "Transaction: a single direct reference is updated on commit")]
    public void SingleRefOid()
    {
        var id = Oid(NewId);

        using var tx = new GitTransaction(this.Repository!);
        tx.LockRef("refs/heads/master");
        tx.SetTarget("refs/heads/master", in id, null, null);
        tx.Commit();

        Assert.Equal(id, this.Lookup("refs/heads/master")!.DirectTarget);
    }

    [Fact(DisplayName = "Transaction: a single symbolic reference is updated on commit")]
    public void SingleRefSymbolic()
    {
        using var tx = new GitTransaction(this.Repository!);
        tx.LockRef("HEAD");
        tx.SetSymbolicTarget("HEAD", "refs/heads/foo", null, null);
        tx.Commit();

        Assert.Equal("refs/heads/foo", this.Lookup("HEAD")!.SymbolicTarget);
    }

    [Fact(DisplayName = "Transaction: direct and symbolic updates can be mixed")]
    public void MixedTypes()
    {
        var id = Oid(NewId);

        using var tx = new GitTransaction(this.Repository!);
        tx.LockRef("refs/heads/master");
        tx.LockRef("HEAD");
        tx.SetSymbolicTarget("refs/heads/master", "refs/heads/foo", null, null);
        tx.SetTarget("HEAD", in id, null, null);
        tx.Commit();

        Assert.Equal("refs/heads/foo", this.Lookup("refs/heads/master")!.SymbolicTarget);
        Assert.Equal(id, this.Lookup("HEAD")!.DirectTarget);
    }

    [Fact(DisplayName = "Transaction: a reference can be deleted without a signature")]
    public void SingleRefDelete()
    {
        using var tx = new GitTransaction(this.Repository!);
        tx.LockRef("refs/heads/master");
        tx.Remove("refs/heads/master");
        tx.Commit();

        Assert.False(this.Repository!.ReferenceExists("refs/heads/master"));
    }

    [Fact(DisplayName = "Transaction: a reference can be created")]
    public void SingleCreate()
    {
        const string name = "refs/heads/new-branch";
        var id = Oid(NewId);

        Assert.False(this.Repository!.ReferenceExists(name));

        using var tx = new GitTransaction(this.Repository!);
        tx.LockRef(name);
        tx.SetTarget(name, in id, null, null);
        tx.Commit();

        Assert.Equal(id, this.Lookup(name)!.DirectTarget);
    }

    [Fact(DisplayName = "Transaction: setting a reference that was not locked fails")]
    public void UnlockedSet()
    {
        var id = Oid(NewId);

        using var tx = new GitTransaction(this.Repository!);
        tx.LockRef("refs/heads/master");

        Assert.Throws<ArgumentException>(() => tx.SetTarget("refs/heads/foo", in id, null, null));

        tx.Commit();
    }

    [Fact(DisplayName = "Transaction: locking a reference that another transaction holds fails")]
    public void ErrorOnLockingLockedRef()
    {
        using var other = GitRepository.Open(this.SandboxPath);
        using var holder = new GitTransaction(other);
        holder.LockRef("refs/heads/master");

        var id = Oid(NewId);

        using var tx = new GitTransaction(this.Repository!);

        Assert.Throws<GitReferenceLockedException>(() => tx.LockRef("refs/heads/master"));
        Assert.Throws<ArgumentException>(() => tx.SetTarget("refs/heads/master", in id, null, null));
    }

    [Fact(DisplayName = "Transaction: committing releases the lock on an unmodified reference")]
    public void CommitUnlocksUnmodifiedRef()
    {
        using (var second = new GitTransaction(this.Repository!))
        {
            second.LockRef("refs/heads/master");
            second.Commit();

            // Committing released the lock on the unmodified reference, even though `second` is not disposed yet.
            using var tx = new GitTransaction(this.Repository!);
            tx.LockRef("refs/heads/master");
        }
    }

    [Fact(DisplayName = "Transaction: disposing releases the lock on an unmodified reference")]
    public void DisposeUnlocksUnmodifiedRef()
    {
        var second = new GitTransaction(this.Repository!);
        second.LockRef("refs/heads/master");
        second.Dispose();

        using var tx = new GitTransaction(this.Repository!);
        tx.LockRef("refs/heads/master");
    }

    [Fact(DisplayName = "Transaction: disposing without committing rolls the changes back")]
    public void DisposeRollsBack()
    {
        var before = this.Lookup("refs/heads/master")!.DirectTarget;
        var id = Oid(NewId);
        Assert.NotEqual(before, id);

        using (var tx = new GitTransaction(this.Repository!))
        {
            tx.LockRef("refs/heads/master");
            tx.LockRef("refs/heads/created");
            tx.SetTarget("refs/heads/master", in id, null, null);
            tx.SetTarget("refs/heads/created", in id, null, null);
        }

        Assert.Equal(before, this.Lookup("refs/heads/master")!.DirectTarget);
        Assert.False(this.Repository!.ReferenceExists("refs/heads/created"));

        // Everything was unlocked again.
        using var again = new GitTransaction(this.Repository!);
        again.LockRef("refs/heads/master");
        again.LockRef("refs/heads/created");
    }

    [Fact(DisplayName = "Transaction: an exception inside a using block does not write the changes")]
    public void ExceptionDoesNotCommit()
    {
        var before = this.Lookup("refs/heads/master")!.DirectTarget;
        var id = Oid(NewId);

        var repository = this.Repository!;

        Assert.Throws<InvalidOperationException>((Action)(() =>
        {
            using var tx = new GitTransaction(repository);
            tx.LockRef("refs/heads/master");
            tx.SetTarget("refs/heads/master", in id, null, null);

            throw new InvalidOperationException();
        }));

        Assert.Equal(before, this.Lookup("refs/heads/master")!.DirectTarget);
    }

    [Fact(DisplayName = "Transaction: disposing after committing, or twice, is harmless")]
    public void DisposeAfterCommit()
    {
        var id = Oid(NewId);

        var tx = new GitTransaction(this.Repository!);
        tx.LockRef("refs/heads/master");
        tx.SetTarget("refs/heads/master", in id, null, null);
        tx.Commit();
        tx.Dispose();
        tx.Dispose();

        Assert.Equal(id, this.Lookup("refs/heads/master")!.DirectTarget);
        Assert.Throws<InvalidOperationException>(() => tx.LockRef("refs/heads/other"));
    }

    // ---- Config transactions ----

    private string CreateConfigFile()
    {
        string path = Path.Combine(Path.GetTempPath(), "sharpgit2-config-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(path, "[section]\n\tname = value\n");
        return path;
    }

    [Fact(DisplayName = "Config transaction: changes made while locked are written on commit")]
    public void ConfigLockAndCommit()
    {
        string path = this.CreateConfigFile();

        try
        {
            using var config = GitConfig.OpenOnDisk(path);

            var tx = config.Lock();
            config.Set("section.name", "other value");
            config.Set("section2.name3", "more value");

            // The file is untouched until the transaction commits.
            using (var reader = GitConfig.OpenOnDisk(path))
            {
                Assert.Equal("value", reader.GetString("section.name"));
                Assert.Null(reader.GetString("section2.name3"));
            }

            tx.Commit();
            tx.Dispose();

            Assert.Equal("other value", config.GetString("section.name"));
            Assert.Equal("more value", config.GetString("section2.name3"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact(DisplayName = "Config transaction: disposing without committing discards the changes")]
    public void ConfigLockAndDispose()
    {
        string path = this.CreateConfigFile();

        try
        {
            using var config = GitConfig.OpenOnDisk(path);

            using (config.Lock())
            {
                config.Set("section.name", "other value");
                config.Set("section2.name3", "more value");
            }

            Assert.Equal("value", config.GetString("section.name"));
            Assert.Null(config.GetString("section2.name3"));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
