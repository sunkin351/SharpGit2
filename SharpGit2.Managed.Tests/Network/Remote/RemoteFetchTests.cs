using SharpGit2.Managed.Remote;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests.Network.Remote;

/// <summary>
/// The '+' of a fetch refspec allows a non-fast-forward update, and negative refspecs are respected.
/// </summary>
public sealed class RemoteFetchTests : SharpGit2RepositoryTestBase
{
    private const string Repo1RefName = "refs/heads/main";
    private const string Repo2RefName = "refs/remotes/repo1/main";
    private const string Repo1UnderscoreRefName = "refs/heads/_branch";
    private const string Repo2UnderscoreRefName = "refs/remotes/repo1/_branch";
    private const string ForceFetchSpec = "+refs/heads/main:refs/remotes/repo1/main";
    private const string NonForceFetchSpec = "refs/heads/main:refs/remotes/repo1/main";
    private const string NegativeSpec = "^refs/heads/_*";

    private readonly GitRepository repo1;
    private readonly GitRepository repo2;

    public RemoteFetchTests()
    {
        this.CreateSandbox(nameof(RemoteFetchTests), null);

        this.repo1 = GitRepository.InitRepository(Path.Combine(this.SandboxPath, "fetchtest_repo1"), true);
        this.repo2 = GitRepository.InitRepository(Path.Combine(this.SandboxPath, "fetchtest_repo2"), true);

        this.repo1.Config.Set("user.email", "some@email");
        this.repo1.Config.Set("user.name", "some@name");
    }

    protected override void Dispose(bool disposing)
    {
        this.repo1.Dispose();
        this.repo2.Dispose();
        base.Dispose(disposing);
    }

    private GitObjectID CreateCommit(string refName, string message, params GitCommit[] parents)
    {
        var emptyTree = this.repo1.Objects.LookupTree(new GitTree.Builder(this.repo1).Write());
        var signature = this.repo1.GetDefaultSignature();

        return this.repo1.Commits.Create(signature, signature, message, emptyTree, new GitCommitCreateOptions { UpdateReference = refName }, parents);
    }

    private Task FetchAsync(string refSpec) =>
        GitRemote.CreateAnonymous(this.repo2, this.repo1.RepositoryPath!).FetchAsync([refSpec], null, "some message");

    private async Task<(GitObjectID Commit1, GitObjectID Commit2)> DoTimeTravellingFetch(bool force)
    {
        string refSpec = force ? ForceFetchSpec : NonForceFetchSpec;

        // Two commits in repo 1, with a reference to them
        var commit1 = this.CreateCommit(Repo1RefName, "one");
        var commit2 = this.CreateCommit(Repo1RefName, "two", this.repo1.Objects.LookupCommit(in commit1));

        // fetch the reference via the remote
        await this.FetchAsync(refSpec);

        // assert that repo2 references the second commit
        Assert.Equal(commit2, this.repo2.References.Lookup(Repo2RefName).DirectTarget);

        // Moves the reference in repo 1 back to the older commit
        this.repo1.References.Lookup(Repo1RefName).SetTarget(in commit1, "rollback");

        // fetch the reference again
        await this.FetchAsync(refSpec);

        return (commit1, commit2);
    }

    [Fact]
    public async Task DontUpdateRefsIfNotDescendantAndNotForce()
    {
        var (_, commit2) = await this.DoTimeTravellingFetch(false);

        // The reference in repo 2 is unchanged
        Assert.Equal(commit2, this.repo2.References.Lookup(Repo2RefName).DirectTarget);
    }

    [Fact]
    public async Task DoUpdateRefsIfNotDescendantAndForce()
    {
        var (commit1, _) = await this.DoTimeTravellingFetch(true);

        // The reference in repo 2 has moved
        Assert.Equal(commit1, this.repo2.References.Lookup(Repo2RefName).DirectTarget);
    }

    [Fact]
    public async Task SkipNegativeRefspecMatch()
    {
        // Creates a commit in repo 1, with a reference under a '_' prefix
        this.CreateCommit(Repo1UnderscoreRefName, "one");

        // Fetches with a negative refspec that excludes the '_' prefixed references
        await this.FetchAsync(NegativeSpec);

        // The reference exists in repo 1 but not in repo 2
        _ = this.repo1.References.Lookup(Repo1UnderscoreRefName);
        Assert.Throws<GitReferenceNotFoundException>(() => this.repo2.References.Lookup(Repo2UnderscoreRefName));
    }
}
