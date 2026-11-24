using SharpGit2.Managed.ReferenceDB;
using SharpGit2.Managed.ReferenceDB.RefTable;
using SharpGit2.Managed.Tests.Config;
using SharpGit2.Managed.Transaction;

using static SharpGit2.Managed.Tests.RefTable.ReftableTestHelpers;

namespace SharpGit2.Managed.Tests.RefTable;

/// <summary>
/// The reftable reference backend and its git-style transactions, checked against the git CLI.
/// </summary>
public class ReftableBackendTests : ReftableDirectoryTestBase
{
    private const string Branch = "refs/heads/main";

    private readonly string repositoryPath;
    private readonly GitRepository repository;
    private readonly string first;
    private readonly string second;

    public ReftableBackendTests()
    {
        this.repositoryPath = Path.Combine(this.Directory, "repo");

        Git(this.Directory, "init", "-q", "--ref-format=reftable", "-b", "main", this.repositoryPath);
        Git(this.repositoryPath, "config", "user.name", "Re Ftable");
        Git(this.repositoryPath, "config", "user.email", "reftable@example.com");
        this.Commit("first", "1700000000 -0130");
        this.Commit("second", "1700000100 +0545");
        Git(this.repositoryPath, "tag", "-a", "v1", "-m", "a tag");
        Git(this.repositoryPath, "branch", "side", "HEAD~1");

        this.first = Git(this.repositoryPath, "rev-parse", "HEAD~1").Trim();
        this.second = Git(this.repositoryPath, "rev-parse", "HEAD").Trim();

        this.repository = GitRepository.Open(this.repositoryPath);
        Assert.IsType<GitReferenceDatabaseReftableBackend>(this.repository.ReferenceDatabase.Backend);
    }

    protected override void DisposeResources() => this.repository.Dispose();

    private void Commit(string message, string date) => Assert.Equal(0, RunGitWithEnvironment(this.repositoryPath,
        new Dictionary<string, string> { ["GIT_COMMITTER_DATE"] = date, ["GIT_AUTHOR_DATE"] = date },
        "commit", "-q", "--allow-empty", "-m", message).ExitCode);

    private static GitObjectID Oid(string hex) => GitObjectID.Parse(hex, GitObjectIDType.SHA1);

    private string GitOutput(params string[] arguments) => Git(this.repositoryPath, arguments).TrimEnd('\n');

    private ReftableStack OpenStack() => ReftableStack.Open(Path.Combine(this.repositoryPath, ".git", "reftable"),
        new ReftableStackOptions { SuppressDeletions = true });

    private void AssertGitAgrees()
    {
        Assert.Equal(0, RunGit(this.repositoryPath, "refs", "verify").ExitCode);

        var ours = this.repository.References.EnumerateReferences().Select(r => $"{r.ReferenceName} {(r.ReferenceType == GitReferenceType.Direct ? r.DirectTarget.ToString() : r.SymbolicTarget)}");
        var theirs = this.GitOutput("for-each-ref", "--format=%(refname) %(if)%(symref)%(then)%(symref)%(else)%(objectname)%(end)")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(theirs, ours);
    }

    #region Reading

    [Fact]
    public void GitReferencesAreRead()
    {
        var head = this.repository.References.Lookup("HEAD");

        Assert.Equal(GitReferenceType.Symbolic, head.ReferenceType);
        Assert.Equal(Branch, head.SymbolicTarget);
        Assert.Equal(Oid(this.second), this.repository.References.Lookup(Branch).DirectTarget);
        Assert.True(this.repository.References.Exists("refs/heads/side"));
        Assert.False(this.repository.References.Exists("refs/heads/missing"));
        Assert.False(this.repository.References.TryLookup("refs/heads/missing", out _));

        // The tag's peeled value comes from the table
        var tag = this.repository.References.Lookup("refs/tags/v1");
        Assert.Equal(Oid(this.second), tag.peel);

        this.AssertGitAgrees();
    }

    [Theory]
    [InlineData("refs/heads/*", new[] { "refs/heads/main", "refs/heads/side" })]
    [InlineData("refs/tags/*", new[] { "refs/tags/v1" })]

