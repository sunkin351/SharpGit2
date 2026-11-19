namespace SharpGit2.Managed.Tests.Network.Remote;

/// <summary>
/// Renaming remotes.
/// </summary>
public class RenameTests : SharpGit2RepositoryTestBase
{
    private const string RemoteName = "test";

    public RenameTests()
    {
        this.InitSandbox(nameof(RenameTests), null, "testrepo.git");
    }

    private void AssertConfigEntryExistence(string name, bool expected)
    {
        Assert.Equal(expected, this.Repository!.Config.TryGetEntry(name, out _));
    }

    private void AssertConfigEntryValue(string name, string expected)
    {
        Assert.Equal(expected, this.Repository!.Config.GetString(name));
    }

    private List<string> RemoteBranchNames()
    {
        return this.Repository!.References.EnumerateReferenceNames()
            .Where(name => name.StartsWith("refs/remotes/", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    [Fact]
    public void RenamingARemoteMovesRelatedConfigurationSection()
    {
        this.AssertConfigEntryExistence("remote.test.fetch", true);
        this.AssertConfigEntryExistence("remote.just/renamed.fetch", false);

        Assert.Empty(this.Repository!.Remotes.Rename(RemoteName, "just/renamed"));

        this.AssertConfigEntryExistence("remote.test.fetch", false);
        this.AssertConfigEntryExistence("remote.just/renamed.fetch", true);
    }

    [Fact]
    public void RenamingARemoteUpdatesBranchRelatedConfigurationEntries()
    {
        this.AssertConfigEntryValue("branch.master.remote", "test");

        Assert.Empty(this.Repository!.Remotes.Rename(RemoteName, "just/renamed"));

        this.AssertConfigEntryValue("branch.master.remote", "just/renamed");
    }

    [Fact]
    public void RenamingARemoteUpdatesDefaultFetchRefSpec()
    {
        Assert.Empty(this.Repository!.Remotes.Rename(RemoteName, "just/renamed"));

        this.AssertConfigEntryValue("remote.just/renamed.fetch", "+refs/heads/*:refs/remotes/just/renamed/*");
    }

    [Fact]
    public void RenamingARemoteWithoutAFetchRefSpecDoesntCreateOne()
    {
        this.Repository!.Config.DeleteEntry("remote.test.fetch");

        this.Repository.Remotes.Lookup("test").Dispose();

        this.AssertConfigEntryExistence("remote.test.fetch", false);

        Assert.Empty(this.Repository.Remotes.Rename(RemoteName, "just/renamed"));

        this.AssertConfigEntryExistence("remote.just/renamed.fetch", false);
    }

    [Fact]
    public void RenamingARemoteNotifiesOfNonDefaultFetchRefSpec()
    {
        this.Repository!.Config.Set("remote.test.fetch", "+refs/*:refs/*");
        this.Repository.Remotes.Lookup("test").Dispose();

        var problems = this.Repository.Remotes.Rename(RemoteName, "just/renamed");

        Assert.Equal(["+refs/*:refs/*"], problems);

        this.AssertConfigEntryValue("remote.just/renamed.fetch", "+refs/*:refs/*");
    }

    [Fact]
    public void NewNameCanContainDots()
    {
        Assert.Empty(this.Repository!.Remotes.Rename(RemoteName, "just.renamed"));

        this.AssertConfigEntryExistence("remote.just.renamed.fetch", true);
    }

    [Fact]
    public void NewNameMustConformToReferenceNamingConventions()
    {
        Assert.Throws<ArgumentException>(() => this.Repository!.Remotes.Rename(RemoteName, "new@{name"));
    }

    [Fact]
    public void RenamedNameIsPersisted()
    {
        Assert.False(this.Repository!.Remotes.TryLookup("just/renamed", out _));

        Assert.Empty(this.Repository.Remotes.Rename(RemoteName, "just/renamed"));

        using var anotherRepo = GitRepository.Open(this.SandboxPath);
        using var renamed = anotherRepo.Remotes.Lookup("just/renamed");
    }

    [Fact]
    public void CannotOverwriteAnExistingRemote()
    {
        Assert.Throws<GitRemoteExistsException>(() => this.Repository!.Remotes.Rename(RemoteName, "test"));
        Assert.Throws<GitRemoteExistsException>(() => this.Repository!.Remotes.Rename(RemoteName, "test_with_pushurl"));
    }

    [Fact]
    public void RenamingARemoteMovesTheUnderlyingReference()
    {
        var references = this.Repository!.References;

        Assert.False(references.TryLookup("refs/remotes/just/renamed", out _));
        Assert.True(references.TryLookup("refs/remotes/test/master", out _));

        Assert.Empty(this.Repository.Remotes.Rename(RemoteName, "just/renamed"));

        Assert.False(references.TryLookup("refs/remotes/test/master", out _));
        Assert.True(references.TryLookup("refs/remotes/just/renamed/master", out _));
    }

    [Fact]
    public void OverwriteRefInTarget()
    {
        var id = GitObjectID.Parse("a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        this.Repository!.References.Create("refs/remotes/renamed/master", in id, true);

        Assert.Empty(this.Repository.Remotes.Rename(RemoteName, "renamed"));

        // Only one remote-tracking branch is left
        Assert.Equal(["refs/remotes/renamed/master"], this.RemoteBranchNames());

        var reference = this.Repository.References.Lookup("refs/remotes/renamed/master");
        Assert.Equal(GitObjectID.Parse("be3563ae3f795b2b4353bcce3a527ad0a4f7f644"), reference.DirectTarget);
    }

    [Fact]
    public void NonexistentIsNotFound()
    {
        Assert.Throws<GitRemoteNotFoundException>(() => this.Repository!.Remotes.Rename("nonexistent", "renamed"));
    }

    [Fact]
    public void SymRefHead()
    {
        this.Repository!.References.Create("refs/remotes/test/HEAD", "refs/remotes/test/master", false);

        Assert.Empty(this.Repository.Remotes.Rename(RemoteName, "renamed"));

        Assert.Equal(["refs/remotes/renamed/HEAD", "refs/remotes/renamed/master"], this.RemoteBranchNames());

        var head = this.Repository.References.Lookup("refs/remotes/renamed/HEAD");
        Assert.Equal(GitReferenceType.Symbolic, head.ReferenceType);
        Assert.Equal("refs/remotes/renamed/master", head.SymbolicTarget);

        var master = this.Repository.References.Lookup("refs/remotes/renamed/master");
        Assert.Equal(GitObjectID.Parse("be3563ae3f795b2b4353bcce3a527ad0a4f7f644"), master.DirectTarget);
    }
}
