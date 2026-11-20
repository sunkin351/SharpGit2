using System.Buffers.Binary;
using System.Security.Cryptography;

using SharpGit2.Managed.CommitGraph;
using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed.Tests.Graph;

/// <summary>
/// Tests of the commit-graph reader, including the behavior that follows git. More writer tests are in
/// <see cref="CommitGraphWriterTests"/>.
/// </summary>
public sealed class CommitGraphTests : SharpGit2RepositoryTestBase
{
    private static GitObjectID Oid(string hex) => GitObjectID.Parse(hex, GitObjectIDType.SHA1);

    private static GitCommitGraph.Entry Find(GitCommitGraphFile file, string hex)
    {
        var id = Oid(hex);

        Assert.Equal(GitOdbPrefixResult.Found, file.TryFindPrefixEntry(in id, (ushort)GitObjectIDType.SHA1.HexSize, out var entry));
        Assert.NotNull(entry);
        Assert.Equal(id, entry.CommitOid);

        return entry;
    }

    [Fact]
    public void Parse()
    {
        using var repo = GitRepository.Open(Fixture("testrepo.git"));
        string path = Path.Combine(repo.RepositoryPath!, "objects/info/commit-graph");

        using var file = GitCommitGraphFile.Open(path, GitObjectIDType.SHA1);
        Assert.False(file.NeedsRefresh(path));

        var e = Find(file, "5001298e0c09ad9c34e4249bc5801c75e9754fa5");
        Assert.Equal(Oid("418382dff1ffb8bdfba833f4d8bbcde58b1e7f47"), e.TreeOid);
        Assert.Equal(1, e.Generation);
        Assert.Equal(1273610423, e.CommitTime);
        Assert.Equal(0, e.ParentCount);

        e = Find(file, "be3563ae3f795b2b4353bcce3a527ad0a4f7f644");
        Assert.Equal(5, e.Generation);
        Assert.Equal(1274813907, e.CommitTime);
        Assert.Equal(2, e.ParentCount);

        var parent = file.EntryParent(e, 0);
        Assert.Equal(Oid("9fd738e8f7967c078dceed8190330fc8648ee56a"), parent.CommitOid);
        Assert.Equal(4, parent.Generation);

        parent = file.EntryParent(e, 1);
        Assert.Equal(Oid("c47800c7266a2be04c571c04d5a6614691ea99bd"), parent.CommitOid);
        Assert.Equal(3, parent.Generation);
    }

    [Fact]
    public void ParseOctopusMerge()
    {
        using var repo = GitRepository.Open(Fixture("merge-recursive/.gitted"));
        string path = Path.Combine(repo.RepositoryPath!, "objects/info/commit-graph");

        using var file = GitCommitGraphFile.Open(path, GitObjectIDType.SHA1);

        var e = Find(file, "d71c24b3b113fd1d1909998c5bfe33b86a65ee03");
        Assert.Equal(Oid("348f16ffaeb73f319a75cec5b16a0a47d2d5e27c"), e.TreeOid);
        Assert.Equal(7, e.Generation);
        Assert.Equal(1447083009, e.CommitTime);
        Assert.Equal(3, e.ParentCount);

        var parent = file.EntryParent(e, 0);
        Assert.Equal(Oid("ad2ace9e15f66b3d1138922e6ffdc3ea3f967fa6"), parent.CommitOid);
        Assert.Equal(6, parent.Generation);

        parent = file.EntryParent(e, 1);
        Assert.Equal(Oid("483065df53c0f4a02cdc6b2910b05d388fc17ffb"), parent.CommitOid);
        Assert.Equal(2, parent.Generation);

        parent = file.EntryParent(e, 2);
        Assert.Equal(Oid("815b5a1c80ca749d705c7aa0cb294a00cbedd340"), parent.CommitOid);
        Assert.Equal(6, parent.Generation);
    }

    [Fact]
    public void Writer()
    {
        using var repo = GitRepository.Open(Fixture("testrepo.git"));

        var writer = new GitCommitGraphWriter(
            Path.Combine(repo.RepositoryPath!, "objects/info"),
            new GitCommitGraphWriterOptions { OidType = GitObjectIDType.SHA1 });

        // Equivalent to: git commit-graph write --reachable
        var walk = new GitRevWalk(repo);
        walk.PushGlob("refs/*");
        writer.AddRevWalk(walk);

        byte[] graph = writer.Dump();
        byte[] expected = File.ReadAllBytes(Path.Combine(repo.RepositoryPath!, "objects/info/commit-graph"));

        Assert.Equal(expected, graph);
    }

