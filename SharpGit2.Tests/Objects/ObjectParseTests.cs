using System.Text;

namespace SharpGit2.Managed.Tests.Objects;

/// <summary>
/// Parsing commits. The contents are parsed into an unattached <see cref="GitCommit"/>, a commit that isn't in any
/// database, which can be parsed with either kind of ID in any repository.
/// </summary>
public class CommitParseNativeTests : SharpGit2RepositoryTestBase
{
    private const string Sha1Tree = "3e7ac388cadacccdf1c6c5f3445895b71d9cb0f8";
    private const string Sha256Tree = "f2a108f86a3b4fd9ad75ed55e9cb3cb46e348fca3b9dba3db64f7c9f64b8a736";

    public CommitParseNativeTests()
    {
        this.InitSandbox(nameof(CommitParseNativeTests), null, "testrepo.git");
    }

    private GitRepository? sha256Repository;

    protected override void Dispose(bool disposing)
    {
        this.sha256Repository?.Dispose();
        base.Dispose(disposing);
    }

    // An object belongs to a repository of its kind of ID
    private GitCommit NewCommit(GitObjectIDType type)
    {
        var repo = type == GitObjectIDType.SHA1
            ? this.Repository!
            : this.sha256Repository ??= GitRepository.OpenBare(Fixture("testrepo_256.git"));

        return new GitCommit(GitObjectID.Parse(new string('1', type.HexSize), type), repo);
    }

    private static string TreeFor(GitObjectIDType type) => type == GitObjectIDType.SHA1 ? Sha1Tree : Sha256Tree;

    private static string OtherTreeFor(GitObjectIDType type) => type == GitObjectIDType.SHA1 ? Sha256Tree : Sha1Tree;

    // The expected signatures have no time, so they're at the epoch (a signature without a time has time 0)
    private static void AssertSignature(string expected, GitSignature actual)
    {
        int open = expected.IndexOf('<');

        Assert.Equal(expected[..open].TrimEnd(), actual.Name);
        Assert.Equal(expected[(open + 1)..expected.IndexOf('>')], actual.Email);
        Assert.Equal(DateTimeOffset.UnixEpoch, actual.When);
        Assert.Equal(TimeSpan.Zero, actual.When.Offset);
    }

    private void AssertCommitParses(
        string data,
        int length,
        GitObjectIDType type,
        string expectedTree,
        string expectedAuthor,
        string expectedCommitter,
        string? expectedEncoding,
        string expectedMessage,
        int expectedParents)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(data);
        var commit = this.NewCommit(type);

        commit.Parse(bytes.AsSpan(0, length > 0 ? length : bytes.Length), type);

