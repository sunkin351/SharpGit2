using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Stash;
using SharpGit2.Managed.Status;

namespace SharpGit2.Managed.Tests.Stash;

/// <summary>
/// Stash save tests.
/// </summary>
/// <remarks>
/// The parts of a stash are referred to as follows: "stash" is the worktree commit, "stash^1" the base commit (HEAD
/// when the stash was made), "stash^2" the index commit, and "stash^3" the untracked commit.
/// </remarks>
public class StashSaveTests : StashTestBase
{
    private const string EmptyTree = "4b825dc642cb6eb9a060e54bf8d69288fbee4904";

    public StashSaveTests()
    {
        this.Repository = this.Init("stash");

        this.SetupStash(this.Repo);
    }

    private GitObjectID Save(GitStashFlags flags, string? message = null) => this.Repo.Stashes.Save(Signature, message, flags);

    // Checks the id of an object
    private void AssertObjectId(string revision, string? expectedId, GitObjectType type)
    {
        if (expectedId == null)
        {
            AssertNotFound(() => this.Repo.RevParseSingle(revision));
            return;
        }

        var obj = this.Repo.RevParseSingle(revision);

        Assert.NotNull(obj);
        Assert.Equal(expectedId, obj.ObjectID.ToString());
        Assert.True(obj.IsObjectType(type), $"{revision} is a {obj.GetType().Name}");
    }

    // Checks the id of a blob
    private void AssertBlobId(string revision, string? expectedId) => this.AssertObjectId(revision, expectedId, GitObjectType.Blob);

    // Checks that a commit message contains the given text
    private void AssertCommitMessageContains(string revision, string fragment)
    {
        var commit = Assert.IsType<GitCommit>(this.Repo.RevParseSingle(revision));

        Assert.Contains(fragment, MessageOf(commit));
    }

    internal static string MessageOf(GitCommit commit) => Assert.IsType<string>(commit.Message switch { string message => message, _ => null });

    /// <summary>
    /// A path missing from a tree is a <see cref="GitTreeException"/>.
    /// </summary>
    internal static void AssertNotFound(Action action)
    {
        var e = Record.Exception(action);

        Assert.True(
            e is GitReferenceNotFoundException or GitObjectNotFoundException or GitTreeException,
            $"Expected a not-found error, got {e?.GetType().Name ?? "none"}: {e?.Message}");
    }

    [Fact]
    public void DoesNotKeepIndexByDefault()
    {
        this.Save(GitStashFlags.None);
        var status = this.Repo.GetFileStatus("when");

        this.AssertBlobId("refs/stash:what", "bc99dc98b3eba0e9157e94769cd4d49cb49de449");    // see you later
        this.AssertBlobId("refs/stash:how", "e6d64adb2c7f3eb8feb493b556cc8070dca379a3");     // not so small and
        this.AssertBlobId("refs/stash:who", "a0400d4954659306a976567af43125a0b1aa8595");     // funky world
        this.AssertBlobId("refs/stash:when", null);
        this.AssertBlobId("refs/stash:why", "88c2533e21f098b89c91a431d8075cbdbe422a51");     // would anybody use stash?
        this.AssertBlobId("refs/stash:where", "e3d6434ec12eb76af8dfa843a64ba6ab91014a0b");   // ....
        this.AssertBlobId("refs/stash:.gitignore", "ac4d88de61733173d9959e4b77c69b9f17a00980");
        this.AssertBlobId("refs/stash:just.ignore", null);

        this.AssertBlobId("refs/stash^2:what", "dd7e1c6f0fefe118f0b63d9f10908c460aa317a6");  // goodbye
        this.AssertBlobId("refs/stash^2:how", "e6d64adb2c7f3eb8feb493b556cc8070dca379a3");   // not so small and
        this.AssertBlobId("refs/stash^2:who", "cc628ccd10742baea8241c5924df992b5c019f71");   // world
        this.AssertBlobId("refs/stash^2:when", null);
        this.AssertBlobId("refs/stash^2:why", "88c2533e21f098b89c91a431d8075cbdbe422a51");   // would anybody use stash?
        this.AssertBlobId("refs/stash^2:where", "e08f7fbb9a42a0c5367cf8b349f1f08c3d56bd72"); // ????
        this.AssertBlobId("refs/stash^2:.gitignore", "ac4d88de61733173d9959e4b77c69b9f17a00980");
        this.AssertBlobId("refs/stash^2:just.ignore", null);

        this.AssertBlobId("refs/stash^3", null);

        Assert.Equal(GitStatusFlags.WorkTreeNew, status);
    }

