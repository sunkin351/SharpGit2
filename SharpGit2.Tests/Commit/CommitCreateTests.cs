using System.Text;

namespace SharpGit2.Managed.Tests.Commit;

/// <summary>
/// Tests creating commits, amending them, and the validation done when a commit is created.
/// </summary>
public class CommitCreateTests : SharpGit2RepositoryTestBase
{
    private const string CommitterName = "Vicent Marti";
    private const string CommitterEmail = "vicent@github.com";
    private const string CommitMessage = "This commit has been created in memory\n   This is a commit created in memory and it will be written back to disk\n";
    internal const string TreeIdString = "1810dff58d8a660512d4832e740f692884338ccd";
    internal const string ParentIdString = "8496071c1b46c854b31185ea97743be6a8774479";
    internal const string RootCommitMessage = "This is a root commit\n   This is a root commit and should be the only one in this branch\n";
    private const string RootReflogMessage = "commit (initial): This is a root commit This is a root commit and should be the only one in this branch";

    internal const string UnsignedData =
        "tree 4b825dc642cb6eb9a060e54bf8d69288fbee4904\n" +
        "parent 8496071c1b46c854b31185ea97743be6a8774479\n" +
        "author Ben Burkert <ben@benburkert.com> 1358451456 -0800\n" +
        "committer Ben Burkert <ben@benburkert.com> 1358451456 -0800\n" +
        "\n" +
        "a simple commit which works\n";

    internal const string GpgSignature =
        "-----BEGIN PGP SIGNATURE-----\n" +
        "Version: GnuPG v1.4.12 (Darwin)\n" +
        "\n" +
        "iQIcBAABAgAGBQJQ+FMIAAoJEH+LfPdZDSs1e3EQAJMjhqjWF+WkGLHju7pTw2al\n" +
        "o6IoMAhv0Z/LHlWhzBd9e7JeCnanRt12bAU7yvYp9+Z+z+dbwqLwDoFp8LVuigl8\n" +
        "JGLcnwiUW3rSvhjdCp9irdb4+bhKUnKUzSdsR2CK4/hC0N2i/HOvMYX+BRsvqweq\n" +
        "AsAkA6dAWh+gAfedrBUkCTGhlNYoetjdakWqlGL1TiKAefEZrtA1TpPkGn92vbLq\n" +
        "SphFRUY9hVn1ZBWrT3hEpvAIcZag3rTOiRVT1X1flj8B2vGCEr3RrcwOIZikpdaW\n" +
        "who/X3xh/DGbI2RbuxmmJpxxP/8dsVchRJJzBwG+yhwU/iN3MlV2c5D69tls/Dok\n" +
        "6VbyU4lm/ae0y3yR83D9dUlkycOnmmlBAHKIZ9qUts9X7mWJf0+yy2QxJVpjaTGG\n" +
        "cmnQKKPeNIhGJk2ENnnnzjEve7L7YJQF6itbx5VCOcsGh3Ocb3YR7DMdWjt7f8pu\n" +
        "c6j+q1rP7EpE2afUN/geSlp5i3x8aXZPDj67jImbVCE/Q1X9voCtyzGJH7MXR0N9\n" +
        "ZpRF8yzveRfMH8bwAJjSOGAFF5XkcR/RNY95o+J+QcgBLdX48h+ZdNmUf6jqlu3J\n" +
        "7KmTXXQcOVpN6dD3CmRFsbjq+x6RHwa8u1iGn+oIkX908r97ckfB/kHKH7ZdXIJc\n" +
        "cpxtDQQMGYFpXK/71stq\n" +
        "=ozeK\n" +
        "-----END PGP SIGNATURE-----";

    internal const string SignedData =
        "tree 4b825dc642cb6eb9a060e54bf8d69288fbee4904\n" +
        "parent 8496071c1b46c854b31185ea97743be6a8774479\n" +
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

    internal static readonly GitSignature Committer = Signature(CommitterName, CommitterEmail, 123456789, 60);
    internal static readonly GitSignature Author = Signature(CommitterName, CommitterEmail, 987654321, 90);
    internal static readonly GitSignature Burkert = Signature("Ben Burkert", "ben@benburkert.com", 1358451456, -480);

    public CommitCreateTests()
    {
        this.InitSandbox(nameof(CommitCreateTests), null, "testrepo");
    }

    private GitRepository Repo => this.Repository!;

