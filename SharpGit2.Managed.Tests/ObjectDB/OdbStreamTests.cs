using System.Buffers;
using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed.Tests.ObjectDB;

public sealed class OdbWriteStreamTests : IDisposable
{
    private readonly string objectsDirectory = Path.Combine(Path.GetTempPath(), $"{nameof(OdbWriteStreamTests)}_{Guid.NewGuid():N}");
    private readonly GitObjectDatabase odb = new(GitObjectIDType.SHA1);
    private readonly BufferingBackend? bufferingBackend;

    public OdbWriteStreamTests() : this(false)
    {
    }

    // xUnit needs a single public constructor, so the variants are created through the factory below
    private OdbWriteStreamTests(bool buffering)
    {
        Directory.CreateDirectory(this.objectsDirectory);

        var loose = GitObjectDatabase.LooseBackend(
            this.objectsDirectory,
            new GitObjectDatabaseLooseBackendOptions { CompressionLevel = 1, ObjectIdType = GitObjectIDType.SHA1 });

        if (buffering)
        {
            this.bufferingBackend = new BufferingBackend(loose);
            this.odb.AddBackend(this.bufferingBackend, 0);
        }
        else
        {
            this.odb.AddBackend(loose, 0);
        }
    }

    public void Dispose()
    {
        this.odb.Dispose();

        foreach (string file in Directory.EnumerateFiles(this.objectsDirectory, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(this.objectsDirectory, true);
    }

    private static byte[] MakeData(int length)
    {
        var data = new byte[length];
        new Random(length).NextBytes(data);
        return data;
    }

    private string[] StoredFiles() => Directory.GetFiles(this.objectsDirectory, "*", SearchOption.AllDirectories);

    public static TheoryData<bool, int, int> WriteCases()
    {
        var cases = new TheoryData<bool, int, int>();

        foreach (bool buffering in new[] { false, true })
        {
            foreach (int size in new[] { 0, 1, 100, 70_000 })
            {
                cases.Add(buffering, size, 7);
                cases.Add(buffering, size, 4096);
            }
        }

        return cases;
    }

    [Theory(DisplayName = "Streamed writes produce the same ID as hashing the object, and can be read back")]
    [MemberData(nameof(WriteCases))]
    public void ChunkedWriteMatchesHash(bool buffering, int size, int chunkSize)
    {
        using var test = new OdbWriteStreamTests(buffering);

        byte[] data = MakeData(size);
        var expected = GitObjectDatabase.Hash(data, GitObjectType.Blob, GitObjectIDType.SHA1);

        GitObjectID id;
        using (var stream = test.odb.OpenWriteStream(size, GitObjectType.Blob))
        {
            for (int offset = 0; offset < data.Length; offset += chunkSize)
            {
                stream.Write(data.AsSpan(offset, Math.Min(chunkSize, data.Length - offset)));
            }

            id = stream.FinalizeWrite();
        }

        Assert.True(GitObjectID.Equals(in expected, in id));
        Assert.True(test.odb.Exists(in id));

        var stored = test.odb.Read(in id);

        Assert.NotNull(stored);
        Assert.Equal(GitObjectType.Blob, stored.ObjectType);
        Assert.Equal(data, stored.ObjectData.ToArray());
    }

    [Fact(DisplayName = "Streamed writes of other object types are hashed with their own header")]
    public void WriteOtherType()
    {
        byte[] data = "tree 0000000000000000000000000000000000000000\nauthor nobody\n\nmessage\n"u8.ToArray();
        var expected = GitObjectDatabase.Hash(data, GitObjectType.Commit, GitObjectIDType.SHA1);

        using var stream = this.odb.OpenWriteStream(data.Length, GitObjectType.Commit);
        stream.Write(data);

        Assert.True(GitObjectID.Equals(in expected, stream.FinalizeWrite()));
    }

    [Fact(DisplayName = "Finalizing a stream that received less than the declared size fails and stores nothing")]
    public void ShortWrite()
    {
        byte[] data = MakeData(10);

        using (var stream = this.odb.OpenWriteStream(data.Length, GitObjectType.Blob))
        {
            stream.Write(data.AsSpan(0, 5));

            Assert.Throws<GitObjectDatabaseException>(() => stream.FinalizeWrite());
        }

        var id = GitObjectDatabase.Hash(data, GitObjectType.Blob, GitObjectIDType.SHA1);

        Assert.False(this.odb.Exists(in id));
        Assert.Empty(this.StoredFiles());
    }

    [Fact(DisplayName = "Writing more than the declared size fails")]
    public void OverlongWrite()
    {
        using var stream = this.odb.OpenWriteStream(5, GitObjectType.Blob);

        stream.Write(MakeData(3));

        Assert.Throws<InvalidOperationException>(() => stream.Write(MakeData(3)));
    }

    [Fact(DisplayName = "A stream that was disposed without finalizing stores nothing")]
    public void DisposeWithoutFinalize()
    {
        using (var stream = this.odb.OpenWriteStream(10, GitObjectType.Blob))
        {
            stream.Write(MakeData(10));
        }

        Assert.Empty(this.StoredFiles());
    }

    [Fact(DisplayName = "A stream can only be finalized once, and not written to afterwards")]
    public void FinalizeTwice()
    {
        using var stream = this.odb.OpenWriteStream(4, GitObjectType.Blob);

        stream.Write(MakeData(4));
        stream.FinalizeWrite();

        Assert.Throws<InvalidOperationException>(() => stream.FinalizeWrite());
        Assert.Throws<InvalidOperationException>(() => stream.Write(MakeData(0)));
    }

    [Fact(DisplayName = "A disposed stream cannot be used")]
    public void UseAfterDispose()
    {
        var stream = this.odb.OpenWriteStream(4, GitObjectType.Blob);
        stream.Dispose();

        Assert.Throws<ObjectDisposedException>(() => stream.Write(MakeData(1)));
        Assert.Throws<ObjectDisposedException>(() => stream.FinalizeWrite());
    }

    [Fact(DisplayName = "A write stream rejects reads")]
    public void WriteStreamRejectsReads()
    {
        using var stream = this.odb.OpenWriteStream(4, GitObjectType.Blob);

        Assert.Throws<NotSupportedException>(() => stream.Read(new byte[1]));
    }

    [Fact(DisplayName = "Database.Write falls back to a stream when the backend's Write fails")]
    public void DatabaseWriteFallback()
    {
        using var test = new OdbWriteStreamTests(true);
        test.bufferingBackend!.FailNextWrite = true;

        byte[] data = MakeData(1000);
        var expected = GitObjectDatabase.Hash(data, GitObjectType.Blob, GitObjectIDType.SHA1);

        var id = test.odb.Write(data, GitObjectType.Blob);

        Assert.True(GitObjectID.Equals(in expected, in id));
        Assert.Equal(2, test.bufferingBackend.WriteCalls); // The failed attempt, then the one from the buffered stream
        Assert.True(test.odb.Exists(in id));
    }

    /// <summary>
    /// Wraps another backend, but only offers <see cref="IGitObjectDatabaseBackend.Write"/>, so the database has to buffer streams itself.
    /// </summary>
    private sealed class BufferingBackend(IGitObjectDatabaseBackend inner) : IGitObjectDatabaseBackend
    {
        public bool FailNextWrite { get; set; }
        public int WriteCalls { get; private set; }

        public GitObjectDatabase Database { get; set; } = null!;

        public GitOdbBackendSupportedOperations SupportedOperations => inner.SupportedOperations & ~(GitOdbBackendSupportedOperations.WriteStream);

        public void Write(in GitObjectID id, ReadOnlySpan<byte> objectData, GitObjectType type)
        {
            this.WriteCalls++;

            if (this.FailNextWrite)
            {
                this.FailNextWrite = false;
                throw new IOException("Simulated failure");
            }

            inner.Write(in id, objectData, type);
        }

        public bool TryRead(in GitObjectID id, IBufferWriter<byte> destination, out GitObjectType type) => inner.TryRead(in id, destination, out type);

        public GitOdbPrefixResult TryReadPrefix(in GitObjectID prefixId, ushort prefixLength, out GitObjectID foundId, IBufferWriter<byte> destination, out GitObjectType type)
            => inner.TryReadPrefix(in prefixId, prefixLength, out foundId, destination, out type);

        public bool TryReadHeader(in GitObjectID id, out long size, out GitObjectType type) => inner.TryReadHeader(in id, out size, out type);

        public GitOdbPrefixResult TryReadHeaderPrefix(in GitObjectID prefixId, ushort prefixLength, out GitObjectID foundId, out long size, out GitObjectType type)
            => inner.TryReadHeaderPrefix(in prefixId, prefixLength, out foundId, out size, out type);

        public bool TryReadStream(in GitObjectID id, out GitObjectType type, out long size, [NotNullWhen(true)] out Stream? stream) => inner.TryReadStream(in id, out type, out size, out stream);

        public GitOdbStream WriteStream(long sizeHint, GitObjectType type) => throw new NotSupportedException();

        public bool Exists(in GitObjectID id) => inner.Exists(in id);

        public GitOdbPrefixResult ExistsPrefix(in GitObjectID prefixId, ushort prefixLength, out GitObjectID foundId) => inner.ExistsPrefix(in prefixId, prefixLength, out foundId);

        public void Refresh() => inner.Refresh();

        public IGitObjectDatabaseWritePack WritePack(GitObjectDatabase objectDatabase, GitIndexerProgressCallback? progressCallback) => throw new NotSupportedException();

        public void WriteMultiPackIndex() => throw new NotSupportedException();

        public bool Freshen(in GitObjectID id) => inner.Freshen(in id);

        public IEnumerator<GitObjectID> GetEnumerator() => inner.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();

        public void Dispose() => inner.Dispose();
    }
}

public sealed class OdbReadStreamTests
{
    private static readonly FieldInfo HashField = typeof(GitOdbStream).GetField("_hashContext", BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static MemoryStream Source(int length) => new(Enumerable.Range(0, length).Select(i => (byte)i).ToArray());

    private static TestStream Open(GitOdbStreamType mode, int declared, int available)
    {
        var stream = new TestStream(mode, Source(available));
        stream.PostInitialize(GitObjectType.Blob, declared, GitObjectIDType.SHA1);
        return stream;
    }

    [Fact(DisplayName = "Reads are limited to the declared size")]
    public void ReadsAreClamped()
    {
        using var stream = Open(GitOdbStreamType.ReadOnly, 6, 10);

        var buffer = new byte[100];

        Assert.Equal(6, stream.Read(buffer));
        Assert.Equal(new byte[] { 0, 1, 2, 3, 4, 5 }, buffer[..6]);
        Assert.Equal(6, stream.BytesRead);
        Assert.Equal(0, stream.Read(buffer));
        Assert.Equal(6, stream.Length);
    }

    [Fact(DisplayName = "Reads can be split across several calls")]
    public void ReadsInPieces()
    {
        using var stream = Open(GitOdbStreamType.ReadOnly, 10, 10);

        var buffer = new byte[4];
        var result = new List<byte>();

        int read;
        while ((read = stream.Read(buffer)) > 0)
        {
            result.AddRange(buffer.Take(read));
        }

        Assert.Equal(Enumerable.Range(0, 10).Select(i => (byte)i), result);
    }

    [Fact(DisplayName = "Data ending before the declared size is an error")]
    public void TruncatedData()
    {
        using var stream = Open(GitOdbStreamType.ReadOnly, 10, 4);

        var buffer = new byte[100];

        Assert.Equal(4, stream.Read(buffer));
        Assert.Throws<GitObjectDatabaseException>(() => stream.Read(buffer));
        Assert.Throws<InvalidOperationException>(() => stream.Read(buffer)); // Faulted
    }

    [Fact(DisplayName = "A backend reporting more bytes than requested is an error")]
    public void BogusReadCount()
    {
        using var stream = Open(GitOdbStreamType.ReadOnly, 10, 10);
        stream.ReportedExtra = 5;

        Assert.Throws<InvalidOperationException>(() => stream.Read(new byte[4]));
    }

    [Fact(DisplayName = "A read stream rejects writes and finalizing")]
    public void ReadStreamRejectsWrites()
    {
        using var stream = Open(GitOdbStreamType.ReadOnly, 4, 4);

        Assert.Throws<NotSupportedException>(() => stream.Write(new byte[1]));
        Assert.Throws<NotSupportedException>(() => stream.FinalizeWrite());
    }

    [Fact(DisplayName = "A stream cannot be used before it is initialized by a database, or initialized twice")]
    public void InitializationRules()
    {
        using var stream = new TestStream(GitOdbStreamType.ReadOnly, Source(4));

        Assert.Throws<InvalidOperationException>(() => stream.Read(new byte[1]));

        stream.PostInitialize(GitObjectType.Blob, 4, GitObjectIDType.SHA1);

        Assert.Throws<InvalidOperationException>(() => stream.PostInitialize(GitObjectType.Blob, 4, GitObjectIDType.SHA1));
    }

    [Fact(DisplayName = "Only streams that can be written to get a hash context")]
    public void HashContextOnlyForWrites()
    {
        using var read = Open(GitOdbStreamType.ReadOnly, 4, 4);
        using var write = Open(GitOdbStreamType.WriteOnly, 4, 4);
        using var both = Open(GitOdbStreamType.ReadWrite, 4, 4);

        Assert.Null(HashField.GetValue(read));
        Assert.NotNull(HashField.GetValue(write));
        Assert.NotNull(HashField.GetValue(both));
    }

    [Fact(DisplayName = "A read/write stream tracks reads and writes separately")]
    public void ReadWriteStream()
    {
        using var stream = Open(GitOdbStreamType.ReadWrite, 4, 4);

        stream.Write(new byte[] { 9, 9 });
        Assert.Equal(2, stream.Read(new byte[2]));

        Assert.Equal(2, stream.ReceivedBytes);
        Assert.Equal(2, stream.BytesRead);
    }

    [Fact(DisplayName = "Streams reject object types that cannot be hashed")]
    public void InvalidObjectType()
    {
        using var stream = new TestStream(GitOdbStreamType.WriteOnly, Source(0));

        Assert.Throws<GitObjectDatabaseException>(() => stream.PostInitialize(GitObjectType.Invalid, 0, GitObjectIDType.SHA1));
    }

    private sealed class TestStream(GitOdbStreamType mode, MemoryStream source) : GitOdbStream(null!, mode)
    {
        public int ReportedExtra { get; set; }

        protected override int ReadCore(Span<byte> buffer) => source.Read(buffer) + this.ReportedExtra;

        protected override void WriteCore(ReadOnlySpan<byte> buffer)
        {
        }
    }
}
