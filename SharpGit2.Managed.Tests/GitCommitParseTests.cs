using System.Text;

namespace SharpGit2.Managed.Tests;

/// <summary>
/// Commit parsing only validates syntax. Whether the tree and parents exist is checked when a commit is
/// created, not when it is read (shallow and grafted repositories contain commits whose parents are absent).
/// </summary>
public class GitCommitParseTests : SharpGit2RepositoryTestBase
{
    private const string Signature = "A U Thor <author@example.com> 1700000000 +0000";

    private static readonly string MissingId = new('a', 40);

    public GitCommitParseTests()
    {
        this.InitSandbox(nameof(GitCommitParseTests), null, "testrepo.git");
    }

    private GitObjectID Write(string rawCommit)
    {
        return this.Repository!.ObjectDatabase.Write(Encoding.UTF8.GetBytes(rawCommit), GitObjectType.Commit);
    }

    private static string BuildCommit(string tree, string[]? parents = null, string message = "message\n")
    {
        var builder = new StringBuilder();
        builder.Append("tree ").Append(tree).Append('\n');

        foreach (string parent in parents ?? [])
        {
            builder.Append("parent ").Append(parent).Append('\n');
        }

        builder.Append("author ").Append(Signature).Append('\n');
        builder.Append("committer ").Append(Signature).Append('\n');
        builder.Append('\n').Append(message);

        return builder.ToString();
    }

    private GitObjectID WriteEmptyTree()
    {
        return this.Repository!.ObjectDatabase.Write(ReadOnlySpan<byte>.Empty, GitObjectType.Tree);
    }

    [Fact(DisplayName = "Commit: a missing tree does not prevent parsing")]
    public void MissingTreeParses()
    {
        var id = this.Write(BuildCommit(MissingId));

        var commit = this.Repository!.Objects.LookupCommit(in id);

        Assert.Equal(MissingId, commit.TreeId.ToString());
        Assert.Throws<GitObjectNotFoundException>(() => commit.GetTree());
    }

    [Theory(DisplayName = "Commit: the message encoding is exposed as named in the header")]
    [InlineData(null)]
    [InlineData("ISO-8859-1")]
    [InlineData("utf-8")] // kept as written; it is not normalized
    [InlineData("us-ascii")]
    public void MessageEncodingIsExposed(string? encodingName)
    {
        string raw = BuildCommit(MissingId);

        if (encodingName != null)
        {
            // The encoding header goes after the committer line, before the blank line that starts the message.
            raw = raw.Replace("\n\nmessage", $"\nencoding {encodingName}\n\nmessage");
        }

        var id = this.Write(raw);

        Assert.Equal(encodingName, this.Repository!.Objects.LookupCommit(in id).MessageEncoding);
    }

    private GitObjectID WriteWithMessage(string? encodingName, ReadOnlySpan<byte> message)
    {
        string headers = BuildCommit(MissingId, message: "");

        if (encodingName != null)
        {
            headers = headers[..^1] + $"encoding {encodingName}\n\n";
        }

        return this.Repository!.ObjectDatabase.Write([.. Encoding.UTF8.GetBytes(headers), .. message], GitObjectType.Commit);
    }

    [Theory(DisplayName = "Commit: the message is decoded with the commit's encoding")]
    [InlineData(null, new byte[] { 0xC3, 0xA9, (byte)'\n' })]
    [InlineData("utf-8", new byte[] { 0xC3, 0xA9, (byte)'\n' })]
    [InlineData("ISO-8859-1", new byte[] { 0xE9, (byte)'\n' })]
    public void MessageIsDecoded(string? encodingName, byte[] message)
    {
        var commit = this.Repository!.Objects.LookupCommit(this.WriteWithMessage(encodingName, message));

        Assert.Equal("\u00E9\n", Assert.IsType<string>(commit.Message.Value));
        Assert.Equal("\u00E9", commit.Summary);
        Assert.Null(commit.Body);
    }