        AssertSignature(expectedAuthor, commit.Author);
        AssertSignature(expectedCommitter, commit.Committer);
        Assert.Equal(expectedEncoding, commit.MessageEncoding);
        // A message in an encoding .NET doesn't know ("Encoding") is kept as bytes
        string? message = commit.Message is string text ? text : commit.Message is byte[] raw && expectedEncoding != null ? Encoding.ASCII.GetString(raw) : null;
        Assert.Equal(expectedMessage, message);
        Assert.Equal(GitObjectID.Parse(expectedTree, type), commit.TreeId);
        Assert.Equal(expectedParents, commit.Parents.Length);
    }

    private void AssertCommitFails(string data, GitObjectIDType type)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(data);
        var commit = this.NewCommit(type);

        Assert.Throws<GitInvalidObjectException>(() => commit.Parse(bytes, type));
        Assert.False(GitObject.IsRawContentValid(bytes, GitObjectType.Commit, type));
    }

    public static TheoryData<GitObjectIDType> Types => [GitObjectIDType.SHA1, GitObjectIDType.SHA256];

    // A commit parses, with SHA-1 and with SHA-256 IDs
    [Theory]
    [MemberData(nameof(Types))]
    public void ParsingCommitSucceeds(GitObjectIDType type)
    {
        string tree = TreeFor(type);
        this.AssertCommitParses(
            $"tree {tree}\nauthor Author <author@example.com>\ncommitter Committer <committer@example.com>\nencoding Encoding\n\nMessage",
            0, type, tree, "Author <author@example.com>", "Committer <committer@example.com>", "Encoding", "Message", 0);
    }

    // A commit without an encoding parses (SHA-1 and SHA-256)
    [Theory]
    [MemberData(nameof(Types))]
    public void ParsingCommitWithoutEncodingSucceeds(GitObjectIDType type)
    {
        string tree = TreeFor(type);
        this.AssertCommitParses(
            $"tree {tree}\nauthor Author <author@example.com>\ncommitter Committer <committer@example.com>\n\nMessage",
            0, type, tree, "Author <author@example.com>", "Committer <committer@example.com>", null, "Message", 0);
    }

    // A commit with multiple authors parses (SHA-1 and SHA-256)
    [Theory]
    [MemberData(nameof(Types))]
    public void ParsingCommitWithMultipleAuthorsSucceeds(GitObjectIDType type)
    {
        string tree = TreeFor(type);
        this.AssertCommitParses(
            $"tree {tree}\n" +
            "author Author1 <author@example.com>\nauthor Author2 <author@example.com>\n" +
            "author Author3 <author@example.com>\nauthor Author4 <author@example.com>\n" +
            "committer Committer <committer@example.com>\n\nMessage",
            0, type, tree, "Author1 <author@example.com>", "Committer <committer@example.com>", null, "Message", 0);
    }

    // A commit with multiple committers parses (SHA-1 and SHA-256)
    [Theory]
    [MemberData(nameof(Types))]
    public void ParsingCommitWithMultipleCommittersSucceeds(GitObjectIDType type)
    {
        string tree = TreeFor(type);
        this.AssertCommitParses(
            $"tree {tree}\nauthor Author <author@example.com>\n" +
            "committer Committer1 <committer@example.com>\ncommitter Committer2 <committer@example.com>\n" +
            "committer Committer3 <committer@example.com>\ncommitter Committer4 <committer@example.com>\n\nMessage",
            0, type, tree, "Author <author@example.com>", "Committer1 <committer@example.com>", null, "Message", 0);
    }

    // A commit without a message parses (SHA-1 and SHA-256)
    [Theory]
    [MemberData(nameof(Types))]
    public void ParsingCommitWithoutMessageSucceeds(GitObjectIDType type)
    {
        string tree = TreeFor(type);
        this.AssertCommitParses(
            $"tree {tree}\nauthor Author <author@example.com>\ncommitter Committer <committer@example.com>\n",
            0, type, tree, "Author <author@example.com>", "Committer <committer@example.com>", null, "", 0);
    }

    // A commit with unknown fields parses (SHA-1 and SHA-256)
    [Theory]
    [MemberData(nameof(Types))]
    public void ParsingCommitWithUnknownFieldsSucceeds(GitObjectIDType type)
    {
        string tree = TreeFor(type);
        this.AssertCommitParses(
            $"tree {tree}\nauthor Author <author@example.com>\ncommitter Committer <committer@example.com>\nfoo bar\nmore garbage\n\nMessage",
            0, type, tree, "Author <author@example.com>", "Committer <committer@example.com>", null, "Message", 0);
    }

    // A commit with an invalid tree fails (SHA-1 and SHA-256)
    [Theory]
    [InlineData(GitObjectIDType.SHA1, "3e7ac388cadacccdf1xxx5f3445895b71d9cb0f8")]
    [InlineData(GitObjectIDType.SHA256, "f2a108f86a3b4fd9adxxxd55e9cb3cb46e348fca3b9dba3db64f7c9f64b8a736")]
    public void ParsingCommitWithInvalidTreeFails(GitObjectIDType type, string tree)
    {
        this.AssertCommitFails($"tree {tree}\nauthor Author <author@example.com>\ncommitter Committer <committer@example.com>\n\nMessage", type);
    }

    // A commit with a tree of the other ID type fails (SHA-1 and SHA-256)
    [Theory]
    [MemberData(nameof(Types))]
    public void ParsingCommitWithTheOtherKindOfTreeFails(GitObjectIDType type)
    {
        this.AssertCommitFails(
            $"tree {OtherTreeFor(type)}\nauthor Author <author@example.com>\ncommitter Committer <committer@example.com>\n\nMessage", type);
    }

    // A commit without a tree fails (SHA-1 and SHA-256)
    [Theory]
    [MemberData(nameof(Types))]
    public void ParsingCommitWithoutTreeFails(GitObjectIDType type)
    {
        this.AssertCommitFails("author Author <author@example.com>\ncommitter Committer <committer@example.com>\n\nMessage", type);
    }

    // A commit without an author fails (SHA-1 and SHA-256)
    [Theory]
    [MemberData(nameof(Types))]
    public void ParsingCommitWithoutAuthorFails(GitObjectIDType type)
    {
        this.AssertCommitFails($"tree {TreeFor(type)}\ncommitter Committer <committer@example.com>\n\nMessage", type);
    }

    // A commit without a committer fails (SHA-1 and SHA-256)
    [Theory]
    [MemberData(nameof(Types))]
    public void ParsingCommitWithoutCommitterFails(GitObjectIDType type)
    {
        this.AssertCommitFails($"tree {TreeFor(type)}\nauthor Author <author@example.com>\n\nMessage", type);
    }

    // An encoding header at the end of the data doesn't read past the end (SHA-1 and SHA-256)
    [Theory]
    [MemberData(nameof(Types))]
    public void ParsingEncodingWillNotCauseOutOfBoundsRead(GitObjectIDType type)
    {
        string tree = TreeFor(type);
        string commit = $"tree {tree}\nauthor <>\ncommitter <>\nencoding foo\n";

        // As unknown fields are ignored, the cut-off encoding field is parsed just fine
        this.AssertCommitParses(commit, commit.Length - "ncoding foo\n".Length, type, tree, "<>", "<>", null, "", 0);
    }
}

