using SharpGit2.Managed.RefSpec;
using SharpGit2.Managed.Remote;
using SharpGit2.Managed.Tests.Network.Remote;

namespace SharpGit2.Managed.Tests.Network;

/// <summary>
/// Fetches from a local repository: refspecs, pruning, tags, mirrors and progress reporting.
/// </summary>
public class FetchLocalTests : SharpGit2RepositoryTestBase
{
    private const string TaggerName = "Vicent Marti";
    private const string TaggerEmail = "vicent@github.com";
    private const string TaggerMessage = "This is my tag.\n\nThere are many tags, but this one is mine\n";

    private GitRepository? localRepository;
    private string? localPath;

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            this.localRepository?.Dispose();
        }

        base.Dispose(disposing);

        if (this.localPath != null && Directory.Exists(this.localPath))
        {
            Directory.Delete(this.localPath, true);
        }
    }

    /// <summary>
    /// The file:// URL of a local path.
    /// </summary>
    private static string PathUrl(string path) => new Uri(Path.GetFullPath(path)).AbsoluteUri;

    /// <summary>
    /// The sandboxed testrepo.git, which the tests fetch from.
    /// </summary>
    private GitRepository InitRemoteSandbox()
    {
        this.InitSandbox(nameof(FetchLocalTests), null, "testrepo.git");
        return this.Repository;
    }

    /// <summary>
    /// The repository fetched into, next to the sandbox.
    /// </summary>
    private GitRepository InitLocal(bool bare = true)
    {
        if (this.Repository == null)
        {
            this.CreateSandbox(nameof(FetchLocalTests), null);
            this.localPath = Path.Combine(this.SandboxPath, "foo");
        }
        else
        {
            this.localPath = Path.GetFullPath(Path.Combine(this.SandboxPath, "..", "foo"));
        }

        this.localRepository = GitRepository.InitRepository(this.localPath, bare);
        return this.localRepository;
    }

    private static int ReferenceCount(GitRepository repository) => repository.References.EnumerateReferenceNames().Count();

    private static void AssertReferenceExists(GitRepository repository, string name)
    {
        Assert.True(repository.References.TryLookup(name, out _), $"Reference '{name}' should exist");
    }

    private static (GitFetchOptions Options, Func<int> CallCount) TransferCountingOptions()
    {
        int callCount = 0;

        var callbacks = new RemoteCallbacks { transferProgress = _ => callCount++ };

        return (new GitFetchOptions { Callbacks = callbacks }, () => callCount);
    }

    [Fact]
    public async Task Complete()
    {
        var (options, callCount) = TransferCountingOptions();
        var repo = this.InitLocal();

        using var origin = repo.Remotes.Create("origin", PathUrl(Fixture("testrepo.git")));
        await origin.FetchAsync(options: options);

        Assert.Equal(20, ReferenceCount(repo));
        Assert.True(callCount() > 0);
    }

    [Fact]
    public async Task Prune()
    {
        var (options, callCount) = TransferCountingOptions();
        var remoteRepo = this.InitRemoteSandbox();
        string url = PathUrl(remoteRepo.RepositoryPath!);
        var repo = this.InitLocal();

        using (var origin = repo.Remotes.Create("origin", url))
        {
            await origin.FetchAsync(options: options);
        }

        Assert.Equal(20, ReferenceCount(repo));
        Assert.True(callCount() > 0);

        remoteRepo.References.Lookup("refs/heads/br2").Delete();

        using (var origin = repo.Remotes.Lookup("origin"))
        {
            await origin.FetchAsync(options: options);
            origin.Prune(options.Callbacks);
        }

        Assert.Equal(19, ReferenceCount(repo));

        remoteRepo.References.Lookup("refs/heads/packed").Delete();

        using (var origin = repo.Remotes.Lookup("origin"))
        {
            await origin.FetchAsync(options: options);
            origin.Prune(options.Callbacks);
        }

        Assert.Equal(18, ReferenceCount(repo));
    }

    [Fact]
    public async Task PruneOverlapping()
    {
        var (options, _) = TransferCountingOptions();
        var remoteRepo = this.InitRemoteSandbox();
        string url = PathUrl(remoteRepo.RepositoryPath!);

        var target = remoteRepo.References.NameToId("refs/heads/master");
        remoteRepo.References.Create("refs/pull/42/head", in target, true);

        var repo = this.InitLocal();
        repo.Remotes.Create("origin", url).Dispose();

        var config = repo.Config;
        config.Set("remote.origin.prune", true);
        config.SetMultiVar("remote.origin.fetch", "^$", "refs/pull/*/head:refs/remotes/origin/pr/*");

        using (var origin = repo.Remotes.Lookup("origin"))
        {
            await origin.FetchAsync(options: options);
        }

        AssertReferenceExists(repo, "refs/remotes/origin/master");
        AssertReferenceExists(repo, "refs/remotes/origin/pr/42");
        Assert.Equal(21, ReferenceCount(repo));

        var failOnUpdate = new GitFetchOptions
        {
            Callbacks = new RemoteCallbacks { updateReference = (string name, in GitObjectID _, in GitObjectID _, GitRefSpec? _) => Assert.Fail($"update refs called for {name}") }
        };

        config.DeleteMultiVar("remote.origin.fetch", "refs");
        config.SetMultiVar("remote.origin.fetch", "^$", "refs/pull/*/head:refs/remotes/origin/pr/*");
        config.SetMultiVar("remote.origin.fetch", "^$", "refs/heads/*:refs/remotes/origin/*");

        using (var origin = repo.Remotes.Lookup("origin"))
        {
            await origin.FetchAsync(options: failOnUpdate);
        }

        AssertReferenceExists(repo, "refs/remotes/origin/master");
        AssertReferenceExists(repo, "refs/remotes/origin/pr/42");
        Assert.Equal(21, ReferenceCount(repo));

        config.DeleteMultiVar("remote.origin.fetch", "refs");
        config.SetMultiVar("remote.origin.fetch", "^$", "refs/heads/*:refs/remotes/origin/*");
        config.SetMultiVar("remote.origin.fetch", "^$", "refs/pull/*/head:refs/remotes/origin/pr/*");

        using (var origin = repo.Remotes.Lookup("origin"))
        {
            await origin.FetchAsync(options: failOnUpdate);
        }
    }

    [Fact]
    public async Task FetchPrune()
    {
        var (options, callCount) = TransferCountingOptions();
        var remoteRepo = this.InitRemoteSandbox();
        string url = PathUrl(remoteRepo.RepositoryPath!);
        var repo = this.InitLocal();

        using (var origin = repo.Remotes.Create("origin", url))
        {
            await origin.FetchAsync(options: options);
        }

        Assert.Equal(20, ReferenceCount(repo));
        Assert.True(callCount() > 0);

        remoteRepo.References.Lookup("refs/heads/br2").Delete();

        using (var origin = repo.Remotes.Lookup("origin"))
        {
            await origin.FetchAsync(options: options);
            origin.Prune(options.Callbacks);
        }

        Assert.Equal(19, ReferenceCount(repo));

        remoteRepo.References.Lookup("refs/heads/packed").Delete();

        repo.Config.Set("remote.origin.prune", true);

        using (var origin = repo.Remotes.Lookup("origin"))
        {
            Assert.True(origin.PruneRefs);
            await origin.FetchAsync(options: options);
        }

        Assert.Equal(18, ReferenceCount(repo));
    }

    [Fact]
    public async Task PruneTag()
    {
        var (options, _) = TransferCountingOptions();
        var remoteRepo = this.InitRemoteSandbox();
        string url = PathUrl(remoteRepo.RepositoryPath!);
        var repo = this.InitLocal();

        using (var origin = repo.Remotes.Create("origin", url))
        {
            await origin.FetchAsync(options: options);
        }

        var obj = GitRevParse.RevParseSingle(repo, "origin/master");

        repo.References.Create("refs/remotes/origin/fake-remote", in obj.Oid, true);

        var tagger = new GitSignature(TaggerName, TaggerEmail, DateTimeOffset.FromUnixTimeSeconds(123456789).ToOffset(TimeSpan.FromMinutes(60)));
        repo.Tags.Create("some-tag", obj, tagger, TaggerMessage, false);

        repo.Config.Set("remote.origin.prune", true);

        using (var origin = repo.Remotes.Lookup("origin"))
        {
            Assert.True(origin.PruneRefs);
            await origin.FetchAsync(options: options);
        }

        AssertReferenceExists(repo, "refs/tags/some-tag");
        Assert.False(repo.References.TryLookup("refs/remotes/origin/fake-remote", out _));
    }

    [Fact]
    public async Task Partial()
    {
        var (options, callCount) = TransferCountingOptions();

        this.InitSandbox(nameof(FetchLocalTests), null, "partial-testrepo");
        var repo = this.Repository;

        Assert.Equal(1, ReferenceCount(repo));

        using var origin = repo.Remotes.Create("origin", PathUrl(Fixture("testrepo.git")));
        await origin.FetchAsync(options: options);

        Assert.Equal(21, ReferenceCount(repo)); // 18 remote + 1 local
        Assert.True(callCount() > 0);
    }

    [Fact]
    public async Task CloneIntoMirror()
    {
        this.CreateSandbox(nameof(FetchLocalTests), null);

        var options = new GitCloneOptions
        {
            Bare = true,
            RemoteCreate = (repo, name, url) => repo.Remotes.Create(name, url, "+refs/*:refs/*")
        };

        using var repo = await GitRepository.CloneAsync(PathUrl(Fixture("testrepo.git")), Path.Combine(this.SandboxPath, "foo.git"), options);

        var head = repo.References.Lookup("HEAD");
        Assert.Equal(GitReferenceType.Symbolic, head.ReferenceType);
        Assert.Equal("refs/heads/master", head.SymbolicTarget);

        Assert.True(repo.References.TryLookup("refs/remotes/test/master", out _));
    }

    [Fact]
    public async Task AllRefs()
    {
        var repo = this.InitLocal();

        using var remote = GitRemote.CreateAnonymous(repo, PathUrl(Fixture("testrepo.git")));
        await remote.FetchAsync(["+refs/*:refs/*"]);

        AssertReferenceExists(repo, "refs/remotes/test/master");
        AssertReferenceExists(repo, "refs/tags/test");
    }

    [Fact]
    public async Task MultiRemotes()
    {
        var (options, _) = TransferCountingOptions();
        var repo = this.InitRemoteSandbox();

        repo.Remotes.SetUrl("test", PathUrl(Fixture("testrepo.git")));

        using (var test = repo.Remotes.Lookup("test"))
        {
            await test.FetchAsync(options: options);
        }

        Assert.Equal(35, ReferenceCount(repo));

        repo.Remotes.SetUrl("test_with_pushurl", PathUrl(Fixture("testrepo.git")));

        using (var test2 = repo.Remotes.Lookup("test_with_pushurl"))
        {
            await test2.FetchAsync(options: options);
        }

        Assert.Equal(48, ReferenceCount(repo));
    }

    [Fact]
    public async Task CallProgress()
    {
        int callCount = 0;
        var repo = this.InitLocal();

        using var remote = repo.Remotes.Create("origin", PathUrl(Fixture("testrepo.git")), "+refs/heads/*:refs/heads/*", GitRemoteCreateFlags.SkipDefaultFetchSpec);

        var options = new GitFetchOptions { Callbacks = new RemoteCallbacks { sideBandProgress = _ => callCount++ } };

        await remote.FetchAsync(options: options);

        Assert.NotEqual(0, callCount);
    }

    [Fact]
    public void PruneLoadRemotePruneConfig()
    {
        var remoteRepo = this.InitRemoteSandbox();
        string url = PathUrl(remoteRepo.RepositoryPath!);
        var repo = this.InitLocal();

        repo.Config.Set("remote.origin.prune", true);

        using var origin = repo.Remotes.Create("origin", url);
        Assert.True(origin.PruneRefs);
    }

    [Fact]
    public void PruneLoadFetchPruneConfig()
    {
        var remoteRepo = this.InitRemoteSandbox();
        string url = PathUrl(remoteRepo.RepositoryPath!);
        var repo = this.InitLocal();

        repo.Config.Set("fetch.prune", true);

        using var origin = repo.Remotes.Create("origin", url);
        Assert.True(origin.PruneRefs);
    }

    [Fact]
    public async Task UpdateRefsErrorIsPropagated()
    {
        int callCount = 0;
        var repo = this.InitLocal();

        using var remote = repo.Remotes.Create("origin", PathUrl(Fixture("testrepo.git")), "+refs/heads/*:refs/remotes/update-tips/*", GitRemoteCreateFlags.SkipDefaultFetchSpec);

        var options = new GitFetchOptions
        {
            Callbacks = new RemoteCallbacks
            {
                updateReference = (string _, in GitObjectID _, in GitObjectID _, GitRefSpec? _) =>
                {
                    callCount++;
                    throw new InvalidOperationException("update refs failed");
                }
            }
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() => remote.FetchAsync(options: options));
        Assert.Equal(1, callCount);
    }

    // The tests of the deprecated update-tips callback are not written: IGitRemoteCallbacks.UpdateReference
    // replaces it.
}
