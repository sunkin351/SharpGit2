using Mono.Unix.Native;

using SharpGit2.Managed.Remote;

namespace SharpGit2.Managed.Tests.Network.Bundle;

/// <summary>
/// Bundles as remote URLs. The tests name files by absolute path in the sandbox, which transport selection
/// handles like any other path.
/// </summary>
public sealed class BundleRemoteTests : SharpGit2RepositoryTestBase
{
    private readonly GitRepository repo;

    public BundleRemoteTests()
    {
        this.CreateSandbox(nameof(BundleRemoteTests), null);
        this.repo = GitRepository.InitRepository(Path.Combine(this.SandboxPath, "bundle-dest.git"), true);
        this.Repository = this.repo;
    }

    private string Sandboxed(string name) => Path.Combine(this.SandboxPath, name);

    // Copies a fixture into the sandbox and returns its path.
    private string CopyFixture(string fixture, string to)
    {
        string path = this.Sandboxed(to);
        File.Copy(Fixture(fixture), path);
        return path;
    }

    // Creates a remote for url and connects it.
    private async Task<GitRemote> ConnectTo(string url)
    {
        var remote = GitRemote.CreateAnonymous(this.repo, url);
        await remote.ConnectAsync(GitDirection.Fetch);
        return remote;
    }

    // Asserts the bundle transport: it can serve the tips it advertises, but no other object.
    private static void AssertIsBundleTransport(GitRemote remote) => Assert.Equal(GitRemoteCapabilities.TipOID, remote.Capabilities);

    [Fact]
    public async Task SelectsBundleByContent()
    {
        // Only the contents matter, not the extension.
        using (var remote = await this.ConnectTo(this.CopyFixture("bundle/testrepo.bundle", "noextension")))
        {
            AssertIsBundleTransport(remote);
            Assert.NotEmpty(remote.EnumerateRemoteReferences());
        }

        using (var remote = await this.ConnectTo(this.CopyFixture("bundle/testrepo.bundle", "arbitrary.txt")))
        {
            AssertIsBundleTransport(remote);
        }
    }

    [Fact]
    public async Task SelectsBundleByAbsolutePath()
    {
        using var remote = await this.ConnectTo(Fixture("bundle/testrepo.bundle"));
        AssertIsBundleTransport(remote);
    }

    [Fact]
    public async Task LeavesDirectoriesToTheLocalTransport()
    {
        string path = this.Sandboxed("testrepo.git");
        FileSystemCopy(Fixture("testrepo.git"), path);

        using var remote = await this.ConnectTo(path);
        Assert.True(remote.Capabilities.HasFlag(GitRemoteCapabilities.ReachableOid));
    }