/// <summary>
/// Parsing tags, with an unattached <see cref="GitTag"/> for the raw contents.
/// </summary>
public class TagParseNativeTests : SharpGit2RepositoryTestBase
{
    private const string Target = "a8d447f68076d1520f69649bb52629941be7031f";

    public TagParseNativeTests()
    {
        this.InitSandbox(nameof(TagParseNativeTests), null, "testrepo.git");
    }

    private void AssertTagParses(string data, string? expectedName, string? expectedTagger, string? expectedMessage)
    {
        var tag = new GitTag(GitObjectID.Parse(new string('1', 40), GitObjectIDType.SHA1), this.Repository!);
        tag.Parse(Encoding.ASCII.GetBytes(data), GitObjectIDType.SHA1);

        Assert.Equal(GitObjectType.Tag, tag.TargetType);
        Assert.Equal(Target, tag.TargetId.ToString());
        Assert.Equal(expectedName, tag.Name);

        if (expectedTagger != null)
        {
            Assert.NotNull(tag.Tagger);
            Assert.Equal("Taggy Mr. Taggart", tag.Tagger.Value.Name);
            Assert.Equal("taggy@taggart.com", tag.Tagger.Value.Email);
            Assert.Equal(DateTimeOffset.UnixEpoch, tag.Tagger.Value.When);
        }
        else
        {
            Assert.Null(tag.Tagger);
        }

        Assert.Equal(expectedMessage, tag.Message);
    }

    private GitInvalidObjectException AssertTagFails(string data, int length = 0)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(data);
        var span = bytes.AsSpan(0, length > 0 ? length : bytes.Length);
        var tag = new GitTag(GitObjectID.Parse(new string('1', 40), GitObjectIDType.SHA1), this.Repository!);

        Assert.False(GitObject.IsRawContentValid(span, GitObjectType.Tag, GitObjectIDType.SHA1));

        try
        {
            tag.Parse(span, GitObjectIDType.SHA1);
        }
        catch (GitInvalidObjectException ex)
        {
            return ex;
        }

        Assert.Fail("The tag parsed");
        return null!;
    }

    [Fact]
    public void ValidTagParses()
    {
        this.AssertTagParses(
            $"object {Target}\ntype tag\ntag tagname\ntagger Taggy Mr. Taggart <taggy@taggart.com>\n\nMessage",
            "tagname", "Taggy Mr. Taggart <taggy@taggart.com>", "Message");
    }

    [Fact]
    public void MissingTaggerParses()
    {
        this.AssertTagParses($"object {Target}\ntype tag\ntag tagname\n\nMessage", "tagname", null, "Message");
    }

    [Fact]
    public void MissingMessageParses()
    {
        this.AssertTagParses(
            $"object {Target}\ntype tag\ntag tagname\ntagger Taggy Mr. Taggart <taggy@taggart.com>\n",
            "tagname", "Taggy Mr. Taggart <taggy@taggart.com>", null);
    }

    [Fact]
    public void UnknownFieldParses()
    {
        this.AssertTagParses(
            $"object {Target}\ntype tag\ntag tagname\ntagger Taggy Mr. Taggart <taggy@taggart.com>\nfoo bar\nfrubble frabble\n\nMessage",
            "tagname", "Taggy Mr. Taggart <taggy@taggart.com>", "Message");
    }

    [Fact]
    public void MissingObjectFails() =>
        this.AssertTagFails("type tag\ntag tagname\ntagger Taggy Mr. Taggart <taggy@taggart.com>\n\nMessage");

    [Fact]
    public void MalformattedObjectFails() =>
        this.AssertTagFails("object a8d447f68076d15xxxxxxxxxxxxxxxx41be7031f\ntype tag\ntag tagname\ntagger Taggy Mr. Taggart <taggy@taggart.com>\n\nMessage");

    [Fact]
    public void MissingTypeFails() =>
        this.AssertTagFails($"object {Target}\ntag tagname\ntagger Taggy Mr. Taggart <taggy@taggart.com>\n\nMessage");

    [Fact]
    public void InvalidTypeFails() =>
        this.AssertTagFails($"object {Target}\ntype garbage\ntag tagname\ntagger Taggy Mr. Taggart <taggy@taggart.com>\n\nMessage");

    [Fact]
    public void MissingTagNameFails() =>
        this.AssertTagFails($"object {Target}\ntype tag\ntagger Taggy Mr. Taggart <taggy@taggart.com>\n\nMessage");

    [Fact]
    public void MisformattedTaggerFails() =>
        this.AssertTagFails($"object {Target}\ntype tag\ntag Tag\ntagger taggy@taggart.com>\n\nMessage");

    [Fact]
    public void MissingMessageFails() =>
        this.AssertTagFails($"object {Target}\ntype tag\ntag Tag\ntagger taggy@taggart.com>\n");

    [Fact]
    public void NoOutOfBoundsReadWhenSearchingMessage()
    {
        string tag = $"object {Target}\ntype tag\ntag \ntagger <>\n \n\nMessage";

        var exception = this.AssertTagFails(tag, tag.Length - "\n\nMessage".Length);

        Assert.Contains("contains no message", exception.Message);
    }
}
