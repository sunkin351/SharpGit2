using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Remote;
using SharpGit2.Managed.Tests.Network.Remote;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests.Network.Clone;

/// <summary>
/// Clones that need no network: local paths, bad URLs, existing directories and cleanup.
/// </summary>
public class CloneNoNetworkTests : SharpGit2RepositoryTestBase
{
    private readonly GitCloneOptions options = new()
    {
        CheckoutOptions = new GitCheckoutOptions()
    };

    public CloneNoNetworkTests()
    {
        this.CreateSandbox(nameof(CloneNoNetworkTests), null);
    }

    private string Foo => Path.Combine(this.SandboxPath, "foo");

    private static string FixtureUrl(string name) => new Uri(Fixture(name)).AbsoluteUri;

    private async Task Clone(string url, string? path = null, GitCloneOptions? cloneOptions = null, CancellationToken cancellationToken = default)
    {
        this.Repository?.Dispose();
        this.Repository = await GitRepository.CloneAsync(url, path ?? this.Foo, cloneOptions ?? this.options, cancellationToken);
    }

    [Fact]
    public async Task BadUrls()
    {
        // A clone of a URL that isn't a git repository cleans up after itself.
        await Assert.ThrowsAnyAsync<Exception>(() => this.Clone("not_a_repo"));
        Assert.False(Path.Exists(this.Foo));

        this.options.Bare = true;
        await Assert.ThrowsAnyAsync<Exception>(() => this.Clone("not_a_repo"));
        Assert.False(Path.Exists(this.Foo));

        await Assert.ThrowsAnyAsync<Exception>(() => this.Clone("git://example.com:asdf"));
        await Assert.ThrowsAnyAsync<Exception>(() => this.Clone("https://example.com:asdf/foo"));
        // This one really connects (to github.com:9418, which drops the packets). There's no connect timeout, so the clone
        // is canceled instead of waiting for the system to give up.
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
        {
            await Assert.ThrowsAnyAsync<Exception>(() => this.Clone("git://github.com/git://github.com/foo/bar.git.git", cancellationToken: timeout.Token));
        }
        await Assert.ThrowsAnyAsync<Exception>(() => this.Clone("arrbee:my/bad:password@github.com:1111/strange:words.git"));
    }