    [Fact]
    public void Validate()
    {
        using var repo = GitRepository.Open(Fixture("testrepo.git"));

        // GitCommitGraph.Open validates
        using var graph = GitCommitGraph.Open(Path.Combine(repo.RepositoryPath!, "objects"), GitObjectIDType.SHA1);
        Assert.Equal(GitObjectIDType.SHA1, graph.OidType);
    }

    [Fact]
    public void ValidateCorrupt()
    {
        string objectsDir = this.SandboxObjectsDir();

        // A corrupt checksum at the end of the commit graph file
        using (var stream = new FileStream(GraphPath(objectsDir), FileMode.Open, FileAccess.Write))
        {
            stream.Seek(-5, SeekOrigin.End);
            stream.Write([0, 0]);
        }

        Assert.Throws<GitObjectDatabaseException>(() => GitCommitGraph.Open(objectsDir, GitObjectIDType.SHA1));
    }

    [Fact]
    public void CorruptGraphFallsBackToObjectDatabase()
    {
        // The walks ignore an error from reading the commit graph file, as git's walks do
        string objectsDir = this.SandboxObjectsDir();
        RewriteGraph(objectsDir, data => data[0] = (byte)'X'); // bad signature

        using var repo = GitRepository.Open(Path.GetDirectoryName(objectsDir)!);
        Assert.Null(repo.ObjectDatabase.GetCommitGraphFile());

        var (count, headGeneration) = Walk(repo);
        Assert.Equal(15, count);
        Assert.Equal(0u, headGeneration); // the commits came from the object database
    }

    [Fact]
    public void EmptyGraphFallsBackToObjectDatabase()
    {
        // An empty file can't be mapped
        string objectsDir = this.SandboxObjectsDir();
        File.WriteAllBytes(GraphPath(objectsDir), []);

        Assert.Throws<GitObjectDatabaseException>(() => GitCommitGraph.Open(objectsDir, GitObjectIDType.SHA1));

        using var repo = GitRepository.Open(Path.GetDirectoryName(objectsDir)!);
        Assert.Equal((15, 0u), Walk(repo));
    }

    [Fact]
    public void HashVersionMustMatch()
    {
        // git rejects a hash version that isn't the repository's
        string objectsDir = this.SandboxObjectsDir();
        RewriteGraph(objectsDir, data => data[5] = 2);

        var ex = Assert.Throws<GitObjectDatabaseException>(() => GitCommitGraphFile.Open(GraphPath(objectsDir), GitObjectIDType.SHA1));
        Assert.Contains("Hash version 2", ex.Message);

        using var repo = GitRepository.Open(Path.GetDirectoryName(objectsDir)!);
        Assert.Equal((15, 0u), Walk(repo));
    }

    [Fact]
    public void BaseGraphsAreRejected()
    {
        // A base graph count is only valid in a commit-graph chain (git dies on the first parent)
        string objectsDir = this.SandboxObjectsDir();
        RewriteGraph(objectsDir, data => data[7] = 1);

        Assert.Throws<GitObjectDatabaseException>(() => GitCommitGraphFile.Open(GraphPath(objectsDir), GitObjectIDType.SHA1));
    }

    [Fact]
    public void UnknownChunksAreIgnored()
    {
        // git ignores chunks it doesn't know
        string objectsDir = this.SandboxObjectsDir();
        string path = GraphPath(objectsDir);

        File.WriteAllBytes(path, AddChunk(File.ReadAllBytes(path), "ZZZZ"u8, new byte[8]));

        using var graph = GitCommitGraph.Open(objectsDir, GitObjectIDType.SHA1);
        using var file = GitCommitGraphFile.Open(path, GitObjectIDType.SHA1);

        var e = Find(file, "be3563ae3f795b2b4353bcce3a527ad0a4f7f644");
        Assert.Equal(5, e.Generation);
        Assert.Equal(Oid("c47800c7266a2be04c571c04d5a6614691ea99bd"), file.EntryParent(e, 1).CommitOid);

        using var repo = GitRepository.Open(Path.GetDirectoryName(objectsDir)!);
        Assert.Equal((15, 6u), Walk(repo));
    }

    [Fact]
    public void SetCommitGraphOwnership()
    {
        // Setting the commit graph on the object database always takes ownership
        using var repo = GitRepository.Open(Fixture("testrepo.git"));
        string objectsDir = Path.Combine(repo.RepositoryPath!, "objects");

        var owned = GitCommitGraph.Open(objectsDir, GitObjectIDType.SHA1);
        using var borrowed = GitCommitGraph.Open(objectsDir, GitObjectIDType.SHA1);

        repo.ObjectDatabase.SetCommitGraph(owned, true);
        Assert.Equal((15, 6u), Walk(repo));

        // Replacing an owned graph disposes it
        repo.ObjectDatabase.SetCommitGraph(borrowed, false);
        Assert.Throws<ObjectDisposedException>(owned.Validate);
        Assert.Equal((15, 6u), Walk(repo));

        // Replacing a borrowed one doesn't
        repo.ObjectDatabase.SetCommitGraph(null, true);
        borrowed.Validate();

        // Without a graph, walks read the object database
        Assert.Null(repo.ObjectDatabase.GetCommitGraphFile());
        Assert.Equal((15, 0u), Walk(repo));
    }

