using System.Text;

using CommunityToolkit.HighPerformance.Buffers;

namespace SharpGit2.Managed.Tests;

/// <summary>
/// <see cref="GitObject.IsRawContentValid"/>. Includes validation tests.
/// </summary>
public class ObjectValidationTests : SharpGit2RepositoryTestBase
{
    private const string ValidCommitSha1 =
        "tree bdd24e358576f1baa275df98cdcaf3ac9a3f4233\n" +
        "parent d6d956f1d66210bfcd0484166befab33b5987a39\n" +
        "author Edward Thomson <ethomson@edwardthomson.com> 1638286404 -0500\n" +
        "committer Edward Thomson <ethomson@edwardthomson.com> 1638324642 -0500\n" +
        "\n" +
        "commit go here.\n";

    private const string InvalidCommitSha1 =
        "tree bdd24e358576f1baa275df98cdcaf3ac9a3f4233\n" +
        "parent d6d956f1d66210bfcd0484166befab33b5987a39\n" +
        "committer Edward Thomson <ethomson@edwardthomson.com> 1638324642 -0500\n" +
        "\n" +
        "commit go here.\n";

    private const string ValidCommitSha256 =
        "tree d0fc7f52dc42358506e7f3f3be72f5271994abb104b9397ab3e19bb42361504d\n" +
        "parent 652412419a24ba62a1d897f40aeb80eecbf873797b04a1bbb8d71918653ef65b\n" +
        "author Edward Thomson <ethomson@edwardthomson.com> 1638286404 -0500\n" +
        "committer Edward Thomson <ethomson@edwardthomson.com> 1638324642 -0500\n" +
        "\n" +
        "commit go here.\n";

    private const string InvalidCommitSha256 =
        "tree d0fc7f52dc42358506e7f3f3be72f5271994abb104b9397ab3e19bb42361504d\n" +
        "parent 652412419a24ba62a1d897f40aeb80eecbf873797b04a1bbb8d71918653ef65b\n" +
        "committer Edward Thomson <ethomson@edwardthomson.com> 1638324642 -0500\n" +
        "\n" +
        "commit go here.\n";

    private const string ValidTag =
        "object bdd24e358576f1baa275df98cdcaf3ac9a3f4233\n" +
        "type commit\n" +
        "tag v1.0\n" +
        "tagger Edward Thomson <ethomson@edwardthomson.com> 1638286404 -0500\n" +
        "\n" +
        "release\n";

    private static byte[] ValidTree(int hashSize) => [.. "100644 HEADER\0"u8, .. Enumerable.Repeat((byte)0x42, hashSize)];

    private static byte[] InvalidTree(int hashSize) => [.. "100644 HEADER "u8, .. Enumerable.Repeat((byte)0x42, hashSize)];

    private static bool IsValid(string data, GitObjectType type, GitObjectIDType oidType) =>
        GitObject.IsRawContentValid(Encoding.UTF8.GetBytes(data), type, oidType);

    [Theory(DisplayName = "Validation: well-formed objects are valid")]
    [InlineData(GitObjectIDType.SHA1)]
    [InlineData(GitObjectIDType.SHA256)]
    public void ValidObjects(GitObjectIDType oidType)
    {
        Assert.True(GitObject.IsRawContentValid([], GitObjectType.Blob, oidType));
        Assert.True(GitObject.IsRawContentValid("foobar"u8, GitObjectType.Blob, oidType));

        string commit = oidType == GitObjectIDType.SHA1 ? ValidCommitSha1 : ValidCommitSha256;
        Assert.True(IsValid(commit, GitObjectType.Commit, oidType));
        Assert.True(GitObject.IsRawContentValid(ValidTree(oidType.HashSize), GitObjectType.Tree, oidType));
    }

    [Theory(DisplayName = "Validation: malformed objects are invalid")]
    [InlineData(GitObjectIDType.SHA1)]
    [InlineData(GitObjectIDType.SHA256)]
    public void InvalidObjects(GitObjectIDType oidType)
    {
        Assert.False(IsValid("", GitObjectType.Commit, oidType));
        Assert.False(IsValid("foobar", GitObjectType.Commit, oidType));

        string commit = oidType == GitObjectIDType.SHA1 ? InvalidCommitSha1 : InvalidCommitSha256;
        Assert.False(IsValid(commit, GitObjectType.Commit, oidType));
        Assert.False(GitObject.IsRawContentValid(InvalidTree(oidType.HashSize), GitObjectType.Tree, oidType));
    }

    [Fact(DisplayName = "Validation: SHA-256 objects are not valid SHA-1 objects")]
    public void CannotParseSha256AsSha1()
    {
        Assert.False(IsValid(ValidCommitSha256, GitObjectType.Commit, GitObjectIDType.SHA1));
        Assert.False(GitObject.IsRawContentValid(InvalidTree(32), GitObjectType.Tree, GitObjectIDType.SHA1));
    }

    [Fact(DisplayName = "Validation: SHA-1 objects are not valid SHA-256 objects")]
    public void CannotParseSha1AsSha256()
    {
        Assert.False(IsValid(ValidCommitSha1, GitObjectType.Commit, GitObjectIDType.SHA256));
        Assert.False(GitObject.IsRawContentValid(InvalidTree(20), GitObjectType.Tree, GitObjectIDType.SHA256));
    }

