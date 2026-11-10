using System.Text;

using SharpGit2.Managed.Remote;
using SharpGit2.Managed.Remote.Push;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests.Network.Remote;

/// <summary>
/// Local pushes from an empty repository into a copy of testrepo.git.
/// </summary>
public class PushTests : SharpGit2RepositoryTestBase
{
    private readonly GitRepository target;
    private readonly GitRemote remote;

    public PushTests()
    {
        this.CreateSandbox(nameof(PushTests), null);

        string targetPath = Path.Combine(this.SandboxPath, "testrepo.git");
        FileSystemCopy(Fixture("testrepo.git"), targetPath);
        this.target = GitRepository.Open(targetPath, GitRepositoryOpenFlags.Bare);

        // The remote needs a repository to live in
        this.Repository = GitRepository.InitRepository(Path.Combine(this.SandboxPath, "dummy.git"), true);
        this.remote = this.Repository.Remotes.Create("origin", new Uri(targetPath).AbsoluteUri);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            this.remote.Dispose();
            this.target.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>
    /// Writes a commit by "Pusher Joe".
    /// </summary>
    internal static GitObjectID WriteCommit(GitRepository repository, in GitObjectID tree, string message)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        string text = $"tree {tree}\nauthor Pusher Joe <pjoe> {now} +0000\ncommitter Pusher Joe <pjoe> {now} +0000\n\n{message}";

        return repository.ObjectDatabase.Write(Encoding.UTF8.GetBytes(text), GitObjectType.Commit);
    }

    private GitPushOptions ExpectUpdate(GitPushUpdate expected)
    {
        return new GitPushOptions
        {
            Callbacks = new RemoteCallbacks
            {
                pushNegotiation = updates => Assert.Equal(expected, Assert.Single(updates))
            }
        };
    }

    [Fact]
    public async Task DeleteNotification()
    {
        var master = this.target.References.NameToId("refs/heads/master");

        var expected = new GitPushUpdate("", "refs/heads/master", master, new GitObjectID(GitObjectIDType.SHA1));

        await this.remote.PushAsync([":refs/heads/master"], this.ExpectUpdate(expected));

        Assert.False(this.target.References.TryLookup("refs/heads/master", out _));
    }

    /// <summary>
    /// Creates a commit of the (empty) index's tree.
    /// </summary>
    private GitObjectID CreateDummyCommit()
    {
        var tree = new GitTree.Builder(this.Repository!).Write();
        var commit = WriteCommit(this.Repository!, in tree, "Empty tree\n");

        this.Repository!.References.Create("refs/heads/empty-tree", in commit, true, "commit yo");

        return commit;
    }

    [Fact]
    public async Task CreateNotification()
    {
        var commit = this.CreateDummyCommit();

        var expected = new GitPushUpdate("refs/heads/empty-tree", "refs/heads/empty-tree", new GitObjectID(GitObjectIDType.SHA1), commit);

        await this.remote.PushAsync(["refs/heads/empty-tree"], this.ExpectUpdate(expected));

        Assert.True(this.target.References.TryLookup("refs/heads/empty-tree", out _));
    }

    [Fact]
    public async Task PushDifferentTagTypes()
    {
        // Creates one commit, one tree, one blob, and two lightweight tags: one for the commit, one for the blob
        var repo = this.Repository!;

        var blob = repo.ObjectDatabase.Write([], GitObjectType.Blob);

        var builder = new GitTree.Builder(repo);
        builder.Insert("README.md", in blob, GitFileMode.Blob);
        var tree = builder.Write();

        var commit = WriteCommit(repo, in tree, "Tree with tags\n");
        repo.References.Create("refs/heads/tree-with-tags", in commit, true, "commit yo");
        repo.References.Create("refs/tags/tagged-commit", in commit, true);
        repo.References.Create("refs/tags/tagged-blob", in blob, true);

        // Push tree
        await this.remote.PushAsync(["refs/heads/tree-with-tags"]);
        Assert.True(this.target.References.TryLookup("refs/heads/tree-with-tags", out _));

        // Push tagged commit
        await this.remote.PushAsync(["refs/tags/tagged-commit"]);
        Assert.Equal(commit, this.target.References.NameToId("refs/tags/tagged-commit"));

        // Push tagged blob
        await this.remote.PushAsync(["refs/tags/tagged-blob"]);
        Assert.Equal(blob, this.target.References.NameToId("refs/tags/tagged-blob"));
    }
}
