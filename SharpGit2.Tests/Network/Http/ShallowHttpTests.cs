using SharpGit2.Managed.Remote;
using SharpGit2.Managed.Remote.Transport;
using SharpGit2.Managed.Tests.Network.Remote;

namespace SharpGit2.Managed.Tests.Network.Http;

/// <summary>
/// Shallow clones and fetches, offline: an in-process <c>git http-backend</c> serves testrepo.git, whose master
/// has 7 commits:
/// <code>
/// a65fedf - be3563a (merge) -+- 9fd738e - 4a202b3 -+- 5b5b025 - 8496071 (root)
///                            +- c47800c -----------+
/// </code>
/// The depths are scaled to that history, and the expected shallow roots and commit counts are what the git CLI
/// gives for the same fetches (<c>git fetch --depth</c> with the single branch refspec). Roots are compared as sets.
/// </summary>
public sealed class ShallowHttpTests : SharpGit2RepositoryTestBase
{
    private const string Host = "http://git.test";
    private const string RepoUrl = Host + "/testrepo.git";

    private const string A65fedf = "a65fedf39aefe402d3bb6e24df4d4f5fe4547750";
    private const string Be3563a = "be3563ae3f795b2b4353bcce3a527ad0a4f7f644";
    private const string C47800c = "c47800c7266a2be04c571c04d5a6614691ea99bd";
    private const string Fd738e = "9fd738e8f7967c078dceed8190330fc8648ee56a";
    private const string A202b3 = "4a202b346bb0fb0db7eff3cffeb3c70babbd2045";
    private const string B5b025 = "5b5b025afb0b4c913b4c338a42934a3863bf3644";

    private readonly GitHttpBackendHandler handler;

    public ShallowHttpTests()
    {
        Assert.SkipUnless(GitHttpBackendHandler.IsGitAvailable, "git is not installed");

        this.CreateSandbox(nameof(ShallowHttpTests), null);

        FileSystemCopy(Fixture("testrepo.git"), Path.Combine(this.SandboxPath, "testrepo.git"));

        this.handler = new GitHttpBackendHandler(this.SandboxPath);
    }

    private GitFetchOptions Options(int depth) => new()
    {
        Depth = depth,
        Callbacks = new RemoteCallbacks
        {
            transport = (remote, _) => new GitSmartTransport(remote, owner => new GitSmartHttpSubTransport(owner, _ => this.handler), true)
        }
    };

    // Clone options for a single branch, optionally checking out another one.
    private async Task<GitRepository> CloneAsync(string name, int depth)
    {
        var options = new GitCloneOptions
        {
            FetchOptions = this.Options(depth),
            RemoteCreate = (repo, remoteName, url) => repo.Remotes.Create(remoteName, url, "+refs/heads/master:refs/remotes/origin/master")
        };

        this.Repository = await GitRepository.CloneAsync(RepoUrl, Path.Combine(this.SandboxPath, name), options);
        return this.Repository;
    }

    private async Task FetchOriginAsync(GitRepository repo, int depth, IEnumerable<string>? refSpecs = null)
    {
        using var origin = repo.Remotes.Lookup("origin");
        await origin.FetchAsync(refSpecs, this.Options(depth));
    }

    private static void AssertRoots(GitRepository repo, params string[] expected) =>
        Assert.Equal(expected.Order(), repo.GetShallowRoots().Select(id => id.ToString()).Order());

    private static int CountCommits(GitRepository repo, string? from = null)
    {
        var walk = new GitRevWalk(repo);

        if (from == null)
        {
            walk.PushHead();
        }
        else
        {
            walk.Push(GitObjectID.Parse(from, GitObjectIDType.SHA1));
        }

        int count = 0;
        while (walk.Next(out _))
        {
            count++;
        }

        return count;
    }

    [Fact]
    public async Task CloneDepthZero()
    {
        var repo = await this.CloneAsync("shallowclone_0", GitFetchOptions.DepthFull);

        // A depth of 0 gives a full clone.
        Assert.False(repo.IsShallow());

        // full clones do not have shallow roots
        AssertRoots(repo);
    }

