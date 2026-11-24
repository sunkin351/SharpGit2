namespace SharpGit2.Managed.Tests.References;

/// <summary>
/// Listing references. The glob matching is
/// <see cref="GitRepository.ReferenceCollection.EnumerateReferenceNames(string?)"/>. An enumerable has nothing to cancel,
/// so there are no cancellation tests.
/// </summary>
public class ReferenceListTests : SharpGit2RepositoryTestBase
{
    public ReferenceListTests()
    {
        this.CreateSandbox(nameof(ReferenceListTests), null);
    }

    private GitRepository Repo => this.Repository!;

    [Fact]
    public void All()
    {
        this.InitSandbox("testrepo");

        // The repository has 19 refs in total, packed ones included. A reference that is both packed and loose
        // is listed once.
        Assert.Equal(19, this.Repo.References.EnumerateReferenceNames().Count());
    }

    [Fact]
    public void DoNotRetrieveReferencesWhichNameEndWithALockExtension()
    {
        this.InitSandbox("testrepo");
        Assert.SkipUnless(RepositoryHasRefFormat(this.Repo, "files"), "Lock files only exist in the files backend");

        // Create a fake locked reference
        File.WriteAllText(Path.Combine(this.Repo.RepositoryPath!, "refs/heads/hanwen.lock"), "144344043ba4d4a405da03de3844aa829ae8be0e\n");

        Assert.Equal(19, this.Repo.References.EnumerateReferenceNames().Count());
    }

    private void InitWithFakeRemote()
    {
        this.InitSandbox("testrepo.git");

        var id = GitObjectID.Parse("be3563ae3f795b2b4353bcce3a527ad0a4f7f644", GitObjectIDType.SHA1);
        this.Repo.References.Create("refs/remotes/nulltoken/master", in id, false, null);
    }

    [Theory]
    [InlineData("*", 24)] // 13 heads (one of them packed), 1 note, 2 remotes, 7 tags, 1 blob
    [InlineData("refs/remotes/*", 2)]
    [InlineData("refs/heads/*", 13)]
    [InlineData("refs/nonexistent/*", 0)]
    [InlineData("*test*", 4)] // the packed-test and test heads, the test remote branch and the test tag
    public void RetrieveByGlob(string glob, int expectedCount)
    {
        this.InitWithFakeRemote();

        Assert.Equal(expectedCount, this.Repo.References.EnumerateReferenceNames(glob).Count());
    }
}
