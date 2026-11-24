using SharpGit2.Managed.Remote.Transport;
using SharpGit2.Managed.Tests.Network.Http;
using SharpGit2.Managed.Tests.Network.Remote;

namespace SharpGit2.Managed.Tests.Network.Clone;

/// <summary>
/// The online clone tests over smart HTTP, against an in-process <c>git http-backend</c>.
/// </summary>
public class HttpCloneTests : CloneOverHttpTestsBase
{
    private GitHttpBackendHandler handler = null!;

    protected override void SkipIfUnavailable()
    {
        Assert.SkipUnless(GitHttpBackendHandler.IsGitAvailable, "git is not installed");
    }

    protected override string RepoUrl => "http://git.test/testrepo.git";

    protected override string? EmptyRepoUrl => "http://git.test/empty.git";

    protected override string? Sha256RepoUrl => "http://git.test/testrepo_256.git";

    protected override void PrepareServer()
    {
        FileSystemCopy(Fixture("testrepo.git"), Path.Combine(this.Root, "testrepo.git"));
        FileSystemCopy(Fixture("testrepo_256.git"), Path.Combine(this.Root, "testrepo_256.git"));
        GitRepository.InitRepository(Path.Combine(this.Root, "empty.git"), true).Dispose();

        this.handler = new GitHttpBackendHandler(this.Root);
    }

    protected override RemoteCallbacks CreateCallbacks()
    {
        return new RemoteCallbacks
        {
            transport = (remote, _) => new GitSmartTransport(remote, owner => new GitSmartHttpSubTransport(owner, _ => this.handler), true)
        };
    }
}