    [Fact(DisplayName = "Validation: tags")]
    public void Tags()
    {
        Assert.True(IsValid(ValidTag, GitObjectType.Tag, GitObjectIDType.SHA1));

        // No tagger and no message are both allowed.
        Assert.True(IsValid("object bdd24e358576f1baa275df98cdcaf3ac9a3f4233\ntype commit\ntag v1.0\n", GitObjectType.Tag, GitObjectIDType.SHA1));

        Assert.False(IsValid("", GitObjectType.Tag, GitObjectIDType.SHA1));
        Assert.False(IsValid(ValidTag.Replace("type commit", "type banana"), GitObjectType.Tag, GitObjectIDType.SHA1));
        Assert.False(IsValid(ValidTag.Replace("tagger Edward Thomson <ethomson@edwardthomson.com>", "tagger nonsense"), GitObjectType.Tag, GitObjectIDType.SHA1));
        Assert.False(IsValid(ValidTag.Replace("tag v1.0\n", ""), GitObjectType.Tag, GitObjectIDType.SHA1));
    }

    [Fact(DisplayName = "Validation: commit signatures are checked, including extra authors")]
    public void CommitSignatures()
    {
        Assert.False(IsValid(ValidCommitSha1.Replace("committer Edward Thomson <ethomson@edwardthomson.com>", "committer nonsense"), GitObjectType.Commit, GitObjectIDType.SHA1));

        // Extra author lines are ignored when parsing, but must still be well-formed.
        string extraAuthor = ValidCommitSha1.Replace("committer ", "author Someone Else <else@example.com> 1638286404 -0500\ncommitter ");
        Assert.True(IsValid(extraAuthor, GitObjectType.Commit, GitObjectIDType.SHA1));
        Assert.False(IsValid(ValidCommitSha1.Replace("committer ", "author nonsense\ncommitter "), GitObjectType.Commit, GitObjectIDType.SHA1));
    }

    [Fact(DisplayName = "Validation: an unknown message encoding does not make a commit invalid")]
    public void UnknownEncodingIsValid()
    {
        string commit = ValidCommitSha1.Replace("\n\ncommit go here", "\nencoding x-no-such-encoding\n\ncommit go here");

        Assert.True(IsValid(commit, GitObjectType.Commit, GitObjectIDType.SHA1));
    }

    [Fact(DisplayName = "Validation: an invalid object type is rejected")]
    public void InvalidType()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => GitObject.IsRawContentValid([], GitObjectType.Any, GitObjectIDType.SHA1));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => GitObject.IsRawContentValid([], GitObjectType.Invalid, GitObjectIDType.SHA1));
    }

    [Fact(DisplayName = "Validation: agrees with parsing for every object in a real repository")]
    public void AgreesWithParsing()
    {
        this.InitSandbox(nameof(ObjectValidationTests), null, "testrepo.git");
        var repo = this.Repository;
        var odb = repo.ObjectDatabase;

        using var buffer = new ArrayPoolBufferWriter<byte>();
        int checkedObjects = 0;

        // A loose object the fixture truncates on purpose, for the short-lookup error test
        var shortObject = GitObjectID.Parse("bf3d798a12d2bd09a73b1bbdec6fde6f9836f9ac", GitObjectIDType.SHA1);

        foreach (var id in odb.Enumerate())
        {
            if (id == shortObject)
            {
                Assert.ThrowsAny<GitException>(() => odb.TryRead(in id, buffer, out _));
                continue;
            }

            buffer.Clear();
            Assert.True(odb.TryRead(in id, buffer, out var type));

            bool valid = GitObject.IsRawContentValid(buffer.WrittenSpan, type, GitObjectIDType.SHA1);

            bool parses;
            try
            {
                _ = repo.Objects.Lookup(in id);
                parses = true;
            }
            catch (Exception e) when (e is GitInvalidObjectException or GitObjectDatabaseException)
            {
                parses = false;
            }

            Assert.True(valid == parses, $"{type} {id}: valid = {valid}, but parses = {parses}");

            // Everything else in this fixture is readable by git, so it must be readable here too.
            Assert.True(parses, $"{type} {id} should be readable");
            checkedObjects++;
        }

        Assert.True(checkedObjects > 0);
    }

    [Fact(DisplayName = "Validation: validating does not allocate")]
    public void DoesNotAllocate()
    {
        byte[] commit = Encoding.UTF8.GetBytes(ValidCommitSha1);
        byte[] tree = ValidTree(20);
        byte[] tag = Encoding.UTF8.GetBytes(ValidTag);

        // Signatures longer than the stack buffer are decoded into a pooled array instead.
        string longName = new('x', 400);
        byte[] longCommit = Encoding.UTF8.GetBytes(ValidCommitSha1.Replace("author Edward Thomson", "author " + longName));

        bool Validate() =>
            GitObject.IsRawContentValid(commit, GitObjectType.Commit, GitObjectIDType.SHA1)
            & GitObject.IsRawContentValid(longCommit, GitObjectType.Commit, GitObjectIDType.SHA1)
            & GitObject.IsRawContentValid(tree, GitObjectType.Tree, GitObjectIDType.SHA1)
            & GitObject.IsRawContentValid(tag, GitObjectType.Tag, GitObjectIDType.SHA1);

        // Warm up (JIT, the array pool's per-thread storage, ...).
        for (int i = 0; i < 10; ++i)
        {
            Assert.True(Validate());
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        bool valid = Validate();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(valid);
        Assert.Equal(0, allocated);
    }
}
