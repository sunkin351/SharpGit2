using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.ObjectDB.Backends.Loose;

namespace SharpGit2.Managed.Tests.ObjectDB;

/// <summary>
/// Exercises the loose backend on its own, without going through a <see cref="GitObjectDatabase"/>.
/// </summary>
public sealed class LooseBackendDirectTests : IDisposable
{
    private static readonly byte[] BlobData = "Some blob contents for the loose backend.\n"u8.ToArray();

    private readonly string objectsDirectory = Path.Combine(Path.GetTempPath(), $"{nameof(LooseBackendDirectTests)}_{Guid.NewGuid():N}");
    private readonly IGitObjectDatabaseBackend backend;

    public LooseBackendDirectTests()
    {
        Directory.CreateDirectory(this.objectsDirectory);

        this.backend = GitObjectDatabase.LooseBackend(
            this.objectsDirectory,
            new GitObjectDatabaseLooseBackendOptions { CompressionLevel = 1, ObjectIdType = GitObjectIDType.SHA1 });
    }

    public void Dispose()
    {
        this.backend.Dispose();

        foreach (string file in Directory.EnumerateFiles(this.objectsDirectory, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(this.objectsDirectory, true);
    }

    private GitObjectID WriteBlob()
    {
        var id = GitObjectDatabase.Hash(BlobData, GitObjectType.Blob, GitObjectIDType.SHA1);

        this.backend.Write(in id, BlobData, GitObjectType.Blob);

        return id;
    }

    private string ObjectPath(GitObjectID id)
    {
        string hex = id.ToString();

        return Path.Join(this.objectsDirectory, hex.AsSpan(..2), hex.AsSpan(2..));
    }

    [Fact(DisplayName = "Loose: Write creates the fan-out directory and leaves no temporary files")]
    public void WriteCreatesObject()
    {
        var id = this.WriteBlob();

        Assert.True(File.Exists(this.ObjectPath(id)));
        Assert.Empty(Directory.GetFiles(this.objectsDirectory));
        Assert.True(this.backend.Exists(in id));
    }

    [Fact(DisplayName = "Loose: Written objects can be read back")]
    public void WriteThenRead()
    {
        var id = this.WriteBlob();

        using var destination = new ArrayPoolBufferWriter<byte>();

        Assert.True(this.backend.TryRead(in id, destination, out var type));
        Assert.Equal(GitObjectType.Blob, type);
        Assert.Equal(BlobData, destination.WrittenSpan.ToArray());
    }

    [Fact(DisplayName = "Loose: Written objects have a readable header")]
    public void WriteThenReadHeader()
    {
        var id = this.WriteBlob();

        Assert.True(this.backend.TryReadHeader(in id, out long size, out var type));
        Assert.Equal(GitObjectType.Blob, type);
        Assert.Equal(BlobData.Length, size);
    }

    [Fact(DisplayName = "Loose: Written objects can be read as a stream")]
    public void WriteThenReadStream()
    {
        var id = this.WriteBlob();

        Assert.True(this.backend.TryReadStream(in id, out var type, out _, out var stream));

        using (stream)
        using (var result = new MemoryStream())
        {
            stream.CopyTo(result);

            Assert.Equal(GitObjectType.Blob, type);
            Assert.Equal(BlobData, result.ToArray());
        }
    }

    [FactOnUnix(DisplayName = "Loose: Written objects are read-only")]
    public void WrittenObjectsAreReadOnly()
    {
        var id = this.WriteBlob();

        string filePath = this.ObjectPath(id);
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal((FileAttributes)0, File.GetAttributes(filePath) & FileAttributes.ReadOnly);
        }
        else
        {
            Assert.Equal(
                UnixFileMode.None,
                File.GetUnixFileMode(filePath) & (UnixFileMode.UserWrite | UnixFileMode.GroupWrite | UnixFileMode.OtherWrite));
        }
    }

    [Fact(DisplayName = "Loose: Freshen updates the timestamps of a read-only object")]
    public void FreshenUpdatesTimestamps()
    {
        var id = this.WriteBlob();
        string path = this.ObjectPath(id);

        var old = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, old);
        File.SetLastAccessTimeUtc(path, old);

        Assert.True(this.backend.Freshen(in id));

        Assert.True(File.GetLastWriteTimeUtc(path) > old.AddYears(1));
        Assert.True(File.GetLastAccessTimeUtc(path) > old.AddYears(1));
    }

    [Fact(DisplayName = "Loose: Freshen returns false for missing objects")]
    public void FreshenMissing()
    {
        var id = GitObjectDatabase.Hash(BlobData, GitObjectType.Blob, GitObjectIDType.SHA1);

        Assert.False(this.backend.Freshen(in id));
    }

    [Fact(DisplayName = "Loose: The database's fsync setting applies even when it is set after the backend was added")]
    public void FsyncFollowsDatabaseSetting()
    {
        var loose = (GitOdbLooseBackend)this.backend;

        Assert.False(loose.ShouldFsync); // Standalone, with no flags

        using var odb = new GitObjectDatabase(GitObjectIDType.SHA1);
        odb.AddBackend(loose, 0);

        Assert.False(loose.ShouldFsync);

        odb.FsyncObjectFiles = true; // What the owning repository does once it has read its configuration

        Assert.True(loose.ShouldFsync);

        // Both the direct and the streamed write paths work with it on
        var id = this.WriteBlob();
        Assert.True(File.Exists(this.ObjectPath(id)));

        byte[] other = "Another blob, streamed.\n"u8.ToArray();
        using (var stream = odb.OpenWriteStream(other.Length, GitObjectType.Blob))
        {
            stream.Write(other);
            Assert.True(odb.Exists(stream.FinalizeWrite()));
        }
    }

    [Fact(DisplayName = "Loose: The FSync option turns fsync on for a standalone backend")]
    public void FsyncOption()
    {
        using var other = (GitOdbLooseBackend)GitObjectDatabase.LooseBackend(
            this.objectsDirectory,
            new GitObjectDatabaseLooseBackendOptions { Flags = GitObjectDatabaseLooseBackendFlags.FSync, ObjectIdType = GitObjectIDType.SHA1 });

        Assert.True(other.ShouldFsync);
    }
}
