using System.Text;

using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed.Tests.ObjectDB;

public sealed class ExpandIdsTests : IDisposable
{
    private readonly string objectsDirectory = Path.Combine(Path.GetTempPath(), nameof(ExpandIdsTests) + "_" + Guid.NewGuid().ToString("N"));
    private readonly GitObjectDatabase odb = new(GitObjectIDType.SHA1);

    private readonly GitObjectID blob;
    private readonly GitObjectID tree;
    private readonly GitObjectID commit;

    public ExpandIdsTests()
    {
        Directory.CreateDirectory(this.objectsDirectory);

        this.odb.AddBackend(
            GitObjectDatabase.LooseBackend(
                this.objectsDirectory,
                new GitObjectDatabaseLooseBackendOptions { CompressionLevel = 1, ObjectIdType = GitObjectIDType.SHA1 }),
            0);

        this.blob = this.odb.Write("a blob\n"u8, GitObjectType.Blob);
        this.tree = this.odb.Write("a tree-ish payload\n"u8, GitObjectType.Tree);
        this.commit = this.odb.Write("a commit-ish payload\n"u8, GitObjectType.Commit);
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

    private GitObjectIDExpandResult Expand(GitObjectIDExpandQuery query)
    {
        var results = new GitObjectIDExpandResult[1];
        int expanded = this.odb.ExpandIDs([query], results);

        Assert.Equal(results[0].Status == GitObjectIDExpandStatus.Found ? 1 : 0, expanded);

        return results[0];
    }

    private static GitObjectIDExpandQuery Prefix(GitObjectID id, int length, GitObjectType requiredType = GitObjectType.Any) =>
        GitObjectIDExpandQuery.FromHex(id.ToString().AsSpan(0, length), GitObjectIDType.SHA1, requiredType);

    [Fact(DisplayName = "A full ID is confirmed, and its type reported")]
    public void FullId()
    {
        var result = this.Expand(Prefix(this.tree, 40));

        Assert.Equal(GitObjectIDExpandStatus.Found, result.Status);
        Assert.True(GitObjectID.Equals(in this.tree, in result.Id));
        Assert.Equal(GitObjectType.Tree, result.Type);
    }

    [Theory(DisplayName = "A unique prefix of any length is expanded")]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(39)]
    public void UniquePrefix(int length)
    {
        var result = this.Expand(Prefix(this.commit, length));

        Assert.Equal(GitObjectIDExpandStatus.Found, result.Status);
        Assert.True(GitObjectID.Equals(in this.commit, in result.Id));
        Assert.Equal(GitObjectType.Commit, result.Type);
    }

    [Fact(DisplayName = "Digits beyond the prefix length are ignored")]
    public void TrailingDigitsIgnored()
    {
        // The full ID, but only the first 5 digits (an odd number) are claimed to be significant
        var result = this.Expand(new GitObjectIDExpandQuery(this.blob, 5));

        Assert.Equal(GitObjectIDExpandStatus.Found, result.Status);
        Assert.True(GitObjectID.Equals(in this.blob, in result.Id));
    }

    [Fact(DisplayName = "Uppercase hex and UTF-8 input are accepted")]
    public void UppercaseAndUtf8()
    {
        string hex = this.blob.ToString()[..10];

        var upper = this.Expand(GitObjectIDExpandQuery.FromHex(hex.ToUpperInvariant(), GitObjectIDType.SHA1));
        var utf8 = this.Expand(GitObjectIDExpandQuery.FromHex(Encoding.UTF8.GetBytes(hex), GitObjectIDType.SHA1));

        Assert.Equal(GitObjectIDExpandStatus.Found, upper.Status);
        Assert.Equal(GitObjectIDExpandStatus.Found, utf8.Status);
        Assert.True(GitObjectID.Equals(in upper.Id, in utf8.Id));
    }

