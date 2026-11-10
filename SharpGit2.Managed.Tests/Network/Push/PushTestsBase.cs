using System.Text;

using SharpGit2.Managed.RefSpec;
using SharpGit2.Managed.Remote;
using SharpGit2.Managed.Remote.Push;
using SharpGit2.Managed.Tests.Network.Remote;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests.Network.Push;

/// <summary>
/// Push tests: pushes the branches and tags of the push_src fixture to a remote, and checks the server's report, the
/// remote's references, the remote-tracking branches and the update callbacks. The subclasses run it against a local
/// bare repository, <c>git http-backend</c> and the Forgejo test server.
/// </summary>
public abstract class PushTestsBase : SharpGit2RepositoryTestBase
{
    // The push_src history, as git log --format=oneline --decorate --graph shows it:
    // *-.   951bbbb90e2259a4c8950db78946784fb53fcbce (HEAD, b6) merge b3, b4, and b5 to b6
    // |\ \
    // | | * fa38b91f199934685819bea316186d8b008c52a2 (b5) added submodule named 'submodule' pointing to '../testrepo.git'
    // | * | 27b7ce66243eb1403862d05f958c002312df173d (b4) edited fold\b.txt
    // | |/
    // * | d9b63a88223d8367516f50bd131a5f7349b7f3e4 (b3) edited a.txt
    // |/
    // * a78705c3b2725f931d3ee05348d83cc26700f247 (b2, b1) added fold and fold/b.txt
    // * 5c0bb3d1b9449d1cc69d7519fd05166f01840915 added a.txt
    protected static readonly GitObjectID OidB6 = GitObjectID.Parse("951bbbb90e2259a4c8950db78946784fb53fcbce");
    protected static readonly GitObjectID OidB5 = GitObjectID.Parse("fa38b91f199934685819bea316186d8b008c52a2");
    protected static readonly GitObjectID OidB4 = GitObjectID.Parse("27b7ce66243eb1403862d05f958c002312df173d");
    protected static readonly GitObjectID OidB3 = GitObjectID.Parse("d9b63a88223d8367516f50bd131a5f7349b7f3e4");
    protected static readonly GitObjectID OidB2 = GitObjectID.Parse("a78705c3b2725f931d3ee05348d83cc26700f247");
    protected static readonly GitObjectID OidB1 = GitObjectID.Parse("a78705c3b2725f931d3ee05348d83cc26700f247");

    protected static readonly GitObjectID TagCommit = GitObjectID.Parse("805c54522e614f29f70d2413a0470247d8b424ac");
    protected static readonly GitObjectID TagTree = GitObjectID.Parse("ff83aa4c5e5d28e3bcba2f5c6e2adc61286a4e5e");
    protected static readonly GitObjectID TagBlob = GitObjectID.Parse("b483ae7ba66decee9aee971f501221dea84b1498");
    protected static readonly GitObjectID TagLightweight = GitObjectID.Parse("951bbbb90e2259a4c8950db78946784fb53fcbce");
    protected static readonly GitObjectID TagTag = GitObjectID.Parse("eea4f2705eeec2db3813f2430829afce99cd00b5");

    private static readonly GitObjectID NotesCommit = GitObjectID.Parse("8cb9ff293254500858cfb7e507cd8a203042a2e3");

    private readonly List<(string Name, GitObjectID OldId, GitObjectID NewId)> updatedTips = [];
    private readonly List<(string Reference, string? Message)> statuses = [];
    private int packProgressCalls, transferProgressCalls;
    private string? sandboxRoot;

    protected GitRemote? remote;

    /// <summary>
    /// The directory that holds the push_src sandbox; subclasses put their server repositories here.
    /// </summary>
    protected string SandboxRoot => this.sandboxRoot!;

    /// <summary>
    /// Skips the test when the server is not available.
    /// </summary>
    protected virtual void SkipIfUnavailable()
    {
    }

    /// <summary>
    /// Prepares the server (e.g. creates an empty repository) and returns the URL to push to.
    /// </summary>
    protected abstract string PrepareRemote();

    /// <summary>
    /// The callbacks for every operation; subclasses add a transport or credentials.
    /// </summary>
    protected virtual RemoteCallbacks CreateCallbacks() => new();

    /// <summary>
    /// Whether the server records the push options it receives (see <see cref="ReadPushOptions"/>).
    /// </summary>
    protected virtual bool RecordsPushOptions => false;