    [Fact]
    public void CanKeepIndex()
    {
        this.Save(GitStashFlags.KeepIndex);

        AssertStatus(this.Repo, "what", GitStatusFlags.IndexModified);
        AssertStatus(this.Repo, "how", GitStatusFlags.IndexModified);
        AssertStatus(this.Repo, "who", GitStatusFlags.Current);
        AssertStatus(this.Repo, "when", GitStatusFlags.WorkTreeNew);
        AssertStatus(this.Repo, "just.ignore", GitStatusFlags.Ignored);
    }

    [Fact]
    public void CanKeepAll()
    {
        this.Save(GitStashFlags.KeepAll);

        AssertStatus(this.Repo, "what", GitStatusFlags.WorkTreeModified | GitStatusFlags.IndexModified);
        AssertStatus(this.Repo, "how", GitStatusFlags.IndexModified);
        AssertStatus(this.Repo, "who", GitStatusFlags.WorkTreeModified);
        AssertStatus(this.Repo, "when", GitStatusFlags.WorkTreeNew);
        AssertStatus(this.Repo, "why", GitStatusFlags.IndexNew);
        AssertStatus(this.Repo, "where", GitStatusFlags.WorkTreeModified | GitStatusFlags.IndexNew);
        AssertStatus(this.Repo, "just.ignore", GitStatusFlags.Ignored);
    }

    [Fact]
    public void CanIncludeUntrackedFiles()
    {
        this.Save(GitStashFlags.IncludeUntracked);

        this.AssertCommitMessageContains("refs/stash^3", "untracked files on master: ");

        this.AssertBlobId("refs/stash^3:what", null);
        this.AssertBlobId("refs/stash^3:how", null);
        this.AssertBlobId("refs/stash^3:who", null);
        this.AssertBlobId("refs/stash^3:when", "b6ed15e81e2593d7bb6265eb4a991d29dc3e628b");
        this.AssertBlobId("refs/stash^3:just.ignore", null);
    }

    [Fact]
    public void UntrackedSkipsIgnored()
    {
        File.AppendAllText(this.P("stash/.gitignore"), "bundle/vendor/\n");
        Directory.CreateDirectory(this.P("stash/bundle/vendor"));
        this.MakeFile("stash/bundle/vendor/blah", "contents\n");

        Assert.True(File.Exists(this.P("stash/when")));                 // untracked
        Assert.True(File.Exists(this.P("stash/just.ignore")));          // ignored
        Assert.True(File.Exists(this.P("stash/bundle/vendor/blah")));   // ignored

        this.Save(GitStashFlags.IncludeUntracked);

        Assert.False(File.Exists(this.P("stash/when")));
        Assert.True(File.Exists(this.P("stash/bundle/vendor/blah")));
        Assert.True(File.Exists(this.P("stash/just.ignore")));
    }

    [Fact]
    public void CanIncludeUntrackedAndIgnoredFiles()
    {
        this.Save(GitStashFlags.IncludeUntracked | GitStashFlags.IncludeIgnored);

        this.AssertCommitMessageContains("refs/stash^3", "untracked files on master: ");

        this.AssertBlobId("refs/stash^3:what", null);
        this.AssertBlobId("refs/stash^3:how", null);
        this.AssertBlobId("refs/stash^3:who", null);
        this.AssertBlobId("refs/stash^3:when", "b6ed15e81e2593d7bb6265eb4a991d29dc3e628b");
        this.AssertBlobId("refs/stash^3:just.ignore", "78925fb1236b98b37a35e9723033e627f97aa88b");

        Assert.False(File.Exists(this.P("stash/just.ignore")));
    }

    /// <remarks>
    /// Whether the fast (stat-only) path is used inside a stash's diff depends on whether files are "racily clean".
    /// </remarks>
    [Fact]
    public void UntrackedRegression()
    {
        Directory.CreateDirectory(Path.Combine(this.Repo.WorkingDirectory!, "z"));

        var headCommit = this.Repo.GetHead()!.Peel(GitObjectType.Commit);

        this.Repo.CheckoutTree(headCommit, new GitCheckoutOptions
        {
            Strategy = GitCheckoutStrategy.Force,
            Paths = ["what", "where", "how", "why"],
        });

        this.Save(GitStashFlags.None);

        this.AssertCommitMessageContains("refs/stash", "WIP on master");
    }

