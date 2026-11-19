namespace SharpGit2.Managed.Tests.References;

/// <summary>
/// Reading references. The fixture is opened in place (so it's always a files repository); nothing is written to it.
/// </summary>
public sealed class RefsReadTests : SharpGit2RepositoryTestBase
{
    private const string LooseTagRefName = "refs/tags/e90810b";
    private const string NonExistingTagRefName = "refs/tags/i-do-not-exist";
    private const string HeadTrackerSymRefName = "HEAD_TRACKER";
    private const string CurrentHeadTarget = "refs/heads/master";
    private const string CurrentMasterTip = "a65fedf39aefe402d3bb6e24df4d4f5fe4547750";
    private const string PackedHeadName = "refs/heads/packed";
    private const string PackedTestHeadName = "refs/heads/packed-test";

    private readonly GitRepository repo = GitRepository.Open(Fixture("testrepo.git"));

    protected override void Dispose(bool disposing)
    {
        this.repo.Dispose();
        base.Dispose(disposing);
    }

    [Fact]
    public void LooseTag()
    {
        var reference = this.repo.References.Lookup(LooseTagRefName);

        Assert.Equal(GitReferenceType.Direct, reference.ReferenceType);
        Assert.False(IsPackedReference(reference));
        Assert.Equal(LooseTagRefName, reference.ReferenceName);

        var tag = Assert.IsType<GitTag>(this.repo.Objects.Lookup(in reference.DirectTarget));

        // The tag's name matches the reference's name
        Assert.Equal(LooseTagRefName, "refs/tags/" + tag.Name);
    }

    [Fact]
    public void NonExistingTag()
    {
        Assert.Throws<GitReferenceNotFoundException>(() => this.repo.References.Lookup(NonExistingTagRefName));
    }

    [Theory]
    [InlineData("HEAD")]
    [InlineData(HeadTrackerSymRefName)]
    public void Symbolic(string name)
    {
        var reference = this.repo.References.Lookup(name);

        Assert.Equal(GitReferenceType.Symbolic, reference.ReferenceType);
        Assert.False(IsPackedReference(reference));
        Assert.Equal(name, reference.ReferenceName);

        var resolved = reference.Resolve();
        Assert.Equal(GitReferenceType.Direct, resolved.ReferenceType);

        var commit = Assert.IsType<GitCommit>(this.repo.Objects.Lookup(in resolved.DirectTarget));
        Assert.Equal(CurrentMasterTip, commit.ObjectID.ToString());
    }

    [Fact]
    public void HeadThenMaster()
    {
        var compBase = this.repo.References.Lookup(HeadTrackerSymRefName).Resolve();

        Assert.Equal(compBase.DirectTarget, this.repo.References.Lookup("HEAD").Resolve().DirectTarget);
        Assert.Equal(compBase.DirectTarget, this.repo.References.Lookup(CurrentHeadTarget).Resolve().DirectTarget);
    }

    [Fact]
    public void MasterThenHead()
    {
        var master = this.repo.References.Lookup(CurrentHeadTarget);
        var resolved = this.repo.References.Lookup("HEAD").Resolve();

        Assert.Equal(master.DirectTarget, resolved.DirectTarget);
    }

    [Fact]
    public void Packed()
    {
        var reference = this.repo.References.Lookup(PackedHeadName);

        Assert.Equal(GitReferenceType.Direct, reference.ReferenceType);
        Assert.True(IsPackedReference(reference));
        Assert.Equal(PackedHeadName, reference.ReferenceName);

        Assert.IsType<GitCommit>(this.repo.Objects.Lookup(in reference.DirectTarget));
    }

    [Fact]
    public void LooseFirst()
    {
        this.repo.References.Lookup(PackedHeadName);
        var reference = this.repo.References.Lookup(PackedTestHeadName);

        Assert.Equal(GitReferenceType.Direct, reference.ReferenceType);
        Assert.False(IsPackedReference(reference));
        Assert.Equal(PackedTestHeadName, reference.ReferenceName);
    }

    [Fact]
    public void Chomped()
    {
        Assert.Equal(
            this.repo.References.Lookup("refs/heads/test").DirectTarget,
            this.repo.References.Lookup("refs/heads/chomped").DirectTarget);
    }

    [Fact]
    public void Trailing()
    {
        Assert.Equal(
            this.repo.References.Lookup("refs/heads/test").DirectTarget,
            this.repo.References.Lookup("refs/heads/trailing").DirectTarget);

        Assert.NotNull(this.repo.References.Lookup("FETCH_HEAD"));
    }

    // Looking up a missing reference fails with a not-found error
    [Theory]
    [InlineData("TEST_MASTER")]
    [InlineData("refs/test/master")]
    [InlineData("refs/tags/test/master")]
    [InlineData("refs/tags/test/farther/master")]
    public void UnfoundReturnsNotFound(string name)
    {
        Assert.Throws<GitReferenceNotFoundException>(() => this.repo.References.Lookup(name));
    }

    // Converting a missing reference name to an id fails with a not-found error
    [Fact]
    public void UnfoundNameToIdReturnsNotFound()
    {
        Assert.Throws<GitReferenceNotFoundException>(() => this.repo.References.NameToId("refs/tags/test/farther/master"));
        Assert.False(this.repo.References.TryNameToId("refs/tags/test/farther/master", out _));
    }

    [Theory]
    [InlineData("refs/heads/master", true)]
    [InlineData("refs/heads/packed", true)]
    [InlineData("refs/remotes/test/master", false)]
    [InlineData("refs/tags/e90810b", false)]
    public void CanDetermineIfAReferenceIsALocalBranch(string name, bool expected)
    {
        Assert.Equal(expected, this.repo.References.Lookup(name).IsBranch);
    }

    [Theory]
    [InlineData("refs/tags/e90810b", true)]
    [InlineData("refs/tags/test", true)]
    [InlineData("refs/heads/packed", false)]
    [InlineData("refs/remotes/test/master", false)]
    public void CanDetermineIfAReferenceIsATag(string name, bool expected)
    {
        Assert.Equal(expected, this.repo.References.Lookup(name).IsTag);
    }

    [Theory]
    [InlineData("refs/notes/fanout", true)]
    [InlineData("refs/heads/packed", false)]
    [InlineData("refs/remotes/test/master", false)]
    public void CanDetermineIfAReferenceIsANote(string name, bool expected)
    {
        Assert.Equal(expected, this.repo.References.Lookup(name).IsNote);
    }

    // An invalid name throws GitInvalidReferenceNameException
    [Fact]
    public void InvalidNameReturnsInvalidSpec()
    {
        Assert.Throws<GitInvalidReferenceNameException>(() => this.repo.References.Lookup("refs/heads/Inv@{id"));
        Assert.Throws<GitInvalidReferenceNameException>(() => this.repo.References.NameToId("refs/heads/Inv@{id"));
    }
}
