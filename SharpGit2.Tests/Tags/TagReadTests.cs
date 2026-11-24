using System.Text;

using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests.Tags;

/// <summary>
/// Reading, listing and peeling tags, and checking tag names.
/// </summary>
public class TagReadTests : SharpGit2RepositoryTestBase
{
    private const string Tag1Id = "b25fa35b38051e4ae45d4222e795f9df2e43f1d1";
    private const string Tag2Id = "7b4384978d2493e851f9cca7858815fac9b10980";
    private const string TaggedCommit = "e90810b8df3e80c413d903f631643c716887138d";
    private const string BadTagId = "eda9f45a2a98d4c17a09d681d88569fa4ea91755";
    private const string BadlyTaggedCommit = "e90810b8df3e80c413d903f631643c716887138d";
    private const string ShortTagId = "5da7760512a953e3c7c4e47e4392c7a4338fb729";
    private const string ShortTaggedCommit = "4a5ed60bafcf4638b7c8356bd4ce1916bfede93c";
    private const string Taggerless = "4a23e2e65ad4e31c4c9db7dc746650bfad082679";

    public TagReadTests()
    {
        this.CreateSandbox(nameof(TagReadTests), null);
    }

    private GitRepository Repo => this.Repository!;

    // These fixtures are opened in place (they have no reftable seed, and aren't modified)
    private void OpenFixture(string name)
    {
        this.FixtureSandbox(name);
        this.Repository = GitRepository.Open(Path.Combine(this.SandboxPath, name), GitRepositoryOpenFlags.Bare);
    }

    private static GitObjectID Id(string hex) => GitObjectID.Parse(hex, GitObjectIDType.SHA1);

    [Fact]
    public void Parse()
    {
        this.InitSandbox("testrepo");

        // Reads and parses a tag from the repository
        var tag1 = this.Repo.Objects.LookupTag(Id(Tag1Id));

        Assert.Equal("test", tag1.Name);
        Assert.Equal(GitObjectType.Tag, tag1.TargetType);

        var tag2 = Assert.IsType<GitTag>(tag1.GetTarget());
        Assert.Equal(Id(Tag2Id), tag2.ObjectID);

        var commit = Assert.IsType<GitCommit>(tag2.GetTarget());
        Assert.Equal(Id(TaggedCommit), commit.ObjectID);
    }

    [Fact]
    public void ParseWithoutTagger()
    {
        // Reads and parses a tag without a tagger field
        this.OpenFixture("bad_tag.git");

        var badTag = this.Repo.Objects.LookupTag(Id(BadTagId));

        Assert.Equal("e90810b", badTag.Name);
        Assert.Equal(Id(BadTagId), badTag.ObjectID);
        Assert.Null(badTag.Tagger);

        var commit = Assert.IsType<GitCommit>(badTag.GetTarget());
        Assert.Equal(Id(BadlyTaggedCommit), commit.ObjectID);
    }

    [Fact]
    public void ParseWithoutMessage()
    {
        // Reads and parses a tag without a message field
        this.OpenFixture("short_tag.git");

        var shortTag = this.Repo.Objects.LookupTag(Id(ShortTagId));

        Assert.Equal("no_description", shortTag.Name);
        Assert.Equal(Id(ShortTagId), shortTag.ObjectID);
        Assert.Null(shortTag.Message);

        var commit = Assert.IsType<GitCommit>(shortTag.GetTarget());
        Assert.Equal(Id(ShortTaggedCommit), commit.ObjectID);
    }

    [Fact]
    public void WithoutTaggerNorMessage()
    {
        this.InitSandbox("testrepo.git");

        var tag = this.Repo.Objects.LookupTag(Id(Taggerless));

        Assert.Equal("taggerless", tag.Name);
        Assert.Equal(GitObjectType.Commit, tag.TargetType);

        Assert.Null(tag.Message);
        Assert.Null(tag.Tagger);
    }

    private const string SillyTag =
        "object c054ccaefbf2da31c3b19178f9e3ef20a3867924\n" +
        "type commit\n" +
        "tag v1_0_1\n" +
        "tagger Jamis Buck <jamis@37signals.com> 1107717917\n" +
        "diff --git a/lib/sqlite3/version.rb b/lib/sqlite3/version.rb\n" +
        "index 0b3bf69..4ee8fc2 100644\n" +
        "--- a/lib/sqlite3/version.rb\n" +
        "+++ b/lib/sqlite3/version.rb\n" +
        "@@ -36,7 +36,7 @@ module SQLite3\n" +
        " \n" +
        "     MAJOR = 1\n" +
        "     MINOR = 0\n" +
        "-    TINY  = 0\n" +
        "+    TINY  = 1\n" +
        " \n" +
        "     STRING = [ MAJOR, MINOR, TINY ].join( \".\" )\n" +
        " \n" +
        " -0600\n" +
        "\n" +
        "v1_0_1 release\n";