    [Fact]
    public void CanAcceptAMessage()
    {
        const string message = "Look Ma! I'm on TV!";

        this.Save(GitStashFlags.None, message);

        this.AssertCommitMessageContains("refs/stash^2", "index on master: ");
        this.AssertCommitMessageContains("refs/stash", "On master: " + message);
    }

    [Fact]
    public void CannotStashAgainstAnUnbornBranch()
    {
        this.Repo.References.Create("HEAD", "refs/heads/unborn", true);

        Assert.Throws<GitUnbornBranchException>(() => this.Save(GitStashFlags.None));
    }

    [Fact]
    public void CannotStashAgainstABareRepository()
    {
        using var local = this.Init("sorry-it-is-a-non-bare-only-party", bare: true);

        Assert.Throws<GitBareRepositoryException>(() => local.Stashes.Save(Signature));
    }

    [Fact]
    public void CanStashAgainstADetachedHead()
    {
        this.Repo.DetachHead();

        this.Save(GitStashFlags.None);

        this.AssertCommitMessageContains("refs/stash^2", "index on (no branch): ");
        this.AssertCommitMessageContains("refs/stash", "WIP on (no branch): ");
    }

    [Fact]
    public void StashingUpdatesTheReflog()
    {
        this.AssertObjectId("refs/stash@{0}", null, GitObjectType.Commit);

        var stashTip = this.Save(GitStashFlags.None);

        this.AssertObjectId("refs/stash@{0}", stashTip.ToString(), GitObjectType.Commit);
        this.AssertObjectId("refs/stash@{1}", null, GitObjectType.Commit);
    }

    [Fact]
    public void MultilineMessage()
    {
        const string message = "This\n\nis a multiline message\n";

        this.AssertObjectId("refs/stash@{0}", null, GitObjectType.Commit);

        var stashTip = this.Save(GitStashFlags.None, message);

        var reflog = this.Repo.ReferenceLogs.Read("refs/stash");
        Assert.Equal("On master: This  is a multiline message", reflog[0].Message);

        this.AssertObjectId("refs/stash@{0}", stashTip.ToString(), GitObjectType.Commit);
        this.AssertCommitMessageContains("refs/stash@{0}", message);
    }

    [Fact]
    public void CannotStashWhenThereAreNoLocalChange()
    {
        var index = this.Repo.Index;

        // 'what', 'where' and 'who' get committed; 'when' stays untracked.
        index.AddByPath("what");
        index.AddByPath("where");
        index.AddByPath("who");

        CommitFromIndex(this.Repo, Signature, "Initial commit");

        Assert.Throws<GitUnchangedException>(() => this.Save(GitStashFlags.None));

        File.Delete(this.P("stash/when"));

        Assert.Throws<GitUnchangedException>(() => this.Save(GitStashFlags.IncludeUntracked));
    }