    [Theory(DisplayName = "Commit: a message that can't be decoded is kept as bytes, and has no summary or body")]
    [InlineData(null, new byte[] { 0xE9, (byte)'\n' })] // Latin-1 without a header (invalid UTF-8)
    [InlineData("utf-8", new byte[] { 0xFF, (byte)'\n', (byte)'\n', (byte)'b' })]
    [InlineData("us-ascii", new byte[] { 0x80, (byte)'\n' })]
    [InlineData("x-no-such-encoding", new byte[] { (byte)'a', (byte)'\n' })] // unavailable: parsing still succeeds
    public void UndecodableMessageIsKeptAsBytes(string? encodingName, byte[] message)
    {
        var commit = this.Repository!.Objects.LookupCommit(this.WriteWithMessage(encodingName, message));

        Assert.Equal(message, Assert.IsType<byte[]>(commit.Message.Value));
        Assert.Equal(encodingName, commit.MessageEncoding);
        Assert.Throws<NotSupportedException>(() => commit.Summary);
        Assert.Throws<NotSupportedException>(() => commit.Body);
    }

    [Fact(DisplayName = "Commit: missing parents do not prevent parsing")]
    public void MissingParentsParse()
    {
        string otherMissing = new('b', 40);
        var treeId = this.WriteEmptyTree();

        var id = this.Write(BuildCommit(treeId.ToString(), [MissingId, otherMissing]));

        var commit = this.Repository!.Objects.LookupCommit(in id);

        Assert.Equal(2, commit.Parents.Length);
        Assert.Equal(MissingId, commit.Parents[0].ToString());
        Assert.Equal(otherMissing, commit.Parents[1].ToString());
        Assert.Throws<GitObjectNotFoundException>(() => commit.GetParent(0));
    }

    [Fact(DisplayName = "Commit: a tree header naming an object of another type still parses")]
    public void WrongTreeTypeParses()
    {
        var blobId = this.Repository!.ObjectDatabase.Write("not a tree"u8, GitObjectType.Blob);

        var id = this.Write(BuildCommit(blobId.ToString()));

        var commit = this.Repository!.Objects.LookupCommit(in id);

        Assert.True(GitObjectID.Equals(in blobId, in commit.TreeId));
    }

    [Theory(DisplayName = "Commit: malformed commits are still rejected")]
    [InlineData("author A U Thor <author@example.com> 1700000000 +0000\ncommitter A U Thor <author@example.com> 1700000000 +0000\n\nmsg")]
    [InlineData("tree zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz\nauthor A U Thor <author@example.com> 1700000000 +0000\ncommitter A U Thor <author@example.com> 1700000000 +0000\n\nmsg")]
    [InlineData("tree aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\ncommitter A U Thor <author@example.com> 1700000000 +0000\n\nmsg")]
    [InlineData("tree aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\nauthor A U Thor <author@example.com> 1700000000 +0000\n\nmsg")]
    public void MalformedCommitsAreRejected(string rawCommit)
    {
        var id = this.Write(rawCommit);

        Assert.Throws<GitInvalidObjectException>(() => this.Repository!.Objects.LookupCommit(in id));
    }

    // The commit data ends inside (or right after) the header, which used to throw ArgumentOutOfRangeException
    // from an unchecked slice instead of reporting an invalid object.
    [Theory(DisplayName = "Commit: truncated or malformed tree/parent headers are reported as invalid objects")]
    [InlineData("tree")]
    [InlineData("tree ")]
    [InlineData("tree aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")] // no newline
    [InlineData("tree aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\nparent")]
    [InlineData("tree aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\nparent abc")]
    [InlineData("tree aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\nparent bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb")] // no newline
    [InlineData("tree aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\nparent bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb\n")] // 39 digits
    [InlineData("tree aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\nparent zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz\nauthor A U Thor <author@example.com> 1700000000 +0000\ncommitter A U Thor <author@example.com> 1700000000 +0000\n\nmsg")]
    public void TruncatedHeadersAreRejected(string rawCommit)
    {
        var id = this.Write(rawCommit);

        Assert.Throws<GitInvalidObjectException>(() => this.Repository!.Objects.LookupCommit(in id));
    }