    // As in the files backend: with a '/' before the wildcard, the glob is matched as is
    [InlineData("tags/*", new string[0])]
    [InlineData("refs/*/s*", new[] { "refs/heads/side" })]
    [InlineData("*", new[] { "refs/heads/main", "refs/heads/side", "refs/tags/v1" })]
    public void GlobsSelectReferences(string glob, string[] expected)
    {
        Assert.Equal(expected, this.repository.References.EnumerateReferenceNames(glob));
    }

    [Fact]
    public void ReflogsOfGitAreRead()
    {
        var log = this.repository.ReferenceLogs.Read(Branch);

        Assert.Equal(2, log.Count);
        Assert.Equal("commit (initial): first", log[1].Message);
        Assert.Equal("commit: second", log[0].Message);
        Assert.Equal(Oid(this.first), log[0].OldId);
        Assert.Equal(Oid(this.second), log[0].NewId);

        // git stores -0130 as -130; that is an offset of -90 minutes
        Assert.Equal(TimeSpan.FromMinutes(-90), log[1].Committer.When.Offset);
        Assert.Equal(TimeSpan.FromMinutes(345), log[0].Committer.When.Offset);
        Assert.Equal(1700000100, log[0].Committer.When.ToUnixTimeSeconds());
        Assert.Equal("C O Mitter", log[0].Committer.Name);

        Assert.True(this.repository.References.HasLog(Branch));
        Assert.False(this.repository.References.HasLog("refs/tags/v1"));
    }

    #endregion

    #region Writing

    [Fact]
    public void CreatedReferenceIsSeenByGit()
    {
        this.repository.References.Create("refs/heads/created", Oid(this.first), force: false, "created here");

        Assert.Equal(this.first, this.GitOutput("rev-parse", "refs/heads/created"));
        Assert.Equal($"{this.first} created here Re Ftable <reftable@example.com>",
            this.GitOutput("reflog", "show", "--format=%H %gs %gn <%ge>", "refs/heads/created"));
        this.AssertGitAgrees();
    }

    [Fact]
    public void ReflogTimeZoneIsWrittenTheWayGitReadsIt()
    {
        var signature = new GitSignature("Zone Person", "zone@example.com", new DateTimeOffset(2024, 1, 2, 3, 4, 5, TimeSpan.FromMinutes(-150)));

        this.repository.ReferenceDatabase.Write(GitReference.Create("refs/heads/zoned", Oid(this.first), null), false, signature, "zoned");

        string selector = this.GitOutput("reflog", "show", "--format=%gd", "--date=raw", "refs/heads/zoned");

        Assert.EndsWith($"@{{{signature.When.ToUnixTimeSeconds()} -0230}}", selector);
    }

    [Fact]
    public void AnnotatedTagIsStoredWithItsPeeledValue()
    {
        string tagObject = this.GitOutput("rev-parse", "refs/tags/v1");

        this.repository.References.Create("refs/tags/copy", Oid(tagObject), force: false);

        using var stack = this.OpenStack();
        Assert.True(stack.TryReadRef("refs/tags/copy", out var record));
        Assert.Equal(ReftableRefValueType.Val2, record.Kind);
        Assert.Equal(Oid(this.second), record.TargetValue);
        Assert.Equal(this.second, this.GitOutput("for-each-ref", "--format=%(*objectname)", "refs/tags/copy"));
    }

    [Fact]
    public void BranchUpdateAlsoLogsToHead()
    {
        this.repository.References.Lookup(Branch).SetTarget(Oid(this.first), "reset to first");

        Assert.Equal($"{this.first} reset to first", this.GitOutput("reflog", "show", "-1", "--format=%H %gs", "HEAD"));
        Assert.Equal($"{this.first} reset to first", this.GitOutput("reflog", "show", "-1", "--format=%H %gs", Branch));
    }

    [Fact]
    public void NoOpWriteAddsNoReflogEntry()
    {
        int before = this.repository.ReferenceLogs.Read(Branch).Count;

        this.repository.References.Create(Branch, Oid(this.second), force: true, "nothing changes");

        Assert.Equal(before, this.repository.ReferenceLogs.Read(Branch).Count);
    }

    [Fact]
    public void ExistingReferenceNeedsForce()
    {
        Assert.Throws<GitExistsException>(() => this.repository.References.Create("refs/heads/side", Oid(this.second), force: false));

        this.repository.References.Create("refs/heads/side", Oid(this.second), force: true);
        Assert.Equal(this.second, this.GitOutput("rev-parse", "refs/heads/side"));
    }