    [Fact]
    public void CanStageNormalThenStageUntracked()
    {
        AssertStatus(this.Repo, "what", GitStatusFlags.WorkTreeModified | GitStatusFlags.IndexModified);
        AssertStatus(this.Repo, "how", GitStatusFlags.IndexModified);
        AssertStatus(this.Repo, "who", GitStatusFlags.WorkTreeModified);
        AssertStatus(this.Repo, "when", GitStatusFlags.WorkTreeNew);
        AssertStatus(this.Repo, "just.ignore", GitStatusFlags.Ignored);

        this.Save(GitStashFlags.None);
        AssertStatus(this.Repo, "what", GitStatusFlags.Current);
        AssertStatus(this.Repo, "how", GitStatusFlags.Current);
        AssertStatus(this.Repo, "who", GitStatusFlags.Current);
        AssertStatus(this.Repo, "when", GitStatusFlags.WorkTreeNew);
        AssertStatus(this.Repo, "just.ignore", GitStatusFlags.Ignored);

        this.Save(GitStashFlags.IncludeUntracked);
        AssertStatus(this.Repo, "what", GitStatusFlags.Current);
        AssertStatus(this.Repo, "how", GitStatusFlags.Current);
        AssertStatus(this.Repo, "who", GitStatusFlags.Current);
        AssertStatus(this.Repo, "when", GitStatusFlags.NotFound);
        AssertStatus(this.Repo, "just.ignore", GitStatusFlags.Ignored);

        this.AssertBlobId("stash@{1}^0:what", "bc99dc98b3eba0e9157e94769cd4d49cb49de449");   // see you later
        this.AssertBlobId("stash@{1}^0:how", "e6d64adb2c7f3eb8feb493b556cc8070dca379a3");    // not so small and
        this.AssertBlobId("stash@{1}^0:who", "a0400d4954659306a976567af43125a0b1aa8595");    // funky world
        this.AssertBlobId("stash@{1}^0:when", null);

        this.AssertBlobId("stash@{1}^2:what", "dd7e1c6f0fefe118f0b63d9f10908c460aa317a6");   // goodbye
        this.AssertBlobId("stash@{1}^2:how", "e6d64adb2c7f3eb8feb493b556cc8070dca379a3");    // not so small and
        this.AssertBlobId("stash@{1}^2:who", "cc628ccd10742baea8241c5924df992b5c019f71");    // world
        this.AssertBlobId("stash@{1}^2:when", null);

        this.AssertObjectId("stash@{1}^3", null, GitObjectType.Commit);

        this.AssertBlobId("stash@{0}^0:what", "ce013625030ba8dba906f756967f9e9ca394464a");   // hello
        this.AssertBlobId("stash@{0}^0:how", "ac790413e2d7a26c3767e78c57bb28716686eebc");    // small
        this.AssertBlobId("stash@{0}^0:who", "cc628ccd10742baea8241c5924df992b5c019f71");    // world
        this.AssertBlobId("stash@{0}^0:when", null);

        this.AssertBlobId("stash@{0}^2:what", "ce013625030ba8dba906f756967f9e9ca394464a");   // hello
        this.AssertBlobId("stash@{0}^2:how", "ac790413e2d7a26c3767e78c57bb28716686eebc");    // small
        this.AssertBlobId("stash@{0}^2:who", "cc628ccd10742baea8241c5924df992b5c019f71");    // world
        this.AssertBlobId("stash@{0}^2:when", null);

        this.AssertBlobId("stash@{0}^3:when", "b6ed15e81e2593d7bb6265eb4a991d29dc3e628b");   // now
    }

    [Fact]
    public void IncludingUntrackedWithoutAnyUntrackedFileCreatesAnEmptyTree()
    {
        File.Delete(this.P("stash/when"));

        AssertStatus(this.Repo, "what", GitStatusFlags.WorkTreeModified | GitStatusFlags.IndexModified);
        AssertStatus(this.Repo, "how", GitStatusFlags.IndexModified);
        AssertStatus(this.Repo, "who", GitStatusFlags.WorkTreeModified);
        AssertStatus(this.Repo, "when", GitStatusFlags.NotFound);
        AssertStatus(this.Repo, "just.ignore", GitStatusFlags.Ignored);

        this.Save(GitStashFlags.IncludeUntracked);

        this.AssertObjectId("stash^3^{tree}", EmptyTree, GitObjectType.Tree);
    }

    [Fact]
    public void IgnoredDirectory()
    {
        Directory.CreateDirectory(this.P("stash/ignored_directory/sub"));
        this.MakeFile("stash/ignored_directory/sub/some_file", "stuff");

        AssertStatus(this.Repo, "ignored_directory/sub/some_file", GitStatusFlags.WorkTreeNew);
        this.Repo.AddIgnoreRules("ignored_directory/");
        AssertStatus(this.Repo, "ignored_directory/sub/some_file", GitStatusFlags.Ignored);

        this.Save(GitStashFlags.IncludeUntracked | GitStashFlags.IncludeIgnored);

        Assert.False(File.Exists(this.P("stash/ignored_directory/sub/some_file")));
        Assert.False(Directory.Exists(this.P("stash/ignored_directory/sub")));
        Assert.False(Directory.Exists(this.P("stash/ignored_directory")));
    }

    [Fact]
    public void SkipSubmodules()
    {
        using (this.Init("stash/untracked_repo"))
        {
            this.MakeFile("stash/untracked_repo/content", "stuff");
        }

        AssertStatus(this.Repo, "untracked_repo/", GitStatusFlags.WorkTreeNew);

        this.Save(GitStashFlags.IncludeUntracked);

        AssertStatus(this.Repo, "untracked_repo/", GitStatusFlags.WorkTreeNew);
    }