    [Fact(DisplayName = "The required type must match")]
    public void RequiredType()
    {
        Assert.Equal(GitObjectIDExpandStatus.Found, this.Expand(Prefix(this.blob, 10, GitObjectType.Blob)).Status);
        Assert.Equal(GitObjectIDExpandStatus.Found, this.Expand(Prefix(this.blob, 10, GitObjectType.Any)).Status);

        var mismatch = this.Expand(Prefix(this.blob, 10, GitObjectType.Tree));
        Assert.Equal(GitObjectIDExpandStatus.NotFound, mismatch.Status);
        Assert.Equal(GitObjectType.Invalid, mismatch.Type);
        Assert.True(mismatch.Id.IsZero);

        // Applies to full IDs as well
        Assert.Equal(GitObjectIDExpandStatus.NotFound, this.Expand(Prefix(this.blob, 40, GitObjectType.Commit)).Status);
    }

    [Fact(DisplayName = "A default query is treated as any type")]
    public void DefaultRequiredTypeIsAny()
    {
        var query = new GitObjectIDExpandQuery(Prefix(this.blob, 10).Prefix, 10, 0);

        Assert.Equal(GitObjectIDExpandStatus.Found, this.Expand(query).Status);
    }

    [Fact(DisplayName = "Missing objects are not found")]
    public void NotFound()
    {
        var missing = GitObjectDatabase.Hash("never written\n"u8, GitObjectType.Blob, GitObjectIDType.SHA1);

        Assert.Equal(GitObjectIDExpandStatus.NotFound, this.Expand(Prefix(missing, 10)).Status);
        Assert.Equal(GitObjectIDExpandStatus.NotFound, this.Expand(Prefix(missing, 40)).Status);
    }

    [Fact(DisplayName = "A prefix shared by several objects is ambiguous")]
    public void Ambiguous()
    {
        // Find two blobs whose IDs begin with the same 4 digits
        var seen = new Dictionary<string, byte[]>();
        byte[]? first = null, second = null;

        for (int i = 0; second == null; ++i)
        {
            byte[] data = Encoding.UTF8.GetBytes($"collision candidate {i}\n");
            string prefix = GitObjectDatabase.Hash(data, GitObjectType.Blob, GitObjectIDType.SHA1).ToString()[..4];

            if (seen.TryGetValue(prefix, out first))
            {
                second = data;
            }
            else
            {
                seen[prefix] = data;
            }
        }

        var firstId = this.odb.Write(first!, GitObjectType.Blob);
        var secondId = this.odb.Write(second, GitObjectType.Blob);

        Assert.Equal(firstId.ToString()[..4], secondId.ToString()[..4]);

        Assert.Equal(GitObjectIDExpandStatus.Ambiguous, this.Expand(Prefix(firstId, 4)).Status);

        // Long enough to tell them apart
        int distinguishing = Enumerable.Range(4, 36).First(n => firstId.ToString()[..n] != secondId.ToString()[..n]);
        var result = this.Expand(Prefix(firstId, distinguishing));

        Assert.Equal(GitObjectIDExpandStatus.Found, result.Status);
        Assert.True(GitObjectID.Equals(in firstId, in result.Id));
    }

    [Fact(DisplayName = "Unusable prefixes are reported as invalid, not as missing")]
    public void InvalidPrefixes()
    {
        string hex = this.blob.ToString();

        // Too short
        Assert.Equal(GitObjectIDExpandStatus.InvalidPrefix, this.Expand(GitObjectIDExpandQuery.FromHex(hex.AsSpan(0, 3), GitObjectIDType.SHA1)).Status);

        // Not hexadecimal, empty, or too long
        Assert.Equal(GitObjectIDExpandStatus.InvalidPrefix, this.Expand(GitObjectIDExpandQuery.FromHex("zzzzzz", GitObjectIDType.SHA1)).Status);
        Assert.Equal(GitObjectIDExpandStatus.InvalidPrefix, this.Expand(GitObjectIDExpandQuery.FromHex("", GitObjectIDType.SHA1)).Status);
        Assert.Equal(GitObjectIDExpandStatus.InvalidPrefix, this.Expand(GitObjectIDExpandQuery.FromHex(hex + "0", GitObjectIDType.SHA1)).Status);

        // A length that doesn't fit an ID
        Assert.Equal(GitObjectIDExpandStatus.InvalidPrefix, this.Expand(new GitObjectIDExpandQuery(this.blob, 41)).Status);
        Assert.Equal(GitObjectIDExpandStatus.InvalidPrefix, this.Expand(default).Status);

        // Wrong hash algorithm for this database
        Assert.Equal(
            GitObjectIDExpandStatus.InvalidPrefix,
            this.Expand(GitObjectIDExpandQuery.FromHex(hex.AsSpan(0, 10), GitObjectIDType.SHA256)).Status);
    }