    [Fact]
    public void HierarchyConflictsAreRejected()
    {
        // Below an existing reference, and above one (the latter fails with GitDirectoryException)
        Assert.Throws<GitReferenceException>(() => this.repository.References.Create("refs/heads/main/below", Oid(this.second), force: true));
        Assert.Throws<GitDirectoryException>(() => this.repository.References.Create("refs/heads", Oid(this.second), force: true));

        Assert.Equal(1, RunGit(this.repositoryPath, "rev-parse", "--verify", "-q", "refs/heads/main/below").ExitCode);
    }

    [Fact]
    public void OldValueMustMatch()
    {
        Assert.Throws<GitReferenceModifiedException>(() =>
            this.repository.References.CreateMatching(Branch, Oid(this.first), true, Oid(this.first)));

        this.repository.References.CreateMatching(Branch, Oid(this.first), true, Oid(this.second));
        Assert.Equal(this.first, this.GitOutput("rev-parse", Branch));

        // A zero ID expects the reference not to exist
        this.repository.References.CreateMatching("refs/heads/fresh", Oid(this.first), false, new GitObjectID(GitObjectIDType.SHA1));
        Assert.Throws<GitReferenceModifiedException>(() =>
            this.repository.References.CreateMatching("refs/heads/fresh", Oid(this.second), true, new GitObjectID(GitObjectIDType.SHA1)));
    }

    [Fact]
    public void DeleteRemovesTheReferenceAndItsReflog()
    {
        this.repository.References.Remove("refs/heads/side");

        Assert.False(this.repository.References.Exists("refs/heads/side"));
        Assert.False(this.repository.References.HasLog("refs/heads/side"));
        Assert.Equal(1, RunGit(this.repositoryPath, "reflog", "exists", "refs/heads/side").ExitCode);
        this.AssertGitAgrees();
    }

    [Fact]
    public void RenameMovesTheReflog()
    {
        var renamed = this.repository.References.Lookup("refs/heads/side").Rename("refs/heads/renamed", false, "renamed it");

        Assert.Equal("refs/heads/renamed", renamed.ReferenceName);
        Assert.False(this.repository.References.Exists("refs/heads/side"));

        var log = this.GitOutput("reflog", "show", "--format=%gs", "refs/heads/renamed").Split('\n');
        Assert.Equal("renamed it", log[0]);
        Assert.Equal("branch: Created from HEAD~1", log[^1]);
        this.AssertGitAgrees();
    }

    [Fact]
    public void RenameOntoAnExistingReferenceNeedsForce()
    {
        Assert.Throws<GitExistsException>(() => this.repository.References.Lookup("refs/heads/side").Rename(Branch, false));
    }

    [Fact]
    public void SymbolicHeadCanBeRepointed()
    {
        this.repository.References.Create("HEAD", "refs/heads/side", force: true, "checkout side");

        Assert.Equal("refs/heads/side", this.GitOutput("symbolic-ref", "HEAD"));
        Assert.Equal($"{this.first} checkout side", this.GitOutput("reflog", "show", "-1", "--format=%H %gs", "HEAD"));
    }

    #endregion

    #region Reflogs

    [Fact]
    public void EnsureLogCreatesAnEmptyReflog()
    {
        Assert.False(this.repository.References.HasLog("refs/tags/v1"));

        this.repository.References.EnsureLog("refs/tags/v1");

        Assert.True(this.repository.References.HasLog("refs/tags/v1"));
        Assert.Empty(this.repository.ReferenceLogs.Read("refs/tags/v1"));
        Assert.Equal(0, RunGit(this.repositoryPath, "reflog", "exists", "refs/tags/v1").ExitCode);
    }

    [Fact]
    public void ReflogIsRewritten()
    {
        var log = this.repository.ReferenceLogs.Read(Branch);

        log.Drop(log.Count - 1, false);
        log.Append(Oid(this.first), new GitSignature("Some One", "some@one.example", DateTimeOffset.FromUnixTimeSeconds(1700000200)), "appended");
        log.Write();

        Assert.Equal(["appended", "commit: second"], this.GitOutput("reflog", "show", "--format=%gs", Branch).Split('\n'));
        Assert.Equal(2, this.repository.ReferenceLogs.Read(Branch).Count);
    }

