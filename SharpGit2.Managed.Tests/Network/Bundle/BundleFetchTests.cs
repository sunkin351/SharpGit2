using SharpGit2.Managed.Remote;
using SharpGit2.Managed.Tests.Network.Remote;

namespace SharpGit2.Managed.Tests.Network.Bundle;

/// <summary>
/// Fetches from bundle files. A progress callback cancels the fetch by throwing.
/// </summary>
public sealed class BundleFetchTests : SharpGit2RepositoryTestBase
{
    private GitRepository repo = null!;
    private GitRemote? remote;
    private int progressCalls;
    private bool failProgress;
    private GitRemote? stopRemote;

    private sealed class CancelledException : Exception;

    protected override void Dispose(bool disposing)
    {
        this.remote?.Dispose();
        base.Dispose(disposing);
    }

    // Initializes the empty destination repository.
    private void InitDest()
    {
        this.CreateSandbox(nameof(BundleFetchTests), null);
        this.repo = GitRepository.InitRepository(Path.Combine(this.SandboxPath, "bundle-dest.git"), true);
        this.Repository = this.repo;
    }

    // Opens the sandbox repository for the fixture.
    private void OpenSandbox(string fixture)
    {
        this.InitSandbox(nameof(BundleFetchTests), null, fixture);
        this.repo = this.Repository;
    }

    // Creates the origin remote for url.
    private void AddRemote(string url) => this.remote = this.repo.Remotes.Create("origin", url);

    // Fetch options with the progress callback.
    private GitFetchOptions Options() => new()
    {
        Callbacks = new RemoteCallbacks
        {
            transferProgress = _ =>
            {
                this.progressCalls++;
                this.stopRemote?.Stop();

                if (this.failProgress)
                {
                    throw new CancelledException();
                }
            }
        }
    };

    private Task FetchAsync(IEnumerable<string>? refSpecs = null) => this.remote!.FetchAsync(refSpecs, this.Options());

    // Asserts that a reference doesn't exist.
    private void AssertNoRef(string name) => Assert.False(this.repo.References.TryLookup(name, out _), $"{name} exists");

    // Asserts that a reference points at the given object id.
    private void AssertRefEquals(string name, string oid) =>
        Assert.Equal(GitObjectID.Parse(oid, this.repo.ObjectIdType), this.repo.References.Lookup(name).DirectTarget);

