using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Tests.Config;

namespace SharpGit2.Managed.Tests.Repo;

/// <summary>
/// Helpers for the repository tests.
/// </summary>
internal static class RepoHelpers
{
    public const string NonExistingHead = "refs/heads/hide/and/seek";

    // Makes HEAD unborn
    public static void MakeHeadUnborn(GitRepository repo, string target) => repo.References.Create("HEAD", target, true);

    // Deletes HEAD through the reference database, which unlike deleting a reference may remove HEAD
    public static void DeleteHead(GitRepository repo) => repo.ReferenceDatabase.Delete("HEAD");
}

/// <summary>
/// Repository getters.
/// </summary>
[Collection(SearchPathCollection.Name)]
public class RepoGettersTests : SharpGit2RepositoryTestBase
{
    [Fact]
    public void IsEmptyCorrectlyDealsWithPristineLookingRepos()
    {
        this.InitSandbox(nameof(RepoGettersTests), null, "empty_bare.git");

        // Removes the placeholder files
        foreach (string marker in Directory.EnumerateFiles(this.Repository!.RepositoryPath!, "dummy-marker.txt", SearchOption.AllDirectories))
        {
            File.Delete(marker);
        }

        Assert.True(this.Repository.IsEmpty());
    }

    [Fact]
    public void IsEmptyCanDetectUsedRepositories()
    {
        using var repo = GitRepository.Open(Fixture("testrepo.git"));

        Assert.False(repo.IsEmpty());
    }

    [Fact]
    public void IsEmptyCanDetectRepositoriesWithDefaultBranchConfigEmpty()
    {
        this.CreateSandbox(nameof(RepoGettersTests), null);
        string home = Path.Combine(this.SandboxPath, "tmp_global_path");
        Directory.CreateDirectory(home);
        File.WriteAllText(Path.Combine(home, ".gitconfig"), "[init]\n\tdefaultBranch =\n");

        using var paths = new FakeSearchPaths(home);
        using var repo = GitRepository.Open(Fixture("testrepo.git"));

        Assert.False(repo.IsEmpty());
    }

    // The repository disposes only what it owns, see
    // RepositoryDatabaseOwnershipTests

    [Fact]
    public void CommitParents()
    {
        const string FirstParent = "099fabac3a9ea935598528c27f866e34089c2eff";

        // A commit in a new repository has no parents
        this.CreateSandbox(nameof(RepoGettersTests), null);

        using (var newRepo = GitRepository.InitRepository(Path.Combine(this.SandboxPath, "new_repo"), false))
        {
            Assert.Empty(newRepo.GetCommitParents());
        }

        this.CleanupSandbox();

        // A standard commit has one parent
        this.InitSandbox(nameof(RepoGettersTests), null, "testrepo");

        var parents = this.Repository.GetCommitParents();

        Assert.Equal([FirstParent], parents.Select(static c => c.ObjectID.ToString()));

        // A merge commit has multiple parents
        File.WriteAllText(
            Path.Combine(this.Repository.RepositoryPath!, "MERGE_HEAD"),
            "8496071c1b46c854b31185ea97743be6a8774479\n" +
            "5b5b025afb0b4c913b4c338a42934a3863bf3644\n" +
            "4a202b346bb0fb0db7eff3cffeb3c70babbd2045\n" +
            "9fd738e8f7967c078dceed8190330fc8648ee56a\n");

        parents = this.Repository.GetCommitParents();

        Assert.Equal(
            [
                FirstParent,
                "8496071c1b46c854b31185ea97743be6a8774479",
                "5b5b025afb0b4c913b4c338a42934a3863bf3644",
                "4a202b346bb0fb0db7eff3cffeb3c70babbd2045",
                "9fd738e8f7967c078dceed8190330fc8648ee56a",
            ],
            parents.Select(static c => c.ObjectID.ToString()));
    }
}

/// <summary>
/// The tree of HEAD, through <c>GitRepository.GetHeadTree</c>.
/// </summary>
public class RepoHeadTreeTests : SharpGit2RepositoryTestBase
{
    private const string HeadTree = "944c0f6e4dfa41595e6eb3ceecdb14f50fe18162";

