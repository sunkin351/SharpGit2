using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed.Tests.ObjectDB;

/// <summary>
/// An object ID of another hash algorithm can never refer to an object in a database, so using one is rejected.
/// </summary>
public sealed class AlgorithmValidationTests : IDisposable
{
    private static readonly byte[] Data = "algorithm validation\n"u8.ToArray();

    private readonly string directory = Path.Combine(Path.GetTempPath(), nameof(AlgorithmValidationTests) + "_" + Guid.NewGuid().ToString("N"));

    public AlgorithmValidationTests()
    {
        Directory.CreateDirectory(Path.Combine(this.directory, "pack"));
    }

    public void Dispose()
    {
        Directory.Delete(this.directory, true);
    }

    public static TheoryData<GitObjectIDType, GitObjectIDType> Mismatches => new()
    {
        { GitObjectIDType.SHA1, GitObjectIDType.SHA256 },
        { GitObjectIDType.SHA256, GitObjectIDType.SHA1 }
    };

    private static GitObjectID IdOf(GitObjectIDType type) => GitObjectDatabase.Hash(Data, GitObjectType.Blob, type);

    private static void AssertRejected(string expectedParam, Action action)
    {
        var exception = Assert.Throws<ArgumentException>(action);

        Assert.Equal(expectedParam, exception.ParamName);
        Assert.Contains("SHA1", exception.Message);
        Assert.Contains("SHA256", exception.Message);
    }

    private static void AssertBackendRejects(IGitObjectDatabaseBackend backend, GitObjectID wrong, bool canWrite)
    {
        AssertRejected("id", () => backend.TryRead(in wrong, new ArrayPoolBufferWriter<byte>(), out _));
        AssertRejected("prefixId", () => backend.TryReadPrefix(in wrong, 8, out _, new ArrayPoolBufferWriter<byte>(), out _));
        AssertRejected("id", () => backend.TryReadHeader(in wrong, out _, out _));
        AssertRejected("prefixId", () => backend.TryReadHeaderPrefix(in wrong, 8, out _, out _, out _));
        AssertRejected("id", () => backend.TryReadStream(in wrong, out _, out _, out _));
        AssertRejected("id", () => backend.Exists(in wrong));
        AssertRejected("prefixId", () => backend.ExistsPrefix(in wrong, 8, out _));
        AssertRejected("id", () => backend.Freshen(in wrong));

        if (canWrite)
        {
            AssertRejected("id", () => backend.Write(in wrong, Data, GitObjectType.Blob));
        }
    }

    [Theory(DisplayName = "The database rejects IDs of another algorithm at every entry point")]
    [MemberData(nameof(Mismatches))]
    public void DatabaseRejects(GitObjectIDType databaseType, GitObjectIDType idType)
    {
        using var odb = new GitObjectDatabase(this.directory, databaseType);
        var wrong = IdOf(idType);

        AssertRejected("id", () => odb.TryRead(in wrong, new ArrayPoolBufferWriter<byte>(), out _));
        AssertRejected("id", () => odb.Read(in wrong));
        AssertRejected("id", () => odb.ReadPrefix(in wrong, 8, out _));
        AssertRejected("id", () => odb.TryReadHeader(in wrong, out _, out _));
        AssertRejected("id", () => odb.Exists(in wrong));
        AssertRejected("id", () => odb.Exists(in wrong, GitObjectDatabaseLookupFlags.NoRefresh));
        AssertRejected("id", () => odb.ExistsPrefix(in wrong, 8));
        AssertRejected("id", () => odb.ExistsPrefix(in wrong, 8, out _));
        AssertRejected("id", () => odb.OpenReadStream(in wrong, out _));
    }

    [Theory(DisplayName = "The database still accepts IDs of its own algorithm")]
    [InlineData(GitObjectIDType.SHA1)]
    [InlineData(GitObjectIDType.SHA256)]
    public void DatabaseAccepts(GitObjectIDType type)
    {
        using var odb = new GitObjectDatabase(this.directory, type);
        var id = odb.Write(Data, GitObjectType.Blob);

        Assert.True(odb.Exists(in id));
        Assert.True(odb.TryReadHeader(in id, out _, out _));
        Assert.NotNull(odb.Read(in id));
        Assert.Equal(GitOdbPrefixResult.Found, odb.ExistsPrefix(in id, 8));
        Assert.Equal(GitOdbPrefixResult.Found, odb.ReadPrefix(in id, 8, out _));
    }

    [Theory(DisplayName = "A zero ID is still simply not found, whatever algorithm it was created with")]
    [InlineData(GitObjectIDType.SHA1)]
    [InlineData(GitObjectIDType.SHA256)]
    public void ZeroIdIsNotFound(GitObjectIDType type)
    {
        using var odb = new GitObjectDatabase(this.directory, type);
        GitObjectID zero = default; // Created as SHA1, which for a SHA256 database is the wrong algorithm

        Assert.False(odb.Exists(in zero));
        Assert.False(odb.TryRead(in zero, new ArrayPoolBufferWriter<byte>(), out _));
        Assert.Null(odb.Read(in zero));
        Assert.False(odb.TryReadHeader(in zero, out _, out _));
    }

    [Theory(DisplayName = "The loose backend rejects IDs of another algorithm at every entry point")]
    [MemberData(nameof(Mismatches))]
    public void LooseBackendRejects(GitObjectIDType backendType, GitObjectIDType idType)
    {
        using var backend = GitObjectDatabase.LooseBackend(
            this.directory,
            new GitObjectDatabaseLooseBackendOptions { ObjectIdType = backendType });

        AssertBackendRejects(backend, IdOf(idType), canWrite: true);
    }

    [Theory(DisplayName = "The pack backend rejects IDs of another algorithm at every entry point")]
    [MemberData(nameof(Mismatches))]
    public void PackBackendRejects(GitObjectIDType backendType, GitObjectIDType idType)
    {
        using var backend = GitObjectDatabase.PackBackend(this.directory, new GitObjectDatabasePackBackendOptions(backendType));

        AssertBackendRejects(backend, IdOf(idType), canWrite: false);
    }

    [Theory(DisplayName = "Backends still accept IDs of their own algorithm")]
    [InlineData(GitObjectIDType.SHA1)]
    [InlineData(GitObjectIDType.SHA256)]
    public void BackendsAccept(GitObjectIDType type)
    {
        var id = IdOf(type);

        using var loose = GitObjectDatabase.LooseBackend(this.directory, new GitObjectDatabaseLooseBackendOptions { ObjectIdType = type });
        loose.Write(in id, Data, GitObjectType.Blob);

        Assert.True(loose.Exists(in id));
        Assert.True(loose.Freshen(in id));
        Assert.True(loose.TryReadHeader(in id, out _, out _));

        using var pack = GitObjectDatabase.PackBackend(this.directory, new GitObjectDatabasePackBackendOptions(type));

        Assert.False(pack.Exists(in id)); // No packs, but the ID itself is acceptable
    }
}
