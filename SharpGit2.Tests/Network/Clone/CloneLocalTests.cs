using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Remote;

namespace SharpGit2.Managed.Tests.Network.Clone;

/// <summary>
/// Local clones: file:// and local path URLs, hardlinks and UNC paths. The UNC path tests are Windows only, so
/// they skip on other systems.
/// </summary>
public class CloneLocalTests : SharpGit2RepositoryTestBase
{
    public CloneLocalTests()
    {
        this.CreateSandbox(nameof(CloneLocalTests), null);
    }

    private static string FileUrl(string host, string path)
    {
        path = path.Replace('\\', '/');

        if (path.StartsWith('/'))
        {
            path = path[1..];
        }

        return $"file://{host}/{path}";
    }

    [Fact]
    public void ShouldCloneLocal()
    {
        // A fixture path is used because the clone needs an existing source.
        string path = Fixture("testrepo.git");

        void AssertLocal(string url, bool auto, bool local, bool noLinks, bool noLocal)
        {
            Assert.Equal(auto, GitRepository.ShouldCloneLocal(url, GitCloneLocal.Auto));
            Assert.Equal(local, GitRepository.ShouldCloneLocal(url, GitCloneLocal.Local));
            Assert.Equal(noLinks, GitRepository.ShouldCloneLocal(url, GitCloneLocal.LocalNoLinks));
            Assert.Equal(noLocal, GitRepository.ShouldCloneLocal(url, GitCloneLocal.NoLocal));
        }

        // Empty host
        AssertLocal(FileUrl("", path), false, true, true, false);

        // localhost is special
        AssertLocal(FileUrl("localhost", path), false, true, true, false);

        // A remote host
        AssertLocal(FileUrl("other-host.mycompany.com", path), false, false, false, false);

        // file:/// URLs are percent-decoded: .git is written as %2e%67%69%74.
        string encoded = FileUrl("", path);
        encoded = encoded[..^4] + "%2e%67%69%74";
        AssertLocal(encoded, false, true, true, false);

        // A local path on disk
        AssertLocal(path, true, true, true, false);
    }

    private static ulong LinkCount(GitRepository repo)
    {
        string loose = Path.Combine(repo.RepositoryPath!, "objects", "08", "b041783f40edfe12bb406c9c9a8a040177c125");

        Assert.True(FileSystemHelpers.p_stat(loose, out var stat));

        return stat.st_nlink;
    }

    [FactOnUnix]
    public async Task Hardlinks()
    {
        // The first clone copies the objects, since the temp directory is often on another filesystem and can't be linked.
        // Copying also keeps the link count under the test's control.
        var options = new GitCloneOptions { Bare = true, Local = GitCloneLocal.LocalNoLinks };
        string clone = Path.Combine(this.SandboxPath, "clone.git");
        (await GitRepository.CloneAsync(Fixture("testrepo.git"), clone, options)).Dispose();

        // This second clone is on the same filesystem, so it can hardlink.
        options.Local = GitCloneLocal.Local;
        using (var repo = await GitRepository.CloneAsync(new Uri(clone).AbsoluteUri, Path.Combine(this.SandboxPath, "clone2.git"), options))
        {
            Assert.Equal(2UL, LinkCount(repo));
        }

        options.Local = GitCloneLocal.LocalNoLinks;
        using (var repo = await GitRepository.CloneAsync(new Uri(clone).AbsoluteUri, Path.Combine(this.SandboxPath, "clone3.git"), options))
        {
            Assert.Equal(1UL, LinkCount(repo));
        }

        // This one should automatically use links. Checkout isn't implemented yet, so the clone is bare, with the
        // default (Auto) local mode.
        using (var repo = await GitRepository.CloneAsync(clone, Path.Combine(this.SandboxPath, "clone4.git"), new GitCloneOptions { Bare = true }))
        {
            Assert.Equal(3UL, LinkCount(repo));
        }
    }

    [Fact]
    public async Task ShallowFails()
    {
        var options = new GitCloneOptions { FetchOptions = new GitFetchOptions { Depth = 4 } };

        await Assert.ThrowsAsync<NotSupportedException>(() =>
            GitRepository.CloneAsync(Fixture("testrepo.git"), Path.Combine(this.SandboxPath, "clone.git"), options));
    }

    // The SHA-256 object format is propagated in each local clone mode.
    [Theory]
    [InlineData(GitCloneLocal.NoLocal)] // file:// URL + NoLocal -> remote code path
    [InlineData(GitCloneLocal.Local)] // file:// URL + Local -> local code path with hardlinks
    [InlineData(GitCloneLocal.LocalNoLinks)] // file:// URL + LocalNoLinks -> local code path with copy
    public async Task Sha256ObjectFormatIsPropagated(GitCloneLocal local)
    {
        var options = new GitCloneOptions { Bare = true, Local = local };

        using var repo = await GitRepository.CloneAsync(new Uri(Fixture("testrepo_256.git")).AbsoluteUri, Path.Combine(this.SandboxPath, "clone.git"), options);

        Assert.Equal(GitObjectIDType.SHA256, repo.ObjectIdType);
    }

    // Git-style UNC path: //host/C$/path
    private static string GitStyleUncPath(string host, string path)
    {
        path = path.Replace('\\', '/').TrimStart('/');

        if (path.Length > 2 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '/')
        {
            path = $"{path[0]}$/{path[3..]}";
        }

        return $"//{host}/{path}";
    }

    // UNC path: \\host\C$\path
    private static string UncPath(string host, string path) => GitStyleUncPath(host, path).Replace('/', '\\');

    private async Task AssertUncCloneUrl(string url, string expected)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("UNC paths are Windows only");
        }

        using var repo = await GitRepository.CloneAsync(url, Path.Combine(this.SandboxPath, "clone.git"), new GitCloneOptions());

        Assert.Equal(expected, repo.Remotes.Lookup("origin").Url);
    }

    [Fact]
    public Task StandardUncPathsAreWrittenGitStyle()
    {
        string path = Path.GetFullPath(Fixture("testrepo.git"));

        return this.AssertUncCloneUrl(UncPath("localhost", path), GitStyleUncPath("localhost", path));
    }

    [Fact]
    public Task GitStyleUncPaths()
    {
        string path = Path.GetFullPath(Fixture("testrepo.git"));

        return this.AssertUncCloneUrl(GitStyleUncPath("localhost", path), GitStyleUncPath("localhost", path));
    }
}