    [Fact]
    public void ReflogDeleteAndRenameOfMissingReflogsAreNoOps()
    {
        var backend = this.repository.ReferenceDatabase.Backend!;

        backend.ReflogDelete("refs/heads/none");
        backend.ReflogRename("refs/heads/none", "refs/heads/other");

        Assert.False(this.repository.References.HasLog("refs/heads/other"));
    }

    #endregion

    #region Maintenance

    [Fact]
    public void CompressLeavesOneTable()
    {
        for (int i = 0; i < 5; i++)
        {
            this.repository.References.Create($"refs/heads/b{i}", Oid(this.first), force: false);
        }

        this.repository.ReferenceDatabase.Compress();

        using var stack = this.OpenStack();
        Assert.Single(stack.Tables);
        this.AssertGitAgrees();
    }

    [Fact]
    public void InitializeWritesHeadOnlyWhenForcedOrMissing()
    {
        var backend = this.repository.ReferenceDatabase.Backend!;

        backend.Initialize("refs/heads/other", 0, 0);
        Assert.Equal(Branch, this.GitOutput("symbolic-ref", "HEAD"));

        // Writes use update index 1, which fails on a stack with tables
        backend.Initialize("refs/heads/other", 0, ReferenceDatabaseBackendInitFlags.ForceHead);
        Assert.Equal("refs/heads/other", this.GitOutput("symbolic-ref", "HEAD"));
    }

    #endregion

    #region Transactions

    [Fact]
    public void TransactionWritesOneTable()
    {
        using (var stack = this.OpenStack())
        {
            stack.CompactAll();
        }

        using (var tx = new GitTransaction(this.repository))
        {
            tx.LockRef(Branch);
            tx.LockRef("refs/heads/side");
            tx.LockRef("refs/heads/new");
            tx.LockRef("HEAD");

            tx.SetTarget(Branch, Oid(this.first), null, "moved");
            tx.Remove("refs/heads/side");
            tx.SetTarget("refs/heads/new", Oid(this.second), null, "made");
            tx.Commit();
        }

        // All three updates at one update index, the newest (auto-compaction may have merged the table since); HEAD was
        // locked but left alone
        using var after = ReftableStack.Open(Path.Combine(this.repositoryPath, ".git", "reftable"));
        Assert.True(after.TryReadRef(Branch, out var moved));
        Assert.True(after.TryReadRef("refs/heads/new", out var made));

        // Compaction down to the bottom drops the deletion's tombstone, but the reflog entries keep the index
        Assert.True(after.TryReadLog(Branch, out var movedLog));
        Assert.True(after.TryReadLog("refs/heads/new", out var madeLog));
        Assert.True(after.TryReadLog("HEAD", out var headLog));

        Assert.Equal(moved.UpdateIndex, made.UpdateIndex);
        Assert.Equal(moved.UpdateIndex, movedLog.UpdateIndex);
        Assert.Equal(moved.UpdateIndex, madeLog.UpdateIndex);
        Assert.Equal(moved.UpdateIndex, headLog.UpdateIndex);
        Assert.Equal(after.Merged.MaxUpdateIndex, moved.UpdateIndex);
        Assert.True(after.TryReadRef("HEAD", out var head));
        Assert.True(head.UpdateIndex < moved.UpdateIndex);
        Assert.Equal(this.first, this.GitOutput("rev-parse", Branch));
        Assert.Equal(this.second, this.GitOutput("rev-parse", "refs/heads/new"));
        Assert.False(this.repository.References.Exists("refs/heads/side"));
        Assert.Equal(Branch, this.GitOutput("symbolic-ref", "HEAD"));
        this.AssertGitAgrees();
    }

    [Fact]
    public void FailingTransactionAppliesNothing()
    {
        using (var tx = new GitTransaction(this.repository))
        {
            tx.LockRef(Branch);
            tx.LockRef("refs/heads/side/nested");

            tx.SetTarget(Branch, Oid(this.first), null, null);

            // Conflicts with refs/heads/side
            tx.SetTarget("refs/heads/side/nested", Oid(this.first), null, null);

            Assert.Throws<GitReferenceException>(tx.Commit);
        }

        Assert.Equal(this.second, this.GitOutput("rev-parse", Branch));
        Assert.False(File.Exists(Path.Combine(this.repositoryPath, ".git", "reftable", "tables.list.lock")));
    }

