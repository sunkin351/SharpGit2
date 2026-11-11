using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.RefSpec;
using SharpGit2.Managed.Remote;
using SharpGit2.Managed.Tests.Network.Remote;

namespace SharpGit2.Managed.Tests.Network.Clone;

/// <summary>
/// Clone tests over HTTP. The subclasses run them against <c>git http-backend</c> and the Forgejo test server.
/// The authentication, header, certificate and redirect tests are done as fetches in SmartHttpTests and OnlineFetchTests.
/// </summary>
public abstract class CloneOverHttpTestsBase : SharpGit2RepositoryTestBase
{
    private string? root;

    protected string Root => this.root!;

    /// <summary>
    /// Skips the test when the server is not available.
    /// </summary>
    protected virtual void SkipIfUnavailable()
    {
    }

    /// <summary>
    /// The URL of a repository with the content of testrepo.git (HEAD at master).
    /// </summary>
    protected abstract string RepoUrl { get; }

    /// <summary>
    /// The URL of an empty repository, or null when the server has none.
    /// </summary>
    protected abstract string? EmptyRepoUrl { get; }

    protected virtual void PrepareServer()
    {
    }

    protected virtual RemoteCallbacks CreateCallbacks() => new();

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (this.root != null && Directory.Exists(this.root))
        {
            Directory.Delete(this.root, true);
        }
    }

    protected void Setup()
    {
        this.SkipIfUnavailable();

        this.CreateSandbox(this.GetType().Name, null);
        this.root = this.SandboxPath;

        this.PrepareServer();
    }

    protected string Foo => Path.Combine(this.Root, "foo");

    protected GitCloneOptions Options(RemoteCallbacks? callbacks = null) => new()
    {
        CheckoutOptions = new GitCheckoutOptions(),
        FetchOptions = new GitFetchOptions { Callbacks = callbacks ?? this.CreateCallbacks() }
    };

    [Fact]
    public async Task NetworkFull()
    {
        this.Setup();

        this.Repository = await GitRepository.CloneAsync(this.RepoUrl, this.Foo, this.Options());

        Assert.False(this.Repository.IsBare);

        using var origin = this.Repository.Remotes.Lookup("origin");
        Assert.Equal(GitRemoteAutoTagOption.Auto, origin.AutoTag);

        // What checking out would build on
        var head = this.Repository.References.Lookup("HEAD");
        Assert.Equal("refs/heads/master", head.SymbolicTarget);
        Assert.Equal(this.Repository.References.NameToId("refs/remotes/origin/master"), this.Repository.References.NameToId("refs/heads/master"));

        var remoteHead = this.Repository.References.Lookup("refs/remotes/origin/HEAD");
        Assert.Equal(GitReferenceType.Symbolic, remoteHead.ReferenceType);
        Assert.Equal("refs/remotes/origin/master", remoteHead.SymbolicTarget);
    }

    [Fact]
    public async Task CanCheckoutAClonedRepo()
    {
        this.Setup();

        bool checkoutProgressCalled = false, fetchProgressCalled = false;

        var callbacks = this.CreateCallbacks();
        callbacks.transferProgress = _ => fetchProgressCalled = true;

        var options = this.Options(callbacks);
        options.CheckoutOptions!.Progress = (_, _, _) => checkoutProgressCalled = true;

        this.Repository = await GitRepository.CloneAsync(this.RepoUrl, this.Foo, options);

        // testrepo's master has README, so that's the file the test checks for.
        Assert.True(File.Exists(Path.Combine(this.Repository.WorkingDirectory!, "README")));

        var head = this.Repository.References.Lookup("HEAD");
        Assert.Equal(GitReferenceType.Symbolic, head.ReferenceType);
        Assert.Equal("refs/heads/master", head.SymbolicTarget);

        var remoteHead = this.Repository.References.Lookup("refs/remotes/origin/HEAD");
        Assert.Equal(GitReferenceType.Symbolic, remoteHead.ReferenceType);
        Assert.Equal("refs/remotes/origin/master", remoteHead.SymbolicTarget);

        Assert.True(checkoutProgressCalled);
        Assert.True(fetchProgressCalled);
    }

    [Fact]
    public async Task NetworkBare()
    {
        this.Setup();

        var options = this.Options();
        options.Bare = true;

        this.Repository = await GitRepository.CloneAsync(this.RepoUrl, this.Foo, options);

        Assert.True(this.Repository.IsBare);
        using var origin = this.Repository.Remotes.Lookup("origin");
    }

    [Fact]
    public async Task EmptyRepository()
    {
        this.Setup();
        Assert.SkipWhen(this.EmptyRepoUrl == null, "The server has no empty repository");

        this.Repository = await GitRepository.CloneAsync(this.EmptyRepoUrl!, this.Foo, this.Options());

        Assert.True(this.Repository.IsEmpty());
        Assert.True(this.Repository.IsHeadUnborn);

        var head = this.Repository.References.Lookup("HEAD");
        Assert.Equal(GitReferenceType.Symbolic, head.ReferenceType);

        // The initial branch comes from init.defaultBranch, not a fixed name.
        Assert.Equal(this.Repository.GetInitialBranch(), head.SymbolicTarget);
    }

    [Fact]
    public async Task CloneMirror()
    {
        this.Setup();

        bool fetchProgressCalled = false;

        var callbacks = this.CreateCallbacks();
        callbacks.transferProgress = _ => fetchProgressCalled = true;

        var options = this.Options(callbacks);
        options.Bare = true;
        options.RemoteCreate = (repo, name, url) => repo.Remotes.Create(name, url, "+refs/*:refs/*");

        this.Repository = await GitRepository.CloneAsync(this.RepoUrl, Path.Combine(this.Root, "foo.git"), options);

        var head = this.Repository.References.Lookup("HEAD");
        Assert.Equal(GitReferenceType.Symbolic, head.ReferenceType);
        Assert.Equal("refs/heads/master", head.SymbolicTarget);

        Assert.True(fetchProgressCalled);
    }

    [Fact]
    public async Task CustomRemoteCallbacks()
    {
        this.Setup();

        int callCount = 0;

        var callbacks = this.CreateCallbacks();
        callbacks.updateReference = (string _, in GitObjectID _, in GitObjectID _, GitRefSpec? _) => callCount++;

        this.Repository = await GitRepository.CloneAsync(this.RepoUrl, this.Foo, this.Options(callbacks));

        Assert.True(callCount > 0);
    }

    private sealed class CancelledException : Exception;

    [Fact]
    public async Task CanCancel()
    {
        this.Setup();

        var callbacks = this.CreateCallbacks();
        callbacks.transferProgress = stats =>
        {
            if (stats.ReceivedObjects > stats.TotalObjects / 2)
            {
                throw new CancelledException();
            }
        };

        await Assert.ThrowsAsync<CancelledException>(() => GitRepository.CloneAsync(this.RepoUrl, this.Foo, this.Options(callbacks)));

        Assert.False(Path.Exists(this.Foo));
    }
}
