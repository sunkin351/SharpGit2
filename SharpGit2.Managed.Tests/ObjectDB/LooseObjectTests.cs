using System.Text;

using Mono.Unix.Native;

using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed.Tests.ObjectDB;

/// <summary>
/// Loose objects. The objects are another implementation's own, byte for byte, in both hash algorithms.
/// The fsync tests are not included: they count calls to an internal fsync wrapper of that implementation.
/// </summary>
[Collection(UmaskCollection.Name)]
public sealed class LooseObjectTests : IDisposable
{
    private readonly string objectsDirectory = Path.Combine(Path.GetTempPath(), nameof(LooseObjectTests) + "_" + Guid.NewGuid().ToString("N"));

    public LooseObjectTests()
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

    public static TheoryData<string> AllObjects => [.. LooseObjectData.All.Select(f => f.Name)];

    public static TheoryData<GitObjectIDType> Algorithms => [GitObjectIDType.SHA1, GitObjectIDType.SHA256];

    private GitObjectDatabase Open(GitObjectIDType type) => new(this.objectsDirectory, type);

    private void WriteObjectFile(LooseObjectFixture fixture, int? length = null)
    {
        string directory = Path.Combine(this.objectsDirectory, fixture.Directory);
        Directory.CreateDirectory(directory);

        File.WriteAllBytes(Path.Combine(directory, fixture.FileName), fixture.StoredBytes.AsSpan(0, length ?? fixture.StoredBytes.Length).ToArray());
    }

    private static GitObjectID IdOf(LooseObjectFixture fixture) => GitObjectID.Parse(fixture.Id, fixture.IdType);

    [Theory(DisplayName = "Loose: exists, and exists by prefix")]
    [MemberData(nameof(Algorithms))]
    public void Exists(GitObjectIDType type)
    {
        var one = LooseObjectData.Get(type == GitObjectIDType.SHA1 ? "one" : "one_sha256");
        this.WriteObjectFile(one);

        using var odb = this.Open(type);

        var id = IdOf(one);
        Assert.True(odb.Exists(in id));

        var prefix = GitObjectIDExpandQuery.FromHex(one.Id.AsSpan(0, 8), type).Prefix;
        Assert.Equal(GitOdbPrefixResult.Found, odb.ExistsPrefix(in prefix, 8, out var found));
        Assert.True(GitObjectID.Equals(in id, in found));

        // A missing object: the same ID with its last digits changed
        var missing = GitObjectID.Parse(one.Id[..^2] + "aa", type);
        Assert.False(odb.Exists(in missing));

        var missingPrefix = GitObjectIDExpandQuery.FromHex(one.Id[..7] + "a", type).Prefix;
        Assert.Equal(GitOdbPrefixResult.NotFound, odb.ExistsPrefix(in missingPrefix, 8, out _));
    }

    [Theory(DisplayName = "Loose: simple reads")]
    [MemberData(nameof(AllObjects))]
    public void SimpleReads(string name)
    {
        var fixture = LooseObjectData.Get(name);
        this.WriteObjectFile(fixture);

        using var odb = this.Open(fixture.IdType);
        var id = IdOf(fixture);

        var obj = odb.Read(in id);

        Assert.NotNull(obj);
        Assert.Equal(fixture.Type, obj.ObjectType);
        Assert.Equal(fixture.Data, obj.ObjectData.ToArray());
    }

    [Theory(DisplayName = "Loose: streaming reads")]
    [MemberData(nameof(AllObjects))]
    public void StreamingReads(string name)
    {
        var fixture = LooseObjectData.Get(name);
        this.WriteObjectFile(fixture);

        using var odb = this.Open(fixture.IdType);
        var id = IdOf(fixture);

        foreach (int blockSize in new[] { 1, 2, 4, 16, 99, 1024, 123456789 })
        {
            using var stream = odb.OpenReadStream(in id, out var type);

            var buffer = new byte[fixture.Data.Length];
            int offset = 0;

            while (offset < buffer.Length)
            {
                int read = stream.Read(buffer, offset, Math.Min(blockSize, buffer.Length - offset));

                Assert.True(read > 0, $"Stream ended after {offset} of {buffer.Length} bytes (block size {blockSize})");
                offset += read;
            }

            Assert.Equal(0, stream.Read(new byte[1]));
            Assert.Equal(fixture.Type, type);
            Assert.Equal(fixture.Data, buffer);
        }
    }