    public RepoHeadTreeTests()
    {
        this.InitSandbox(nameof(RepoHeadTreeTests), null, "testrepo.git");
    }

    private GitRepository Repo => this.Repository!;

    [Fact]
    public void CanRetrieveTheRootTreeFromADetachedHead()
    {
        this.Repo.DetachHead();

        Assert.Equal(HeadTree, this.Repo.GetHeadTree().ObjectID.ToString());
    }

    [Fact]
    public void CanRetrieveTheRootTreeFromANonDetachedHead()
    {
        Assert.False(this.Repo.IsHeadDetached);

        Assert.Equal(HeadTree, this.Repo.GetHeadTree().ObjectID.ToString());
    }

    // An unborn HEAD fails with an unborn-branch error
    [Fact]
    public void WhenHeadIsUnborn()
    {
        RepoHelpers.MakeHeadUnborn(this.Repo, RepoHelpers.NonExistingHead);

        Assert.True(this.Repo.IsHeadUnborn);
        Assert.Throws<GitUnbornBranchException>(() => this.Repo.GetHeadTree());
    }

    // A missing HEAD fails with a not-found error
    [Fact]
    public void WhenHeadIsMissing()
    {
        RepoHelpers.DeleteHead(this.Repo);

        Assert.Throws<GitReferenceNotFoundException>(() => this.Repo.GetHeadTree());
    }
}

/// <summary>
/// The prepared commit message (<c>MERGE_MSG</c>): <see cref="GitRepository.GetMessage"/> and
/// <see cref="GitRepository.RemoveMessage"/>.
/// </summary>
public class RepoMessageTests : SharpGit2RepositoryTestBase
{
    public RepoMessageTests()
    {
        this.InitSandbox(nameof(RepoMessageTests), null, "testrepo.git");
    }

    [Fact]
    public void None()
    {
        Assert.Null(this.Repository!.GetMessage());
    }

    [Fact]
    public void Message()
    {
        const string Expected = "Test\n\nThis is a test of the emergency broadcast system\n";

        string path = Path.Combine(this.Repository!.RepositoryPath!, "MERGE_MSG");
        File.WriteAllText(path, Expected);

        Assert.True(this.Repository.GetMessage() is string message && message == Expected);

        File.Delete(path);
        Assert.Null(this.Repository.GetMessage());
    }

    [Fact]
    public void InvalidUtf8IsReturnedAsBytes()
    {
        byte[] latin1 = [(byte)'c', 0xE9, (byte)'\n'];
        File.WriteAllBytes(Path.Combine(this.Repository!.RepositoryPath!, "MERGE_MSG"), latin1);

        Assert.True(this.Repository.GetMessage() is byte[] bytes && bytes.AsSpan().SequenceEqual(latin1));
    }

    [Fact]
    public void Remove()
    {
        string path = Path.Combine(this.Repository!.RepositoryPath!, "MERGE_MSG");
        File.WriteAllText(path, "message\n");

        Assert.True(this.Repository.RemoveMessage());
        Assert.False(File.Exists(path));

        // Nothing left to remove
        Assert.False(this.Repository.RemoveMessage());
    }
}

/// <summary>
/// Setting the repository's properties. The ownership tests are in <see cref="RepositoryDatabaseOwnershipTests"/>:
/// the repository disposes only what it owns.
/// </summary>
public sealed class RepoSettersTests : SharpGit2RepositoryTestBase
{
    private readonly string newWorkdir;

    public RepoSettersTests()
    {
        this.InitSandbox(nameof(RepoSettersTests), null, "testrepo.git");
        this.newWorkdir = Path.Combine(Path.GetDirectoryName(this.SandboxPath)!, "new_workdir");
        Directory.CreateDirectory(this.newWorkdir);
    }

    private GitRepository Repo => this.Repository!;

    [Fact]
    public void SettingAWorkdirTurnsABareRepositoryIntoAStandardOne()
    {
        Assert.True(this.Repo.IsBare);
        Assert.Null(this.Repo.WorkingDirectory);

        this.Repo.SetWorkingDirectory(this.newWorkdir, false);

        Assert.NotNull(this.Repo.WorkingDirectory);
        Assert.False(this.Repo.IsBare);
    }