    /// <summary>
    /// The push options the server received in the last push, concatenated.
    /// </summary>
    protected virtual string ReadPushOptions() => throw new NotSupportedException();

    /// <summary>
    /// Runs before the cleanup of previously pushed references; the remote is connected for pushing.
    /// </summary>
    protected virtual Task BeforeCleanupAsync(GitPushOptions options) => Task.CompletedTask;

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            this.remote?.Dispose();
            this.remote = null;
        }

        base.Dispose(disposing);

        if (this.sandboxRoot != null && Directory.Exists(this.sandboxRoot))
        {
            Directory.Delete(this.sandboxRoot, true);
        }
    }

    /// <summary>
    /// The callbacks that record what happens.
    /// </summary>
    private RemoteCallbacks RecordCallbacks()
    {
        var callbacks = this.CreateCallbacks();

        callbacks.updateReference = (string name, in GitObjectID oldId, in GitObjectID newId, GitRefSpec? _) =>
            this.updatedTips.Add((name, oldId, newId));

        return callbacks;
    }

    /// <summary>
    /// Prepares the remote and the local repository for a push test.
    /// </summary>
    protected async Task Setup()
    {
        this.SkipIfUnavailable();

        this.CreateSandbox(this.GetType().Name, null);
        this.sandboxRoot = this.SandboxPath;

        this.InitSandbox("push_src");
        this.Repository.SetIdentity("Random J. Hacker", "foo@example.com");

        string url = this.PrepareRemote();

        this.remote = this.Repository.Remotes.Create("test", url);

        var callbacks = this.RecordCallbacks();
        await this.remote.ConnectAsync(GitDirection.Push, new GitRemoteConnectOptions { Callbacks = callbacks });

        var pushOptions = new GitPushOptions { Callbacks = callbacks };
        await this.BeforeCleanupAsync(pushOptions);

        // Deletes the branches pushed by earlier tests. This fails if receive.denyDeletes is set on the remote.
        var deleteSpecs = CreateDeletionRefSpecs(this.remote.EnumerateRemoteReferences());

        if (deleteSpecs.Count > 0)
        {
            await this.remote.UploadAsync(deleteSpecs, pushOptions);
        }

        this.remote.Disconnect();

        // With everything deleted, fetch from the remote.
        await this.remote.FetchAsync(options: new GitFetchOptions { Callbacks = callbacks });

        this.ClearRecordedData();
    }

    /// <summary>
    /// Clears the recorded callback data.
    /// </summary>
    private void ClearRecordedData()
    {
        this.updatedTips.Clear();
        this.statuses.Clear();
        this.packProgressCalls = 0;
        this.transferProgressCalls = 0;
    }

    /// <summary>
    /// Creates a deletion refspec for every branch except master.
    /// </summary>
    private static List<string> CreateDeletionRefSpecs(IEnumerable<GitRemoteHead> heads)
    {
        var specs = new List<string>();

        foreach (var head in heads)
        {
            // Ignore malformed ref names, which also skips peeled tags such as tag^{}.
            if (!GitReference.IsReferenceNameValid(head.Name))
            {
                break;
            }

            // Creates a refspec that deletes a branch on the remote.
            if (head.Name != "refs/heads/master")
            {
                specs.Add(":" + head.Name);
            }
        }

        return specs;
    }

    private sealed class PushCancelledException : Exception;

    /// <summary>
    /// Pushes, then lists the remote's refs again to confirm the outcome.
    /// </summary>
    /// <param name="refSpecs">The refspecs to push, or null/empty for the configured ones.</param>
    /// <param name="expectedStatuses">The expected report; a null message only checks for success.</param>
    /// <param name="expectedRefs">The expected references on the remote after the push, master excluded.</param>
    /// <param name="expectedException">The exception the push should fail with, or null.</param>
    /// <param name="checkProgress">Check that the progress callbacks were called.</param>
    /// <param name="checkUpdateTips">Check the update callbacks for the remote-tracking branches.</param>
    /// <param name="cancelInTransfer">Throw from the transfer progress callback.</param>
    /// <param name="pushOptions">The push options to send.</param>
    protected async Task DoPush(
        string[]? refSpecs,
        (string Reference, bool Success)[] expectedStatuses,
        (string Name, GitObjectID Id)[] expectedRefs,
        Type? expectedException = null,
        bool checkProgress = false,
        bool checkUpdateTips = false,
        bool cancelInTransfer = false,
        string[]? pushOptions = null)
    {
        var callbacks = this.RecordCallbacks();

        // The progress counts add up until ClearRecordedData.

        callbacks.packProgress = (_, _, _) => this.packProgressCalls++;
        callbacks.pushTransferProgress = (_, _, _) =>
        {
            if (cancelInTransfer)
            {
                throw new PushCancelledException();
            }

            this.transferProgressCalls++;
        };
        callbacks.pushUpdateReference = (reference, message) => this.statuses.Add((reference, message));

        var options = new GitPushOptions
        {
            // Let the number of threads be detected automatically.
            PackBuilderParallelism = 0,
            Callbacks = callbacks,
            RemotePushOptions = pushOptions == null ? default : [.. pushOptions]
        };

        var push = this.remote!.PushAsync(refSpecs, options);

        if (expectedException != null)
        {
            var thrown = await Assert.ThrowsAnyAsync<Exception>(() => push);
            Assert.IsType(expectedException, thrown);
        }
        else
        {
            await push;
        }

        if (checkProgress && expectedException == null)
        {
            Assert.True(this.packProgressCalls > 0);
            Assert.True(this.transferProgressCalls > 0);
        }

        this.VerifyPushStatus(expectedStatuses);
        this.VerifyRefs(expectedRefs);
        this.VerifyTrackingBranches(expectedRefs);

        if (checkUpdateTips)
        {
            this.VerifyUpdateTipsCallback(expectedRefs);
        }
    }

    /// <summary>
    /// Checks the push status report against the expected statuses.
    /// </summary>
    private void VerifyPushStatus((string Reference, bool Success)[] expected)
    {
        var actual = this.statuses.ToList();
        this.statuses.Clear();

        string Describe() =>
            $"Expected and actual push statuses differ:\nEXPECTED:\n{string.Join("\n", expected.Select(e => $"{e.Reference}: {(e.Success ? "success" : "failed")}"))}"
            + $"\n\nACTUAL:\n{string.Join("\n", actual.Select(a => $"{a.Reference}: {a.Message ?? "success"}"))}";

        Assert.True(expected.Length == actual.Count, Describe());

        for (int i = 0; i < expected.Length; i++)
        {
            Assert.True(expected[i].Reference == actual[i].Reference && expected[i].Success == (actual[i].Message == null), Describe());
        }
    }

    /// <summary>
    /// Checks the references on the remote. Whether "master" is present on the other end is not checked.
    /// </summary>
    private void VerifyRefs((string Name, GitObjectID Id)[] expected)
    {
        var actual = this.remote!.EnumerateRemoteReferences()
            .Where(head => head.Name != "refs/heads/master")
            .Select(head => (head.Name, head.Oid))
            .ToList();

        Assert.Equal(expected.Select(e => (e.Name, e.Id)), actual);
    }

    /// <summary>
    /// The remote-tracking branches match the expected references exactly.
    /// </summary>
    private void VerifyTrackingBranches((string Name, GitObjectID Id)[] expected)
    {
        var repo = this.Repository!;

        // As in VerifyRefs, the check ignores whether "master" exists on the remote.
        string? masterTracking = this.remote!.MatchingRefSpec("refs/heads/master") is { } spec
            && spec.TryTransform("refs/heads/master", out string? transformed) ? transformed : null;

        var actual = repo.References.EnumerateReferenceNames()
            .Where(name => name.StartsWith("refs/remotes/", StringComparison.Ordinal) && name != masterTracking)
            .ToList();

        foreach (var (name, id) in expected)
        {
            // Maps a remote ref name to its remote-tracking branch name. Specs outside refs/heads/ are skipped.
            var fetchSpec = this.remote!.MatchingRefSpec(name);

            if (fetchSpec == null)
            {
                continue;
            }

            Assert.True(fetchSpec.TryTransform(name, out string? trackingName));

            Assert.True(actual.Remove(trackingName), $"Did not find expected tracking branch '{trackingName}'.");

            // The tracking branch is at the expected commit id.
            Assert.Equal(id, repo.References.NameToId(trackingName));
        }

        // Make sure there are no extra branches
        Assert.True(actual.Count == 0, $"Unexpected remote tracking branches exist: {string.Join(", ", actual)}");
    }

    /// <summary>
    /// Checks the update-tips callbacks against the expected references.
    /// </summary>
    private void VerifyUpdateTipsCallback((string Name, GitObjectID Id)[] expected)
    {
        foreach (var (name, id) in expected)
        {
            var fetchSpec = this.remote!.MatchingRefSpec(name);

            if (fetchSpec == null)
            {
                continue;
            }

            Assert.True(fetchSpec.TryTransform(name, out string? trackingName));

            var tip = this.updatedTips.FindLast(t => t.Name == trackingName);

            Assert.True(tip.Name != null, $"Did not find expected updated tip entry for branch '{trackingName}'.");
            Assert.Equal(id, tip.NewId);
        }
    }

    /// <summary>
    /// Creates the note "hello world\n" on b6, by nulltoken.
    /// </summary>
    private void CreateNote()
    {
        var odb = this.Repository!.ObjectDatabase;

        var blob = odb.Write("hello world\n"u8, GitObjectType.Blob);

        var builder = new GitTree.Builder(this.Repository);
        builder.Insert(OidB6.ToString(), in blob, GitFileMode.Blob);
        var tree = builder.Write();

        string commit = $"tree {tree}\n"
            + "author nulltoken <emeric.fermas@gmail.com> 1323847743 +0100\n"
            + "committer nulltoken <emeric.fermas@gmail.com> 1323847743 +0100\n\n"
            + "Notes added by SharpGit2";

        var id = odb.Write(Encoding.UTF8.GetBytes(commit), GitObjectType.Commit);
        Assert.Equal(NotesCommit, id);

        this.Repository.References.Create("refs/notes/commits", in id, false, "Note added by test");
    }

    // Finishes a push without any refspec added, which does nothing.
    [Fact]
    public async Task Noop()
    {
        await this.Setup();
        await this.DoPush(null, [], [], checkUpdateTips: true);
    }

    [Fact]
    public async Task B1()
    {
        await this.Setup();
        await this.DoPush(["refs/heads/b1:refs/heads/b1"], [("refs/heads/b1", true)], [("refs/heads/b1", OidB1)], checkProgress: true, checkUpdateTips: true);
    }

    [Fact]
    public async Task B2()
    {
        await this.Setup();
        await this.DoPush(["refs/heads/b2:refs/heads/b2"], [("refs/heads/b2", true)], [("refs/heads/b2", OidB2)], checkProgress: true, checkUpdateTips: true);
    }

    [Fact]
    public async Task B3()
    {
        await this.Setup();
        await this.DoPush(["refs/heads/b3:refs/heads/b3"], [("refs/heads/b3", true)], [("refs/heads/b3", OidB3)], checkProgress: true, checkUpdateTips: true);
    }

    [Fact]
    public async Task B4()
    {
        await this.Setup();
        await this.DoPush(["refs/heads/b4:refs/heads/b4"], [("refs/heads/b4", true)], [("refs/heads/b4", OidB4)], checkProgress: true, checkUpdateTips: true);
    }

    [Fact]
    public async Task B5()
    {
        await this.Setup();
        await this.DoPush(["refs/heads/b5:refs/heads/b5"], [("refs/heads/b5", true)], [("refs/heads/b5", OidB5)], checkProgress: true, checkUpdateTips: true);
    }

    [Fact]
    public async Task B5Cancel()
    {
        await this.Setup();
        await this.DoPush(["refs/heads/b5:refs/heads/b5"], [], [], typeof(PushCancelledException), checkProgress: true, checkUpdateTips: true, cancelInTransfer: true);
    }

    [Fact]
    public async Task Multi()
    {
        await this.Setup();

        await this.DoPush(
            ["refs/heads/b1:refs/heads/b1", "refs/heads/b2:refs/heads/b2", "refs/heads/b3:refs/heads/b3", "refs/heads/b4:refs/heads/b4", "refs/heads/b5:refs/heads/b5"],
            [("refs/heads/b1", true), ("refs/heads/b2", true), ("refs/heads/b3", true), ("refs/heads/b4", true), ("refs/heads/b5", true)],
            [("refs/heads/b1", OidB1), ("refs/heads/b2", OidB2), ("refs/heads/b3", OidB3), ("refs/heads/b4", OidB4), ("refs/heads/b5", OidB5)],
            checkProgress: true,
            checkUpdateTips: true);

        var log = this.Repository!.ReferenceLogs.Read("refs/remotes/test/b1");

        if (log.Entries.Count > 0)
        {
            var entry = log.Entries[0];
            Assert.Equal("update by push", entry.Message);
            Assert.Equal("foo@example.com", entry.Committer.Email);
        }
    }

    [Fact]
    public async Task ImplicitTarget()
    {
        await this.Setup();

        await this.DoPush(["refs/heads/b1"], [("refs/heads/b1", true)], [("refs/heads/b1", OidB1)], checkProgress: true, checkUpdateTips: true);

        await this.DoPush(["refs/heads/b2"], [("refs/heads/b2", true)], [("refs/heads/b1", OidB1), ("refs/heads/b2", OidB2)]);
    }

    [Fact]
    public async Task FastForward()
    {
        // Fast forward b1 on the target from its B1 id to the B6 id.
        await this.Setup();

        (string, bool)[] statuses = [("refs/heads/b1", true)];
        (string, GitObjectID)[] refsInit = [("refs/heads/b1", OidB1)];
        (string, GitObjectID)[] refsFastForward = [("refs/heads/b1", OidB6)];

        await this.DoPush(["refs/heads/b1:refs/heads/b1"], statuses, refsInit, checkProgress: true, checkUpdateTips: true);

        await this.DoPush(["refs/heads/b6:refs/heads/b1"], statuses, refsFastForward);

        // Force push to reset b1 on the target back to its B1 id.
        await this.DoPush(["+refs/heads/b1:refs/heads/b1"], statuses, refsInit);

        // Forcing has no effect when a push is a fast-forward.
        await this.DoPush(["+refs/heads/b6:refs/heads/b1"], statuses, refsFastForward);
    }

    [Fact]
    public async Task TagCommitPush()
    {
        await this.Setup();
        await this.DoPush(["refs/tags/tag-commit:refs/tags/tag-commit"], [("refs/tags/tag-commit", true)], [("refs/tags/tag-commit", TagCommit)], checkProgress: true, checkUpdateTips: true);
    }

    [Fact]
    public async Task TagTreePush()
    {
        await this.Setup();
        await this.DoPush(["refs/tags/tag-tree:refs/tags/tag-tree"], [("refs/tags/tag-tree", true)], [("refs/tags/tag-tree", TagTree)], checkProgress: true, checkUpdateTips: true);
    }

    [Fact]
    public async Task TagBlobPush()
    {
        await this.Setup();
        await this.DoPush(["refs/tags/tag-blob:refs/tags/tag-blob"], [("refs/tags/tag-blob", true)], [("refs/tags/tag-blob", TagBlob)], checkProgress: true, checkUpdateTips: true);
    }

    [Fact]
    public async Task TagLightweightPush()
    {
        await this.Setup();
        await this.DoPush(["refs/tags/tag-lightweight:refs/tags/tag-lightweight"], [("refs/tags/tag-lightweight", true)], [("refs/tags/tag-lightweight", TagLightweight)], checkProgress: true, checkUpdateTips: true);
    }

    [Fact]
    public async Task TagToTag()
    {
        await this.Setup();
        await this.DoPush(["refs/tags/tag-tag:refs/tags/tag-tag"], [("refs/tags/tag-tag", true)], [("refs/tags/tag-tag", TagTag)]);
    }

    [Fact]
    public async Task Force()
    {
        await this.Setup();

        (string, GitObjectID)[] refs1 = [("refs/heads/tgt", OidB3)];

        await this.DoPush(["refs/heads/b3:refs/heads/tgt"], [("refs/heads/tgt", true)], refs1, checkProgress: true, checkUpdateTips: true);

        await this.DoPush(["refs/heads/b4:refs/heads/tgt"], [], refs1, typeof(GitNonFastForwardException));

        // Non-fast-forward update with force should pass.
        this.ClearRecordedData();
        await this.DoPush(["+refs/heads/b4:refs/heads/tgt"], [("refs/heads/tgt", true)], [("refs/heads/tgt", OidB4)], checkProgress: true, checkUpdateTips: true);
    }

    private async Task PushOptionTest(string[] givenOptions, string expectedOption)
    {
        await this.DoPush(["refs/heads/b1:refs/heads/b1"], [("refs/heads/b1", true)], [("refs/heads/b1", OidB1)], checkProgress: true, checkUpdateTips: true, pushOptions: givenOptions);

        Assert.Equal(expectedOption, this.ReadPushOptions());
    }

    [Fact]
    public async Task Options()
    {
        await this.Setup();

        // Skip the test if the server doesn't record push options
        Assert.SkipUnless(this.RecordsPushOptions, "The server does not record push options");

        await this.PushOptionTest(["test_string"], "test_string");
        await this.PushOptionTest(["test_string", "another arg?"], "test_stringanother arg?");
        await this.PushOptionTest(["👨🏿‍💻 but can it do unicode? 🇺🇦"], "👨🏿‍💻 but can it do unicode? 🇺🇦");
    }

    [Fact]
    public async Task Delete()
    {
        await this.Setup();

        string[] specs1 = ["refs/heads/b1:refs/heads/tgt1", "refs/heads/b1:refs/heads/tgt2"];
        (string, bool)[] statuses1 = [("refs/heads/tgt1", true), ("refs/heads/tgt2", true)];
        (string, GitObjectID)[] refs1 = [("refs/heads/tgt1", OidB1), ("refs/heads/tgt2", OidB1)];

        (string, bool)[] statusesFake = [("refs/heads/fake", true)];

        (string, bool)[] statusesDelete = [("refs/heads/tgt1", true)];
        (string, GitObjectID)[] refsDelete = [("refs/heads/tgt2", OidB1)];

        await this.DoPush(specs1, statuses1, refs1, checkProgress: true, checkUpdateTips: true);

        // Deleting a branch that doesn't exist: git sends zero for both the old and the new id. The server should succeed
        // with the same status report as for a real deletion.
        await this.DoPush([":refs/heads/fake"], statusesFake, refs1);

        // Force has no effect for delete.
        await this.DoPush(["+:refs/heads/fake"], statusesFake, refs1);

        // Delete one of the pushed branches.
        await this.DoPush([":refs/heads/tgt1"], statusesDelete, refsDelete);

        // Pushes the branches again, then retries the deletion with force.
        await this.DoPush(specs1, statuses1, refs1);
        await this.DoPush(["+:refs/heads/tgt1"], statusesDelete, refsDelete);
    }

    [Fact]
    public async Task BadRefSpecs()
    {
        // Every class of refspec that should be rejected belongs in this test.
        await this.Setup();

        await Assert.ThrowsAnyAsync<Exception>(() => this.remote!.UploadAsync(["b6:b6"], new GitPushOptions { Callbacks = this.CreateCallbacks() }));
    }

    [Fact]
    public async Task Expressions()
    {
        await this.Setup();

        await this.DoPush(
            ["refs/heads/b3~1:refs/heads/b2", "b4:refs/heads/b4", "fa38b91f199934685819bea316186d8b008c52a2:refs/heads/b5", "951bbbb:refs/heads/b6"],
            [("refs/heads/b2", true), ("refs/heads/b4", true), ("refs/heads/b5", true), ("refs/heads/b6", true)],
            [("refs/heads/b2", OidB2), ("refs/heads/b4", OidB4), ("refs/heads/b5", OidB5), ("refs/heads/b6", OidB6)],
            checkProgress: true,
            checkUpdateTips: true);
    }

    [Fact]
    public async Task Notes()
    {
        await this.Setup();

        // Create note to push
        this.CreateNote();

        await this.DoPush(["refs/notes/commits:refs/notes/commits"], [("refs/notes/commits", true)], [("refs/notes/commits", NotesCommit)], checkProgress: true, checkUpdateTips: true);

        // And make sure to delete the note
        await this.DoPush([":refs/notes/commits"], [("refs/notes/commits", true)], []);
    }

    [Fact]
    public async Task Configured()
    {
        await this.Setup();

        this.Repository!.Remotes.AddPush(this.remote!.Name!, "refs/notes/commits:refs/notes/commits");

        var oldRemote = this.remote;
        this.remote = this.Repository.Remotes.Lookup(oldRemote.Name!);
        oldRemote.Dispose();

        // Create note to push
        this.CreateNote();

        await this.DoPush(null, [("refs/notes/commits", true)], [("refs/notes/commits", NotesCommit)], checkProgress: true, checkUpdateTips: true);

        // And make sure to delete the note
        await this.DoPush([":refs/notes/commits"], [("refs/notes/commits", true)], []);
    }
}