    [Fact]
    public async Task SelfContained()
    {
        this.InitDest();
        this.AddRemote(Fixture("bundle/testrepo.bundle"));

        await this.FetchAsync();

        this.AssertRefEquals("refs/remotes/origin/master", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        this.AssertRefEquals("refs/remotes/origin/br2", "a4a7dce85cf63874e984719f4fdd239f5145052f");

        // the transfer was reported
        Assert.True(this.progressCalls > 0);

        // A bundle fetch never makes the destination shallow.
        Assert.False(File.Exists(Path.Combine(this.repo.RepositoryPath!, "shallow")));
    }

    // The pack is thin, its commit deltas against the prerequisite
    [Fact]
    public async Task IncrementalWithPrerequisites()
    {
        this.OpenSandbox("testrepo.git");
        this.AddRemote(Fixture("bundle/incremental.bundle"));

        await this.FetchAsync();

        this.AssertRefEquals("refs/remotes/origin/master", "337b691ad579ebb288c6f0a8e066b4c0c9f3e7a4");
        this.repo.Objects.LookupCommit(GitObjectID.Parse("337b691ad579ebb288c6f0a8e066b4c0c9f3e7a4", GitObjectIDType.SHA1));
    }

    [Fact]
    public async Task MissingPrerequisiteFails()
    {
        this.InitDest();
        this.AddRemote(Fixture("bundle/incremental.bundle"));

        var e = await Assert.ThrowsAsync<GitBundleException>(() => this.FetchAsync());

        // the error names the object we needed
        Assert.Contains("a65fedf39aefe402d3bb6e24df4d4f5fe4547750", e.Message);

        // nothing was ingested and no reference moved
        Assert.Equal(0, this.progressCalls);
        this.AssertNoRef("refs/remotes/origin/master");
    }

    // When every wanted tip exists locally, nothing is asked of the
    // transport (and the prerequisites aren't checked)
    [Fact]
    public async Task NoPackFetchSkipsIngestion()
    {
        this.OpenSandbox("testrepo.git");
        this.AddRemote(Fixture("bundle/incremental.bundle"));

        await this.FetchAsync();
        Assert.True(this.progressCalls > 0);

        // Everything the bundle offers is now present locally.
        this.progressCalls = 0;
        await this.FetchAsync();

        Assert.Equal(0, this.progressCalls);
        this.AssertRefEquals("refs/remotes/origin/master", "337b691ad579ebb288c6f0a8e066b4c0c9f3e7a4");
    }

    [Fact]
    public async Task RejectsObjectFormatMismatch()
    {
        this.InitDest();
        this.AddRemote(Fixture("bundle/testrepo_256.bundle"));

        var e = await Assert.ThrowsAnyAsync<GitException>(() => this.FetchAsync());

        Assert.Contains("object ids", e.Message);
        Assert.Equal(0, this.progressCalls);
        this.AssertNoRef("refs/remotes/origin/master");
    }

    // Writes a bundle with an intact header but a truncated pack.
    private string WriteTruncatedBundle()
    {
        byte[] contents = File.ReadAllBytes(Fixture("bundle/testrepo.bundle"));
        int separator = contents.AsSpan().IndexOf("\n\n"u8);
        Assert.True(separator >= 0);

        int headerLength = separator + 2;
        Assert.True(contents.Length > headerLength + 64);

        string path = Path.Combine(this.SandboxPath, "truncated.bundle");
        File.WriteAllBytes(path, contents.AsSpan(0, headerLength + 64).ToArray());

        return path;
    }

    [Fact]
    public async Task TruncatedPackFailsWithoutUpdatingRefs()
    {
        this.InitDest();
        this.AddRemote(this.WriteTruncatedBundle());

        await Assert.ThrowsAnyAsync<Exception>(() => this.FetchAsync());

        this.AssertNoRef("refs/remotes/origin/master");
    }

    // Every pack object is ingested, yet only the chosen references get updated.
    [Fact]
    public async Task UpdatesOnlySelectedRefs()
    {
        this.InitDest();
        this.AddRemote(Fixture("bundle/testrepo.bundle"));

        await this.FetchAsync(["+refs/heads/br2:refs/remotes/origin/br2"]);

        this.AssertRefEquals("refs/remotes/origin/br2", "a4a7dce85cf63874e984719f4fdd239f5145052f");
        this.AssertNoRef("refs/remotes/origin/master");
    }

    [Fact]
    public async Task PropagatesCallbackCancellation()
    {
        this.InitDest();
        this.AddRemote(Fixture("bundle/testrepo.bundle"));
        this.failProgress = true;

        await Assert.ThrowsAsync<CancelledException>(() => this.FetchAsync());

        this.AssertNoRef("refs/remotes/origin/master");
    }

    // Stopping doesn't poison the transport, a new negotiation resets it
    [Fact]
    public async Task RetryAfterStop()
    {
        this.InitDest();
        this.AddRemote(Fixture("bundle/testrepo.bundle"));
        this.stopRemote = this.remote;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => this.FetchAsync());
        this.AssertNoRef("refs/remotes/origin/master");

        this.stopRemote = null;
        this.progressCalls = 0;
        await this.FetchAsync();

        Assert.True(this.progressCalls > 0);
        this.AssertRefEquals("refs/remotes/origin/master", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
    }

    [Fact]
    public async Task StopBeforeNegotiation()
    {
        this.InitDest();
        this.AddRemote(Fixture("bundle/testrepo.bundle"));

        await this.remote!.ConnectAsync(GitDirection.Fetch, new GitRemoteConnectOptions { Callbacks = this.Options().Callbacks });
        this.remote.Stop();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => this.FetchAsync());
        this.AssertNoRef("refs/remotes/origin/master");

        await this.FetchAsync();
        this.AssertRefEquals("refs/remotes/origin/master", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
    }

    [Fact]
    public async Task RejectsDepth()
    {
        this.InitDest();
        this.AddRemote(Fixture("bundle/testrepo.bundle"));

        var options = this.Options();
        options.Depth = 1;

        await Assert.ThrowsAsync<NotSupportedException>(() => this.remote!.FetchAsync(null, options));
        Assert.Equal(0, this.progressCalls);
        this.AssertNoRef("refs/remotes/origin/master");
    }

    [Fact]
    public async Task RejectsUnshallow()
    {
        this.InitDest();
        this.AddRemote(Fixture("bundle/testrepo.bundle"));

        var options = this.Options();
        options.Depth = GitFetchOptions.DepthUnshallow;

        await Assert.ThrowsAsync<NotSupportedException>(() => this.remote!.FetchAsync(null, options));
        this.AssertNoRef("refs/remotes/origin/master");
    }

    // A bundle has no shallow roots, so a successful download would
    // delete the destination's "shallow" file
    [Fact]
    public async Task RejectsShallowDestination()
    {
        this.OpenSandbox("shallow.git");

        // The fixture comes with an origin of its own.
        this.repo.Remotes.Delete("origin");
        this.AddRemote(Fixture("bundle/testrepo.bundle"));

        string shallow = Path.Combine(this.repo.RepositoryPath!, "shallow");
        byte[] before = File.ReadAllBytes(shallow);

        await Assert.ThrowsAsync<NotSupportedException>(() => this.FetchAsync());

        Assert.Equal(0, this.progressCalls);
        this.AssertNoRef("refs/remotes/origin/master");
        Assert.Equal(before, File.ReadAllBytes(shallow));
    }
}
