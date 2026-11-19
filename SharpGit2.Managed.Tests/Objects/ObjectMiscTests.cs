using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests.Objects;

/// <summary>
/// Looking up objects by path (<see cref="GitObject.LookupByPath"/>).
/// </summary>
public class ObjectLookupByPathTests : SharpGit2RepositoryTestBase
{
    private readonly GitTree rootTree;
    private readonly GitCommit headCommit;
    private readonly GitObject expectedObject;

    public ObjectLookupByPathTests()
    {
        this.InitSandbox(nameof(ObjectLookupByPathTests), null, "attr");

        var repo = this.Repository!;
        this.headCommit = (GitCommit)repo.GetHead()!.Peel(GitObjectType.Commit);
        this.rootTree = this.headCommit.GetTree();
        this.expectedObject = this.rootTree.GetEntryByPath("subdir/subdir_test2.txt").ToObject(repo);
    }

    [Fact]
    public void Errors()
    {
        // It's not a tree
        Assert.Throws<GitException>(() => this.rootTree.LookupByPath("subdir/subdir_test2.txt", GitObjectType.Tree));

        // The path doesn't exist
        Assert.Throws<GitTreeException>(() => this.rootTree.LookupByPath("file/doesnt/exist", GitObjectType.Any));
    }

    [Fact]
    public void FromRootTree()
    {
        var actual = this.rootTree.LookupByPath("subdir/subdir_test2.txt", GitObjectType.Blob);

        Assert.Equal(this.expectedObject.ObjectID, actual.ObjectID);
    }

    [Fact]
    public void FromHeadCommit()
    {
        var actual = this.headCommit.LookupByPath("subdir/subdir_test2.txt", GitObjectType.Blob);

        Assert.Equal(this.expectedObject.ObjectID, actual.ObjectID);
    }

    [Fact]
    public void FromSubdirTree()
    {
        var entry = this.rootTree.GetEntryByPath("subdir");
        var tree = this.Repository!.Objects.LookupTree(in entry.ObjectId);

        var actual = tree.LookupByPath("subdir_test2.txt", GitObjectType.Blob);

        Assert.Equal(this.expectedObject.ObjectID, actual.ObjectID);
    }
}

/// <summary>
/// Short IDs (<see cref="GitObject.GetShortId"/>).
/// </summary>
public class ObjectShortIdTests : SharpGit2RepositoryTestBase
{
    public ObjectShortIdTests()
    {
        this.InitSandbox(nameof(ObjectShortIdTests), null, "duplicate.git");
    }

    private GitObject Lookup(string sha) => this.Repository!.Objects.Lookup(GitObjectID.Parse(sha, GitObjectIDType.SHA1));

    [Theory]
    [InlineData("ce013625030ba8dba906f756967f9e9ca394464a", "ce01362")]
    [InlineData("038d718da6a1ebbc6a7780a96ed75a70cc2ad6e2", "038d718")]
    [InlineData("dea509d097ce692e167dfc6a48a7a280cc5e877e", "dea509d09")]
    [InlineData("dea509d0b3cb8ee0650f6ca210bc83f4678851ba", "dea509d0b")]
    public void Select(string sha, string expected)
    {
        Assert.Equal(expected, this.Lookup(sha).GetShortId());
    }

    [Fact]
    public void CoreAbbrev()
    {
        const string full = "ce013625030ba8dba906f756967f9e9ca394464a";
        var repo = this.Repository!;
        var obj = this.Lookup(full);

        repo.Config.Set("core.abbrev", "auto");
        Assert.Equal("ce01362", obj.GetShortId());

        repo.Config.Set("core.abbrev", "off");
        Assert.Equal(full, obj.GetShortId());

        repo.Config.Set("core.abbrev", "false");
        Assert.Equal(full, obj.GetShortId());

        repo.Config.Set("core.abbrev", "99");
        Assert.Equal(full, obj.GetShortId());

        repo.Config.Set("core.abbrev", "4");
        Assert.Equal("ce01", obj.GetShortId());

        foreach (string invalid in (string[])["0", "3", "invalid", "true"])
        {
            repo.Config.Set("core.abbrev", invalid);
            Assert.ThrowsAny<GitException>(() => obj.GetShortId());
        }
    }
}

/// <summary>
/// Ancestors of commits by generation (<see cref="GitCommit.NthGenerationAncestor"/>).
/// </summary>
public class CommitParentTests : SharpGit2RepositoryTestBase
{
    private readonly GitCommit commit;

    public CommitParentTests()
    {
        this.InitSandbox(nameof(CommitParentTests), null, "testrepo.git");
        this.commit = this.Repository!.Objects.LookupCommit(GitObjectID.Parse("be3563ae3f795b2b4353bcce3a527ad0a4f7f644", GitObjectIDType.SHA1));
    }

    [Theory]
    [InlineData(0, "be3563ae3f795b2b4353bcce3a527ad0a4f7f644")]
    [InlineData(1, "9fd738e8f7967c078dceed8190330fc8648ee56a")]
    [InlineData(3, "5b5b025afb0b4c913b4c338a42934a3863bf3644")]
    [InlineData(42, null)]
    public void CanRetrieveNthGenerationParent(int generation, string? expected)
    {
        if (expected != null)
        {
            Assert.Equal(expected, this.commit.NthGenerationAncestor(generation).ObjectID.ToString());
        }
        else
        {
            // The path doesn't exist
            Assert.Throws<GitObjectNotFoundException>(() => this.commit.NthGenerationAncestor(generation));
        }
    }
}
