namespace SharpGit2.Managed.Tests.Network;

/// <summary>
/// Fetches from a local repository: the default fetch and fetching a reachable commit.
/// </summary>
public sealed class LocalFetchTests : SharpGit2RepositoryTestBase
{
    public LocalFetchTests()
    {
        this.CreateSandbox(nameof(LocalFetchTests), null);
        this.Repository = GitRepository.InitRepository(Path.Combine(this.SandboxPath, "fetch"), false);
    }

    private GitRepository Repo => this.Repository!;

    [Fact]
    public async Task Defaults()
    {
        var remote = this.Repo.Remotes.Create("test", Fixture("testrepo.git"));
        await remote.FetchAsync();

        Assert.Equal("258f0e2a959a364e40ed6603d5d44fbb24765b10", this.Repo.RevParseSingle("refs/remotes/test/haacked").Oid.ToString());
    }

    [Fact]
    public async Task ReachableCommit()
    {
        const string Id = "5b5b025afb0b4c913b4c338a42934a3863bf3644";

        var remote = this.Repo.Remotes.Create("test", Fixture("testrepo.git"));
        await remote.FetchAsync([$"+{Id}:refs/success"]);

        Assert.Equal(Id, this.Repo.RevParseSingle("refs/success").Oid.ToString());

        string fetchHead = File.ReadAllText(Path.Combine(this.Repo.RepositoryPath!, "FETCH_HEAD"));
        Assert.StartsWith($"{Id}\t\t'{Id}' of ", fetchHead);
    }
}
