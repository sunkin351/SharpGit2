using System.Collections.Immutable;
using System.Text;

using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed.Tests.ObjectDB;

/// <summary>
/// The setup of the refreshing and non-refreshing backend tests: testrepo.git with a fake backend
/// (see <see cref="SharpGit2RepositoryTestBase.FakeBackend"/>) holding only the empty blob.
/// </summary>
/// <remarks>
/// Each operation is counted as one call of the backend method behind it. Here an object lookup reads the object's header
/// before its data, and a prefix lookup resolves the prefix with <c>ExistsPrefix</c> first (see
/// <see cref="ObjectLookupPrefixTests"/>), so the tests count the calls of the method each operation ends on, and check
/// that nothing else is retried.
/// </remarks>
public abstract class OdbRefreshTestBase : SharpGit2RepositoryTestBase
{
    protected static readonly GitObjectID ExistingId = GitObjectID.Parse("e69de29bb2d1d6434b8b29ae775ad8c2e48c5391", GitObjectIDType.SHA1);
    protected static readonly GitObjectID NonExistingId = GitObjectID.Parse("deadbeefdeadbeefdeadbeefdeadbeefdeadbeef", GitObjectIDType.SHA1);

    protected readonly FakeBackend Fake;

    protected OdbRefreshTestBase(bool supportRefresh)
    {
        this.InitSandbox(this.GetType().Name, null, "testrepo.git");

        this.Fake = (FakeBackend)BuildFakeBackend([new KeyValuePair<GitObjectID, ImmutableArray<byte>>(ExistingId, [])], supportRefresh);
        this.Repository!.ObjectDatabase.AddBackend(this.Fake, 10);
    }

    protected GitObjectDatabase Odb => this.Repository!.ObjectDatabase;

    // All the calls that can tell whether an object exists, whichever the operation uses
    protected int Lookups => this.Fake.ReadCalls + this.Fake.ReadHeaderCalls + this.Fake.ExistsCalls;

    protected int PrefixLookups => this.Fake.ReadPrefixCalls + this.Fake.ReadHeaderPrefixCalls + this.Fake.ExistsPrefixCalls;
}

/// <summary>
/// A backend that supports refreshing is refreshed once when an object isn't found, and asked again.
/// </summary>
public sealed class RefreshingTests() : OdbRefreshTestBase(true)
{
    [Fact]
    public void ExistsIsInvokedTwiceOnFailure()
    {
        Assert.False(this.Odb.Exists(in NonExistingId));
        Assert.Equal(2, this.Fake.ExistsCalls);
        Assert.Equal(1, this.Fake.RefreshCalls);
    }

    [Fact]
    public void ReadIsInvokedTwiceOnFailure()
    {
        Assert.Throws<GitObjectNotFoundException>(() => this.Repository!.Objects.Lookup(in NonExistingId));
        Assert.Equal(2, this.Lookups);
        Assert.Equal(1, this.Fake.RefreshCalls);
    }

    [Fact]
    public void ReadPrefixIsInvokedTwiceOnFailure()
    {
        Assert.Throws<GitObjectNotFoundException>(() => this.Repository!.Objects.LookupPrefix(in NonExistingId, 7));
        Assert.Equal(2, this.PrefixLookups);
        Assert.Equal(1, this.Fake.RefreshCalls);
    }

    [Fact]
    public void ReadHeaderIsInvokedTwiceOnFailure()
    {
        Assert.False(this.Odb.TryReadHeader(in NonExistingId, out _, out _));
        Assert.Equal(2, this.Fake.ReadHeaderCalls);
        Assert.Equal(1, this.Fake.RefreshCalls);
    }

    [Fact]
    public void ExistsIsInvokedOnceOnSuccess()
    {
        Assert.True(this.Odb.Exists(in ExistingId));
        Assert.Equal(1, this.Fake.ExistsCalls);
        Assert.Equal(0, this.Fake.RefreshCalls);
    }

    [Fact]
    public void ReadIsInvokedOnceOnSuccess()
    {
        Assert.IsType<GitBlob>(this.Repository!.Objects.Lookup(in ExistingId));
        Assert.Equal(1, this.Fake.ReadCalls);
        Assert.Equal(0, this.Fake.RefreshCalls);
    }