    [Fact]
    public async Task CloneDepthOne()
    {
        var repo = await this.CloneAsync("shallowclone_1", 1);

        Assert.True(repo.IsShallow());
        AssertRoots(repo, A65fedf);
        Assert.Equal(1, CountCommits(repo));
    }

    [Fact]
    public async Task CloneDepthFive()
    {
        var repo = await this.CloneAsync("shallowclone_5", 3);

        Assert.True(repo.IsShallow());
        AssertRoots(repo, Fd738e, C47800c);
        Assert.Equal(4, CountCommits(repo));
    }

    [Fact]
    public async Task Unshallow()
    {
        var repo = await this.CloneAsync("unshallow", 3);
        Assert.True(repo.IsShallow());

        await this.FetchOriginAsync(repo, GitFetchOptions.DepthUnshallow);

        Assert.False(repo.IsShallow());
        Assert.Equal(7, CountCommits(repo));
    }

    [Fact]
    public async Task DeepenFull()
    {
        var repo = await this.CloneAsync("deepen_full", 3);
        Assert.True(repo.IsShallow());

        await this.FetchOriginAsync(repo, 6);

        Assert.False(repo.IsShallow());
        AssertRoots(repo);
        Assert.Equal(7, CountCommits(repo));
    }

    [Fact]
    public async Task DeepenSix()
    {
        var repo = await this.CloneAsync("deepen_6", 3);
        Assert.True(repo.IsShallow());

        await this.FetchOriginAsync(repo, 4);

        Assert.True(repo.IsShallow());
        AssertRoots(repo, A202b3, B5b025);
        Assert.Equal(6, CountCommits(repo));
    }

    [Fact]
    public async Task ShortenFour()
    {
        var repo = await this.CloneAsync("shorten_4", 3);
        Assert.True(repo.IsShallow());

        await this.FetchOriginAsync(repo, 2);

        Assert.True(repo.IsShallow());

        // Roots from the initial clone that the fetch doesn't encounter are kept, and so is the one the fetch adds.
        AssertRoots(repo, Fd738e, C47800c, Be3563a);
        Assert.Equal(2, CountCommits(repo));
    }

    [Fact]
    public async Task PreserveUnrelatedRoots()
    {
        const string FirstCommit = B5b025;
        const string SecondCommit = C47800c;
        const string ThirdCommit = Fd738e;

        // setup empty repository without cloning
        this.Repository = GitRepository.InitRepository(Path.Combine(this.SandboxPath, "preserve_unrelated_roots"), true);
        var repo = this.Repository;
        repo.Remotes.Create("origin", RepoUrl).Dispose();
        Assert.False(repo.IsShallow());

        // shallow fetch for first commit
        await this.FetchOriginAsync(repo, 1, [FirstCommit]);
        Assert.True(repo.IsShallow());
        AssertRoots(repo, FirstCommit);
        Assert.Equal(1, CountCommits(repo, FirstCommit));

        // shallow fetch for second commit
        await this.FetchOriginAsync(repo, 1, [SecondCommit]);
        Assert.True(repo.IsShallow());
        AssertRoots(repo, FirstCommit, SecondCommit);
        Assert.Equal(1, CountCommits(repo, SecondCommit));

        // Fetching the full history of the third commit includes the first commit, which must leave the shallow roots.
        await this.FetchOriginAsync(repo, 100, [ThirdCommit]);
        Assert.True(repo.IsShallow());
        AssertRoots(repo, SecondCommit);
        Assert.Equal(4, CountCommits(repo, ThirdCommit));
        Assert.Equal(2, CountCommits(repo, FirstCommit));

        // unshallow repository without specifying any refspec
        await this.FetchOriginAsync(repo, GitFetchOptions.DepthUnshallow);
        Assert.False(repo.IsShallow());
        AssertRoots(repo);

        var walk = new GitRevWalk(repo);
        walk.Push(GitObjectID.Parse(FirstCommit, GitObjectIDType.SHA1));
        walk.Push(GitObjectID.Parse(SecondCommit, GitObjectIDType.SHA1));
        walk.Push(GitObjectID.Parse(ThirdCommit, GitObjectIDType.SHA1));

        int count = 0;
        while (walk.Next(out _))
        {
            count++;
        }

        Assert.Equal(5, count);
    }
}