    internal static GitSignature Signature(string name, string email, long seconds, int offsetMinutes)
    {
        return new GitSignature(name, email, DateTimeOffset.FromUnixTimeSeconds(seconds).ToOffset(TimeSpan.FromMinutes(offsetMinutes)));
    }

    private static byte[] Latin1(string value) => Encoding.Latin1.GetBytes(value);

    private static void AssertEndsWith(byte[] expected, byte[] actual)
    {
        Assert.True(actual.AsSpan().EndsWith(expected), $"Expected the object to end with {Convert.ToHexString(expected)}, but it is {Convert.ToHexString(actual)}.");
    }

    private static GitObjectID Id(string hex) => GitObjectID.Parse(hex, GitObjectIDType.SHA1);

    private string ReadRaw(in GitObjectID id) => Encoding.UTF8.GetString(this.Repo.ObjectDatabase.Read(in id)!.ObjectData);

    private byte[] ReadRawBytes(in GitObjectID id) => this.Repo.ObjectDatabase.Read(in id)!.ObjectData.ToArray();

    private GitObjectID CreateFromIds(in GitObjectID tree, in GitObjectID parent)
    {
        return this.Repo.Commits.Create(Author, Committer, RootCommitMessage, in tree, parent);
    }

    private sealed class OptionOverrides : GitOptions.IOverride
    {
        public bool? StrictInputValidation { get; set; }
    }

    [Fact]
    public void FromMemory()
    {
        var tree = this.Repo.Objects.LookupTree(Id(TreeIdString));
        var parent = this.Repo.Objects.LookupCommit(Id(ParentIdString));

        var commitId = this.Repo.Commits.Create(Author, Committer, CommitMessage, tree, parent);

        var commit = this.Repo.Objects.LookupCommit(in commitId);

        Assert.Equal(CommitterName, commit.Author.Name);
        Assert.Equal(CommitterEmail, commit.Author.Email);
        Assert.Equal(987654321, commit.Author.When.ToUnixTimeSeconds());
        Assert.Equal(90, commit.Author.When.TotalOffsetMinutes);

        Assert.Equal(CommitterName, commit.Committer.Name);
        Assert.Equal(CommitterEmail, commit.Committer.Email);
        Assert.Equal(123456789, commit.Committer.When.ToUnixTimeSeconds());
        Assert.Equal(60, commit.Committer.When.TotalOffsetMinutes);

        Assert.Equal(CommitMessage, Assert.IsType<string>(commit.Message.Value));
        Assert.Equal([parent.ObjectID], commit.Parents);
    }

    [Fact]
    public void Root()
    {
        const string branchName = "refs/heads/root-commit-branch";

        var tree = this.Repo.Objects.LookupTree(Id(TreeIdString));

        // First update HEAD so that it points at the branch that does not exist yet
        Assert.Equal(GitReferenceType.Symbolic, this.Repo.References.Lookup("HEAD")!.ReferenceType);
        this.Repo.References.Create("HEAD", branchName, true);

        var options = new GitCommitCreateOptions { UpdateReference = "HEAD" };
        var commitId = this.Repo.Commits.Create(Author, Committer, RootCommitMessage, tree, options);

        var commit = this.Repo.Objects.LookupCommit(in commitId);
        Assert.Empty(commit.Parents);
        Assert.Equal(commitId, this.Repo.References.Lookup(branchName)!.DirectTarget);
        Assert.Equal(RootCommitMessage, Assert.IsType<string>(commit.Message.Value));

        var log = this.Repo.ReferenceLogs.Read(branchName);
        Assert.Single(log);
        Assert.Equal(Committer.Email, log[0].Committer.Email);
        Assert.Equal(Committer.Name, log[0].Committer.Name);
        Assert.Equal(RootReflogMessage, log[0].Message);
    }

    [Fact]
    public void CanWriteInvalidObjects()
    {
        GitOptions.OverrideForThread(new OptionOverrides { StrictInputValidation = false });
        try
        {
            // This is a valid tree and parent
            Assert.Equal(Id("c8571bbec3a72c4bcad31648902e5a453f1adece"), this.CreateFromIds(Id(TreeIdString), Id(ParentIdString)));

            // This is a wholly invented tree id
            Assert.Equal(Id("996008340b8e68d69bf3c28d7c57fb7ec3c8e202"), this.CreateFromIds(Id("1234567890123456789012345678901234567890"), Id(ParentIdString)));

            // This is a wholly invented parent id
            Assert.Equal(Id("d78f660cab89d9791ca6714b57978bf2a7e709fd"), this.CreateFromIds(Id(TreeIdString), Id("1234567890123456789012345678901234567890")));

            // These are legitimate objects, but of the wrong type
            Assert.Equal(Id("5d80c07414e3f18792949699dfcacadf7748f361"), this.CreateFromIds(Id(ParentIdString), Id(TreeIdString)));
        }
        finally
        {
            GitOptions.OverrideForThread(null);
        }
    }

