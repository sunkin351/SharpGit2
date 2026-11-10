using SharpGit2.Managed.Remote;
using SharpGit2.Managed.Remote.Transport;
using SharpGit2.Managed.Tests.Network.Remote;

namespace SharpGit2.Managed.Tests.Network.Clone;

/// <summary>
/// Cloning through a custom transport.
/// </summary>
public class CloneTransportTests : SharpGit2RepositoryTestBase
{
    [Fact]
    public async Task CustomTransport()
    {
        this.CreateSandbox(nameof(CloneTransportTests), null);

        bool customTransportUsed = false;

        var options = new GitCloneOptions
        {
            // Checkout is not implemented yet, so this clone doesn't check out.
            CheckoutOptions = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.None },
            RemoteCreate = (repo, name, url) => repo.Remotes.Create(name, url),
            FetchOptions = new GitFetchOptions
            {
                Callbacks = new RemoteCallbacks
                {
                    transport = (remote, _) =>
                    {
                        customTransportUsed = true;
                        return GitTransport.CreateLocal(remote);
                    }
                }
            }
        };

        using var repo = await GitRepository.CloneAsync(Fixture("testrepo.git"), Path.Combine(this.SandboxPath, "custom_transport.git"), options);

        Assert.True(customTransportUsed);
    }
}