    [Fact]
    public void ReadPrefixIsInvokedOnceOnSuccess()
    {
        Assert.IsType<GitBlob>(this.Repository!.Objects.LookupPrefix(in ExistingId, 7));
        Assert.Equal(0, this.Fake.RefreshCalls);
    }

    [Fact]
    public void ReadHeaderIsInvokedOnceOnSuccess()
    {
        Assert.True(this.Odb.TryReadHeader(in ExistingId, out _, out _));
        Assert.Equal(1, this.Fake.ReadHeaderCalls);
        Assert.Equal(0, this.Fake.RefreshCalls);
    }

    [Fact]
    public void ReadIsInvokedTwiceWhenRevparsingAFullOid()
    {
        Assert.ThrowsAny<GitException>(() => this.Repository!.RevParseSingle("deadbeefdeadbeefdeadbeefdeadbeefdeadbeef"));
        Assert.Equal(2, this.Lookups);
        Assert.Equal(1, this.Fake.RefreshCalls);
    }

    [Fact]
    public void RefreshIsInvoked()
    {
        this.Odb.Refresh();
        Assert.Equal(1, this.Fake.RefreshCalls);
    }

    [Fact]
    public void RefreshSuppressedWithNoRefresh()
    {
        Assert.False(this.Odb.Exists(in NonExistingId, GitObjectDatabaseLookupFlags.NoRefresh));
        Assert.Equal(0, this.Fake.RefreshCalls);
    }
}

/// <summary>
/// Tests of a single backend in the object database.
/// </summary>
public sealed class OdbBackendSimpleTests : SharpGit2RepositoryTestBase
{
    public OdbBackendSimpleTests()
    {
        this.InitSandbox(nameof(OdbBackendSimpleTests), null, "testrepo.git");
    }

    private GitObjectDatabase Odb => this.Repository!.ObjectDatabase;

    private static GitObjectID Id(string hex) => GitObjectID.Parse(hex, GitObjectIDType.SHA1);

    private void SetupBackend(params (string Oid, string Content)[] objects)
    {
        var backend = BuildFakeBackend(
            objects.Select(o => new KeyValuePair<GitObjectID, ImmutableArray<byte>>(Id(o.Oid), [.. Encoding.ASCII.GetBytes(o.Content)])),
            false);

        this.Odb.AddBackend(backend, 10);
    }

    private static void AssertObjectContains(GitOdbObject? obj, string expected)
    {
        Assert.NotNull(obj);
        Assert.Equal(expected, Encoding.ASCII.GetString(obj.ObjectData));
    }

    private sealed class NoHashVerification : GitOptions.IOverride
    {
        public bool? StrictHashVerification => false;
    }

    private static T WithoutHashVerification<T>(Func<T> action)
    {
        GitOptions.OverrideForThread(new NoHashVerification());

        try
        {
            return action();
        }
        finally
        {
            GitOptions.OverrideForThread(null);
        }
    }

    [Fact]
    public void ReadOfObjectSucceeds()
    {
        this.SetupBackend(("f6ea0495187600e7b2288c8ac19c5886383a4632", "foobar"));

        AssertObjectContains(this.Odb.Read(Id("f6ea0495187600e7b2288c8ac19c5886383a4632")), "foobar");
    }

    [Fact]
    public void ReadOfNonexistingObjectFails()
    {
        this.SetupBackend(("f6ea0495187600e7b2288c8ac19c5886383a4632", "foobar"));

        Assert.Null(this.Odb.Read(Id("f6ea0495187600e7b2288c8ac19c5886383a4633")));
    }

    [Fact]
    public void ReadWithHashMismatchFails()
    {
        this.SetupBackend(("1234567890123456789012345678901234567890", "nonmatching content"));

        var exception = Assert.Throws<GitObjectDatabaseException>(() => this.Odb.Read(Id("1234567890123456789012345678901234567890")));
        Assert.Contains("mismatch", exception.Message);
    }