    [Fact]
    public void CanValidateObjects()
    {
        // This is a valid tree and parent
        this.CreateFromIds(Id(TreeIdString), Id(ParentIdString));

        // This is a wholly invented tree id
        Assert.Throws<ArgumentException>(() => this.CreateFromIds(Id("1234567890123456789012345678901234567890"), Id(ParentIdString)));

        // This is a wholly invented parent id
        Assert.Throws<ArgumentException>(() => this.CreateFromIds(Id(TreeIdString), Id("1234567890123456789012345678901234567890")));

        // These are legitimate objects, but of the wrong type
        Assert.Throws<ArgumentException>(() => this.CreateFromIds(Id(ParentIdString), Id(TreeIdString)));
    }

    [Fact]
    public void CanAddExtraHeaders()
    {
        const string expected =
            "tree 1810dff58d8a660512d4832e740f692884338ccd\n" +
            "parent 8496071c1b46c854b31185ea97743be6a8774479\n" +
            "author Vicent Marti <vicent@github.com> 987654321 +0130\n" +
            "committer Vicent Marti <vicent@github.com> 123456789 +0100\n" +
            "line_one First extra header\n" +
            "line_two Second extra header\n" +
            "\n" +
            "This is a fun new commit.";

        var tree = this.Repo.Objects.LookupTree(Id(TreeIdString));
        var parent = this.Repo.Objects.LookupCommit(Id(ParentIdString));

        var options = new GitCommitCreateOptions
        {
            ExtraHeaders = [new("line_one", "First extra header"), new("line_two", "Second extra header")],
        };

        var commitId = this.Repo.Commits.Create(Author, Committer, "This is a fun new commit.", tree, options, parent);

        Assert.Equal(expected, this.ReadRaw(in commitId));
    }

    [Fact]
    public void ExtraHeaderNewlinesAreContinuationLines()
    {
        var tree = this.Repo.Objects.LookupTree(Id(TreeIdString));

        var options = new GitCommitCreateOptions { ExtraHeaders = [new("multi", "one\ntwo\n\nfour")] };

        var commitId = this.Repo.Commits.Create(Author, Committer, "msg\n", tree, options);

        Assert.Contains("\nmulti one\n two\n \n four\n\nmsg\n", this.ReadRaw(in commitId));

        // The result is still a valid commit
        Assert.Equal("msg\n", this.Repo.Objects.LookupCommit(in commitId).Message.Value);
    }

    [Fact]
    public void SignatureCallback()
    {
        var tree = this.Repo.Objects.LookupTree(Id("4b825dc642cb6eb9a060e54bf8d69288fbee4904"));
        var parent = this.Repo.Objects.LookupCommit(Id(ParentIdString));

        string? signedContent = null;
        GitRepository? callbackRepository = null;

        var options = new GitCommitCreateOptions
        {
            Signer = (repository, content, builder) =>
            {
                callbackRepository = repository;
                signedContent = Encoding.UTF8.GetString(content);
                builder.AddHeader("gpgsig", GpgSignature);
                return true;
            },
        };

        var resultId = this.Repo.Commits.Create(Burkert, Burkert, "a simple commit which works\n", tree, options, parent);

        Assert.Equal(SignedData, this.ReadRaw(in resultId));
        Assert.Equal(UnsignedData, signedContent);
        Assert.Same(this.Repo, callbackRepository);
    }

    [Fact]
    public void SignatureCallbackCanPassThrough()
    {
        var tree = this.Repo.Objects.LookupTree(Id("4b825dc642cb6eb9a060e54bf8d69288fbee4904"));
        var parent = this.Repo.Objects.LookupCommit(Id(ParentIdString));

        // Headers added before declining are ignored
        var options = new GitCommitCreateOptions
        {
            Signer = (_, _, builder) =>
            {
                builder.AddHeader("gpgsig", GpgSignature);
                return false;
            },
        };

        var resultId = this.Repo.Commits.Create(Burkert, Burkert, "a simple commit which works\n", tree, options, parent);

        Assert.Equal(UnsignedData, this.ReadRaw(in resultId));
    }