    [Fact]
    public void ExtraHeaderFields()
    {
        this.InitSandbox("testrepo");

        var id = this.Repo.ObjectDatabase.Write(Encoding.UTF8.GetBytes(SillyTag), GitObjectType.Tag);
        var tag = this.Repo.Objects.LookupTag(in id);

        Assert.Equal("v1_0_1 release\n", tag.Message);
    }

    [Fact]
    public void ListAll()
    {
        this.InitSandbox("testrepo");

        // list all tag names from the repository
        Assert.Equal(6, this.Repo.Tags.Count());
    }

    [Theory]
    // All tags, including a packed tag and two namespaced ones.
    [InlineData("", "e90810b", "point_to_blob", "test", "packed-tag", "foo/bar", "foo/foo/bar")]
    // beginning with
    [InlineData("t*", "test")]
    // ending with
    [InlineData("*b", "e90810b", "point_to_blob")]
    // exact match
    [InlineData("e")]
    [InlineData("e90810b", "e90810b")]
    // either or
    [InlineData("e90810[ab]", "e90810b")]
    // glob in the middle
    [InlineData("foo/*/bar", "foo/foo/bar")]
    // '*' matches any string, including '/', as in the regular expression ".*"
    // so a '/' in a tag name has no special meaning. Compare with `git tag -l "*bar"`.
    [InlineData("*bar", "foo/bar", "foo/foo/bar")]
    public void ListByPattern(string pattern, params string[] expected)
    {
        this.InitSandbox("testrepo");

        // Tags may come in any order.
        Assert.Equal(expected.Order(StringComparer.Ordinal), this.Repo.Tags.EnumerateNames(pattern).Order(StringComparer.Ordinal));
    }

    // The tag enumeration view
    [Fact]
    public void EnumerateGivesFullNamesAndResolvedIds()
    {
        this.InitSandbox("testrepo");

        var tags = this.Repo.Tags.Enumerate().ToDictionary(tag => tag.ReferenceName, tag => tag.Id);

        Assert.Equal(6, tags.Count);
        Assert.All(tags.Keys, name => Assert.StartsWith("refs/tags/", name));
        Assert.Equal(Id(Tag2Id), tags["refs/tags/e90810b"]);
        Assert.Equal(Id(Tag1Id), tags["refs/tags/test"]);
        Assert.Equal(
            this.Repo.Tags.Order(StringComparer.Ordinal),
            tags.Keys.Select(name => name["refs/tags/".Length..]).Order(StringComparer.Ordinal));
    }

    // Peeling tags to their targets

    [Theory]
    [InlineData("7b4384978d2493e851f9cca7858815fac9b10980", GitObjectType.Commit, "e90810b8df3e80c413d903f631643c716887138d")] // peels a tag to a commit
    [InlineData("b25fa35b38051e4ae45d4222e795f9df2e43f1d1", GitObjectType.Commit, "e90810b8df3e80c413d903f631643c716887138d")] // peels several nested tags to a commit
    [InlineData("521d87c1ec3aef9824daf6d96cc0ae3710766d91", GitObjectType.Blob, "1385f264afb75a56a5bec74243be9b367ba4ca08")] // peels a tag to a non-commit object
    public void Peel(string tagId, GitObjectType expectedType, string expectedId)
    {
        this.InitSandbox("testrepo.git");

        var tag = this.Repo.Objects.LookupTag(Id(tagId));

        // Peeling a tag is peeling to any object type
        var target = tag.Peel(GitObjectType.Any);
        var actualType = target switch
        {
            GitCommit => GitObjectType.Commit,
            GitTree => GitObjectType.Tree,
            GitBlob => GitObjectType.Blob,
            GitTag => GitObjectType.Tag,
            _ => GitObjectType.Invalid
        };
        Assert.Equal(expectedType, actualType);
        Assert.Equal(Id(expectedId), target.ObjectID);
    }

    // Tag name checks (refs/tags)

    [Theory]
    [InlineData("sometag", true)]
    [InlineData("test/sometag", true)]
    [InlineData("test/HEAD", true)]
    [InlineData("", false)]
    [InlineData("-dash", false)]
    [InlineData("HEAD", false)]
    public void IsNameValid(string name, bool expected)
    {
        Assert.Equal(expected, GitTag.IsValidTagName(name));
    }

    // "refs/tags/<name>" is built on the stack up to 256 chars and in a pooled array beyond
    [Theory]
    [InlineData(246)]
    [InlineData(247)]
    [InlineData(1000)]
    public void LongNamesAreValidatedWholly(int length)
    {
        string name = new('a', length);

        Assert.True(GitTag.IsValidTagName(name));
        Assert.False(GitTag.IsValidTagName(name[..^2] + ".."));
    }
}