    [Fact]
    public void SettingAWorkdirPrettifiesItsPath()
    {
        this.Repo.SetWorkingDirectory(Path.Combine(this.newWorkdir, "..", "new_workdir"), false);

        Assert.EndsWith("new_workdir/", this.Repo.WorkingDirectory);
    }

    [Fact]
    public void SettingAWorkdirCreatesAGitlink()
    {
        this.Repo.SetWorkingDirectory(this.newWorkdir, true);

        string gitlink = Path.Combine(this.newWorkdir, ".git");
        Assert.True(File.Exists(gitlink));

        string content = File.ReadAllText(gitlink);
        Assert.StartsWith("gitdir: ", content);
        Assert.EndsWith("testrepo.git/\n", content);

        Assert.EndsWith("new_workdir/", this.Repo.Config.GetString("core.worktree"));
    }

    // Setting the repository bare undoes setting a working directory with a gitlink, and leaves the gitlink alone
    [Fact]
    public void SetBareUndoesSettingAWorkdir()
    {
        this.Repo.SetWorkingDirectory(this.newWorkdir, true);
        Assert.False(this.Repo.IsBare);

        this.Repo.SetBare();

        Assert.True(this.Repo.IsBare);
        Assert.Null(this.Repo.WorkingDirectory);
        Assert.True(this.Repo.Config.GetBoolean("core.bare"));
        Assert.Null(this.Repo.Config.GetString("core.worktree"));
        Assert.True(File.Exists(Path.Combine(this.newWorkdir, ".git")));

        // Already bare: nothing to do
        this.Repo.SetBare();
        Assert.True(this.Repo.IsBare);

        // Reopened, it's bare too
        using var reopened = GitRepository.Open(this.Repo.RepositoryPath!);
        Assert.True(reopened.IsBare);
    }
}

/// <summary>
/// Repository state (<see cref="GitRepository.State"/> and <see cref="GitRepository.CleanupState"/>).
/// </summary>
public class RepoStateTests : SharpGit2RepositoryTestBase
{
    public RepoStateTests()
    {
        this.InitSandbox(nameof(RepoStateTests), null, "testrepo.git");
    }

    private GitRepository Repo => this.Repository!;