    [Fact]
    public void SignatureCallbackCanAddSeveralHeaders()
    {
        var tree = this.Repo.Objects.LookupTree(Id("4b825dc642cb6eb9a060e54bf8d69288fbee4904"));
        var parent = this.Repo.Objects.LookupCommit(Id(ParentIdString));

        var options = new GitCommitCreateOptions
        {
            ExtraHeaders = [new("extra", "value")],
            Signer = (_, _, builder) =>
            {
                builder.AddHeader("gpgsig", "first");
                builder.AddHeader("gpgsig-sha256", "second");
                return true;
            },
        };

        var resultId = this.Repo.Commits.Create(Burkert, Burkert, "msg\n", tree, options, parent);

        Assert.EndsWith("-0800\nextra value\ngpgsig first\ngpgsig-sha256 second\n\nmsg\n", this.ReadRaw(in resultId));
    }

    [Fact]
    public void SignatureBuilderCanOnlyBeUsedDuringTheCallback()
    {
        var tree = this.Repo.Objects.LookupTree(Id(TreeIdString));
        GitCommitSignatureBuilder? leaked = null;

        var options = new GitCommitCreateOptions
        {
            Signer = (_, _, builder) =>
            {
                leaked = builder;
                return false;
            },
        };

        this.Repo.Commits.Create(Author, Committer, "msg\n", tree, options);

        Assert.Throws<InvalidOperationException>(() => leaked!.AddHeader("gpgsig", "late"));
    }

    [Fact]
    public void SignatureCallbackExceptionStopsTheCommit()
    {
        var tree = this.Repo.Objects.LookupTree(Id(TreeIdString));
        var head = this.Repo.References.Lookup("refs/heads/master")!.DirectTarget;
        var parent = this.Repo.Objects.LookupCommit(in head);

        var options = new GitCommitCreateOptions
        {
            UpdateReference = "HEAD",
            Signer = (_, _, _) => throw new InvalidOperationException("no key"),
        };

        Assert.Throws<InvalidOperationException>(() => this.Repo.Commits.Create(Author, Committer, "msg\n", tree, options, parent));
        Assert.Equal(head, this.Repo.References.Lookup("refs/heads/master")!.DirectTarget);
    }

    [Theory]
    [InlineData("", "value")]
    [InlineData("has space", "value")]
    [InlineData("has\nnewline", "value")]
    [InlineData("has\0nul", "value")]
    [InlineData("tree", "value")]
    [InlineData("parent", "value")]
    [InlineData("author", "value")]
    [InlineData("committer", "value")]
    [InlineData("encoding", "value")]
    [InlineData("field", "has\0nul")]
    public void InvalidHeadersAreRejected(string field, string value)
    {
        var tree = this.Repo.Objects.LookupTree(Id(TreeIdString));

        var options = new GitCommitCreateOptions { ExtraHeaders = [new(field, value)] };
        Assert.Throws<ArgumentException>(() => this.Repo.Commits.Create(Author, Committer, "msg\n", tree, options));

        options = new GitCommitCreateOptions
        {
            Signer = (_, _, builder) =>
            {
                builder.AddHeader(field, value);
                return true;
            },
        };
        Assert.Throws<ArgumentException>(() => this.Repo.Commits.Create(Author, Committer, "msg\n", tree, options));
    }

    [Fact]
    public void MessageWithNulIsRejected()
    {
        var tree = this.Repo.Objects.LookupTree(Id(TreeIdString));

        Assert.Throws<ArgumentException>(() => this.Repo.Commits.Create(Author, Committer, "before\0after", tree));
    }

    [Fact]
    public void EncodingIncompatibleWithAsciiIsRejected()
    {
        var tree = this.Repo.Objects.LookupTree(Id(TreeIdString));

        var options = new GitCommitCreateOptions { MessageEncoding = Encoding.Unicode };
        Assert.Throws<ArgumentException>(() => this.Repo.Commits.Create(Author, Committer, "msg\n", tree, options));
    }