    [Fact]
    public void DisposingTheDatabaseDisposesAnOwnedGraph()
    {
        // Freeing the object database frees the commit graph
        string objectsDir = Path.Combine(Fixture("testrepo.git"), "objects");

        var owned = GitCommitGraph.Open(objectsDir, GitObjectIDType.SHA1);
        using var borrowed = GitCommitGraph.Open(objectsDir, GitObjectIDType.SHA1);

        var odb = new GitObjectDatabase(objectsDir);
        odb.SetCommitGraph(owned, true);
        odb.Dispose();
        Assert.Throws<ObjectDisposedException>(owned.Validate);

        odb = new GitObjectDatabase(objectsDir);
        odb.SetCommitGraph(borrowed, false);
        odb.Dispose();
        borrowed.Validate();
    }

    [Fact]
    public void SetCommitGraphRejectsOtherObjectIdType()
    {
        // A graph of another object ID type can't describe the database's commits
        using var graph = GitCommitGraph.Open(Path.Combine(Fixture("testrepo.git"), "objects"), GitObjectIDType.SHA1);
        using var odb = new GitObjectDatabase(GitObjectIDType.SHA256);

        Assert.Throws<ArgumentException>(() => odb.SetCommitGraph(graph, false));
    }

    private string SandboxObjectsDir()
    {
        this.CreateSandbox(nameof(CommitGraphTests), null);
        this.FixtureSandbox("testrepo.git");

        return Path.Combine(this.SandboxPath, "objects");
    }

    private static string GraphPath(string objectsDir) => Path.Combine(objectsDir, "info", "commit-graph");

    private static (int Count, uint HeadGeneration) Walk(GitRepository repository)
    {
        var walk = new GitRevWalk(repository);
        walk.Sorting(GitRevWalk.SortType.Topological | GitRevWalk.SortType.Time);
        walk.PushGlob("*");

        int count = 0;
        while (walk.Next(out _))
        {
            count++;
        }

        var headId = repository.References.NameToId("HEAD");

        return (count, walk.CommitLookup(in headId).Generation);
    }

    /// <summary>
    /// Changes the commit-graph's contents (without its trailer), then recomputes the trailing checksum.
    /// </summary>
    private static void RewriteGraph(string objectsDir, Action<byte[]> mutate)
    {
        string path = GraphPath(objectsDir);
        byte[] data = File.ReadAllBytes(path)[..^20];

        mutate(data);

        File.WriteAllBytes(path, [.. data, .. SHA1.HashData(data)]);
    }

    /// <summary>
    /// Appends a chunk to a SHA-1 commit-graph, as the last chunk of the table of contents.
    /// </summary>
    private static byte[] AddChunk(byte[] file, ReadOnlySpan<byte> chunkId, byte[] chunk)
    {
        var body = file.AsSpan(0, file.Length - 20);
        int chunks = body[6];
        int tocEnd = 8 + (chunks + 1) * 12;

        var output = new List<byte>(file.Length + 12 + chunk.Length);
        output.AddRange(body[..6]);
        output.Add((byte)(chunks + 1));
        output.Add(body[7]);

        Span<byte> entry = stackalloc byte[12];

        // Every chunk moves by the size of the new table entry
        for (int i = 0; i < chunks; ++i)
        {
            var old = body.Slice(8 + i * 12, 12);
            old[..4].CopyTo(entry);
            BinaryPrimitives.WriteInt64BigEndian(entry[4..], BinaryPrimitives.ReadInt64BigEndian(old[4..]) + 12);
            output.AddRange(entry);
        }

        long end = BinaryPrimitives.ReadInt64BigEndian(body.Slice(8 + chunks * 12 + 4, 8)) + 12;

        chunkId.CopyTo(entry);
        BinaryPrimitives.WriteInt64BigEndian(entry[4..], end);
        output.AddRange(entry);

        entry[..4].Clear();
        BinaryPrimitives.WriteInt64BigEndian(entry[4..], end + chunk.Length);
        output.AddRange(entry);

        output.AddRange(body[tocEnd..]);
        output.AddRange(chunk);

        byte[] result = [.. output];
        return [.. result, .. SHA1.HashData(result)];
    }
}