    private void SetupSimpleStateFile(string filename)
    {
        string path = Path.Combine(this.Repo.RepositoryPath!, filename);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "dummy");
    }

    private void SetupSimpleStateRef(string refname)
    {
        var id = this.Repo.References.NameToId("HEAD");
        this.Repo.References.Create(refname, in id, true);
    }

    private void AssertStateAndCleanup(GitRepositoryState expected)
    {
        Assert.Equal(expected, this.Repo.State);
        this.Repo.CleanupState();
        Assert.Equal(GitRepositoryState.None, this.Repo.State);
    }

    // No state, with HEAD attached
    [Fact]
    public void NoneWithHeadAttached() => Assert.Equal(GitRepositoryState.None, this.Repo.State);

    // No state, with HEAD detached
    [Fact]
    public void NoneWithHeadDetached()
    {
        this.Repo.DetachHead();
        Assert.Equal(GitRepositoryState.None, this.Repo.State);
    }

    [Fact]
    public void Merge()
    {
        this.SetupSimpleStateFile("MERGE_HEAD");
        this.AssertStateAndCleanup(GitRepositoryState.Merge);
    }

    [Fact]
    public void Revert()
    {
        this.SetupSimpleStateRef("REVERT_HEAD");
        this.AssertStateAndCleanup(GitRepositoryState.Revert);
    }

    [Fact]
    public void RevertSequence()
    {
        this.SetupSimpleStateRef("REVERT_HEAD");
        this.SetupSimpleStateFile("sequencer/todo");
        this.AssertStateAndCleanup(GitRepositoryState.RevertSequence);
    }

    [Fact]
    public void CherryPick()
    {
        this.SetupSimpleStateRef("CHERRY_PICK_HEAD");
        this.AssertStateAndCleanup(GitRepositoryState.CherryPick);
    }

    [Fact]
    public void CherryPickSequence()
    {
        this.SetupSimpleStateRef("CHERRY_PICK_HEAD");
        this.SetupSimpleStateFile("sequencer/todo");
        this.AssertStateAndCleanup(GitRepositoryState.CherryPickSequence);
    }

    [Fact]
    public void Bisect()
    {
        this.SetupSimpleStateFile("BISECT_LOG");
        this.AssertStateAndCleanup(GitRepositoryState.Bisect);
    }

    [Fact]
    public void RebaseInteractive()
    {
        this.SetupSimpleStateFile("rebase-merge/interactive");
        this.AssertStateAndCleanup(GitRepositoryState.RebaseInteractive);
    }

    [Fact]
    public void RebaseMerge()
    {
        this.SetupSimpleStateFile("rebase-merge/whatever");
        this.AssertStateAndCleanup(GitRepositoryState.RebaseMerge);
    }

    [Fact]
    public void Rebase()
    {
        this.SetupSimpleStateFile("rebase-apply/rebasing");
        this.AssertStateAndCleanup(GitRepositoryState.Rebase);
    }

    [Fact]
    public void ApplyMailbox()
    {
        this.SetupSimpleStateFile("rebase-apply/applying");
        this.AssertStateAndCleanup(GitRepositoryState.ApplyMailbox);
    }

    [Fact]
    public void ApplyMailboxOrRebase()
    {
        this.SetupSimpleStateFile("rebase-apply/whatever");
        this.AssertStateAndCleanup(GitRepositoryState.ApplyMailboxOrRebase);
    }
}

/// <summary>
/// Hashing files: <see cref="GitRepository.HashFile"/> and
/// <see cref="GitObjectDatabase.Hash(string, GitObjectType, GitObjectIDType)"/>.
/// </summary>
public class RepoHashFileTests : SharpGit2RepositoryTestBase
{
    public RepoHashFileTests()
    {
        this.InitSandbox(nameof(RepoHashFileTests), null, "status");
    }

    private GitRepository Repo => this.Repository!;

    private static GitObjectID Unfiltered(string path) => GitObjectDatabase.Hash(path, GitObjectType.Blob);

    [Fact]
    public void Simple()
    {
        string full = Path.Combine(this.SandboxPath, "current_file");

        // with a repository relative path
        Assert.Equal(Unfiltered(full), this.Repo.HashFile("current_file"));

        // with a full path
        Assert.Equal(Unfiltered(full), this.Repo.HashFile(full));

        // with an invalid type
        Assert.ThrowsAny<GitException>(() => this.Repo.HashFile(full, (GitObjectType)6));
    }

    private void SetupFiltering()
    {
        this.Repo.Config.Set("core.autocrlf", true);
        File.AppendAllText(Path.Combine(this.SandboxPath, ".gitattributes"), "*.txt text\n*.bin binary\n\n");
    }

