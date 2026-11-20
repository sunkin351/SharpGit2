using System.Buffers;
using System.Text;

using SharpGit2.Managed.ObjectDB;

using static SharpGit2.Managed.Tests.Commit.CommitCreateTests;

namespace SharpGit2.Managed.Tests.Commit;

/// <summary>
/// Tests the signed commit buffers and their signatures: building a buffer, attaching a signature, and extracting the
/// signature of a commit. Also covers the validation, and the search for the signature in the header only.
/// </summary>
public class CommitSignatureTests : SharpGit2RepositoryTestBase
{
    // A simple commit with no parent
    private const string UnsignedCommit =
        "tree 1810dff58d8a660512d4832e740f692884338ccd\n" +
        "author Vicent Marti <tanoku@gmail.com> 1273848544 +0200\n" +
        "committer Vicent Marti <tanoku@gmail.com> 1273848544 +0200\n" +
        "\n" +
        "a simple commit which works\n";

    // A simple commit with a GPG signature
    private const string SignedCommit =
        "tree 6b79e22d69bf46e289df0345a14ca059dfc9bdf6\n" +
        "parent 34734e478d6cf50c27c9d69026d93974d052c454\n" +
        "author Ben Burkert <ben@benburkert.com> 1358451456 -0800\n" +
        "committer Ben Burkert <ben@benburkert.com> 1358451456 -0800\n" +
        "gpgsig -----BEGIN PGP SIGNATURE-----\n" +
        " Version: GnuPG v1.4.12 (Darwin)\n" +
        " \n" +
        " iQIcBAABAgAGBQJQ+FMIAAoJEH+LfPdZDSs1e3EQAJMjhqjWF+WkGLHju7pTw2al\n" +
        " o6IoMAhv0Z/LHlWhzBd9e7JeCnanRt12bAU7yvYp9+Z+z+dbwqLwDoFp8LVuigl8\n" +
        " JGLcnwiUW3rSvhjdCp9irdb4+bhKUnKUzSdsR2CK4/hC0N2i/HOvMYX+BRsvqweq\n" +
        " AsAkA6dAWh+gAfedrBUkCTGhlNYoetjdakWqlGL1TiKAefEZrtA1TpPkGn92vbLq\n" +
        " SphFRUY9hVn1ZBWrT3hEpvAIcZag3rTOiRVT1X1flj8B2vGCEr3RrcwOIZikpdaW\n" +
        " who/X3xh/DGbI2RbuxmmJpxxP/8dsVchRJJzBwG+yhwU/iN3MlV2c5D69tls/Dok\n" +
        " 6VbyU4lm/ae0y3yR83D9dUlkycOnmmlBAHKIZ9qUts9X7mWJf0+yy2QxJVpjaTGG\n" +
        " cmnQKKPeNIhGJk2ENnnnzjEve7L7YJQF6itbx5VCOcsGh3Ocb3YR7DMdWjt7f8pu\n" +
        " c6j+q1rP7EpE2afUN/geSlp5i3x8aXZPDj67jImbVCE/Q1X9voCtyzGJH7MXR0N9\n" +
        " ZpRF8yzveRfMH8bwAJjSOGAFF5XkcR/RNY95o+J+QcgBLdX48h+ZdNmUf6jqlu3J\n" +
        " 7KmTXXQcOVpN6dD3CmRFsbjq+x6RHwa8u1iGn+oIkX908r97ckfB/kHKH7ZdXIJc\n" +
        " cpxtDQQMGYFpXK/71stq\n" +
        " =ozeK\n" +
        " -----END PGP SIGNATURE-----\n" +
        "\n" +
        "a simple commit which works\n";

    public CommitSignatureTests()
    {
        this.InitSandbox(nameof(CommitSignatureTests), null, "testrepo");
    }

    private GitRepository Repo => this.Repository!;

    private static GitObjectID Id(string hex) => GitObjectID.Parse(hex, GitObjectIDType.SHA1);

    private static byte[] Bytes(string value) => Encoding.UTF8.GetBytes(value);

    private static string Text(byte[] value) => Encoding.UTF8.GetString(value);

    private GitObjectID WriteRaw(string content) => this.Repo.ObjectDatabase.Write(Bytes(content), GitObjectType.Commit);

    private string ReadRaw(in GitObjectID id) => Encoding.UTF8.GetString(this.Repo.ObjectDatabase.Read(in id)!.ObjectData);