    [Fact]
    public void ReadWithHashMismatchSucceedsWithoutVerification()
    {
        this.SetupBackend(("1234567890123456789012345678901234567890", "nonmatching content"));

        AssertObjectContains(WithoutHashVerification(() => this.Odb.Read(Id("1234567890123456789012345678901234567890"))), "nonmatching content");
    }

    [Fact]
    public void ReadPrefixSucceeds()
    {
        this.SetupBackend(("f6ea0495187600e7b2288c8ac19c5886383a4632", "foobar"));

        AssertObjectContains(this.Odb.Read(Id("f6ea0495187600e7b2288c8ac19c5886383a4632")), "foobar");
    }

    [Fact]
    public void ReadPrefixOfNonexistingObjectFails()
    {
        this.SetupBackend(("f6ea0495187600e7b2288c8ac19c5886383a4632", "foobar"));

        Assert.True(GitObjectID.TryParsePrefix("f6ea0495187600e8", out var prefix, out _, GitObjectIDType.SHA1));
        Assert.Null(this.Odb.Read(in prefix));
    }

    [Fact]
    public void ReadWithAmbiguousPrefixFails()
    {
        this.SetupBackend(
            ("1234567890111111111111111111111111111111", "first content"),
            ("1234567890222222222222222222222222222222", "second content"));

        Assert.Equal(GitOdbPrefixResult.Ambiguous, this.Odb.ReadPrefix(Id("1234567890111111111111111111111111111111"), 7, out _));
    }

    [Fact]
    public void ReadWithHighlyAmbiguousPrefix()
    {
        this.SetupBackend(
            ("1234567890111111111111111111111111111111", "first content"),
            ("1234567890111111111111111111111111111112", "second content"));

        var id = Id("1234567890111111111111111111111111111111");

        WithoutHashVerification(() =>
        {
            Assert.Equal(GitOdbPrefixResult.Ambiguous, this.Odb.ReadPrefix(in id, 39, out _));
            Assert.Equal(GitOdbPrefixResult.Found, this.Odb.ReadPrefix(in id, 40, out var obj));
            AssertObjectContains(obj, "first content");
            return 0;
        });
    }

    [Fact]
    public void ExistsSucceeds()
    {
        this.SetupBackend(("f6ea0495187600e7b2288c8ac19c5886383a4632", "foobar"));

        Assert.True(this.Odb.Exists(Id("f6ea0495187600e7b2288c8ac19c5886383a4632")));
    }

    [Fact]
    public void ExistsFailsForNonexistingObject()
    {
        this.SetupBackend(("f6ea0495187600e7b2288c8ac19c5886383a4632", "foobar"));

        Assert.False(this.Odb.Exists(Id("f6ea0495187600e7b2288c8ac19c5886383a4633")));
    }

    [Fact]
    public void ExistsPrefixSucceeds()
    {
        this.SetupBackend(
            ("1234567890111111111111111111111111111111", "first content"),
            ("1234567890222222222222222222222222222222", "second content"));

        var id = Id("1234567890111111111111111111111111111111");

        Assert.Equal(GitOdbPrefixResult.Found, this.Odb.ExistsPrefix(in id, 12, out var found));
        Assert.Equal(id, found);
    }

    [Fact]
    public void ExistsWithAmbiguousPrefixFails()
    {
        this.SetupBackend(
            ("1234567890111111111111111111111111111111", "first content"),
            ("1234567890222222222222222222222222222222", "second content"));

        Assert.Equal(GitOdbPrefixResult.Ambiguous, this.Odb.ExistsPrefix(Id("1234567890111111111111111111111111111111"), 7));
    }

    [Fact]
    public void ExistsWithHighlyAmbiguousPrefix()
    {
        this.SetupBackend(
            ("1234567890111111111111111111111111111111", "first content"),
            ("1234567890111111111111111111111111111112", "second content"));

        var id = Id("1234567890111111111111111111111111111111");

        WithoutHashVerification(() =>
        {
            Assert.Equal(GitOdbPrefixResult.Ambiguous, this.Odb.ExistsPrefix(in id, 39, out _));
            Assert.Equal(GitOdbPrefixResult.Found, this.Odb.ExistsPrefix(in id, 40, out var found));
            Assert.Equal(id, found);
            return 0;
        });
    }

