using System.Net;
using System.Net.Sockets;
using System.Text;

using SharpGit2.Managed.Remote;
using SharpGit2.Managed.Remote.Transport;
using SharpGit2.Managed.Tests.Network.Http;
using SharpGit2.Managed.Tests.RefTable;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests.Network.GitProtocol;

/// <summary>
/// The request that starts a git:// exchange.
/// </summary>
public sealed class GitProtocolRequestTests
{
    private static string Request(string command, string streamUrl) =>
        Encoding.UTF8.GetString(GitSmartGitSubTransport.GenerateRequest(command, streamUrl));

    [Fact]
    public void RequestIsAPacketLineWithThePathAndHost()
    {
        Assert.Equal("0032git-upload-pack /project.git\0host=example.com\0", Request("git-upload-pack", "example.com/project.git"));
    }

    // Like git, the "host=" parameter keeps the port.
    [Fact]
    public void HostKeepsThePort()
    {
        Assert.Equal("0034git-receive-pack /a/b.git\0host=example.com:1234\0", Request("git-receive-pack", "example.com:1234/a/b.git"));
        Assert.Equal("0027git-upload-pack /x\0host=[::1]:9418\0", Request("git-upload-pack", "[::1]:9418/x"));

        // A colon in the path isn't a port.
        Assert.Equal("002agit-upload-pack /a:b\0host=example.com\0", Request("git-upload-pack", "example.com/a:b"));
    }

    // "/~user/repo" asks for "~user/repo"
    [Fact]
    public void TildePathDropsTheLeadingSlash()
    {
        Assert.Equal("0034git-upload-pack ~user/repo.git\0host=example.com\0", Request("git-upload-pack", "example.com/~user/repo.git"));
    }

    [Fact]
    public void MalformedOrTooLongUrlsThrow()
    {
        Assert.Throws<GitNetException>(() => Request("git-upload-pack", "example.com"));
        Assert.Throws<GitNetException>(() => Request("git-upload-pack", "example.com/" + new string('a', 70000)));
    }
}

/// <summary>
/// Fetches, clones and pushes over git:// against a local <c>git daemon</c> (see <see cref="GitDaemon"/>).
/// </summary>
public sealed class GitProtocolTests : SharpGit2RepositoryTestBase
{
    private GitDaemon daemon = null!;
    private string serverPath = null!;

    private void Setup()
    {
        Assert.SkipUnless(GitHttpBackendHandler.IsGitAvailable, "git is not installed");

        this.CreateSandbox(nameof(GitProtocolTests), null);

        string served = Path.Combine(this.SandboxPath, "served");
        this.serverPath = Path.Combine(served, "testrepo.git");
        FileSystemCopy(Fixture("testrepo.git"), this.serverPath);

        // No background gc in the server while the sandbox is removed
        RunGit(this.serverPath, "config", "receive.autogc", "false");
        RunGit(this.serverPath, "config", "gc.auto", "0");

        this.daemon = GitDaemon.Start(served);
    }

    protected override void Dispose(bool disposing)
    {
        this.daemon?.Dispose();
        base.Dispose(disposing);
    }

    private static string RunGit(string directory, params string[] arguments)
    {
        var (exitCode, output, error) = ReftableTestHelpers.RunGit(directory, arguments);
        Assert.True(exitCode == 0, $"git {string.Join(' ', arguments)}: {output}{error}");

        return output;
    }

    private string Url => this.daemon.Url("testrepo.git");

    [Fact]
    public async Task ListsTheSameReferencesAsGit()
    {
        this.Setup();
        this.Repository = GitRepository.InitRepository(Path.Combine(this.SandboxPath, "client.git"), true);

        using var remote = GitRemote.CreateAnonymous(this.Repository, this.Url);
        await remote.ConnectAsync(GitDirection.Fetch);

        var ours = remote.EnumerateRemoteReferences().Select(h => $"{h.Oid}\t{h.Name}").ToList();
        remote.Disconnect();

        var theirs = RunGit(this.SandboxPath, "ls-remote", this.Url).Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();

        Assert.Equal(theirs, ours);
    }

    [Fact]
    public async Task ClonesAndFetches()
    {
        this.Setup();
        string clonePath = Path.Combine(this.SandboxPath, "clone.git");

        using (var clone = await GitRepository.CloneAsync(this.Url, clonePath, new GitCloneOptions { Bare = true }))
        {
            Assert.Equal(RunGit(this.serverPath, "rev-parse", "HEAD").Trim(), clone.GetHead()!.Peel(GitObjectType.Commit).Oid.ToString());
            Assert.Equal(this.Url, clone.Remotes.Lookup("origin").Url);
        }

        // A new commit on the server comes with the next fetch
        string newCommit = RunGit(this.serverPath, "-c", "user.name=Server", "-c", "user.email=server@example.com",
            "commit-tree", "-p", "HEAD", "-m", "on the server", "HEAD^{tree}").Trim();
        RunGit(this.serverPath, "update-ref", "refs/heads/served", newCommit);

        using var repo = GitRepository.Open(clonePath);
        using var origin = repo.Remotes.Lookup("origin");
        await origin.FetchAsync();

        Assert.Equal(newCommit, repo.References.Lookup("refs/remotes/origin/served").DirectTarget.ToString());
    }

    [Fact]
    public async Task Pushes()
    {
        this.Setup();
        string clonePath = Path.Combine(this.SandboxPath, "clone.git");
        using var repo = await GitRepository.CloneAsync(this.Url, clonePath, new GitCloneOptions { Bare = true });

        var head = (GitCommit)repo.GetHead()!.Peel(GitObjectType.Commit);
        var blob = repo.CreateBlob("pushed over git://\n"u8);
        var builder = new GitTree.Builder(repo, head.GetTree());
        builder.Insert("pushed.txt", in blob, GitFileMode.Blob);
        var tree = repo.Objects.LookupTree(builder.Write());

        var signature = new GitSignature("Pusher", "pusher@example.com", DateTimeOffset.FromUnixTimeSeconds(1700000000));
        var commit = repo.Commits.Create(signature, signature, "pushed\n", tree, head);
        repo.References.Create("refs/heads/pushed", in commit, false);

        using var origin = repo.Remotes.Lookup("origin");
        await origin.PushAsync(["refs/heads/pushed:refs/heads/pushed"]);

        Assert.Equal(commit.ToString(), RunGit(this.serverPath, "rev-parse", "refs/heads/pushed").Trim());
        Assert.Equal("pushed over git://\n", RunGit(this.serverPath, "cat-file", "-p", $"{commit}:pushed.txt"));
    }

    [Fact]
    public async Task MissingRepositoryFails()
    {
        this.Setup();
        this.Repository = GitRepository.InitRepository(Path.Combine(this.SandboxPath, "client.git"), true);

        using var remote = GitRemote.CreateAnonymous(this.Repository, this.daemon.Url("missing.git"));

        await Assert.ThrowsAnyAsync<GitException>(() => remote.ConnectAsync(GitDirection.Fetch));
    }

    [Fact]
    public async Task ClosedPortFails()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        this.CreateSandbox(nameof(GitProtocolTests), null);
        this.Repository = GitRepository.InitRepository(Path.Combine(this.SandboxPath, "client.git"), true);

        using var remote = GitRemote.CreateAnonymous(this.Repository, $"git://127.0.0.1:{port}/testrepo.git");

        var e = await Assert.ThrowsAsync<GitNetException>(() => remote.ConnectAsync(GitDirection.Fetch));
        Assert.Contains($"127.0.0.1:{port}", e.Message);
    }
}
