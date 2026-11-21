using System.Text;

namespace SharpGit2.Managed.Tests;

public class ObjectLookupPrefixTests : SharpGit2RepositoryTestBase
{
    private const string CommitHex = "258f0e2a959a364e40ed6603d5d44fbb24765b10";

    public ObjectLookupPrefixTests()
    {
        this.InitSandbox(nameof(ObjectLookupPrefixTests), null, "testrepo.git");
    }

    private static GitObjectID Oid(string hex) => GitObjectID.Parse(hex, GitObjectIDType.SHA1);

    [Fact(DisplayName = "Prefix lookup: resolves to the same cached object as a lookup by full ID")]
    public void PrefixLookupSharesTheCache()
    {
        var repo = this.Repository!;
        var id = Oid(CommitHex);

        var viaPrefix = repo.Objects.LookupPrefix(in id, 8);
        var viaId = repo.Objects.Lookup(in id);

        Assert.IsType<GitCommit>(viaPrefix);
        Assert.Same(viaId, viaPrefix);
        Assert.Same(viaId, repo.Objects.LookupCommitPrefix(in id, 12));
    }

    [Fact(DisplayName = "Prefix lookup: a requested type that does not match is rejected")]
    public void PrefixLookupChecksType()
    {
        var repo = this.Repository!;
        var id = Oid(CommitHex);

        Assert.Throws<GitObjectDatabaseException>(() => repo.Objects.LookupBlobPrefix(in id, 8));
        Assert.Throws<GitObjectDatabaseException>(() => repo.Objects.LookupTreePrefix(in id, 8));

        // The failed lookups did not poison the cache for the right type.
        Assert.IsType<GitCommit>(repo.Objects.LookupCommitPrefix(in id, 8));
    }

    [Fact(DisplayName = "Prefix lookup: a prefix that matches nothing is not found")]
    public void PrefixLookupNotFound()
    {
        var repo = this.Repository!;
        var id = Oid("0000000000000000000000000000000000000001");

        Assert.False(repo.Objects.TryLookupPrefix(in id, 8, out var obj));
        Assert.Null(obj);
        Assert.Throws<GitObjectNotFoundException>(() => repo.Objects.LookupPrefix(in id, 8));
    }

    [Fact(DisplayName = "Prefix lookup: an ambiguous prefix is an error, not a miss")]
    public void PrefixLookupAmbiguous()
    {
        var repo = this.Repository!;
        var odb = repo.ObjectDatabase;

        // Write blobs until two share their first four hex digits, the shortest prefix allowed.
        var seen = new Dictionary<string, GitObjectID>();
        GitObjectID? ambiguous = null;

        for (int i = 0; i < 20000 && ambiguous == null; ++i)
        {
            var id = odb.Write(Encoding.ASCII.GetBytes($"ambiguous prefix blob {i}"), GitObjectType.Blob);
            string prefix = id.ToString()[..4];

            if (!seen.TryAdd(prefix, id))
            {
                ambiguous = id;
            }
        }

        Assert.NotNull(ambiguous);
        var query = ambiguous.Value;

        Assert.Throws<GitObjectDatabaseException>(() => repo.Objects.LookupPrefix(in query, 4));
        Assert.Throws<GitObjectDatabaseException>(() => repo.Objects.TryLookupPrefix(in query, 4, out _));

        // Longer prefixes tell the two apart.
        Assert.IsType<GitBlob>(repo.Objects.LookupPrefix(in query, 40));
    }

    [Fact(DisplayName = "Prefix lookup: a large blob is streamed, not read into memory")]
    public void PrefixLookupStreamsLargeBlobs()
    {
        var repo = this.Repository!;

        byte[] content = new byte[200 * 1024];
        new Random(1234).NextBytes(content);

        var id = repo.ObjectDatabase.Write(content, GitObjectType.Blob);

        var blob = repo.Objects.LookupBlobPrefix(in id, 10);

        Assert.True(blob.RequiresStreaming);
        Assert.Equal(content.Length, blob.RawSize);
        Assert.False(blob.TryGetSpan(out _));

        using var stream = blob.GetContentStream();
        using var copy = new MemoryStream();
        stream.CopyTo(copy);

        Assert.Equal(content, copy.ToArray());

        // Same blob as a lookup by the full ID; not the same instance, as it's over the blob cache limit
        // (GitOptions.GetCacheObjectLimit).
        var full = repo.Objects.LookupBlob(in id);
        Assert.NotSame(blob, full);
        Assert.Equal(blob.ObjectID, full.ObjectID);
        Assert.True(full.RequiresStreaming);
    }

    [Fact(DisplayName = "Prefix lookup: a small blob is loaded into memory")]
    public void PrefixLookupLoadsSmallBlobs()
    {
        var repo = this.Repository!;

        var id = repo.ObjectDatabase.Write("small blob"u8, GitObjectType.Blob);

        var blob = repo.Objects.LookupBlobPrefix(in id, 10);

        Assert.False(blob.RequiresStreaming);
        Assert.True(blob.TryGetSpan(out var span));
        Assert.Equal("small blob", Encoding.ASCII.GetString(span));
    }
}