    [Fact]
    public void TransactionMayReplaceADeletedReferencesPlace()
    {
        using var tx = new GitTransaction(this.repository);

        tx.LockRef("refs/heads/side");
        tx.LockRef("refs/heads/side/nested");
        tx.Remove("refs/heads/side");
        tx.SetTarget("refs/heads/side/nested", Oid(this.first), null, null);
        tx.Commit();

        Assert.Equal(this.first, this.GitOutput("rev-parse", "refs/heads/side/nested"));
        this.AssertGitAgrees();
    }

    [Fact]
    public void LockedStackStopsOtherTransactions()
    {
        // Another repository instance, so that the reference is locked by someone else
        using var other = GitRepository.Open(this.repositoryPath);

        using (var holder = new GitTransaction(other))
        {
            holder.LockRef(Branch);

            using var tx = new GitTransaction(this.repository);
            Assert.Throws<GitReferenceLockedException>(() => tx.LockRef("refs/heads/side"));
        }

        // Released by disposing
        using var after = new GitTransaction(this.repository);
        after.LockRef("refs/heads/side");
    }

    [Fact]
    public void CommittingUnmodifiedLocksReleasesThem()
    {
        using (var tx = new GitTransaction(this.repository))
        {
            tx.LockRef(Branch);
            tx.Commit();
        }

        using var again = new GitTransaction(this.repository);
        again.LockRef(Branch);
    }

    [Fact]
    public void TransactionReplacesAReflogInTheSameTable()
    {
        var log = this.repository.ReferenceLogs.Read(Branch);
        log.Drop(log.Count - 1, false);

        using (var tx = new GitTransaction(this.repository))
        {
            tx.LockRef(Branch);
            tx.SetReflog(Branch, log);
            tx.SetTarget(Branch, Oid(this.first), null, "not logged");
            tx.Commit();
        }

        // The replaced reflog stands; the update adds no entry of its own
        Assert.Equal(["commit: second"], this.GitOutput("reflog", "show", "--format=%gs", Branch).Split('\n'));
        Assert.Equal(this.first, this.GitOutput("rev-parse", Branch));
    }

    [Fact]
    public void PerReferenceLockingStillWorks()
    {
        var database = this.repository.ReferenceDatabase;
        object payload = database.Lock("refs/heads/side");

        database.Unlock(payload, true, true, GitReference.Create("refs/heads/side", Oid(this.second), null),
            new GitSignature("Lock Er", "lock@example.com", DateTimeOffset.FromUnixTimeSeconds(1700000300)), "via lock");

        Assert.Equal(this.second, this.GitOutput("rev-parse", "refs/heads/side"));
        Assert.Equal("via lock", this.GitOutput("reflog", "show", "-1", "--format=%gs", "refs/heads/side"));
    }

    #endregion
}

/// <summary>
/// The reftable backend with <c>GIT_NAMESPACE</c>. The variable is process wide and is inherited by every git process
/// the tests start (a concurrent <c>git http-backend</c> serving a fetch then only sees the namespace's refs and refuses
/// the client's wants), so this runs in the serialized collection with the other environment variable tests.
/// </summary>
[Collection(SearchPathCollection.Name)]
public sealed class ReftableNamespaceTests : ReftableDirectoryTestBase
{
    [Fact]
    public void NamespacesAreNotSupported()
    {
        string repositoryPath = Path.Combine(this.Directory, "repo");
        Git(this.Directory, "init", "-q", "--ref-format=reftable", "-b", "main", repositoryPath);

        string? previous = Environment.GetEnvironmentVariable("GIT_NAMESPACE");
        Environment.SetEnvironmentVariable("GIT_NAMESPACE", "space");

        try
        {
            using var spaced = GitRepository.Open(repositoryPath, GitRepositoryOpenFlags.FromEnvironment | GitRepositoryOpenFlags.NoSearch);

            Assert.Equal("space", spaced.Namespace);
            Assert.Throws<GitReferenceException>(() => spaced.ReferenceDatabase);
        }
        finally
        {
            Environment.SetEnvironmentVariable("GIT_NAMESPACE", previous);
        }
    }
}
