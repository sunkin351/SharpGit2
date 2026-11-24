using SharpGit2.Managed.Remote;
using SharpGit2.Managed.Remote.Push;

namespace SharpGit2.Managed.Tests.Network.Remote;

/// <summary>
/// Remotes over the local transport: connecting, advertised references, negotiation, fetching and pushing.
/// </summary>
public class LocalTests : SharpGit2RepositoryTestBase
{
    private GitRemote? remote;

    public LocalTests()
    {
        this.CreateSandbox(nameof(LocalTests), null);

        this.Repository = GitRepository.InitRepository(Path.Combine(this.SandboxPath, "remotelocal"), false);
        this.Repository.SetIdentity("Foo Bar", "foo@example.com");
    }

    private void AssertReferenceExists(string name, bool expected = true)
    {
        Assert.Equal(expected, this.Repository!.References.TryLookup(name, out _));
    }

    private void AssertSingleReflogEntry(string referenceName, string expectedMessage)
    {
        var log = this.Repository!.ReferenceLogs.Read(referenceName);

        var entry = Assert.Single(log);
        Assert.Equal("foo@example.com", entry.Committer.Email);
        Assert.Equal(expectedMessage, entry.Message);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            this.remote?.Dispose();
            this.remote = null;
        }

        base.Dispose(disposing);
    }

    /// <summary>
    /// The "file://" URL of a local path.
    /// </summary>
    private static string PathUrl(string path) => new Uri(Path.GetFullPath(path)).AbsoluteUri;

    private async Task ConnectToLocalRepository(string localRepository)
    {
        this.remote = GitRemote.CreateAnonymous(this.Repository!, PathUrl(localRepository));

        await this.remote.ConnectAsync(GitDirection.Fetch);
    }

    [Fact]
    public async Task Connected()
    {
        await this.ConnectToLocalRepository(Fixture("testrepo.git"));
        Assert.True(this.remote!.Connected);

        this.remote.Disconnect();
        Assert.False(this.remote.Connected);
    }

    [Fact]
    public async Task RetrieveAdvertisedReferences()
    {
        await this.ConnectToLocalRepository(Fixture("testrepo.git"));

        Assert.Equal(31, this.remote!.EnumerateRemoteReferences().Count());
    }

    [Fact]
    public void RetrieveAdvertisedBeforeConnect()
    {
        this.remote = GitRemote.CreateAnonymous(this.Repository!, PathUrl(Fixture("testrepo.git")));

        Assert.Throws<GitNetException>(() => this.remote.EnumerateRemoteReferences());
    }

    [Fact]
    public async Task RetrieveAdvertisedReferencesAfterDisconnect()
    {
        await this.ConnectToLocalRepository(Fixture("testrepo.git"));
        this.remote!.Disconnect();

        Assert.Equal(31, this.remote.EnumerateRemoteReferences().Count());
    }

    [Fact]
    public async Task RetrieveAdvertisedReferencesFromSpacedRepository()
    {
        string spacedPath = Path.Combine(this.SandboxPath, "spaced testrepo.git");
        FileSystemCopy(Fixture("testrepo.git"), spacedPath);

        Assert.Contains("%20", PathUrl(spacedPath));

        await this.ConnectToLocalRepository(spacedPath);

        Assert.Equal(31, this.remote!.EnumerateRemoteReferences().Count());
    }

    [Fact]
    public async Task RetrieveAdvertisedReferencesFromPlainPath()
    {
        // A local path, not only a "file://" URL, also picks the local transport.
        this.remote = GitRemote.CreateAnonymous(this.Repository!, Fixture("testrepo.git"));

        await this.remote.ConnectAsync(GitDirection.Fetch);

        Assert.Equal(31, this.remote.EnumerateRemoteReferences().Count());
    }

    [Fact]
    public async Task NestedTagsAreCompletelyPeeled()
    {
        await this.ConnectToLocalRepository(Fixture("testrepo.git"));

        var refs = this.remote!.EnumerateRemoteReferences().ToList();

        var peeled = Assert.Single(refs, head => head.Name == "refs/tags/test^{}");
        Assert.Equal(GitObjectID.Parse("e90810b8df3e80c413d903f631643c716887138d"), peeled.Oid);

        // The tag itself is still listed, with the tag object's id.
        var tag = Assert.Single(refs, head => head.Name == "refs/tags/test");
        Assert.NotEqual(peeled.Oid, tag.Oid);

        Assert.Equal(refs.Count, refs.Select(head => head.Name).Distinct().Count());
    }

    [Fact]
    public async Task HeadIsListedFirstWithItsSymbolicTarget()
    {
        // The first head is HEAD, and it carries the branch it points to.
        await this.ConnectToLocalRepository(Fixture("testrepo.git"));

        var head = this.remote!.EnumerateRemoteReferences().First();

        Assert.Equal("HEAD", head.Name);
        Assert.Equal("refs/heads/master", head.SymRefTarget);
    }

    [Fact]
    public async Task UnbornHeadIsNotListed()
    {
        // An empty repository's HEAD points to a branch that doesn't exist yet.
        this.remote = GitRemote.CreateAnonymous(this.Repository!, this.Repository!.RepositoryPath!);

        await this.remote.ConnectAsync(GitDirection.Fetch);

        Assert.Empty(this.remote.EnumerateRemoteReferences());
    }

    [Fact]
    public async Task NegotiateFillsInLocalIds()
    {
        // Negotiation fills in the local ids (fetch covers this too).
        using var local = GitRepository.Open(Fixture("testrepo.git"));

        await this.ConnectToLocalRepository(Fixture("testrepo.git"));

        await this.remote!.transport!.NegotiateFetchAsync(local, default, CancellationToken.None);

        foreach (var head in this.remote.EnumerateRemoteReferences())
        {
            Assert.Equal(head.Oid, head.LocalOid);
        }
    }

    [Fact]
    public async Task NegotiateLeavesMissingLocalIdsEmpty()
    {
        await this.ConnectToLocalRepository(Fixture("testrepo.git"));

        await this.remote!.transport!.NegotiateFetchAsync(this.Repository!, default, CancellationToken.None);

        Assert.All(this.remote.EnumerateRemoteReferences(), head => Assert.True(head.LocalOid.IsZero));
    }

    [Fact]
    public async Task NegotiateRejectsShallowFetch()
    {
        await this.ConnectToLocalRepository(Fixture("testrepo.git"));

        await Assert.ThrowsAsync<NotSupportedException>(async () =>
            await this.remote!.transport!.NegotiateFetchAsync(this.Repository!, new GitFetchNegotiation { Depth = 1 }, CancellationToken.None));
    }

    [Fact]
    public async Task ShorthandFetchRefSpec0()
    {
        await this.ConnectToLocalRepository(Fixture("testrepo.git"));

        await this.remote!.FetchAsync(["master:remotes/sloppy/master", "master:boh/sloppy/master"]);

        this.AssertReferenceExists("refs/remotes/sloppy/master");
        this.AssertReferenceExists("refs/heads/boh/sloppy/master");
    }

    [Fact]
    public async Task ShorthandFetchRefSpec1()
    {
        await this.ConnectToLocalRepository(Fixture("testrepo.git"));

        await this.remote!.FetchAsync(["master", "hard_tag"]);

        this.AssertReferenceExists("refs/remotes/origin/master", false);
        this.AssertReferenceExists("refs/tags/hard_tag", false);
    }

    [Fact]
    public async Task TagOpt()
    {
        this.remote = this.Repository!.Remotes.Create("tagopt", PathUrl(Fixture("testrepo.git")));

        await this.remote.FetchAsync(options: new GitFetchOptions { DownloadTags = GitRemoteAutoTagOption.All });

        this.AssertReferenceExists("refs/remotes/tagopt/master");
        this.AssertReferenceExists("refs/tags/hard_tag");

        await this.remote.FetchAsync(options: new GitFetchOptions { DownloadTags = GitRemoteAutoTagOption.Auto });

        this.AssertReferenceExists("refs/remotes/tagopt/master");
    }

    /// <summary>
    /// Fetches master from testrepo.git, then creates an empty repository to push into.
    /// </summary>
    private async Task<string> FetchMasterAndCreateTarget(string name, bool bare)
    {
        await this.ConnectToLocalRepository(Fixture("testrepo.git"));
        await this.remote!.FetchAsync(["master:master"]);

        string target = Path.Combine(this.SandboxPath, name);
        GitRepository.InitRepository(target, bare).Dispose();

        return target;
    }

    [Fact]
    public async Task PushToBareRemote()
    {
        // Should be able to push to a bare remote
        string target = await this.FetchMasterAndCreateTarget("localbare.git", true);

        using var localRemote = GitRemote.CreateAnonymous(this.Repository!, target);
        await localRemote.ConnectAsync(GitDirection.Push);

        // Indexing the pack locally doesn't count received bytes
        var options = new GitPushOptions
        {
            Callbacks = new RemoteCallbacks { pushTransferProgress = (_, _, bytes) => Assert.Equal(0, bytes) }
        };

        await localRemote.UploadAsync(["refs/heads/master"], options);

        using var bare = GitRepository.Open(target, GitRepositoryOpenFlags.Bare);
        Assert.Equal(this.Repository!.References.NameToId("refs/heads/master"), bare.References.NameToId("refs/heads/master"));
    }

    [Fact]
    public async Task PushToBareRemoteWithFileUrl()
    {
        string target = await this.FetchMasterAndCreateTarget("localbare.git", true);

        using var localRemote = GitRemote.CreateAnonymous(this.Repository!, PathUrl(target));
        await localRemote.ConnectAsync(GitDirection.Push);

        await localRemote.UploadAsync(["refs/heads/master"]);

        using var bare = GitRepository.Open(target, GitRepositoryOpenFlags.Bare);
        Assert.True(bare.References.TryLookup("refs/heads/master", out _));
    }

    [Fact]
    public async Task PushToNonBareRemote()
    {
        // Pushing to a non-bare remote is refused.
        string target = await this.FetchMasterAndCreateTarget("localnonbare", false);

        using var localRemote = GitRemote.CreateAnonymous(this.Repository!, target);
        await localRemote.ConnectAsync(GitDirection.Push);

        await Assert.ThrowsAsync<GitBareRepositoryException>(() => localRemote.UploadAsync(["refs/heads/master"]));
    }

    [Fact]
    public async Task Fetch()
    {
        await this.ConnectToLocalRepository(Fixture("testrepo.git"));

        await this.remote!.FetchAsync(["master:remotes/sloppy/master"], reflogMessage: "UPDAAAAAATE!!");

        this.AssertReferenceExists("refs/remotes/sloppy/master");
        this.AssertSingleReflogEntry("refs/remotes/sloppy/master", "UPDAAAAAATE!!");
    }

    [Fact]
    public async Task Reflog()
    {
        await this.ConnectToLocalRepository(Fixture("testrepo.git"));

        await this.remote!.FetchAsync(["master:remotes/sloppy/master"], reflogMessage: "UPDAAAAAATE!!");

        this.AssertSingleReflogEntry("refs/remotes/sloppy/master", "UPDAAAAAATE!!");
    }

    [Fact]
    public async Task FetchDefaultReflogMessage()
    {
        await this.ConnectToLocalRepository(Fixture("testrepo.git"));

        await this.remote!.FetchAsync(["master:remotes/sloppy/master"]);

        this.AssertSingleReflogEntry("refs/remotes/sloppy/master", $"fetch {this.remote.Url}");
    }

    [Fact]
    public async Task OpportunisticUpdate()
    {
        // This remote has a passive refspec of "refs/heads/*:refs/remotes/origin/*"
        this.remote = this.Repository!.Remotes.Create("origin", PathUrl(Fixture("testrepo.git")));

        // And we pass the active refspec "master"
        await this.remote.FetchAsync(["master"]);

        // That should update the local copy of origin's master.
        this.AssertReferenceExists("refs/remotes/origin/master");
    }

    [Fact]
    public async Task FetchDownloadsTheObjects()
    {
        // After a fetch, the remote-tracking branch's history is in the local object database, and its object format
        // checks out.
        this.remote = this.Repository!.Remotes.Create("origin", PathUrl(Fixture("testrepo.git")));

        await this.remote.FetchAsync();

        var master = this.Repository.References.NameToId("refs/remotes/origin/master");

        var walk = new GitRevWalk(this.Repository);
        walk.Push(in master);

        int count = 0;
        while (walk.Next(out var id))
        {
            Assert.NotNull(this.Repository.Objects.LookupCommit(in id).GetTree());
            count++;
        }

        // git log master --oneline | wc -l => 7
        Assert.Equal(7, count);
        Assert.True(this.remote.Stats.ReceivedObjects > 0);
        Assert.Equal(this.remote.Stats.TotalObjects, this.remote.Stats.IndexedObjects);
    }

    [Fact]
    public async Task SecondFetchDownloadsNothing()
    {
        // When everything is already local, no pack is needed. Stats keeps the numbers of the last download, so the
        // pack files are counted instead.
        this.remote = this.Repository!.Remotes.Create("origin", PathUrl(Fixture("testrepo.git")));
        string packDirectory = Path.Combine(this.Repository.RepositoryPath!, "objects", "pack");

        await this.remote.FetchAsync();
        int packs = Directory.GetFiles(packDirectory, "*.pack").Length;

        await this.remote.FetchAsync();

        Assert.Equal(1, packs);
        Assert.Equal(packs, Directory.GetFiles(packDirectory, "*.pack").Length);
    }

    [Fact]
    public async Task UpdateTipsForNewRemote()
    {
        // Copy test repo
        string sourcePath = Path.Combine(this.SandboxPath, "testrepo.git");
        FileSystemCopy(Fixture("testrepo.git"), sourcePath);
        using var source = GitRepository.Open(sourcePath, GitRepositoryOpenFlags.Bare);

        // Set up an empty bare repo to push into
        string target = Path.Combine(this.SandboxPath, "localbare.git");
        GitRepository.InitRepository(target, true).Dispose();

        // Push to bare repo
        using var newRemote = source.Remotes.Create("bare", target);
        await newRemote.PushAsync(["refs/heads/master"]);

        // Make sure remote branch has been created
        Assert.True(source.References.TryLookup("refs/remotes/bare/master", out _));
    }

    [Fact]
    public async Task PushDelete()
    {
        string sourcePath = Path.Combine(this.SandboxPath, "testrepo.git");
        FileSystemCopy(Fixture("testrepo.git"), sourcePath);
        using var source = GitRepository.Open(sourcePath, GitRepositoryOpenFlags.Bare);

        string target = Path.Combine(this.SandboxPath, "target.git");
        GitRepository.InitRepository(target, true).Dispose();

        using var origin = source.Remotes.Create("origin", target);

        // Push the master branch and verify it's there
        await origin.PushAsync(["refs/heads/master"]);

        using (var bare = GitRepository.Open(target, GitRepositoryOpenFlags.Bare))
        {
            Assert.True(bare.References.TryLookup("refs/heads/master", out _));
        }

        await origin.PushAsync([":refs/heads/master"]);

        using (var bare = GitRepository.Open(target, GitRepositoryOpenFlags.Bare))
        {
            Assert.False(bare.References.TryLookup("refs/heads/master", out _));
        }
    }

    [Fact]
    public async Task Sha256OidType()
    {
        await this.ConnectToLocalRepository(Fixture("testrepo_256.git"));

        Assert.Equal(GitObjectIDType.SHA256, this.remote!.ObjectIdType);

        this.remote.Disconnect();

        // The object format remains available after disconnect
        Assert.Equal(GitObjectIDType.SHA256, this.remote.ObjectIdType);
    }

    [Fact]
    public async Task AnonymousRemoteInMemoryRepo()
    {
        using var inMemory = GitRepository.CreateInMemory();
        using var remote = GitRemote.CreateAnonymous(inMemory, PathUrl(Fixture("testrepo.git")));

        await remote.ConnectAsync(GitDirection.Fetch);
        Assert.True(remote.Connected);

        remote.Disconnect();
    }
}