    [Fact(DisplayName = "Commit: a well-formed commit round-trips through creation and lookup")]
    public void RoundTrip()
    {
        var treeId = this.WriteEmptyTree();
        var parentId = this.Repository!.CreateCommitInternal(
            null,
            new GitSignature("A U Thor", "author@example.com", DateTimeOffset.FromUnixTimeSeconds(1700000000)),
            new GitSignature("A U Thor", "author@example.com", DateTimeOffset.FromUnixTimeSeconds(1700000000)),
            "parent\n",
            null,
            in treeId,
            [],
            true);

        var id = this.Repository!.CreateCommitInternal(
            null,
            new GitSignature("A U Thor", "author@example.com", DateTimeOffset.FromUnixTimeSeconds(1700000000)),
            new GitSignature("C O Mitter", "committer@example.com", DateTimeOffset.FromUnixTimeSeconds(1700000100)),
            "the message\n",
            null,
            in treeId,
            [parentId],
            true);

        var commit = this.Repository!.Objects.LookupCommit(in id);

        Assert.Equal("the message\n", Assert.IsType<string>(commit.Message.Value));
        Assert.Equal("A U Thor", commit.Author.Name);
        Assert.Equal("C O Mitter", commit.Committer.Name);
        Assert.True(GitObjectID.Equals(in treeId, in commit.TreeId));
        Assert.Single(commit.Parents);
        Assert.True(GitObjectID.Equals(in parentId, commit.Parents[0]));
        Assert.Equal(parentId, commit.GetParent(0).ObjectID);
    }

    [Fact(DisplayName = "Commit: angle brackets in a stored name are read as libgit2 reads them")]
    public void AngleBracketsInStoredName()
    {
        // The commit's author and committer are "<Yu V. Bin Haacked> <foo@example.com> 1323847743 +0100", which git fsck
        // reports but git itself reads.
        var id = GitObjectID.Parse("258f0e2a959a364e40ed6603d5d44fbb24765b10", GitObjectIDType.SHA1);

        var commit = this.Repository!.Objects.LookupCommit(in id);

        Assert.Equal("foo@example.com", commit.Committer.Email);
        Assert.Equal("Yu V. Bin Haacked", commit.Committer.Name);
        Assert.Equal(1323847743, commit.Committer.When.ToUnixTimeSeconds());
        Assert.Equal(60, commit.Committer.When.TotalOffsetMinutes);
        Assert.Equal(commit.Committer, commit.Author);
    }

    [Fact(DisplayName = "Commit creation: a signature read leniently can't put malformed data into a new commit")]
    public void CreationRejectsUnwritableSignature()
    {
        var treeId = this.WriteEmptyTree();
        Assert.True(GitSignature.TryParseStored("a<b <c@d> 1700000000 +0000", out var lenient));

        var good = new GitSignature("A U Thor", "author@example.com", DateTimeOffset.FromUnixTimeSeconds(1700000000));

        Assert.Throws<ArgumentException>(() => this.Repository!.CreateCommitInternal(
            null, lenient, good, "msg\n", null, in treeId, [], true));
        Assert.Throws<ArgumentException>(() => this.Repository!.CreateCommitInternal(
            null, good, lenient, "msg\n", null, in treeId, [], true));
    }

    [Fact(DisplayName = "Commit creation: a nonexistent tree is rejected when validating")]
    public void CreationRejectsMissingTree()
    {
        var treeId = GitObjectID.Parse(MissingId, GitObjectIDType.SHA1);

        Assert.Throws<ArgumentException>(() => this.Repository!.CreateCommitInternal(
            null,
            new GitSignature("A U Thor", "author@example.com", DateTimeOffset.UnixEpoch),
            new GitSignature("A U Thor", "author@example.com", DateTimeOffset.UnixEpoch),
            "msg\n",
            null,
            in treeId,
            [],
            true));
    }

    [Fact(DisplayName = "Commit creation: a nonexistent parent is rejected when validating")]
    public void CreationRejectsMissingParent()
    {
        var treeId = this.WriteEmptyTree();
        var parentId = GitObjectID.Parse(MissingId, GitObjectIDType.SHA1);

        Assert.Throws<ArgumentException>(() => this.Repository!.CreateCommitInternal(
            null,
            new GitSignature("A U Thor", "author@example.com", DateTimeOffset.UnixEpoch),
            new GitSignature("A U Thor", "author@example.com", DateTimeOffset.UnixEpoch),
            "msg\n",
            null,
            in treeId,
            [parentId],
            true));
    }
}
