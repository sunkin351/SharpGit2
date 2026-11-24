using SharpGit2.Managed.Remote;
using SharpGit2.Managed.Tests.Network.Online;
using SharpGit2.Managed.Tests.Network.Remote;

namespace SharpGit2.Managed.Tests.Network.Clone;

/// <summary>
/// The online clone tests against the Forgejo test server (see <see cref="OnlineTestSettings"/>).
/// </summary>
[Trait("Category", OnlineTestSettings.Category)]
public class OnlineCloneTests : CloneOverHttpTestsBase
{
    private string repoUrl = null!;

    protected override void SkipIfUnavailable()
    {
        this.repoUrl = OnlineTestSettings.RepoUrl(OnlineTestSettings.PublicRepo);
    }

    protected override string RepoUrl => this.repoUrl;

    // The test server has no repository that is guaranteed to stay empty
    protected override string? EmptyRepoUrl => null;

    protected override string? Sha256RepoUrl => OnlineTestSettings.RepoUrl(OnlineTestSettings.Sha256Repo);

    [Fact]
    public async Task Credentials()
    {
        // Clones the private repository with the user's credentials.
        this.Setup();

        string url = OnlineTestSettings.RepoUrl(OnlineTestSettings.PrivateRepo);
        string secret = OnlineTestSettings.Token ?? OnlineTestSettings.RequirePassword();

        var callbacks = new RemoteCallbacks
        {
            credentials = request => request.Attempt == 1 ? new GitUserPassCredential(OnlineTestSettings.User!, secret) : null
        };

        this.Repository = await GitRepository.CloneAsync(url, this.Foo, this.Options(callbacks));

        Assert.True(this.Repository.References.TryLookup("refs/heads/master", out _));
    }
}
