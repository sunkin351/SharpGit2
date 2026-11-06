using System.Text;

using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests;

/// <summary>
/// Tree entry names are arbitrary bytes in git, not necessarily UTF-8. A tree that is read and written back must
/// keep the exact bytes of every name, or its hash changes and history rewritten through it is silently corrupted.
/// </summary>
public class GitTreeEntryNameTests : SharpGit2RepositoryTestBase
{
    private static readonly GitObjectID MissingId = GitObjectID.Parse(new string('a', 40), GitObjectIDType.SHA1);

    public GitTreeEntryNameTests()
    {
        this.InitSandbox(nameof(GitTreeEntryNameTests), null, "testrepo.git");
    }

    private static byte[] RawEntry(string octalMode, ReadOnlySpan<byte> name, in GitObjectID id)
    {
        var bytes = new List<byte>();
        bytes.AddRange(Encoding.ASCII.GetBytes(octalMode + " "));
        bytes.AddRange(name.ToArray());
        bytes.Add(0);
        bytes.AddRange(Convert.FromHexString(id.ToString()));
        return [.. bytes];
    }

    private GitObjectID WriteRawTree(params byte[][] entries)
    {
        return this.Repository!.ObjectDatabase.Write([.. entries.SelectMany(e => e)], GitObjectType.Tree);
    }

    // Entries must be in git's order (byte-wise) for the written tree to match the stored one.
    private static readonly byte[] LatinName = [(byte)'c', (byte)'a', (byte)'f', 0xE9];        // "caf" + Latin-1 é
    private static readonly byte[] InvalidA = [(byte)'x', 0xFF];
    private static readonly byte[] InvalidB = [(byte)'x', 0xFE];

    [Fact(DisplayName = "Tree names: a tree with a non-UTF-8 name is written back byte for byte")]
    public void NonUtf8NameRoundTrips()
    {
        var treeId = this.WriteRawTree(
            RawEntry("100644", "a.txt"u8, in MissingId),
            RawEntry("100644", LatinName, in MissingId),
            RawEntry("100644", "z.txt"u8, in MissingId));

        var tree = this.Repository!.Objects.LookupTree(in treeId);

        var rewritten = new GitTree.Builder(this.Repository, tree).Write();

        Assert.Equal(treeId, rewritten);
    }

    [Fact(DisplayName = "Tree names: distinct names that are invalid UTF-8 stay distinct")]
    public void DistinctInvalidNamesDoNotCollapse()
    {
        // Both decode to the same replacement-character string, but they are different names.
        var treeId = this.WriteRawTree(
            RawEntry("100644", InvalidB, in MissingId),
            RawEntry("100644", InvalidA, in MissingId));

        var tree = this.Repository!.Objects.LookupTree(in treeId);

        Assert.Equal(2, tree.EntryCount);
        Assert.Equal(2, new GitTree.Builder(this.Repository, tree).Count);
        Assert.Equal(treeId, new GitTree.Builder(this.Repository, tree).Write());
    }

    [Fact(DisplayName = "Tree names: updating a tree leaves entries with non-UTF-8 names untouched")]
    public void UpdatePreservesNonUtf8Entries()
    {
        var repo = this.Repository!;
        var blobId = repo.ObjectDatabase.Write("content"u8, GitObjectType.Blob);

        var treeId = this.WriteRawTree(
            RawEntry("100644", "a.txt"u8, in MissingId),
            RawEntry("100644", LatinName, in MissingId));

        var baseline = repo.Objects.LookupTree(in treeId);

        var updated = GitTree.CreateUpdated(
            repo,
            baseline,
            new GitTreeUpdate { Action = GitTreeUpdateAction.InsertOrUpdate, FileMode = GitFileMode.Blob, Id = blobId, Path = "new.txt" });

        var after = repo.Objects.LookupTree(in updated);

        Assert.Equal(3, after.EntryCount);

        // The untouched entries are in the new tree with exactly the same bytes.
        var expected = this.WriteRawTree(
            RawEntry("100644", "a.txt"u8, in MissingId),
            RawEntry("100644", LatinName, in MissingId),
            RawEntry("100644", "new.txt"u8, in blobId));

        Assert.Equal(expected, updated);
    }

    [Fact(DisplayName = "Tree names: entries expose their exact bytes and whether the name is valid UTF-8")]
    public void EntriesExposeNameBytes()
    {
        var treeId = this.WriteRawTree(
            RawEntry("100644", "a.txt"u8, in MissingId),
            RawEntry("100644", LatinName, in MissingId),
            RawEntry("100644", "z-\u00E9.txt"u8, in MissingId));

        var tree = this.Repository!.Objects.LookupTree(in treeId);

        Assert.True(tree[0].IsFileNameValidUtf8);
        Assert.Equal("a.txt", tree[0].FileName);

        Assert.False(tree[1].IsFileNameValidUtf8);
        Assert.Equal(LatinName, tree[1].FileNameBytes.ToArray());
        Assert.Equal("caf\uFFFD", tree[1].FileName); // approximate, for display only

        Assert.True(tree[2].IsFileNameValidUtf8);
        Assert.Equal("z-\u00E9.txt", tree[2].FileName);
    }

