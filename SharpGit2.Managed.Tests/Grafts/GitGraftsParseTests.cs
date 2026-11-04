using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Tests.Grafts;

/// <summary>
/// Parsing of the grafts file.
/// </summary>
public class GitGraftsParseTests
{
    private const string OID1 = "cfc50a0db87ce908fb8a8c5b8f7b4ab96eee8643";
    private const string OID2 = "6914d97cd08b9edf5e855fca211c750fa82fd80a";
    private const string OID3 = "516521937d0e9ce9d0d836149a0702671f326b4a";
    private const string OID4 = "e2c29d67ef2f217650196f94c796f0532b8caad6";
    private const string OID5 = "79bcb936596cb50353fe7be28b7444e66e4a2842";
    private const string OID6 = "b9c54107d57c17dbcaf646c4d52f66eb9e69d23d";
    private const string OID7 = "9f8a746e9ad7b58cc840016bc3944d5ad262acb5";
    private const string OID8 = "392f4beef7d0d15b2bc5b1abe1a754eba0ec36da";

    private const string OIDTruncated = "392f4beef7d0d15b2bc5b1abe1a754eba0ec36d";
    private const string OIDNonHex = "9f8a746e9ax7b58cc840016bc3944d5ad262acb5";

    private readonly GitGrafts grafts = new(GitObjectIDType.SHA1, null);

    private void AssertParseSucceeds(string contents, int count)
    {
        this.grafts.Parse(contents);
        Assert.Equal(count, this.grafts.Count);
    }

    private void AssertParseFails(string contents)
    {
        // Seed a graft, so we can tell that a failed parse leaves the set empty.
        this.grafts.Parse(OID8);

        Assert.Throws<InvalidDataException>(() => this.grafts.Parse(contents));
        Assert.Equal(0, this.grafts.Count);
    }

    private void AssertGraftContains(string graft, params string[] parents)
    {
        var oid = GitObjectID.Parse(graft, GitObjectIDType.SHA1);

        Assert.True(this.grafts.TryGetParents(in oid, out var actual), $"No graft for {graft}");
        Assert.Equal(parents, actual.Select(static p => p.ToString()));
    }

    [Fact(DisplayName = "Grafts parse: a single OID")]
    public void SingleOid()
    {
        this.AssertParseSucceeds(OID1, 1);
        this.AssertGraftContains(OID1);
    }

    [Fact(DisplayName = "Grafts parse: a single OID with a newline")]
    public void SingleOidWithNewline()
    {
        this.AssertParseSucceeds(OID1 + "\n", 1);
        this.AssertGraftContains(OID1);
    }

    [Fact(DisplayName = "Grafts parse: multiple OIDs")]
    public void MultipleOids()
    {
        this.AssertParseSucceeds(OID1 + "\n" + OID2 + "\n" + OID3, 3);
        this.AssertGraftContains(OID1);
        this.AssertGraftContains(OID2);
        this.AssertGraftContains(OID3);
    }

    [Fact(DisplayName = "Grafts parse: the same OID twice")]
    public void SameOid()
    {
        this.AssertParseSucceeds(OID1 + "\n" + OID1, 1);
        this.AssertGraftContains(OID1);
    }

    [Fact(DisplayName = "Grafts parse: an OID with a parent")]
    public void OidWithParent()
    {
        this.AssertParseSucceeds(OID1 + " " + OID2, 1);
        this.AssertGraftContains(OID1, OID2);
    }

    [Fact(DisplayName = "Grafts parse: an OID with a parent and a newline")]
    public void OidWithParentAndNewline()
    {
        this.AssertParseSucceeds(OID1 + " " + OID2 + "\n", 1);
        this.AssertGraftContains(OID1, OID2);
    }

    [Fact(DisplayName = "Grafts parse: an OID with multiple parents")]
    public void OidWithMultipleParents()
    {
        this.AssertParseSucceeds($"{OID1} {OID2} {OID3} {OID4} {OID5}", 1);
        this.AssertGraftContains(OID1, OID2, OID3, OID4, OID5);
    }

    [Fact(DisplayName = "Grafts parse: multiple OIDs with multiple parents")]
    public void MultipleOidsWithMultipleParents()
    {
        this.AssertParseSucceeds($"{OID1} {OID2} {OID3} {OID4} {OID5}\n{OID6} {OID7} {OID8}\n", 2);
        this.AssertGraftContains(OID1, OID2, OID3, OID4, OID5);
        this.AssertGraftContains(OID6, OID7, OID8);
    }

    [Fact(DisplayName = "Grafts parse: empty contents mean no grafts")]
    public void EmptyContents()
    {
        this.AssertParseSucceeds("", 0);
    }

    [Theory(DisplayName = "Grafts parse: malformed contents fail")]
    [InlineData(OID1 + "  " + OID2)] // multiple spaces
    [InlineData(OID1 + " " + OID2 + " ")] // trailing space
    [InlineData(OID1 + " x " + OID2)] // invalid character in between
    [InlineData(OIDTruncated)]
    [InlineData(OID1 + " " + OIDTruncated)]
    [InlineData(OIDNonHex)]
    [InlineData(OID1 + " " + OIDNonHex)]
    public void MalformedContentsFail(string contents)
    {
        this.AssertParseFails(contents);
    }

    [Fact(DisplayName = "Grafts: adding a graft (port of grafts/basic.c graft_add)")]
    public void GraftAdd()
    {
        var commit = GitObjectID.Parse("f503807ffa920e407a600cfaee96b7152259acc7", GitObjectIDType.SHA1);
        var parent = GitObjectID.Parse("2f3053cbff8a4ca2f0666de364ddb734a28a31a9", GitObjectIDType.SHA1);

        this.grafts.Add(in commit, [parent]);

        Assert.Equal(1, this.grafts.Count);
        this.AssertGraftContains(commit.ToString(), parent.ToString());
    }

    [Fact(DisplayName = "Grafts: adding replaces an existing graft, and removing deletes it")]
    public void AddReplacesAndRemoveDeletes()
    {
        var commit = GitObjectID.Parse(OID1, GitObjectIDType.SHA1);

        this.grafts.Add(in commit, [GitObjectID.Parse(OID2, GitObjectIDType.SHA1)]);
        this.grafts.Add(in commit, [GitObjectID.Parse(OID3, GitObjectIDType.SHA1)]);

        Assert.Equal(1, this.grafts.Count);
        this.AssertGraftContains(OID1, OID3);

        Assert.True(this.grafts.Remove(in commit));
        Assert.False(this.grafts.Remove(in commit));
        Assert.Equal(0, this.grafts.Count);
    }
}