    [Fact]
    public void IntoBuf()
    {
        var tree = this.Repo.Objects.LookupTree(Id(TreeIdString));
        var parent = this.Repo.Objects.LookupCommit(Id(ParentIdString));

        const string expected =
            "tree 1810dff58d8a660512d4832e740f692884338ccd\n" +
            "parent 8496071c1b46c854b31185ea97743be6a8774479\n" +
            "author Vicent Marti <vicent@github.com> 987654321 +0130\n" +
            "committer Vicent Marti <vicent@github.com> 123456789 +0100\n" +
            "\n" +
            "This is a root commit\n" +
            "   This is a root commit and should be the only one in this branch\n";

        Assert.Equal(expected, Text(this.Repo.Commits.CreateBuffer(Author, Committer, RootCommitMessage, tree, parent)));

        // The writer overload produces the same bytes, and nothing is written to the object database
        var writer = new ArrayBufferWriter<byte>();
        this.Repo.Commits.CreateBuffer(writer, Author, Committer, RootCommitMessage, tree, parent);
        Assert.Equal(expected, Encoding.UTF8.GetString(writer.WrittenSpan));

        Assert.False(this.Repo.ObjectDatabase.Exists(GitObjectDatabase.Hash(Bytes(expected), GitObjectType.Commit)));
    }

    [Fact]
    public void BufferMatchesTheCreatedCommit()
    {
        var tree = this.Repo.Objects.LookupTree(Id(TreeIdString));
        var parent = this.Repo.Objects.LookupCommit(Id(ParentIdString));

        var buffer = this.Repo.Commits.CreateBuffer(Author, Committer, "Café\n", tree, Encoding.Latin1, parent);
        var id = this.Repo.Commits.Create(Author, Committer, "Café\n", tree, new GitCommitCreateOptions { MessageEncoding = Encoding.Latin1 }, parent);

        Assert.Equal(this.Repo.ObjectDatabase.Read(in id)!.ObjectData.ToArray(), buffer);
    }

    [Fact]
    public void BufferValidatesLikeCreate()
    {
        var tree = this.Repo.Objects.LookupTree(Id(TreeIdString));
        using var other = GitRepository.Open(this.Repo.RepositoryPath!);

        Assert.Throws<ArgumentException>(() => this.Repo.Commits.CreateBuffer(Author, Committer, "a\0b", tree));
        Assert.Throws<ArgumentException>(() => this.Repo.Commits.CreateBuffer(Author, Committer, "msg", tree, Encoding.Unicode));
        Assert.Throws<ArgumentException>(() => this.Repo.Commits.CreateBuffer(Author, Committer, "msg", other.Objects.LookupTree(Id(TreeIdString))));
    }

    [Fact]
    public void AttachSignatureChecksObjects()
    {
        const string sig = "magic word: pretty please";

        const string badTree =
            "tree 6b79e22d69bf46e289df0345a14ca059dfc9bdf6\n" +
            "parent 34734e478d6cf50c27c9d69026d93974d052c454\n" +
            "author Ben Burkert <ben@benburkert.com> 1358451456 -0800\n" +
            "committer Ben Burkert <ben@benburkert.com> 1358451456 -0800\n" +
            "\n" +
            "a simple commit which does not work\n";

        const string badParent =
            "tree 4b825dc642cb6eb9a060e54bf8d69288fbee4904\n" +
            "parent 34734e478d6cf50c27c9d69026d93974d052c454\n" +
            "author Ben Burkert <ben@benburkert.com> 1358451456 -0800\n" +
            "committer Ben Burkert <ben@benburkert.com> 1358451456 -0800\n" +
            "\n" +
            "a simple commit which does not work\n";

        Assert.Throws<ArgumentException>(() => this.Repo.Commits.CreateWithSignature(Bytes(badTree), Bytes(sig), "magicsig"));
        Assert.Throws<ArgumentException>(() => this.Repo.Commits.CreateWithSignature(Bytes(badParent), Bytes(sig), "magicsig"));
    }