    [Fact]
    public void MessageEncodingIsWrittenAndRoundTrips()
    {
        var tree = this.Repo.Objects.LookupTree(Id(TreeIdString));

        var options = new GitCommitCreateOptions { MessageEncoding = Encoding.Latin1 };
        var commitId = this.Repo.Commits.Create(Author, Committer, "Café\n", tree, options);

        var raw = this.ReadRawBytes(in commitId);
        AssertEndsWith(Latin1("\nencoding iso-8859-1\n\nCaf\u00e9\n"), raw);

        var commit = this.Repo.Objects.LookupCommit(in commitId);
        Assert.Equal("iso-8859-1", commit.MessageEncoding);
        Assert.Equal("Café\n", commit.Message.Value);

        // UTF-8 needs no header
        commitId = this.Repo.Commits.Create(Author, Committer, "Café\n", tree);
        Assert.DoesNotContain("encoding", this.ReadRaw(in commitId));
    }

    [Fact]
    public void ObjectsFromAnotherRepositoryAreRejected()
    {
        using var other = GitRepository.Open(this.Repo.RepositoryPath!);

        var tree = this.Repo.Objects.LookupTree(Id(TreeIdString));
        var otherTree = other.Objects.LookupTree(Id(TreeIdString));
        var otherParent = other.Objects.LookupCommit(Id(ParentIdString));

        // A tree or a parent from another repository is refused with ArgumentException
        Assert.Throws<ArgumentException>(() => this.Repo.Commits.Create(Author, Committer, "msg\n", otherTree));
        Assert.Throws<ArgumentException>(() => this.Repo.Commits.Create(Author, Committer, "msg\n", tree, otherParent));
    }

    [Fact]
    public void UpdateReferenceMustPointToTheFirstParent()
    {
        var tree = this.Repo.Objects.LookupTree(Id(TreeIdString));
        var notTheTip = this.Repo.Objects.LookupCommit(Id(ParentIdString));
        var head = this.Repo.References.Lookup("refs/heads/master")!.DirectTarget;

        Assert.NotEqual(head, notTheTip.ObjectID);

        var options = new GitCommitCreateOptions { UpdateReference = "HEAD" };
        Assert.Throws<ArgumentException>(() => this.Repo.Commits.Create(Author, Committer, "msg\n", tree, options, notTheTip));
        Assert.Throws<ArgumentException>(() => this.Repo.Commits.Create(Author, Committer, "msg\n", tree, options));

        Assert.Equal(head, this.Repo.References.Lookup("refs/heads/master")!.DirectTarget);
    }

    [Fact]
    public void OptionsCanBeReused()
    {
        var tree = this.Repo.Objects.LookupTree(Id(TreeIdString));
        var options = new GitCommitCreateOptions { UpdateReference = "refs/heads/reuse", ExtraHeaders = [new("x", "y")] };

        var first = this.Repo.Commits.Create(Author, Committer, "first\n", tree, options);
        var second = this.Repo.Commits.Create(Author, Committer, "second\n", tree, options, this.Repo.Objects.LookupCommit(in first));

        Assert.Equal(second, this.Repo.References.Lookup("refs/heads/reuse")!.DirectTarget);

        options.UpdateReference = null;
        options.ExtraHeaders = null;

        var third = this.Repo.Commits.Create(Author, Committer, "third\n", tree, options);

        Assert.Equal(second, this.Repo.References.Lookup("refs/heads/reuse")!.DirectTarget);
        Assert.Contains("\nx y\n", this.ReadRaw(in second));
        Assert.DoesNotContain("\nx y\n", this.ReadRaw(in third));
    }

    [Fact]
    public void ParamsAcceptSeveralParents()
    {
        var tree = this.Repo.Objects.LookupTree(Id(TreeIdString));
        var a = this.Repo.Objects.LookupCommit(Id(ParentIdString));
        var b = this.Repo.Objects.LookupCommit(this.Repo.References.Lookup("refs/heads/master")!.DirectTarget);

        var commitId = this.Repo.Commits.Create(Author, Committer, "merge\n", tree, a, b);
        Assert.Equal([a.ObjectID, b.ObjectID], this.Repo.Objects.LookupCommit(in commitId).Parents);

        var idsCommitId = this.Repo.Commits.Create(Author, Committer, "merge\n", in tree.ObjectID, a.ObjectID, b.ObjectID);
        Assert.Equal(commitId, idsCommitId);
    }

