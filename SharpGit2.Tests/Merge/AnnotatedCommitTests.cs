namespace SharpGit2.Managed.Tests.Merge;

/// <summary>
/// Tests of annotated commits, plus managed extras for the other lookups.
/// </summary>
public class AnnotatedCommitTests : SharpGit2RepositoryTestBase
{
    public AnnotatedCommitTests()
    {
        this.InitSandbox(nameof(AnnotatedCommitTests), null, "testrepo");
    }

    [Fact]
    public void LookupAnnotatedTag()
    {
        var reference = this.Repository!.References.Lookup("refs/tags/test");

        var commit = this.Repository.GetAnnotatedCommit(reference);

        Assert.Equal(reference.Peel(GitObjectType.Commit).Oid, commit.Id);
    }

    // Managed extras

    [Fact]
    public void FromReferenceRemembersTheReference()
    {
        var reference = this.Repository!.References.Lookup("refs/heads/br2");

        var commit = this.Repository.GetAnnotatedCommit(reference);

        Assert.Equal(GitObjectID.Parse("a4a7dce85cf63874e984719f4fdd239f5145052f", GitObjectIDType.SHA1), commit.Id);
        Assert.Equal("refs/heads/br2", commit.ReferenceName);
        Assert.Equal("refs/heads/br2", commit.Description);
    }

    [Fact]
    public void LookupHasNoReference()
    {
        var id = GitObjectID.Parse("a4a7dce85cf63874e984719f4fdd239f5145052f", GitObjectIDType.SHA1);

        var commit = this.Repository!.GetAnnotatedCommit(in id);

        Assert.Equal(id, commit.Id);
        Assert.Null(commit.ReferenceName);
        Assert.Equal("a4a7dce85cf63874e984719f4fdd239f5145052f", commit.Description);
    }

    [Fact]
    public void FromRevSpecHasNoReference()
    {
        var commit = this.Repository!.GetAnnotatedCommitFromRevSpec("br2~1");

        Assert.Equal(GitObjectID.Parse("c47800c7266a2be04c571c04d5a6614691ea99bd", GitObjectIDType.SHA1), commit.Id);
        Assert.Null(commit.ReferenceName);
        Assert.Equal("br2~1", commit.Description);
    }

    [Fact]
    public void FromHeadUsesTheHeadReference()
    {
        var commit = this.Repository!.GetAnnotatedCommitFromHead();

        Assert.Equal(this.Repository.GetHead()!.Peel(GitObjectType.Commit).Oid, commit.Id);
        Assert.Equal("HEAD", commit.ReferenceName);
    }

    [Fact]
    public void LookupOfANonCommitThrows()
    {
        // The tree of HEAD
        var tree = this.Repository!.GetHead()!.Peel(GitObjectType.Tree).Oid;

        Assert.ThrowsAny<GitException>(() => this.Repository.GetAnnotatedCommit(in tree));
    }
}
