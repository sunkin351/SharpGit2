using System.Collections.Immutable;

namespace SharpGit2.Managed.Tests.ObjectDB;

public class NonRefreshingTests : SharpGit2RepositoryTestBase
{
    private static readonly GitObjectID ExistingHash = GitObjectID.Parse("e69de29bb2d1d6434b8b29ae775ad8c2e48c5391", GitObjectIDType.SHA1);
    private static readonly GitObjectID NonExistingHash = GitObjectID.Parse("deadbeefdeadbeefdeadbeefdeadbeefdeadbeef", GitObjectIDType.SHA1);

    private FakeBackend fake;

    public NonRefreshingTests()
    {
        this.InitSandbox(nameof(NonRefreshingTests), null, "testrepo.git");

        var backend = BuildFakeBackend([
            new KeyValuePair<GitObjectID, ImmutableArray<byte>>(ExistingHash, [])
        ], false);

        this.Repository.ObjectDatabase.AddBackend(backend, 10);

        this.fake = (FakeBackend)backend;
    }

    [Fact]
    public void ExistsIsInvokedOnceOnFailure()
    {
        Assert.False(this.Repository!.ObjectDatabase.Exists(in NonExistingHash));
        Assert.Equal(1, this.fake.ExistsCalls);
    }
}