    [Fact]
    public void NullOidIsIgnored()
    {
        this.SetupBackend(("0000000000000000000000000000000000000000", "null oid content"));

        var nullId = new GitObjectID(GitObjectIDType.SHA1);

        WithoutHashVerification(() =>
        {
            Assert.False(this.Odb.Exists(in nullId));
            Assert.Null(this.Odb.Read(in nullId));
            return 0;
        });
    }
}

/// <summary>
/// Several backends: the order they are asked in, by priority (see also <see cref="BackendOrderTests"/>).
/// </summary>
public sealed class OdbBackendMultipleTests : SharpGit2RepositoryTestBase
{
    private static readonly GitObjectID ExistingId = GitObjectID.Parse("e69de29bb2d1d6434b8b29ae775ad8c2e48c5391", GitObjectIDType.SHA1);

    private readonly FakeBackend filled = (FakeBackend)BuildFakeBackend([new KeyValuePair<GitObjectID, ImmutableArray<byte>>(ExistingId, [])], false);
    private readonly FakeBackend empty = (FakeBackend)BuildFakeBackend([], false);

    public OdbBackendMultipleTests()
    {
        this.InitSandbox(nameof(OdbBackendMultipleTests), null, "testrepo.git");
    }

    private GitObjectDatabase Odb => this.Repository!.ObjectDatabase;

    [Fact]
    public void ReadWithEmptyFirstSucceeds()
    {
        this.Odb.AddBackend(this.filled, 10);
        this.Odb.AddBackend(this.empty, 50);

        Assert.NotNull(this.Odb.Read(in ExistingId));

        Assert.Equal(1, this.filled.ReadCalls);
        Assert.Equal(1, this.empty.ReadCalls);
    }

    [Fact]
    public void ReadWithFirstMatchingStops()
    {
        this.Odb.AddBackend(this.empty, 10);
        this.Odb.AddBackend(this.filled, 50);

        Assert.NotNull(this.Odb.Read(in ExistingId));

        Assert.Equal(1, this.filled.ReadCalls);
        Assert.Equal(0, this.empty.ReadCalls);
    }

    [Fact]
    public void ReadPrefixWithFirstEmptySucceeds()
    {
        this.Odb.AddBackend(this.filled, 10);
        this.Odb.AddBackend(this.empty, 50);

        Assert.Equal(GitOdbPrefixResult.Found, this.Odb.ReadPrefix(in ExistingId, 7, out _));

        Assert.Equal(1, this.filled.ReadPrefixCalls);
        Assert.Equal(1, this.empty.ReadPrefixCalls);
    }

    [Fact]
    public void ReadPrefixWithFirstMatchingReadsBoth()
    {
        this.Odb.AddBackend(this.empty, -10);
        this.Odb.AddBackend(this.filled, 50);

        Assert.Equal(GitOdbPrefixResult.Found, this.Odb.ReadPrefix(in ExistingId, 7, out _));

        Assert.Equal(1, this.filled.ReadPrefixCalls);
        Assert.Equal(1, this.empty.ReadPrefixCalls);
    }

    private sealed class NoHashVerification : GitOptions.IOverride
    {
        public bool? StrictHashVerification => false;
    }

    [Fact]
    public void ReadPrefixWithFirstMatchingSucceedsWithoutHashVerification()
    {
        GitOptions.OverrideForThread(new NoHashVerification());

        try
        {
            this.Odb.AddBackend(this.empty, -10);
            this.Odb.AddBackend(this.filled, 50);

            Assert.Equal(GitOdbPrefixResult.Found, this.Odb.ReadPrefix(in ExistingId, 7, out _));

            // Both backends are asked, to check for collisions
            Assert.Equal(1, this.filled.ReadPrefixCalls);
            Assert.Equal(1, this.empty.ReadPrefixCalls);
        }
        finally
        {
            GitOptions.OverrideForThread(null);
        }
    }
}
