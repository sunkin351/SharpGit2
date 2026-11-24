using System.Diagnostics;

using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Remote;
using SharpGit2.Managed.Remote.Push;
using SharpGit2.Managed.Remote.Transport;
using SharpGit2.Managed.Tests.Network.Remote;

namespace SharpGit2.Managed.Tests.Network.Http;

/// <summary>
/// Fetching and pushing over smart HTTP in both object formats, against an in-process <c>git http-backend</c>
/// serving repositories made with the git CLI. The clone tests shared with the Forgejo server are in
/// <see cref="Clone.CloneOverHttpTestsBase"/>.
/// </summary>
public class ObjectFormatHttpTests : SharpGit2RepositoryTestBase
{
    private GitHttpBackendHandler handler = null!;
    private string root = null!;

    private string Source => Path.Combine(this.root, "src");

    private string Server => Path.Combine(this.root, "srv.git");

    private string Clone => Path.Combine(this.root, "clone");

    private static void Git(string directory, string arguments) => GitOutput(directory, arguments);

    private static string GitOutput(string directory, string arguments)
    {
        var info = new ProcessStartInfo("git", $"-c user.name=Tester -c user.email=tester@example.com {arguments}")
        {
            WorkingDirectory = directory,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false
        };

        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEndAsync();
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();

        Assert.True(process.ExitCode == 0, $"git {arguments} failed: {error}");
        return output.Result.Trim();
    }

    /// <summary>
    /// Makes a server repository with one commit and an annotated tag, plus an empty one, in <paramref name="format"/>.
    /// </summary>
    private void Setup(string format)
    {
        Assert.SkipUnless(GitHttpBackendHandler.IsGitAvailable, "git is not installed");

        this.CreateSandbox(nameof(ObjectFormatHttpTests), null);
        this.root = this.SandboxPath;

        Directory.CreateDirectory(this.Source);
        Git(this.Source, $"init -q -b master --object-format={format}");
        this.CommitOnServer("a.txt", "one");
        Git(this.Source, "tag -a v1 -m tag");
        Git(this.root, "clone -q --bare src srv.git");
        Git(this.root, $"init -q --bare --object-format={format} empty.git");

        this.handler = new GitHttpBackendHandler(this.root);
        this.handler.GitConfig["http.receivepack"] = "true";
    }

    /// <summary>
    /// Adds a commit to the server's master.
    /// </summary>
    private void CommitOnServer(string file, string message)
    {
        File.WriteAllText(Path.Combine(this.Source, file), message + "\n");
        Git(this.Source, $"add {file}");
        Git(this.Source, $"commit -q -m {message}");

        if (Directory.Exists(this.Server))
        {
            Git(this.Source, "push -q ../srv.git master");
        }
    }

    private RemoteCallbacks Callbacks() => new()
    {
        transport = (remote, _) => new GitSmartTransport(remote, owner => new GitSmartHttpSubTransport(owner, _ => this.handler), true)
    };

    private GitCloneOptions CloneOptions(int depth = 0) => new()
    {
        CheckoutOptions = new GitCheckoutOptions(),
        FetchOptions = new GitFetchOptions { Callbacks = this.Callbacks(), Depth = depth }
    };

    private static GitObjectIDType IdType(string format) => format == "sha256" ? GitObjectIDType.SHA256 : GitObjectIDType.SHA1;

    [Theory]
    [InlineData("sha1")]
    [InlineData("sha256")]
    public async Task CloneTakesTheServersObjectFormat(string format)
    {
        this.Setup(format);

        this.Repository = await GitRepository.CloneAsync("http://git.test/srv.git", this.Clone, this.CloneOptions());

        Assert.Equal(IdType(format), this.Repository.ObjectIdType);
        Assert.True(File.Exists(Path.Combine(this.Clone, "a.txt")));
        Assert.True(this.Repository.References.TryLookup("refs/tags/v1", out _));
    }

    [Theory]
    [InlineData("sha1")]
    [InlineData("sha256")]
    public async Task CloneEmpty(string format)
    {
        this.Setup(format);

        this.Repository = await GitRepository.CloneAsync("http://git.test/empty.git", this.Clone, this.CloneOptions());

        Assert.Equal(IdType(format), this.Repository.ObjectIdType);
        Assert.True(this.Repository.IsEmpty());
    }

    [Theory]
    [InlineData("sha1")]
    [InlineData("sha256")]
    public async Task FetchNegotiatesWithLocalCommits(string format)
    {
        this.Setup(format);

        this.Repository = await GitRepository.CloneAsync("http://git.test/srv.git", this.Clone, this.CloneOptions());

        // The fetch sends "have" lines for the cloned commit and reads the server's ACKs
        this.CommitOnServer("b.txt", "two");

        using var origin = this.Repository.Remotes.Lookup("origin");
        await origin.FetchAsync(null, new GitFetchOptions { Callbacks = this.Callbacks() });

        var fetched = this.Repository.References.NameToId("refs/remotes/origin/master");
        Assert.Equal(GitOutput(this.Server, "rev-parse master"), fetched.ToString());
        Assert.True(this.Repository.ObjectDatabase.Exists(in fetched));
    }

    [Theory]
    [InlineData("sha1")]
    [InlineData("sha256")]
    public async Task Push(string format)
    {
        this.Setup(format);

        this.Repository = await GitRepository.CloneAsync("http://git.test/srv.git", this.Clone, this.CloneOptions());

        var tree = GitRevParse.RevParseSingle(this.Repository, "HEAD^{tree}").Oid;
        var commit = PushTests.WriteCommit(this.Repository, in tree, "pushed\n");
        this.Repository.References.Create("refs/heads/pushed", in commit, true);

        using var origin = this.Repository.Remotes.Lookup("origin");
        await origin.PushAsync(["refs/heads/pushed"], new GitPushOptions { Callbacks = this.Callbacks() });

        var status = Assert.Single(origin.LastPush!.Status);
        Assert.True(status.Accepted, status.Message);

        Git(this.Server, $"rev-parse --verify --quiet {commit}^{{commit}}");
        Git(this.Server, "fsck --strict --no-dangling");
    }

    [Theory]
    [InlineData("sha1")]
    [InlineData("sha256")]
    public async Task FetchIntoShallowClone(string format)
    {
        this.Setup(format);
        this.CommitOnServer("b.txt", "two");

        this.Repository = await GitRepository.CloneAsync("http://git.test/srv.git", this.Clone, this.CloneOptions(depth: 1));
        Assert.True(this.Repository.IsShallow());

        // Without a depth, the fetch still sends the shallow roots and gets a pack that relies on them
        this.CommitOnServer("c.txt", "three");

        using var origin = this.Repository.Remotes.Lookup("origin");
        await origin.FetchAsync(null, new GitFetchOptions { Callbacks = this.Callbacks() });

        Assert.True(this.Repository.IsShallow());
        var fetched = this.Repository.References.NameToId("refs/remotes/origin/master");
        Assert.Equal(GitOutput(this.Server, "rev-parse master"), fetched.ToString());
        Assert.True(this.Repository.ObjectDatabase.Exists(in fetched));
    }
}