    [Fact]
    public async Task RejectsUnknownUrlScheme()
    {
        var error = await Assert.ThrowsAsync<GitNetException>(() => this.Clone("foo://example.com"));

        Assert.StartsWith("unsupported URL protocol", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(Path.Exists(this.Foo));
    }

    [Fact]
    public async Task DoNotCleanExistingDirectory()
    {
        // A clone must not remove a directory that already exists, but cleans up the entries it creates.
        Directory.CreateDirectory(this.Foo);

        await Assert.ThrowsAnyAsync<Exception>(() => this.Clone("not_a_repo"));
        Assert.Empty(Directory.EnumerateFileSystemEntries(this.Foo));

        // Try again with a bare repository
        this.options.Bare = true;
        await Assert.ThrowsAnyAsync<Exception>(() => this.Clone("not_a_repo"));
        Assert.Empty(Directory.EnumerateFileSystemEntries(this.Foo));
    }

    [Fact]
    public Task Local() => this.Clone(FixtureUrl("testrepo.git"));

    [Fact]
    public Task LocalAbsolutePath() => this.Clone(Fixture("testrepo.git"));

    [Fact]
    public async Task LocalBare()
    {
        this.options.Bare = true;
        await this.Clone(FixtureUrl("testrepo.git"));

        Assert.True(this.Repository!.IsBare);
    }

    [Fact]
    public async Task FailWhenTheTargetIsAFile()
    {
        File.WriteAllText(this.Foo, "Bar!");

        await Assert.ThrowsAnyAsync<Exception>(() => this.Clone(FixtureUrl("testrepo.git")));
    }

    [Fact]
    public async Task FailWithAlreadyExistingButNonEmptyDirectory()
    {
        Directory.CreateDirectory(this.Foo);
        File.WriteAllText(Path.Combine(this.Foo, "bar"), "Baz!");

        await Assert.ThrowsAsync<GitExistsException>(() => this.Clone(FixtureUrl("testrepo.git")));
    }

    [Fact]
    public async Task CustomOriginName()
    {
        this.options.RemoteCreate = (repo, _, url) => repo.Remotes.Create("my_origin", url);

        await this.Clone(FixtureUrl("testrepo.git"));

        using var remote = this.Repository!.Remotes.Lookup("my_origin");
    }

    [Fact]
    public async Task Defaults()
    {
        this.Repository = await GitRepository.CloneAsync(FixtureUrl("testrepo.git"), this.Foo);

        using var remote = this.Repository.Remotes.Lookup("origin");
    }

    [Fact]
    public async Task CopeWithAlreadyExistingDirectory()
    {
        Directory.CreateDirectory(this.Foo);

        await this.Clone(FixtureUrl("testrepo.git"));
    }

    [Fact]
    public async Task CanPreventTheCheckoutOfAStandardRepo()
    {
        // testrepo has no master.txt, so the test doesn't expect one.
        this.options.CheckoutOptions!.Strategy = GitCheckoutStrategy.Safe;
        await this.Clone(FixtureUrl("testrepo.git"));

        Assert.False(File.Exists(Path.Combine(this.Repository!.WorkingDirectory!, "master.txt")));
    }

    [Fact]
    public async Task CanCheckoutGivenBranch()
    {
        this.options.CheckoutBranch = "test";

        await this.Clone(FixtureUrl("testrepo.git"));

        Assert.False(this.Repository!.IsHeadUnborn);
        Assert.Equal("refs/heads/test", this.Repository.GetHead()!.ReferenceName);

        Assert.True(Path.Exists(Path.Combine(this.Foo, "readme.txt")));

        var remoteHead = this.Repository.References.Lookup("refs/remotes/origin/HEAD");
        Assert.Equal(GitReferenceType.Symbolic, remoteHead.ReferenceType);
        Assert.Equal("refs/remotes/origin/master", remoteHead.SymbolicTarget);
    }

    private sealed class CancelledException : Exception;

    [Fact]
    public async Task CanCancelCloneInFetch()
    {
        this.options.CheckoutBranch = "test";
        this.options.FetchOptions = new GitFetchOptions
        {
            Callbacks = new RemoteCallbacks { transferProgress = _ => throw new CancelledException() }
        };

        await Assert.ThrowsAsync<CancelledException>(() => this.Clone(FixtureUrl("testrepo.git")));

        Assert.Null(this.Repository);
        Assert.False(Path.Exists(Path.Combine(this.Foo, "readme.txt")));
        Assert.False(Path.Exists(this.Foo));
    }

    [Fact]
    public async Task CanCancelCloneInCheckout()
    {
        this.options.CheckoutBranch = "test";

        // Returning false from the callback cancels the clone.
        this.options.CheckoutOptions!.NotifyFlags = GitCheckoutNotifyFlags.Updated;
        this.options.CheckoutOptions.Notify = (_, path, _, _, _) => path != "readme.txt";

        await Assert.ThrowsAsync<OperationCanceledException>(() => this.Clone(FixtureUrl("testrepo.git")));

        Assert.Null(this.Repository);
        Assert.False(Path.Exists(Path.Combine(this.Foo, "readme.txt")));
    }

    [Fact]
    public async Task CanDetachedHead()
    {
        await this.Clone(FixtureUrl("testrepo.git"));

        var obj = this.Repository!.RevParseSingle("master~1")!;
        this.Repository.SetHeadDetached(in obj.ObjectID);

        using var cloned = await GitRepository.CloneAsync(this.Foo, Path.Combine(this.SandboxPath, "foo1"), this.options);

        Assert.True(cloned.IsHeadDetached);
        Assert.Equal(obj.ObjectID, cloned.References.NameToId("HEAD"));
    }

    [Fact]
    public async Task CloneTagToTree()
    {
        // The tree is built with a tree builder, not an in-memory index.
        string stagePath = Path.Combine(this.SandboxPath, "testrepo.git");
        FileSystemCopy(Fixture("testrepo.git"), stagePath);

        const string FilePath = "some/deep/path.txt";
        const string TagName = "refs/tags/tree-tag";

        using (var stage = GitRepository.Open(stagePath, GitRepositoryOpenFlags.Bare))
        {
            var blob = stage.ObjectDatabase.Write("some content\n"u8, GitObjectType.Blob);

            var deep = new GitTree.Builder(stage);
            deep.Insert("path.txt", in blob, GitFileMode.Blob);
            var deepId = deep.Write();

            var some = new GitTree.Builder(stage);
            some.Insert("deep", in deepId, GitFileMode.Tree);
            var someId = some.Write();

            var root = new GitTree.Builder(stage);
            root.Insert("some", in someId, GitFileMode.Tree);
            var treeId = root.Write();

            stage.References.Create(TagName, in treeId, false);
        }

        this.options.Local = GitCloneLocal.NoLocal;
        await this.Clone(new Uri(stagePath).AbsoluteUri);

        var tag = this.Repository!.References.NameToId(TagName);
        var tree = this.Repository.Objects.LookupTree(in tag);

        tree.GetEntryByPath(FilePath);
    }

    private void AssertCorrectReflog(string name)
    {
        var log = this.Repository!.ReferenceLogs.Read(name);

        var entry = Assert.Single(log);
        Assert.Equal($"clone: from {FixtureUrl("testrepo.git")}", entry.Message);
    }

    [Fact]
    public async Task CloneUpdatesReflogProperly()
    {
        await this.Clone(FixtureUrl("testrepo.git"));

        this.AssertCorrectReflog("HEAD");
        this.AssertCorrectReflog("refs/heads/master");
    }

    [Fact]
    public async Task CloneFromEmptySetsUpstream()
    {
        // Create an empty repo to clone from
        string test1 = Path.Combine(this.SandboxPath, "test1");
        GitRepository.InitRepository(test1, false).Dispose();

        // HEAD is unborn, so nothing is checked out and the defaults work
        this.Repository = await GitRepository.CloneAsync(test1, Path.Combine(this.SandboxPath, "repowithunborn"));

        // The initial branch comes from init.defaultBranch, not a fixed name.
        string initial = this.Repository.GetInitialBranch();
        string branch = initial["refs/heads/".Length..];

        Assert.Equal("origin", this.Repository.Config.GetString($"branch.{branch}.remote"));
        Assert.Equal(initial, this.Repository.Config.GetString($"branch.{branch}.merge"));
    }
}
