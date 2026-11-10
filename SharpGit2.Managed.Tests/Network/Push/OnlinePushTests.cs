using System.Text;

using SharpGit2.Managed.Remote;
using SharpGit2.Managed.Remote.Push;
using SharpGit2.Managed.Tests.Network.Online;
using SharpGit2.Managed.Tests.Network.Remote;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests.Network.Push;

/// <summary>
/// The online push tests against the Forgejo test server's push repository (<c>SHARPGIT2_TEST_PUSH_REPO</c>, by
/// default "push-target"; see <see cref="OnlineTestSettings"/>). The repository can start empty; every test first
/// points master at a placeholder commit and deletes everything else. Pushing needs the password, or a token with the
/// write:repository scope.
/// </summary>
[Trait("Category", OnlineTestSettings.Category)]
public class OnlinePushTests : PushTestsBase
{
    private string url = null!;

    protected override void SkipIfUnavailable()
    {
        this.url = OnlineTestSettings.RepoUrl(OnlineTestSettings.PushRepo);
        OnlineTestSettings.RequireUser();

        Assert.SkipWhen(OnlineTestSettings.Token == null && OnlineTestSettings.Password == null, "Neither SHARPGIT2_TEST_TOKEN nor SHARPGIT2_TEST_PASSWORD is set");
    }

    protected override string PrepareRemote() => this.url;

    protected override RemoteCallbacks CreateCallbacks()
    {
        return new RemoteCallbacks
        {
            credentials = request => request.Attempt == 1
                // The password first: a token needs the write:repository scope to push, and the fetch tests already
                // cover tokens
                ? new GitUserPassCredential(OnlineTestSettings.User!, OnlineTestSettings.Password ?? OnlineTestSettings.Token!)
                : null
        };
    }

    protected override async Task BeforeCleanupAsync(GitPushOptions options)
    {
        // Forgejo refuses to delete the default branch, so master has to stay. Point it at a commit that shares no history
        // with push_src, so the tests still have to send every object, as they would to an empty remote.
        var unrelated = this.WriteUnrelatedCommit();

        var master = this.remote!.EnumerateRemoteReferences().FirstOrDefault(head => head.Name == "refs/heads/master");

        if (master == null || master.Oid != unrelated)
        {
            await this.remote.UploadAsync([$"+{unrelated}:refs/heads/master"], options);
        }
    }

    /// <summary>
    /// A commit of the empty tree with a fixed date, so it is the same commit in every run.
    /// </summary>
    private GitObjectID WriteUnrelatedCommit()
    {
        var odb = this.Repository!.ObjectDatabase;

        var tree = new GitTree.Builder(this.Repository).Write();

        string commit = $"tree {tree}\n"
            + "author SharpGit2 Tests <tests@sharpgit2.invalid> 1700000000 +0000\n"
            + "committer SharpGit2 Tests <tests@sharpgit2.invalid> 1700000000 +0000\n\n"
            + "Placeholder master for the online push tests\n";

        return odb.Write(Encoding.UTF8.GetBytes(commit), GitObjectType.Commit);
    }
}