    [Fact]
    public void FilteredInWorkdir()
    {
        this.SetupFiltering();

        string txt = Path.Combine(this.SandboxPath, "testfile.txt");
        string bin = Path.Combine(this.SandboxPath, "testfile.bin");

        // some sample content with CRLF in it
        File.WriteAllText(txt, "content\r\n");
        File.WriteAllText(bin, "other\r\nstuff\r\n");

        // not equal because of filtering, by relative and by absolute path
        Assert.NotEqual(Unfiltered(txt), this.Repo.HashFile("testfile.txt"));
        Assert.NotEqual(Unfiltered(txt), this.Repo.HashFile(txt));

        // equal because the filter is binary
        Assert.Equal(Unfiltered(bin), this.Repo.HashFile("testfile.bin"));
        Assert.Equal(Unfiltered(bin), this.Repo.HashFile(bin));

        // Equal when the path gets binary filtering
        Assert.Equal(Unfiltered(txt), this.Repo.HashFile("testfile.txt", GitObjectType.Blob, "foo.bin"));
        Assert.Equal(Unfiltered(txt), this.Repo.HashFile(txt, GitObjectType.Blob, "foo.bin"));

        // Not equal when the path gets text filtering
        Assert.NotEqual(Unfiltered(bin), this.Repo.HashFile("testfile.bin", GitObjectType.Blob, "foo.txt"));
        Assert.NotEqual(Unfiltered(bin), this.Repo.HashFile(bin, GitObjectType.Blob, "foo.txt"));

        // Equal when the path is empty, which turns filtering off
        Assert.Equal(Unfiltered(txt), this.Repo.HashFile("testfile.txt", GitObjectType.Blob, ""));
        Assert.Equal(Unfiltered(bin), this.Repo.HashFile("testfile.bin", GitObjectType.Blob, ""));
        Assert.Equal(Unfiltered(txt), this.Repo.HashFile(txt, GitObjectType.Blob, ""));
        Assert.Equal(Unfiltered(bin), this.Repo.HashFile(bin, GitObjectType.Blob, ""));

        // some hash type failures
        Assert.ThrowsAny<GitException>(() => this.Repo.HashFile("testfile.txt", GitObjectType.Any));
    }

    [Fact]
    public void FilteredOutsideWorkdir()
    {
        this.SetupFiltering();

        string absolute = Path.Combine(Path.GetDirectoryName(this.SandboxPath)!, "absolute");
        Directory.CreateDirectory(absolute);

        string txt = Path.Combine(absolute, "testfile.txt");
        string bin = Path.Combine(absolute, "testfile.bin");

        File.WriteAllText(txt, "content\r\n");
        File.WriteAllText(bin, "other\r\nstuff\r\n");

        // not equal because of filtering
        Assert.NotEqual(Unfiltered(txt), this.Repo.HashFile(txt, GitObjectType.Blob, "testfile.txt"));

        // equal because the filter is binary
        Assert.Equal(Unfiltered(bin), this.Repo.HashFile(bin, GitObjectType.Blob, "testfile.bin"));

        // Equal, since nothing is filtered for a path outside the working directory unless a path is given
        Assert.Equal(Unfiltered(txt), this.Repo.HashFile(txt));
        Assert.Equal(Unfiltered(bin), this.Repo.HashFile(bin));
    }
}

/// <summary>
/// HEAD of a repository. <see cref="GitRepository.GetHead"/> returns <see langword="null"/> for an unborn HEAD.
/// </summary>
public class RepoHeadTests : SharpGit2RepositoryTestBase
{
    public RepoHeadTests()
    {
        this.InitSandbox(nameof(RepoHeadTests), null, "testrepo.git");
        this.Repository!.SetIdentity("Foo Bar", "foo@example.com");
    }

    private GitRepository Repo => this.Repository!;

    private void AssertHeadIsCorrectlyDetached()
    {
        Assert.True(this.Repo.IsHeadDetached);

        var head = this.Repo.GetHead();
        Assert.NotNull(head);
        Assert.IsType<GitCommit>(this.Repo.Objects.Lookup(in head.DirectTarget, GitObjectType.Commit));
    }

    [Fact]
    public void UnbornHead()
    {
        Assert.False(this.Repo.IsHeadDetached);

        RepoHelpers.MakeHeadUnborn(this.Repo, RepoHelpers.NonExistingHead);
        Assert.True(this.Repo.IsHeadUnborn);

        // Restore the repository to its original state
        this.Repo.References.Create("HEAD", "refs/heads/master", true);
        Assert.False(this.Repo.IsHeadUnborn);
    }

    // SetHead attaches HEAD to an unborn branch when the branch doesn't exist
    [Fact]
    public void SetHeadAttachesHeadToAnUnbornBranch()
    {
        this.Repo.SetHead("refs/heads/doesnt/exist/yet");

        Assert.False(this.Repo.IsHeadDetached);
        Assert.Null(this.Repo.GetHead());
        Assert.True(this.Repo.IsHeadUnborn);
    }

    // SetHead fails with a not-found error when the reference doesn't exist
    [Fact]
    public void SetHeadThrowsWhenTheReferenceDoesNotExist()
    {
        Assert.Throws<GitReferenceNotFoundException>(() => this.Repo.SetHead("refs/tags/doesnt/exist/yet"));
    }