    [Fact]
    public void DeletedInIndexModifiedInWorkdir()
    {
        var index = this.Repo.Index;

        index.RemoveByPath("who");
        index.Write();

        AssertStatus(this.Repo, "who", GitStatusFlags.WorkTreeNew | GitStatusFlags.IndexDeleted);

        this.Save(GitStashFlags.None);

        this.AssertBlobId("stash@{0}^0:who", "a0400d4954659306a976567af43125a0b1aa8595");
        this.AssertBlobId("stash@{0}^2:who", null);
    }

    [Fact]
    public void OptionPaths()
    {
        this.Repo.Stashes.Save(new GitStashSaveOptions
        {
            Paths = ["who", "where"],
            Stasher = Signature,
        });

        this.AssertBlobId("refs/stash:who", "a0400d4954659306a976567af43125a0b1aa8595");
        this.AssertBlobId("refs/stash:where", "e3d6434ec12eb76af8dfa843a64ba6ab91014a0b");

        this.AssertBlobId("refs/stash:what", "ce013625030ba8dba906f756967f9e9ca394464a");
        this.AssertBlobId("refs/stash:how", "ac790413e2d7a26c3767e78c57bb28716686eebc");
        this.AssertBlobId("refs/stash:when", null);
        this.AssertBlobId("refs/stash:why", null);
        this.AssertBlobId("refs/stash:.gitignore", "ac4d88de61733173d9959e4b77c69b9f17a00980");
        this.AssertBlobId("refs/stash:just.ignore", null);
    }

    // Deleting a remote-tracking branch keeps the config of the local branch with the same name

    /// <summary>
    /// Stashing some paths resets only those paths, so the changes to every other file are kept, like with
    /// <c>git stash push -- who where</c> (the expected status is git's).
    /// </summary>
    [Fact]
    public void OptionPathsOnlyResetsThosePaths()
    {
        this.Repo.Stashes.Save(new GitStashSaveOptions
        {
            Paths = ["who", "where"],
            Stasher = Signature,
        });

        AssertStatus(this.Repo, "what", GitStatusFlags.WorkTreeModified | GitStatusFlags.IndexModified);
        AssertStatus(this.Repo, "how", GitStatusFlags.IndexModified);
        AssertStatus(this.Repo, "why", GitStatusFlags.IndexNew);
        AssertStatus(this.Repo, "when", GitStatusFlags.WorkTreeNew);
        AssertStatus(this.Repo, "who", GitStatusFlags.Current);
        AssertStatus(this.Repo, "where", GitStatusFlags.NotFound);

        Assert.Equal("see you later\n", File.ReadAllText(this.P("stash/what")));
        Assert.False(File.Exists(this.P("stash/where")));
    }

    [Fact]
    public void OptionPathsWithoutChangesThrows()
    {
        Assert.Throws<GitUnchangedException>(() => this.Repo.Stashes.Save(new GitStashSaveOptions
        {
            Paths = ["who", ".gitignore"],
            Stasher = Signature,
        }));

        Assert.Empty(this.Repo.Stashes);
    }

    [Fact]
    public void OptionsWithoutStasherThrow()
    {
        Assert.Throws<ArgumentException>(() => this.Repo.Stashes.Save(new GitStashSaveOptions()));
    }

    [Fact]
    public void DefaultMessagesAndParents()
    {
        var head = this.Repo.GetHead()!.DirectTarget;
        string abbreviated = head.ToString()[..7];

        var stashTip = this.Save(GitStashFlags.IncludeUntracked);
        var stash = this.Repo.Objects.LookupCommit(stashTip);

        Assert.Equal($"WIP on master: {abbreviated} Initial commit\n", MessageOf(stash));
        Assert.Equal(3, stash.Parents.Length);
        Assert.Equal(head, stash.GetParent(0).ObjectID);
        // The stash message is "index on %s\n" around a message that ends with a newline
        Assert.Equal($"index on master: {abbreviated} Initial commit\n\n", MessageOf(stash.GetParent(1)));
        Assert.Equal($"untracked files on master: {abbreviated} Initial commit\n\n", MessageOf(stash.GetParent(2)));
        Assert.Equal(0, stash.GetParent(2).Parents.Length);
        Assert.Equal(Signature, stash.Author);
        Assert.Equal(Signature, stash.Committer);

        var reflog = this.Repo.ReferenceLogs.Read("refs/stash");
        Assert.Equal($"WIP on master: {abbreviated} Initial commit", reflog[0].Message);
    }
}