    [Fact]
    public void AmendCommit()
    {
        // Make a root commit on an unborn branch
        this.Repo.References.Create("HEAD", "refs/heads/amend", true);

        var tree = this.Repo.Objects.LookupTree(Id(TreeIdString));
        var oldId = this.Repo.Commits.Create(Committer, Committer, "first commit", tree, new GitCommitCreateOptions { UpdateReference = "HEAD" });
        var oldCommit = this.Repo.Objects.LookupCommit(in oldId);

        Assert.Empty(oldCommit.Parents);
        Assert.Equal(oldId, this.Repo.RevParseSingle("HEAD")!.ObjectID);

        // Amend the message of the HEAD commit
        var newId = this.Repo.Commits.Amend(oldCommit, "HEAD", message: "Initial commit");

        // Fail, because the commit is no longer the tip of the branch
        Assert.Throws<GitReferenceException>(() => this.Repo.Commits.Amend(oldCommit, "HEAD", message: "Initial commit"));

        var newCommit = this.Repo.Objects.LookupCommit(in newId);
        Assert.Empty(newCommit.Parents);
        Assert.Equal(tree.ObjectID, newCommit.TreeId);
        Assert.Equal("Initial commit", newCommit.Message.Value);
        Assert.Equal(newId, this.Repo.RevParseSingle("HEAD")!.ObjectID);

        // Amend the tree of that last commit
        oldCommit = newCommit;
        var otherTree = this.Repo.Objects.LookupTree(Id("4b825dc642cb6eb9a060e54bf8d69288fbee4904"));

        // Fail to amend on a reference that does not exist
        Assert.Throws<GitReferenceNotFoundException>(() => this.Repo.Commits.Amend(oldCommit, "refs/heads/nope", message: "Initial commit", tree: otherTree));

        newId = this.Repo.Commits.Amend(oldCommit, "HEAD", message: "Initial commit", tree: otherTree);

        newCommit = this.Repo.Objects.LookupCommit(in newId);
        Assert.Empty(newCommit.Parents);
        Assert.Equal(otherTree.ObjectID, newCommit.TreeId);
        Assert.Equal(newId, this.Repo.RevParseSingle("HEAD")!.ObjectID);

        // The reflog says "commit", while git says "commit (amend)"
        Assert.Equal("commit (initial): Initial commit", this.Repo.ReferenceLogs.Read("refs/heads/amend")[0].Message);
    }

    [Fact]
    public void AmendKeepsWhatIsNotReplaced()
    {
        var head = this.Repo.Objects.LookupCommit(this.Repo.References.Lookup("refs/heads/master")!.DirectTarget);

        var amendedId = this.Repo.Commits.Amend(head, null, author: Author);
        var amended = this.Repo.Objects.LookupCommit(in amendedId);

        Assert.Equal(Author, amended.Author);
        Assert.Equal(head.Committer, amended.Committer);
        Assert.Equal(head.Parents, amended.Parents);
        Assert.Equal(head.TreeId, amended.TreeId);
        Assert.Equal(head.Message.Value, amended.Message.Value);

        // Without a reference to update, nothing moves
        Assert.Equal(head.ObjectID, this.Repo.References.Lookup("refs/heads/master")!.DirectTarget);
    }

    [Fact]
    public void AmendDropsLeadingNewlinesOfAKeptMessage()
    {
        var tree = this.Repo.Objects.LookupTree(Id(TreeIdString));
        var id = this.Repo.Commits.Create(Author, Committer, "\n\nmessage\n", tree);

        var amendedId = this.Repo.Commits.Amend(this.Repo.Objects.LookupCommit(in id), null, author: Committer);

        Assert.Equal("message\n", this.Repo.Objects.LookupCommit(in amendedId).Message.Value);
    }

    [Fact]
    public void AmendKeepsTheEncoding()
    {
        var tree = this.Repo.Objects.LookupTree(Id(TreeIdString));

        // A stored encoding name is kept verbatim, and a new message is written in it
        var raw = "tree " + TreeIdString + "\nauthor A <a@example.com> 1 +0000\ncommitter A <a@example.com> 1 +0000\nencoding ISO-8859-1\n\nold\n";
        var id = this.Repo.ObjectDatabase.Write(Encoding.ASCII.GetBytes(raw), GitObjectType.Commit);
        var commit = this.Repo.Objects.LookupCommit(in id);

        var amendedId = this.Repo.Commits.Amend(commit, null, message: "Café\n");
        AssertEndsWith(Latin1("\nencoding ISO-8859-1\n\nCaf\u00e9\n"), this.ReadRawBytes(in amendedId));

        // A new encoding with a kept message only replaces the header
        amendedId = this.Repo.Commits.Amend(commit, null, messageEncoding: Encoding.UTF8);
        Assert.EndsWith("A <a@example.com> 1 +0000\n\nold\n", this.ReadRaw(in amendedId));
    }