    // SetHead fails when the reference points to a non-commit
    [Fact]
    public void SetHeadFailsWhenTheReferencePointsToANonCommitish()
    {
        Assert.ThrowsAny<Exception>(() => this.Repo.SetHead("refs/tags/point_to_blob"));
    }

    // SetHead attaches HEAD when the reference points to a branch
    [Fact]
    public void SetHeadAttachesHeadToABranch()
    {
        this.Repo.SetHead("refs/heads/br2");

        Assert.False(this.Repo.IsHeadDetached);
        Assert.Equal("refs/heads/br2", this.Repo.GetHead()!.ReferenceName);
    }

    // SetHead detaches HEAD when the reference doesn't point to a branch
    [Fact]
    public void SetHeadDetachesHeadForANonBranch()
    {
        this.Repo.SetHead("refs/tags/test");

        this.AssertHeadIsCorrectlyDetached();
    }

    // SetHead detached fails with a not-found error when the object doesn't exist
    [Fact]
    public void SetHeadDetachedThrowsWhenTheObjectDoesNotExist()
    {
        var id = GitObjectID.Parse("deadbeefdeadbeefdeadbeefdeadbeefdeadbeef", GitObjectIDType.SHA1);

        Assert.Throws<GitObjectNotFoundException>(() => this.Repo.SetHeadDetached(in id));
    }

    // SetHead detached fails when the object isn't a commit-ish
    [Fact]
    public void SetHeadDetachedFailsWhenTheObjectIsNotACommitish()
    {
        var blob = this.Repo.RevParseSingle("point_to_blob");
        Assert.NotNull(blob);

        Assert.ThrowsAny<Exception>(() => this.Repo.SetHeadDetached(in blob.ObjectID));
    }

    // SetHead detached detaches HEAD and points it at the peeled commit
    [Fact]
    public void SetHeadDetachedPointsToThePeeledCommit()
    {
        var tag = this.Repo.RevParseSingle("tags/test");
        Assert.IsType<GitTag>(tag);

        this.Repo.SetHeadDetached(in tag.ObjectID);

        this.AssertHeadIsCorrectlyDetached();
    }

    // DetachHead detaches HEAD and points it at the peeled commit
    [Fact]
    public void DetachHeadPointsToThePeeledCommit()
    {
        Assert.False(this.Repo.IsHeadDetached);

        this.Repo.DetachHead();

        this.AssertHeadIsCorrectlyDetached();
    }

    // DetachHead fails when HEAD points to a non-commit-ish
    [Fact]
    public void DetachHeadFailsForANonCommitish()
    {
        this.Repo.References.Create("HEAD", "refs/tags/point_to_blob", true);

        Assert.ThrowsAny<Exception>(() => this.Repo.DetachHead());
    }

    // Detaching an unborn branch fails with an unborn-branch error
    [Fact]
    public void DetachingAnUnbornBranch()
    {
        RepoHelpers.MakeHeadUnborn(this.Repo, RepoHelpers.NonExistingHead);

        Assert.Throws<GitUnbornBranchException>(() => this.Repo.DetachHead());
    }

    // Retrieving an unborn branch fails with an unborn-branch error
    [Fact]
    public void RetrievingAnUnbornBranch()
    {
        RepoHelpers.MakeHeadUnborn(this.Repo, RepoHelpers.NonExistingHead);

        Assert.Null(this.Repo.GetHead());
    }

    // Retrieving a missing HEAD fails with a not-found error
    [Fact]
    public void RetrievingAMissingHead()
    {
        RepoHelpers.DeleteHead(this.Repo);

        Assert.Throws<GitReferenceNotFoundException>(() => this.Repo.GetHead());
    }

    [Fact]
    public void CanTellIfAnUnbornHeadIsDetached()
    {
        RepoHelpers.MakeHeadUnborn(this.Repo, RepoHelpers.NonExistingHead);

        Assert.False(this.Repo.IsHeadDetached);
    }
}