    [Theory(DisplayName = "Loose: read header")]
    [MemberData(nameof(AllObjects))]
    public void ReadHeader(string name)
    {
        var fixture = LooseObjectData.Get(name);
        this.WriteObjectFile(fixture);

        using var odb = this.Open(fixture.IdType);
        var id = IdOf(fixture);

        Assert.True(odb.TryReadHeader(in id, out long size, out var type));
        Assert.Equal(fixture.Data.Length, size);
        Assert.Equal(fixture.Type, type);
    }

    // Reading a truncated object must fail, not succeed, not report the object as missing, and not hang
    private void AssertReadFails(LooseObjectFixture fixture, int length)
    {
        this.WriteObjectFile(fixture, length);

        using var odb = this.Open(fixture.IdType);
        var id = IdOf(fixture);

        Assert.Throws<GitObjectDatabaseException>(() => odb.Read(in id));
    }

    private void AssertStreamingReadFails(LooseObjectFixture fixture, int length)
    {
        this.WriteObjectFile(fixture, length);

        using var odb = this.Open(fixture.IdType);
        var id = IdOf(fixture);

        // Truncation may already be detected when the header is inflated
        Assert.Throws<GitObjectDatabaseException>(() =>
        {
            using var stream = odb.OpenReadStream(in id, out _);

            var buffer = new byte[128];
            while (stream.Read(buffer) > 0)
            {
            }
        });
    }

    [Theory(DisplayName = "Loose: reading an object truncated within the zlib header fails", Timeout = 30000)]
    [InlineData("commit")]
    [InlineData("commit_sha256")]
    public void ReadTruncatedZlibHeaderFails(string name)
    {
        this.AssertReadFails(LooseObjectData.Get(name), 2);
    }

    [Theory(DisplayName = "Loose: reading an object truncated within its body fails", Timeout = 30000)]
    [InlineData("commit")]
    [InlineData("commit_sha256")]
    public void ReadTruncatedBodyFails(string name)
    {
        var fixture = LooseObjectData.Get(name);

        this.AssertReadFails(fixture, fixture.StoredBytes.Length / 2);
    }

    [Theory(DisplayName = "Loose: streaming an object that is truncated fails", Timeout = 30000)]
    [InlineData("commit")]
    [InlineData("commit_sha256")]
    public void StreamingReadTruncatedFails(string name)
    {
        var fixture = LooseObjectData.Get(name);

        this.AssertStreamingReadFails(fixture, 2);
        this.AssertStreamingReadFails(fixture, fixture.StoredBytes.Length / 2);
    }

    // The last bytes of a loose object are the end of the deflate data and the 4 byte Adler-32 checksum of the zlib stream.
    // With these gone, all of the object's data has still been decompressed.
    private const int ZlibStreamEnd = 5;

    [Theory(DisplayName = "Loose: reading an object truncated within its data fails", Timeout = 60000)]
    [MemberData(nameof(AllObjects))]
    public void ReadTruncatedAtAnyPointFails(string name)
    {
        var fixture = LooseObjectData.Get(name);

        for (int length = 0; length < fixture.StoredBytes.Length - ZlibStreamEnd; ++length)
        {
            var exception = Record.Exception(() => this.AssertReadFails(fixture, length));

            Assert.True(exception == null, $"{name} truncated to {length} of {fixture.StoredBytes.Length} bytes was read without an error");
        }
    }

    // These reads should fail ("stream aborted prematurely"). All of the data is there, so only the end of the zlib stream
    // shows that the file is cut off.
    [Theory(DisplayName = "Loose: reading an object whose zlib stream is cut off at its very end fails", Timeout = 60000)]
    [MemberData(nameof(AllObjects))]
    public void ReadWithTruncatedZlibStreamEndFails(string name)
    {
        var fixture = LooseObjectData.Get(name);

        for (int length = fixture.StoredBytes.Length - ZlibStreamEnd; length < fixture.StoredBytes.Length; ++length)
        {
            this.AssertReadFails(fixture, length);
            this.AssertStreamingReadFails(fixture, length);
        }
    }

