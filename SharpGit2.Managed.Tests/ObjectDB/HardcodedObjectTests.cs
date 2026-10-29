using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed.Tests.ObjectDB;

public sealed class HardcodedObjectTests
{
    public static TheoryData<GitObjectIDType> Algorithms => [GitObjectIDType.SHA1, GitObjectIDType.SHA256];

    private static GitObjectID EmptyTree(GitObjectIDType type) =>
        type == GitObjectIDType.SHA1 ? Constants.EmptyTreeSHA1 : Constants.EmptyTreeSHA256;

    private static GitObjectID EmptyBlob(GitObjectIDType type) =>
        type == GitObjectIDType.SHA1 ? Constants.EmptyBlobSHA1 : Constants.EmptyBlobSHA256;

    [Theory(DisplayName = "The empty tree and blob constants match what hashing the empty objects produces")]
    [MemberData(nameof(Algorithms))]
    public void ConstantsAreCorrect(GitObjectIDType type)
    {
        var tree = GitObjectDatabase.Hash([], GitObjectType.Tree, type);
        var blob = GitObjectDatabase.Hash([], GitObjectType.Blob, type);

        Assert.True(GitObjectID.Equals(EmptyTree(type), in tree));
        Assert.True(GitObjectID.Equals(EmptyBlob(type), in blob));
    }

    [Fact(DisplayName = "The SHA256 constants have the well known values")]
    public void Sha256Values()
    {
        Assert.Equal("6ef19b41225c5369f1c104d45d8d85efa9b057b53b14b4b9b939dd74decc5321", Constants.EmptyTreeSHA256.ToString());
        Assert.Equal("473a0f4c3be8a93681a267e3b1e9a7dcda1185436fe141f7749120a303721813", Constants.EmptyBlobSHA256.ToString());
    }

    [Theory(DisplayName = "The empty tree is readable from a database without any backends")]
    [MemberData(nameof(Algorithms))]
    public void EmptyTreeIsHardcoded(GitObjectIDType type)
    {
        using var odb = new GitObjectDatabase(type);
        var id = EmptyTree(type);

        using var destination = new ArrayPoolBufferWriter<byte>();
        Assert.True(odb.TryRead(in id, destination, out var objectType));
        Assert.Equal(GitObjectType.Tree, objectType);
        Assert.Equal(0, destination.WrittenCount);

        Assert.True(odb.TryReadHeader(in id, out long size, out objectType));
        Assert.Equal(GitObjectType.Tree, objectType);
        Assert.Equal(0, size);

        var obj = odb.Read(in id);
        Assert.NotNull(obj);
        Assert.Equal(GitObjectType.Tree, obj.ObjectType);
        Assert.Equal(0, obj.ObjectData.Length);
    }

    [Theory(DisplayName = "The empty blob is not hardcoded")]
    [MemberData(nameof(Algorithms))]
    public void EmptyBlobIsNotHardcoded(GitObjectIDType type)
    {
        using var odb = new GitObjectDatabase(type);
        var id = EmptyBlob(type);

        using var destination = new ArrayPoolBufferWriter<byte>();
        Assert.False(odb.TryRead(in id, destination, out _));
        Assert.Null(odb.Read(in id));
    }
}

public sealed class OdbTryReadTests : IDisposable
{
    private readonly string objectsDirectory = Path.Combine(Path.GetTempPath(), nameof(OdbTryReadTests) + "_" + Guid.NewGuid().ToString("N"));

    public OdbTryReadTests()
    {
        Directory.CreateDirectory(this.objectsDirectory);
    }

    public void Dispose()
    {
        foreach (string file in Directory.EnumerateFiles(this.objectsDirectory, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(this.objectsDirectory, true);
    }

    public static TheoryData<GitObjectIDType> Algorithms => [GitObjectIDType.SHA1, GitObjectIDType.SHA256];

    [Theory(DisplayName = "TryRead hands the verified object data to the caller")]
    [MemberData(nameof(Algorithms))]
    public void TryReadReturnsData(GitObjectIDType type)
    {
        using var odb = new GitObjectDatabase(type);
        odb.AddBackend(
            GitObjectDatabase.LooseBackend(
                this.objectsDirectory,
                new GitObjectDatabaseLooseBackendOptions { CompressionLevel = 1, ObjectIdType = type }),
            0);

        byte[] data = "The data of a blob, written then read back.\n"u8.ToArray();
        var id = odb.Write(data, GitObjectType.Blob);

        using var destination = new ArrayPoolBufferWriter<byte>();
        Assert.True(odb.TryRead(in id, destination, out var objectType));
        Assert.Equal(GitObjectType.Blob, objectType);
        Assert.Equal(data, destination.WrittenSpan.ToArray());
    }
}