    // Asserts that the URL is not supported by any transport.
    private async Task AssertUnsupportedUrl(string url)
    {
        using var remote = GitRemote.CreateAnonymous(this.repo, url);

        var e = await Assert.ThrowsAsync<GitNetException>(() => remote.ConnectAsync(GitDirection.Fetch));
        Assert.Contains("unsupported URL", e.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public Task NonexistentPathIsUnsupported() => this.AssertUnsupportedUrl(this.Sandboxed("does-not-exist-at-all"));

    [Fact]
    public Task ArbitraryFileIsNotABundle()
    {
        File.WriteAllText(this.Sandboxed("arbitrary.txt"), "just some text\nand more of it\n");
        return this.AssertUnsupportedUrl(this.Sandboxed("arbitrary.txt"));
    }

    [Fact]
    public Task MalformedHeaderIsNotABundle()
    {
        File.WriteAllText(this.Sandboxed("arbitrary.txt"), "# v2 git bundle\nthis is not a reference line\n\n");
        return this.AssertUnsupportedUrl(this.Sandboxed("arbitrary.txt"));
    }

    // Asserts that a bundle which can't be used still selects the bundle transport, so connecting can say why.
    private async Task AssertUnsupportedBundle(string contents, string expected)
    {
        File.WriteAllText(this.Sandboxed("copied.bundle"), contents);
        using var remote = GitRemote.CreateAnonymous(this.repo, this.Sandboxed("copied.bundle"));

        var e = await Assert.ThrowsAsync<NotSupportedException>(() => remote.ConnectAsync(GitDirection.Fetch));
        Assert.Contains(expected, e.Message);
    }

    [Fact]
    public Task FilteredBundleReportsItsError() => this.AssertUnsupportedBundle(
        "# v3 git bundle\n@filter=blob:none\na65fedf39aefe402d3bb6e24df4d4f5fe4547750 refs/heads/master\n\n",
        "filtered bundles");

    [Fact]
    public Task UnknownCapabilityReportsItsError() => this.AssertUnsupportedBundle(
        "# v3 git bundle\n@nonsense\na65fedf39aefe402d3bb6e24df4d4f5fe4547750 refs/heads/master\n\n",
        "unsupported bundle capability");

    // An operational failure isn't cleared as a format miss
    [FactOnUnix]
    public async Task ReadFailurePropagates()
    {
        Assert.SkipWhen(Syscall.geteuid() == 0, "root can read any file");

        string path = this.CopyFixture("bundle/testrepo.bundle", "unreadable.bundle");
        File.SetUnixFileMode(path, UnixFileMode.None);

        try
        {
            using var remote = GitRemote.CreateAnonymous(this.repo, path);

            var e = await Assert.ThrowsAsync<GitOSException>(() => remote.ConnectAsync(GitDirection.Fetch));
            Assert.DoesNotContain("unsupported URL", e.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    // On Unix any colon selects SSH first
    [FactOnUnix]
    public async Task DistinguishesScpStylePaths()
    {
        string path = this.CopyFixture("bundle/testrepo.bundle", "host:like.bundle");

        using (var remote = GitRemote.CreateAnonymous(this.repo, path))
        {
            await Assert.ThrowsAnyAsync<Exception>(() => remote.ConnectAsync(GitDirection.Fetch));
        }

        // On Unix, an SSH host made of one character is not treated as a Windows drive letter.
        Directory.CreateDirectory(this.Sandboxed("b:"));
        path = this.CopyFixture("bundle/testrepo.bundle", "b:/like.bundle");

        using (var remote = GitRemote.CreateAnonymous(this.repo, path))
        {
            await Assert.ThrowsAnyAsync<Exception>(() => remote.ConnectAsync(GitDirection.Fetch));
        }
    }

    [Fact]
    public async Task AdvertisesAllRefsWithHeadFirst()
    {
        using var remote = await this.ConnectTo(Fixture("bundle/testrepo.bundle"));
        var refs = remote.EnumerateRemoteReferences().ToList();

        // The fixture records HEAD last, but advertises it first.
        Assert.True(refs.Count > 1);
        Assert.Equal("HEAD", refs[0].Name);
        Assert.Equal("refs/blobs/annotated_tag_to_blob", refs[1].Name);
        Assert.Equal("refs/heads/br2", refs[2].Name);

        // the bundle format carries no symref information
        Assert.All(refs, r => Assert.Null(r.SymRefTarget));
    }

    [Fact]
    public async Task DoesNotSynthesizeHead()
    {
        using var remote = await this.ConnectTo(Fixture("bundle/nohead.bundle"));

        var only = Assert.Single(remote.EnumerateRemoteReferences());
        Assert.NotEqual("HEAD", only.Name);
    }

    // Both master and not-good (under refs/heads) carry HEAD's id, and the initial branch wins.
    [Fact]
    public async Task DefaultBranchPrefersInitialBranch()
    {
        using var remote = await this.ConnectTo(Fixture("bundle/testrepo.bundle"));

        Assert.Equal("refs/heads/master", remote.GetDefaultBranch());
    }

    [Fact]
    public async Task DefaultBranchAbsentWithoutHead()
    {
        using var remote = await this.ConnectTo(Fixture("bundle/nohead.bundle"));

        Assert.Null(remote.GetDefaultBranch());
    }

    [Fact]
    public async Task RefsRemainAvailableAfterDisconnect()
    {
        using var remote = await this.ConnectTo(Fixture("bundle/testrepo.bundle"));
        int connectedCount = remote.EnumerateRemoteReferences().Count();

        remote.Disconnect();

        var refs = remote.EnumerateRemoteReferences().ToList();
        Assert.Equal(connectedCount, refs.Count);
        Assert.Equal("HEAD", refs[0].Name);
    }

    [Fact]
    public async Task ReportsSha256ObjectType()
    {
        using var remote = await this.ConnectTo(Fixture("bundle/testrepo_256.bundle"));

        Assert.Equal(GitObjectIDType.SHA256, remote.ObjectIdType);
    }

    [Fact]
    public async Task RejectsPush()
    {
        using var remote = GitRemote.CreateAnonymous(this.repo, Fixture("bundle/testrepo.bundle"));

        await Assert.ThrowsAsync<NotSupportedException>(() => remote.ConnectAsync(GitDirection.Push));
    }
}