    // ---- objects written by hand: (wrong) data under the ID of a fixture ----

    private const string Commit = "commit";

    private void WriteRawObject(LooseObjectFixture fixture, byte[] bytes)
    {
        string directory = Path.Combine(this.objectsDirectory, fixture.Directory);
        Directory.CreateDirectory(directory);

        File.WriteAllBytes(Path.Combine(directory, fixture.FileName), bytes);
    }

    private static byte[] StandardObject(LooseObjectFixture fixture, long declaredSize)
    {
        string typeName = fixture.Type switch
        {
            GitObjectType.Commit => "commit",
            GitObjectType.Tree => "tree",
            GitObjectType.Blob => "blob",
            _ => "tag",
        };

        return TestPackBuilder.Deflate([.. Encoding.ASCII.GetBytes($"{typeName} {declaredSize}\0"), .. fixture.Data]);
    }

    // The old format which git wrote for a while: a pack style header, uncompressed, before a zlib stream of the data alone
    private static byte[] PacklikeObject(int type, ReadOnlySpan<byte> data)
    {
        var bytes = new List<byte>();
        long size = data.Length;

        byte first = (byte)((type << 4) | (int)(size & 0x0f));
        size >>= 4;
        bytes.Add(size != 0 ? (byte)(first | 0x80) : first);

        while (size != 0)
        {
            byte next = (byte)(size & 0x7f);
            size >>= 7;
            bytes.Add(size != 0 ? (byte)(next | 0x80) : next);
        }

        bytes.AddRange(TestPackBuilder.Deflate(data));
        return [.. bytes];
    }

    private byte[] ReadObject(LooseObjectFixture fixture, bool streaming, out GitObjectType type)
    {
        using var odb = this.Open(fixture.IdType);
        var id = IdOf(fixture);

        if (!streaming)
        {
            var obj = odb.Read(in id);
            type = obj.ObjectType;
            return obj.ObjectData.ToArray();
        }

        using var stream = odb.OpenReadStream(in id, out type);
        using var result = new MemoryStream();
        stream.CopyTo(result);
        return result.ToArray();
    }

    private void AssertRejected(LooseObjectFixture fixture, bool streaming, string messagePart)
    {
        var exception = Assert.Throws<GitObjectDatabaseException>(() => this.ReadObject(fixture, streaming, out _));
        Assert.Contains(messagePart, exception.Message);
    }

    [Theory(DisplayName = "Loose: an object whose zlib checksum is wrong is rejected")]
    [InlineData(false)]
    [InlineData(true)]
    public void RejectsWrongChecksum(bool streaming)
    {
        var fixture = LooseObjectData.Get(Commit);
        byte[] bytes = (byte[])fixture.StoredBytes.Clone();
        bytes[^1] ^= 1;

        this.WriteRawObject(fixture, bytes);

        this.AssertRejected(fixture, streaming, "corrupt");
    }