    [Fact]
    public void AttachSinglelineSignature()
    {
        const string complete =
            "tree 4b825dc642cb6eb9a060e54bf8d69288fbee4904\n" +
            "parent 8496071c1b46c854b31185ea97743be6a8774479\n" +
            "author Ben Burkert <ben@benburkert.com> 1358451456 -0800\n" +
            "committer Ben Burkert <ben@benburkert.com> 1358451456 -0800\n" +
            "magicsig magic word: pretty please\n" +
            "\n" +
            "a simple commit which works\n";

        var id = this.Repo.Commits.CreateWithSignature(Bytes(UnsignedData), Bytes("magic word: pretty please"), "magicsig");

        Assert.Equal(complete, this.ReadRaw(in id));
    }

    [Fact]
    public void AttachMultilineSignature()
    {
        var one = this.Repo.Commits.CreateWithSignature(Bytes(UnsignedData), Bytes(GpgSignature), "gpgsig");
        var two = this.Repo.Commits.CreateWithSignature(Bytes(UnsignedData), Bytes(GpgSignature));

        Assert.Equal(one, two);
        Assert.Equal(SignedData, this.ReadRaw(in one));
    }

    [Fact]
    public void AttachSignatureEndingWithANewlineLikeGit()
    {
        // GPG and SSH signatures end with a newline, and the header ends with it, as in git
        var id = this.Repo.Commits.CreateWithSignature(Bytes(UnsignedData), Bytes(GpgSignature + "\n"));

        Assert.Equal(SignedData, this.ReadRaw(in id));

        Assert.True(this.Repo.Commits.TryExtractSignature(in id, out var signature, out _));
        Assert.Equal(GpgSignature, Text(signature));

        // Only the last newline ends the header; one before it is an empty continuation line, as in git
        id = this.Repo.Commits.CreateWithSignature(Bytes(UnsignedData), Bytes("sig\n\n"), "magicsig");
        Assert.Contains("\nmagicsig sig\n \n\na simple", this.ReadRaw(in id));
    }

    [Fact]
    public void AttachEmptySignatureWritesTheContentUnchanged()
    {
        var id = this.Repo.Commits.CreateWithSignature(Bytes(UnsignedData), []);

        Assert.Equal(UnsignedData, this.ReadRaw(in id));
    }

    [Fact]
    public void AttachSignatureValidates()
    {
        var content = Bytes(UnsignedData);

        // Not a commit
        Assert.Throws<ArgumentException>(() => this.Repo.Commits.CreateWithSignature(Bytes("not a commit\n\n"), Bytes("sig")));

        // A NUL byte in the data is refused, rather than cutting the data off
        Assert.Throws<ArgumentException>(() => this.Repo.Commits.CreateWithSignature(Bytes(UnsignedData + "\0tail"), Bytes("sig")));
        Assert.Throws<ArgumentException>(() => this.Repo.Commits.CreateWithSignature(content, Bytes("s\0g")));

        // Invalid or reserved fields
        Assert.Throws<ArgumentException>(() => this.Repo.Commits.CreateWithSignature(content, Bytes("sig"), ""));
        Assert.Throws<ArgumentException>(() => this.Repo.Commits.CreateWithSignature(content, Bytes("sig"), "two words"));
        Assert.Throws<ArgumentException>(() => this.Repo.Commits.CreateWithSignature(content, Bytes("sig"), "tree"));
    }