    [Fact]
    public void AmendKeepsAnUndecodableMessageAndUpdatesTheReflog()
    {
        // A commit without an encoding header (UTF-8) holding Latin-1 text
        var raw = Encoding.ASCII.GetBytes("tree " + TreeIdString + "\nauthor A <a@example.com> 1 +0000\ncommitter A <a@example.com> 1 +0000\n\n")
            .Concat(Latin1("Caf\u00e9\n")).ToArray();
        var id = this.Repo.ObjectDatabase.Write(raw, GitObjectType.Commit);
        var commit = this.Repo.Objects.LookupCommit(in id);
        Assert.IsType<byte[]>(commit.Message.Value);

        this.Repo.References.Create("refs/heads/latin1", in id, false);

        var amendedId = this.Repo.Commits.Amend(commit, "refs/heads/latin1", committer: Committer);

        AssertEndsWith(Latin1("\n\nCaf\u00e9\n"), this.ReadRawBytes(in amendedId));
        Assert.Equal(amendedId, this.Repo.References.Lookup("refs/heads/latin1")!.DirectTarget);
        Assert.StartsWith("commit (initial): Caf", this.Repo.ReferenceLogs.Read("refs/heads/latin1")[0].Message);
    }

    [Fact]
    public void AmendRejectsATreeFromAnotherRepository()
    {
        using var other = GitRepository.Open(this.Repo.RepositoryPath!);

        var head = this.Repo.Objects.LookupCommit(this.Repo.References.Lookup("refs/heads/master")!.DirectTarget);
        var otherTree = other.Objects.LookupTree(Id(TreeIdString));

        Assert.Throws<ArgumentException>(() => this.Repo.Commits.Amend(head, null, tree: otherTree));
    }
    [Fact]
    public void CreateWithAnEncodedMessageWritesItVerbatim()
    {
        var tree = this.Repo.Objects.LookupTree(Id(TreeIdString));
        var parent = this.Repo.Objects.LookupCommit(Id(ParentIdString));
        byte[] message = Latin1("Grüße\n");

        var id = this.Repo.Commits.Create(Author, Committer, message, "ISO-8859-1", tree, parent);

        byte[] raw = this.ReadRawBytes(in id);
        AssertEndsWith([.. "encoding ISO-8859-1\n\n"u8, .. message], raw);

        // The same contents as the buffer
        Assert.Equal(raw, this.Repo.Commits.CreateBuffer(Author, Committer, message, "ISO-8859-1", tree, parent));

        // Without an encoding name, there's no header (even for bytes that aren't UTF-8)
        var utf8Id = this.Repo.Commits.Create(Author, Committer, message, null, tree, parent);
        Assert.DoesNotContain("encoding", this.ReadRaw(in utf8Id));
        Assert.Equal(message, this.Repo.Objects.LookupCommit(in utf8Id).Message is byte[] bytes ? bytes : null);
    }

    [Fact]
    public void CreateWithAnEncodedMessageRejectsAnEncodingOption()
    {
        var tree = this.Repo.Objects.LookupTree(Id(TreeIdString));
        var options = new GitCommitCreateOptions { MessageEncoding = Encoding.Latin1 };

        Assert.Throws<ArgumentException>(() => this.Repo.Commits.Create(Author, Committer, "message\n"u8, null, tree, options));
    }

    [Theory]
    [InlineData("")]
    [InlineData("bad\nname")]
    public void CreateWithAnEncodedMessageRejectsInvalidEncodingNames(string encoding)
    {
        var tree = this.Repo.Objects.LookupTree(Id(TreeIdString));

        var e = Assert.Throws<ArgumentException>(() => this.Repo.Commits.Create(Author, Committer, "message\n"u8, encoding, tree));
        Assert.Equal("messageEncoding", e.ParamName);
        Assert.Throws<ArgumentException>(() => this.Repo.Commits.CreateBuffer(Author, Committer, "message\n"u8, encoding, tree));
    }
}