    [Fact(DisplayName = "Batches report each query on its own, and leave the queries untouched")]
    public void Batch()
    {
        var missing = GitObjectDatabase.Hash("never written\n"u8, GitObjectType.Blob, GitObjectIDType.SHA1);

        GitObjectIDExpandQuery[] queries =
        [
            Prefix(this.blob, 8),
            Prefix(missing, 8),
            Prefix(this.tree, 8, GitObjectType.Blob),
            GitObjectIDExpandQuery.FromHex("ab", GitObjectIDType.SHA1),
            Prefix(this.commit, 40, GitObjectType.Commit)
        ];

        var copy = queries.ToArray();
        var results = new GitObjectIDExpandResult[queries.Length + 2]; // Longer than needed is fine

        int expanded = this.odb.ExpandIDs(queries, results);

        Assert.Equal(2, expanded);
        Assert.Equal(
            [
                GitObjectIDExpandStatus.Found,
                GitObjectIDExpandStatus.NotFound,
                GitObjectIDExpandStatus.NotFound,
                GitObjectIDExpandStatus.InvalidPrefix,
                GitObjectIDExpandStatus.Found
            ],
            results.Take(queries.Length).Select(r => r.Status));
        Assert.Equal(copy, queries);
    }

    [Fact(DisplayName = "The results must be able to hold every query")]
    public void ResultsTooShort()
    {
        var queries = new GitObjectIDExpandQuery[2];

        Assert.Throws<ArgumentException>(() => this.odb.ExpandIDs(queries, new GitObjectIDExpandResult[1]));
    }

    [Fact(DisplayName = "An empty batch is fine")]
    public void EmptyBatch()
    {
        Assert.Equal(0, this.odb.ExpandIDs([], []));
    }

    [Theory(DisplayName = "The hardcoded empty tree can be expanded without any backend")]
    [InlineData(GitObjectIDType.SHA1)]
    [InlineData(GitObjectIDType.SHA256)]
    public void HardcodedEmptyTree(GitObjectIDType type)
    {
        using var empty = new GitObjectDatabase(type);
        var id = type == GitObjectIDType.SHA1 ? Constants.EmptyTreeSHA1 : Constants.EmptyTreeSHA256;

        var results = new GitObjectIDExpandResult[1];
        Assert.Equal(1, empty.ExpandIDs([new GitObjectIDExpandQuery(id, (ushort)type.HexSize)], results));

        Assert.Equal(GitObjectType.Tree, results[0].Type);
        Assert.True(GitObjectID.Equals(in id, in results[0].Id));
    }

    [Fact(DisplayName = "FromHex builds a query with the given prefix and required type")]
    public void FromHexContents()
    {
        var query = GitObjectIDExpandQuery.FromHex("DEADbeef1", GitObjectIDType.SHA1, requiredType: GitObjectType.Tag);

        Assert.Equal(9, query.PrefixLength);
        Assert.Equal(GitObjectType.Tag, query.RequiredType);
        Assert.Equal(GitObjectIDType.SHA1, query.Prefix.IdType);
        Assert.StartsWith("deadbeef1", query.Prefix.ToString());
        Assert.Equal(GitObjectType.Any, GitObjectIDExpandQuery.FromHex("deadbeef", GitObjectIDType.SHA1).RequiredType);
    }
}