    [Fact]
    public void ExtractSignature()
    {
        const string data =
            "tree 6b79e22d69bf46e289df0345a14ca059dfc9bdf6\n" +
            "parent 34734e478d6cf50c27c9d69026d93974d052c454\n" +
            "author Ben Burkert <ben@benburkert.com> 1358451456 -0800\n" +
            "committer Ben Burkert <ben@benburkert.com> 1358451456 -0800\n" +
            "\n" +
            "a simple commit which works\n";

        const string onelineSignature =
            "tree 51832e6397b30309c8bcad9c55fa6ae67778f378\n" +
            "parent a1b6decaaac768b5e01e1b5dbf5b2cc081bed1eb\n" +
            "author Some User <someuser@gmail.com> 1454537944 -0700\n" +
            "committer Some User <someuser@gmail.com> 1454537944 -0700\n" +
            "gpgsig bad\n" +
            "\n" +
            "corrupt signature\n";

        const string onelineData =
            "tree 51832e6397b30309c8bcad9c55fa6ae67778f378\n" +
            "parent a1b6decaaac768b5e01e1b5dbf5b2cc081bed1eb\n" +
            "author Some User <someuser@gmail.com> 1454537944 -0700\n" +
            "committer Some User <someuser@gmail.com> 1454537944 -0700\n" +
            "\n" +
            "corrupt signature\n";

        var commitId = this.WriteRaw(SignedCommit);

        Assert.True(this.Repo.Commits.TryExtractSignature(in commitId, out var signature, out var signedData));
        Assert.Equal(GpgSignature, Text(signature));
        Assert.Equal(data, Text(signedData));

        Assert.True(this.Repo.Commits.TryExtractSignature(in commitId, out signature, out signedData, "gpgsig"));
        Assert.Equal(GpgSignature, Text(signature));
        Assert.Equal(data, Text(signedData));

        // Try to parse a tree
        var treeId = Id("45dd856fdd4d89b884c340ba0e047752d9b085d6");
        Assert.Throws<GitObjectDatabaseException>(() => this.Repo.Commits.TryExtractSignature(in treeId, out _, out _));

        // Try to parse an unsigned commit
        commitId = this.WriteRaw(UnsignedCommit);
        Assert.False(this.Repo.Commits.TryExtractSignature(in commitId, out signature, out signedData));
        Assert.Null(signature);
        Assert.Null(signedData);

        // Parse the commit with a single-line signature
        commitId = this.WriteRaw(onelineSignature);
        Assert.True(this.Repo.Commits.TryExtractSignature(in commitId, out signature, out signedData));
        Assert.Equal("bad", Text(signature));
        Assert.Equal(onelineData, Text(signedData));
    }

    [Fact]
    public void ExtractSignatureOfAMissingObjectThrows()
    {
        var missing = Id("1234567890123456789012345678901234567890");

        Assert.Throws<GitObjectNotFoundException>(() => this.Repo.Commits.TryExtractSignature(in missing, out _, out _));
    }

    [Fact]
    public void ExtractSignatureOnlySearchesTheHeaders()
    {
        // A message line that starts with the field name is not matched
        var commitId = this.WriteRaw(UnsignedCommit + "\ngpgsig not a signature\n");

        Assert.False(this.Repo.Commits.TryExtractSignature(in commitId, out _, out _));
    }

    [Fact]
    public void ExtractSignatureMatchesTheWholeField()
    {
        // A field that only starts with the requested name is kept in the signed data, prefix and all
        const string content =
            "tree 1810dff58d8a660512d4832e740f692884338ccd\n" +
            "author A <a@example.com> 1 +0000\n" +
            "committer A <a@example.com> 1 +0000\n" +
            "gpgsig-sha256 second\n" +
            "gpgsig first\n" +
            "\n" +
            "msg\n";

        var commitId = this.WriteRaw(content);

        Assert.True(this.Repo.Commits.TryExtractSignature(in commitId, out var signature, out var signedData));
        Assert.Equal("first", Text(signature));
        Assert.Equal(content.Replace("gpgsig first\n", ""), Text(signedData));

        Assert.True(this.Repo.Commits.TryExtractSignature(in commitId, out signature, out signedData, "gpgsig-sha256"));
        Assert.Equal("second", Text(signature));
        Assert.Equal(content.Replace("gpgsig-sha256 second\n", ""), Text(signedData));
    }

    [Fact]
    public void ExtractSignatureRejectsInvalidFields()
    {
        var commitId = this.WriteRaw(SignedCommit);

        Assert.Throws<ArgumentException>(() => this.Repo.Commits.TryExtractSignature(in commitId, out _, out _, ""));
        Assert.Throws<ArgumentException>(() => this.Repo.Commits.TryExtractSignature(in commitId, out _, out _, "gpg sig"));
    }

    [Fact]
    public void SignatureRoundTrips()
    {
        // The signing flow: create a buffer, sign it, write it with the signature, then verify
        var tree = this.Repo.Objects.LookupTree(Id("4b825dc642cb6eb9a060e54bf8d69288fbee4904"));
        var parent = this.Repo.Objects.LookupCommit(Id(ParentIdString));

        var buffer = this.Repo.Commits.CreateBuffer(Burkert, Burkert, "a simple commit which works\n", tree, parent);
        Assert.Equal(UnsignedData, Text(buffer));

        var id = this.Repo.Commits.CreateWithSignature(buffer, Bytes(GpgSignature));

        Assert.True(this.Repo.Commits.TryExtractSignature(in id, out var signature, out var signedData));
        Assert.Equal(GpgSignature, Text(signature));
        Assert.Equal(buffer, signedData);
    }
}