    [Fact(DisplayName = "Tree names: entries are found by their bytes, and by text only when the name is valid UTF-8")]
    public void LookupByBytesAndByText()
    {
        var treeId = this.WriteRawTree(
            RawEntry("100644", "a.txt"u8, in MissingId),
            RawEntry("100644", LatinName, in MissingId),
            RawEntry("100644", "z-\u00E9.txt"u8, in MissingId));

        var tree = this.Repository!.Objects.LookupTree(in treeId);

        Assert.Same(tree[1], tree.GetByName(LatinName));
        Assert.Same(tree[2], tree.GetByName("z-\u00E9.txt"));
        Assert.Same(tree[2], tree.GetByName("z-\u00E9.txt"u8));
        Assert.Same(tree[2], tree["z-\u00E9.txt"]);

        // The lossy display string does not identify the entry.
        Assert.Null(tree.GetByName(tree[1].FileName));
        Assert.Throws<KeyNotFoundException>(() => tree[tree[1].FileName]);

        // Case-sensitive, as in git.
        Assert.Null(tree.GetByName("A.TXT"));
        Assert.Null(tree.GetByName(""));
        Assert.Null(tree.GetByName("missing"u8));

        // A name with no UTF-8 encoding can not match anything, and does not throw.
        Assert.Null(tree.GetByName("a\uD800.txt"));
    }

    [Fact(DisplayName = "Tree names: long names are looked up and written in full")]
    public void LongNames()
    {
        var repo = this.Repository!;
        var blobId = repo.ObjectDatabase.Write("long"u8, GitObjectType.Blob);

        string longName = new string('n', 1000) + "\u00E9";

        var builder = new GitTree.Builder(repo);
        builder.Insert(longName, in blobId, GitFileMode.Blob);
        var tree = repo.Objects.LookupTree(builder.Write());

        Assert.Same(tree[0], tree.GetByName(longName));
        Assert.Same(tree[0], tree.GetByName(Encoding.UTF8.GetBytes(longName)));
    }

    [Fact(DisplayName = "Tree names: entries are ordered by their UTF-8 bytes, not by UTF-16 code units")]
    public void OrderFollowsUtf8Bytes()
    {
        var repo = this.Repository!;
        var blobId = repo.ObjectDatabase.Write("order"u8, GitObjectType.Blob);

        // U+FF5E is EF BD 9E and U+1F600 is F0 9F 98 80 in UTF-8, so the first sorts first. In UTF-16 the emoji is a
        // surrogate pair starting at D83D, which would put it before U+FF5E.
        string fullwidthTilde = "\uFF5E", emoji = "\U0001F600";

        var builder = new GitTree.Builder(repo);
        builder.Insert(emoji, in blobId, GitFileMode.Blob);
        builder.Insert(fullwidthTilde, in blobId, GitFileMode.Blob);

        var tree = repo.Objects.LookupTree(builder.Write());

        Assert.Equal(fullwidthTilde, tree[0].FileName);
        Assert.Equal(emoji, tree[1].FileName);
    }

    [Fact(DisplayName = "Tree names: a directory sorts as if its name were followed by a slash")]
    public void DirectoriesSortWithTrailingSlash()
    {
        var repo = this.Repository!;
        var blobId = repo.ObjectDatabase.Write("dir order"u8, GitObjectType.Blob);
        var emptyTreeId = repo.ObjectDatabase.Write(ReadOnlySpan<byte>.Empty, GitObjectType.Tree);

        var builder = new GitTree.Builder(repo);
        builder.Insert("a", in emptyTreeId, GitFileMode.Tree); // sorts as "a/"
        builder.Insert("a.b", in blobId, GitFileMode.Blob);    // '.' (2E) comes before '/' (2F)
        builder.Insert("a0", in blobId, GitFileMode.Blob);     // '0' (30) comes after '/'
        builder.Insert("a-b", in blobId, GitFileMode.Blob);    // '-' (2D) comes before '.'

        var tree = repo.Objects.LookupTree(builder.Write());

        Assert.Equal(["a-b", "a.b", "a", "a0"], Enumerable.Range(0, tree.EntryCount).Select(i => tree[i].FileName));
    }

    [Fact(DisplayName = "Tree names: a name with an unpaired surrogate is rejected instead of being altered")]
    public void UnpairedSurrogateIsRejected()
    {
        var repo = this.Repository!;
        var blobId = repo.ObjectDatabase.Write("surrogate"u8, GitObjectType.Blob);

        var builder = new GitTree.Builder(repo);

        Assert.Throws<ArgumentException>(() => builder.Insert("bad\uD800name", in blobId, GitFileMode.Blob));
        Assert.Equal(0, builder.Count);
    }
}