    // All of the file must be used up; git reports "garbage at end of loose object"
    [Theory(DisplayName = "Loose: an object with data after its zlib stream is rejected")]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(100, false)]
    [InlineData(100, true)]
    public void RejectsTrailingData(int extra, bool streaming)
    {
        var fixture = LooseObjectData.Get(Commit);

        this.WriteRawObject(fixture, [.. fixture.StoredBytes, .. new byte[extra]]);

        this.AssertRejected(fixture, streaming, "garbage");
    }

    [Theory(DisplayName = "Loose: an object which doesn't inflate to the size its header states is rejected")]
    [InlineData(-1, false)]
    [InlineData(-1, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    public void RejectsSizeMismatch(int sizeDifference, bool streaming)
    {
        var fixture = LooseObjectData.Get(Commit);

        this.WriteRawObject(fixture, StandardObject(fixture, fixture.Data.Length + sizeDifference));

        this.AssertRejected(fixture, streaming, "size does not match");
    }

    [Theory(DisplayName = "Loose: an object whose header is in the same piece of output as all of its data is read")]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadsObjectWhoseDataFollowsTheHeader(bool streaming)
    {
        // "zero" is an empty blob, so the zlib stream ends right after the header
        var fixture = LooseObjectData.Get("zero");
        this.WriteObjectFile(fixture);

        Assert.Empty(this.ReadObject(fixture, streaming, out var type));
        Assert.Equal(GitObjectType.Blob, type);
    }

    [Theory(DisplayName = "Loose: an object in the old pack style format is read")]
    [InlineData("commit", false)]
    [InlineData("commit", true)]
    [InlineData("zero", false)]
    [InlineData("zero", true)]
    public void ReadsPacklikeObject(string name, bool streaming)
    {
        var fixture = LooseObjectData.Get(name);
        this.WriteRawObject(fixture, PacklikeObject((int)fixture.Type, fixture.Data));

        Assert.Equal(fixture.Data, this.ReadObject(fixture, streaming, out var type));
        Assert.Equal(fixture.Type, type);

        using var odb = this.Open(fixture.IdType);
        var id = IdOf(fixture);

        Assert.True(odb.TryReadHeader(in id, out long size, out type));
        Assert.Equal(fixture.Data.Length, size);
        Assert.Equal(fixture.Type, type);
    }

    [Theory(DisplayName = "Loose: an object in the old pack style format is checked like any other")]
    [InlineData(false)]
    [InlineData(true)]
    public void RejectsPacklikeObjectWithTrailingData(bool streaming)
    {
        var fixture = LooseObjectData.Get(Commit);
        this.WriteRawObject(fixture, [.. PacklikeObject((int)fixture.Type, fixture.Data), 0]);

        this.AssertRejected(fixture, streaming, "garbage");
    }

    [Theory(DisplayName = "Loose: an object in the old pack style format whose type is a delta is rejected")]
    [InlineData(6, false)] // An offset delta
    [InlineData(6, true)]
    [InlineData(7, false)] // A reference delta
    [InlineData(7, true)]
    public void RejectsPacklikeDelta(int type, bool streaming)
    {
        var fixture = LooseObjectData.Get(Commit);
        this.WriteRawObject(fixture, PacklikeObject(type, fixture.Data));

        this.AssertRejected(fixture, streaming, "Invalid header");
    }

    private static UnixFileMode CurrentUmask()
    {
        var previous = Syscall.umask((FilePermissions)0);
        Syscall.umask(previous);

        return (UnixFileMode)(int)previous;
    }

    private void AssertWritePermissions(UnixFileMode dirMode, UnixFileMode fileMode, UnixFileMode expectedDirMode, UnixFileMode expectedFileMode)
    {
        const UnixFileMode mask = (UnixFileMode)0x1FF; // rwxrwxrwx
        var umask = CurrentUmask();

        using var odb = new GitObjectDatabase(GitObjectIDType.SHA1);
        odb.AddBackend(
            GitObjectDatabase.LooseBackend(
                this.objectsDirectory,
                new GitObjectDatabaseLooseBackendOptions { DirectoryMode = dirMode, FileMode = fileMode, ObjectIdType = GitObjectIDType.SHA1 }),
            1);

        odb.Write("Test data\n"u8, GitObjectType.Blob);

        string directory = Path.Combine(this.objectsDirectory, "67");
        string file = Path.Combine(directory, "b808feb36201507a77f85e6d898f0a2836e4a5");

        Assert.Equal(expectedDirMode & ~umask & mask, File.GetUnixFileMode(directory) & mask);
        Assert.Equal(expectedFileMode & ~umask & mask, File.GetUnixFileMode(file) & mask);
    }

    private const UnixFileMode Mode0777 = (UnixFileMode)0x1FF;
    private const UnixFileMode Mode0666 = (UnixFileMode)0x1B6;
    private const UnixFileMode Mode0444 = (UnixFileMode)0x124;

    [FactOnUnix(DisplayName = "Loose: standard permissions")]
    public void PermissionsStandard() => this.AssertWritePermissions(0, 0, Mode0777, Mode0444);

    [FactOnUnix(DisplayName = "Loose: read-only permissions")]
    public void PermissionsReadOnly() => this.AssertWritePermissions(Mode0777, Mode0444, Mode0777, Mode0444);

    [FactOnUnix(DisplayName = "Loose: read-write permissions")]
    public void PermissionsReadWrite() => this.AssertWritePermissions(Mode0777, Mode0666, Mode0777, Mode0666);
}
