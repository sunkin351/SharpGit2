using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed.Tests.ObjectDB;

/// <summary>
/// Lookups that only need an object's header must also reach objects stored in packs.
/// </summary>
public sealed class PackedHeaderLookupTests : SharpGit2RepositoryTestBase
{
    private readonly GitObjectDatabase odb;
    private readonly IGitObjectDatabaseBackend packedBackend;

    public PackedHeaderLookupTests()
    {
        string objects = Fixture("testrepo.git/objects");

        this.odb = new GitObjectDatabase(objects, GitObjectIDType.SHA1);
        this.packedBackend = GitObjectDatabase.PackBackend(objects, new GitObjectDatabasePackBackendOptions(GitObjectIDType.SHA1));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            this.odb.Dispose();
            this.packedBackend.Dispose();
        }
    }

    public static TheoryData<string> Objects => [.. PackBackendRepositoryTests.PackedObjects];

    [Theory(DisplayName = "TryReadHeader finds packed objects through the database")]
    [MemberData(nameof(Objects))]
    public void TryReadHeaderFindsPackedObjects(string objectId)
    {
        var id = GitObjectID.Parse(objectId);

        Assert.True(this.packedBackend.TryReadHeader(in id, out long expectedSize, out var expectedType));

        Assert.True(this.odb.TryReadHeader(in id, out long size, out var type));
        Assert.Equal(expectedSize, size);
        Assert.Equal(expectedType, type);
    }

    [Theory(DisplayName = "ExpandIDs finds packed objects and their types")]
    [MemberData(nameof(Objects))]
    public void ExpandIdsFindsPackedObjects(string objectId)
    {
        var id = GitObjectID.Parse(objectId);

        Assert.True(this.packedBackend.TryReadHeader(in id, out _, out var expectedType));

        var results = new GitObjectIDExpandResult[2];
        int expanded = this.odb.ExpandIDs(
            [
                GitObjectIDExpandQuery.FromHex(objectId.AsSpan(0, 12), GitObjectIDType.SHA1),
                GitObjectIDExpandQuery.FromHex(objectId, GitObjectIDType.SHA1, expectedType)
            ],
            results);

        Assert.Equal(2, expanded);

        foreach (var result in results)
        {
            Assert.Equal(GitObjectIDExpandStatus.Found, result.Status);
            Assert.Equal(expectedType, result.Type);
            Assert.True(GitObjectID.Equals(in id, in result.Id));
        }
    }
}
