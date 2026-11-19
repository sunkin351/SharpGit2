using System.IO.Compression;
using System.Text;

using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Tests.ObjectDB;

namespace SharpGit2.Managed.Tests.Objects;

/// <summary>
/// Hashing, writing and type names of raw objects. The raw test objects are the SHA-1 objects of
/// <see cref="LooseObjectData"/>, which have the same bytes. Hashing a buffer is
/// <see cref="GitObjectDatabase.Hash(ReadOnlySpan{byte}, GitObjectType, GitObjectIDType)"/>.
/// </summary>
public sealed class RawObjectTests : IDisposable
{
    private readonly string root = Path.Combine(SharpGit2RepositoryTestBase.TemporaryDirectory, nameof(RawObjectTests) + "_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(this.root))
        {
            foreach (string file in Directory.EnumerateFiles(this.root, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(this.root, true);
        }
    }

    public static TheoryData<string> Sha1Objects => ["commit", "tree", "tag", "zero", "one", "two", "some"];

    // Hashing commit, tree, tag, zero-length, one-byte, two-byte and multi-byte objects
    [Theory]
    [MemberData(nameof(Sha1Objects))]
    public void HashObject(string name)
    {
        var fixture = LooseObjectData.Get(name);

        var id = GitObjectDatabase.Hash(fixture.Data, fixture.Type, GitObjectIDType.SHA1);

        Assert.Equal(fixture.Id, id.ToString());
    }

    [Theory]
    [InlineData((short)0)] // The invalid object type, in the junk object
    [InlineData((short)5)] // unused
    [InlineData((short)6)] // packfile offset delta
    [InlineData((short)7)] // packfile ref delta
    [InlineData((short)42)]
    [InlineData((short)GitObjectType.Invalid)]
    [InlineData((short)GitObjectType.Any)]
    public void HashJunkData(short type)
    {
        byte[] someData = LooseObjectData.Get("some").Data;

        Assert.Throws<GitObjectDatabaseException>(() => GitObjectDatabase.Hash(someData, (GitObjectType)type, GitObjectIDType.SHA1));
    }

    // An empty blob hashes to the empty blob's ID
    [Fact]
    public void HashEmptyData()
    {
        var id = GitObjectDatabase.Hash(ReadOnlySpan<byte>.Empty, GitObjectType.Blob, GitObjectIDType.SHA1);

        Assert.Equal(LooseObjectData.Get("zero").Id, id.ToString());
    }

    // Writing loose objects: commit, tree, tag, zero-length, one-byte, two-byte and several-byte objects
    [Theory]
    [MemberData(nameof(Sha1Objects))]
    public void StreamingWrite(string name)
    {
        var fixture = LooseObjectData.Get(name);
        string objects = Path.Combine(this.root, "test-objects");
        Directory.CreateDirectory(objects);

        using (var odb = new GitObjectDatabase(objects, GitObjectIDType.SHA1))
        {
            GitObjectID id;

            using (var stream = odb.OpenWriteStream(fixture.Data.Length, fixture.Type))
            {
                stream.Write(fixture.Data);
                id = stream.FinalizeWrite();
            }

            Assert.Equal(fixture.Id, id.ToString());

            // The object file is at objects/xx/yyyy...
            Assert.True(Directory.Exists(Path.Combine(objects, fixture.Directory)));
            Assert.True(File.Exists(Path.Combine(objects, fixture.Directory, fixture.FileName)));

            var read = odb.Read(in id);
            Assert.NotNull(read);
            Assert.Equal(fixture.Type, read.ObjectType);
            Assert.Equal(fixture.Data, read.ObjectData.ToArray());
        }

        // Nothing else was left behind
        File.Delete(Path.Combine(objects, fixture.Directory, fixture.FileName));
        Directory.Delete(Path.Combine(objects, fixture.Directory));
        Assert.Empty(Directory.EnumerateFileSystemEntries(objects));
    }

    // The type names of object headers
    [Theory]
    [InlineData(GitObjectType.Commit, "commit")]
    [InlineData(GitObjectType.Tree, "tree")]
    [InlineData(GitObjectType.Blob, "blob")]
    [InlineData(GitObjectType.Tag, "tag")]
    public void ConvertTypeToString(GitObjectType type, string expected)
    {
        Span<byte> header = stackalloc byte[32];
        int length = GitObjectDatabase.FormatObjectHeader(header, 0, type);

        Assert.Equal(expected + " 0\0", Encoding.ASCII.GetString(header[..length]));
    }

    // Types convert to their names, and invalid types have no name
    [Theory]
    [InlineData((short)GitObjectType.Invalid)]
    [InlineData((short)0)]
    [InlineData((short)5)]
    [InlineData((short)6)]
    [InlineData((short)7)]
    [InlineData((short)-2)]
    [InlineData((short)8)]
    [InlineData((short)1234)]
    public void InvalidTypesHaveNoName(short type)
    {
        Assert.Throws<GitObjectDatabaseException>(() => GitObjectDatabase.FormatObjectHeader(new byte[32], 0, (GitObjectType)type));
    }

    // Only the exact, lower-case names are object types
    [Theory]
    [InlineData("commit", true)]
    [InlineData("tree", true)]
    [InlineData("blob", true)]
    [InlineData("tag", true)]
    [InlineData("", false)]
    [InlineData("OFS_DELTA", false)]
    [InlineData("REF_DELTA", false)]
    [InlineData("CoMmIt", false)]
    [InlineData("hohoho", false)]
    public void ConvertStringToType(string name, bool valid)
    {
        // A loose object whose header names the type
        string objects = Path.Combine(this.root, "objects");
        byte[] raw = Encoding.ASCII.GetBytes(name + " 0\0");
        byte[] compressed = Compress(raw);
        var id = GitObjectID.Parse(new string('1', 40), GitObjectIDType.SHA1);

        Directory.CreateDirectory(Path.Combine(objects, "11"));
        File.WriteAllBytes(Path.Combine(objects, "11", new string('1', 38)), compressed);

        using var odb = new GitObjectDatabase(objects, GitObjectIDType.SHA1);

        if (valid)
        {
            Assert.True(odb.TryReadHeader(in id, out long size, out _));
            Assert.Equal(0, size);
        }
        else
        {
            Assert.ThrowsAny<Exception>(() => odb.TryReadHeader(in id, out _, out _));
        }

        static byte[] Compress(byte[] data)
        {
            using var output = new MemoryStream();

            using (var zlib = new ZLibStream(output, CompressionLevel.Optimal, true))
            {
                zlib.Write(data);
            }

            return output.ToArray();
        }
    }
}
