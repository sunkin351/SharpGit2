namespace SharpGit2.Managed.Tests.Objects;

/// <summary>
/// Peeling objects to a type. A tag whose chain doesn't reach the type, and an object that can't be peeled to it at all,
/// are both a <see cref="GitException"/>.
/// </summary>
public class ObjectPeelTests : SharpGit2RepositoryTestBase
{
    private const string Tag = "7b4384978d2493e851f9cca7858815fac9b10980";
    private const string Commit = "e90810b8df3e80c413d903f631643c716887138d";
    private const string Tree = "53fc32d17276939fc79ed05badaef2db09990016";
    private const string Blob = "0266163a49e280c4f5ed1e08facd36a2bd716bcf";

    public ObjectPeelTests()
    {
        this.InitSandbox(nameof(ObjectPeelTests), null, "testrepo.git");
    }

    private GitObject Lookup(string sha) => this.Repository!.Objects.Lookup(GitObjectID.Parse(sha, GitObjectIDType.SHA1));

    private void AssertPeel(string sha, GitObjectType requested, string expectedSha, GitObjectType expectedType)
    {
        var peeled = this.Lookup(sha).Peel(requested);

        Assert.Equal(expectedSha, peeled.ObjectID.ToString());
        Assert.True(peeled.IsObjectType(expectedType));

        Assert.True(this.Lookup(sha).TryPeel(requested, out var tryPeeled));
        Assert.Equal(expectedSha, tryPeeled.ObjectID.ToString());
    }

    private void AssertPeelError(string sha, GitObjectType requested)
    {
        var obj = this.Lookup(sha);

        Assert.Throws<GitException>(() => obj.Peel(requested));
        Assert.False(obj.TryPeel(requested, out _));
    }

    [Fact]
    public void PeelingIntoOwnType()
    {
        this.AssertPeel(Commit, GitObjectType.Commit, Commit, GitObjectType.Commit);
        this.AssertPeel(Tag, GitObjectType.Tag, Tag, GitObjectType.Tag);
        this.AssertPeel(Tree, GitObjectType.Tree, Tree, GitObjectType.Tree);
        this.AssertPeel(Blob, GitObjectType.Blob, Blob, GitObjectType.Blob);
    }

    [Fact]
    public void PeelTag()
    {
        this.AssertPeel(Tag, GitObjectType.Commit, Commit, GitObjectType.Commit);
        this.AssertPeel(Tag, GitObjectType.Tree, Tree, GitObjectType.Tree);
        this.AssertPeelError(Tag, GitObjectType.Blob);
        this.AssertPeel(Tag, GitObjectType.Any, Commit, GitObjectType.Commit);
    }

    [Fact]
    public void PeelCommit()
    {
        this.AssertPeelError(Commit, GitObjectType.Blob);
        this.AssertPeel(Commit, GitObjectType.Tree, Tree, GitObjectType.Tree);
        this.AssertPeel(Commit, GitObjectType.Commit, Commit, GitObjectType.Commit);
        this.AssertPeelError(Commit, GitObjectType.Tag);
        this.AssertPeel(Commit, GitObjectType.Any, Tree, GitObjectType.Tree);
    }

    [Fact]
    public void PeelTree()
    {
        this.AssertPeelError(Tree, GitObjectType.Blob);
        this.AssertPeel(Tree, GitObjectType.Tree, Tree, GitObjectType.Tree);
        this.AssertPeelError(Tree, GitObjectType.Commit);
        this.AssertPeelError(Tree, GitObjectType.Tag);
        this.AssertPeelError(Tree, GitObjectType.Any);
    }

    [Fact]
    public void PeelBlob()
    {
        this.AssertPeel(Blob, GitObjectType.Blob, Blob, GitObjectType.Blob);
        this.AssertPeelError(Blob, GitObjectType.Tree);
        this.AssertPeelError(Blob, GitObjectType.Commit);
        this.AssertPeelError(Blob, GitObjectType.Tag);
        this.AssertPeelError(Blob, GitObjectType.Any);
    }

    [Fact]
    public void TargetAnyObjectForTypeChange()
    {
        // tag to commit
        this.AssertPeel(Tag, GitObjectType.Any, Commit, GitObjectType.Commit);

        // commit to tree
        this.AssertPeel(Commit, GitObjectType.Any, Tree, GitObjectType.Tree);
    }
}
