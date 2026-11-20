namespace SharpGit2.Managed.Tests.References;

/// <summary>
/// Reading and writing the reflogs of references.
/// </summary>
/// <remarks>
/// An invalid reference name throws <see cref="GitInvalidReferenceNameException"/>, and a directory conflict
/// throws <see cref="GitDirectoryException"/>.
/// </remarks>
public class ReflogTests : SharpGit2RepositoryTestBase
{
    private const string NewRef = "refs/heads/test-reflog";
    private const string CurrentMasterTip = "a65fedf39aefe402d3bb6e24df4d4f5fe4547750";
    private const string CommitMessage = "commit: bla bla";

    public ReflogTests()
    {
        this.InitSandbox(nameof(ReflogTests), null, "testrepo.git");
    }

    private string LogPath(string referenceName) => Path.Combine(this.Repository!.RepositoryPath!, "logs", referenceName);

    private bool HasFilesFormat => RepositoryHasRefFormat(this.Repository!, "files");

    private static void AssertSignature(GitSignature expected, GitSignature actual)
    {
        Assert.NotNull(actual);
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.Email, actual.Email);
        Assert.Equal(expected.When.Offset, actual.When.Offset);
        Assert.Equal(expected.When.ToUnixTimeSeconds(), actual.When.ToUnixTimeSeconds());
    }

    private void AssertAppends(GitSignature committer, in GitObjectID oid)
    {
        // Reopen a new instance of the repository
        using var repo2 = GitRepository.Open(this.Repository!.RepositoryPath, GitRepositoryOpenFlags.Bare);

        // Lookup the previously created branch
        _ = repo2.References.Lookup(NewRef);

        // Read the reflog of this branch and parse it
        var reflog = repo2.ReferenceLogs.Read(NewRef);
        Assert.Equal(3, reflog.Count);

        // The first entry is the creation of the branch
        var entry = reflog[2];
        Assert.True(entry.OldId.IsZero);

        entry = reflog[1];
        AssertSignature(committer, entry.Committer);
        Assert.Equal(oid, entry.OldId);
        Assert.Equal(oid, entry.NewId);
        Assert.Null(entry.Message);

        entry = reflog[0];
        AssertSignature(committer, entry.Committer);
        Assert.Equal(oid, entry.NewId);
        Assert.Equal(CommitMessage, entry.Message);
    }

    [Fact]
    public void AppendThenRead()
    {
        // Create a new branch that points at HEAD
        var oid = GitObjectID.Parse(CurrentMasterTip, GitObjectIDType.SHA1);
        this.Repository!.References.Create(NewRef, in oid, false);

        var committer = GitSignature.Now("foo", "foo@bar");

        var reflog = this.Repository.ReferenceLogs.Read(NewRef);
        reflog.Append(in oid, committer, null);
        reflog.Append(in oid, committer, CommitMessage + "\n");
        reflog.Write();

        this.AssertAppends(committer, in oid);
    }

    [Fact]
    public void RenamingTheReferenceMovesTheReflog()
    {
        string masterLogPath = this.LogPath("refs/heads/master");
        string movedLogPath = this.LogPath("refs/moved");

        if (this.HasFilesFormat)
        {
            Assert.True(File.Exists(masterLogPath));
            Assert.False(File.Exists(movedLogPath));
        }

        var master = this.Repository!.References.Lookup("refs/heads/master");
        master.Rename("refs/moved", false);

        if (this.HasFilesFormat)
        {
            Assert.False(File.Exists(masterLogPath));
            Assert.True(File.Exists(movedLogPath));
        }
    }

    [Fact]
    public void DeletingTheReferenceDeletesTheReflog()
    {
        string masterLogPath = this.LogPath("refs/heads/master");

        if (this.HasFilesFormat)
        {
            Assert.True(File.Exists(masterLogPath));
        }

        var master = this.Repository!.References.Lookup("refs/heads/master");
        master.Delete();

        if (this.HasFilesFormat)
        {
            Assert.False(File.Exists(masterLogPath));
        }
    }

    [Fact]
    public void RemovesEmptyReflogDir()
    {
        // Create a new branch that points at HEAD
        var id = GitObjectID.Parse(CurrentMasterTip, GitObjectIDType.SHA1);
        var reference = this.Repository!.References.Create("refs/heads/new-dir/new-head", in id, false);

        string logPath = this.LogPath("refs/heads/new-dir/new-head");

        if (this.HasFilesFormat)
        {
            Assert.True(File.Exists(logPath));
        }

        reference.Delete();

        // Creating the reference succeeds, since new-dir is empty
        this.Repository.References.Create("refs/heads/new-dir", in id, false);
    }

    [Fact]
    public void FailsGracefullyOnNonEmptyReflogDir()
    {
        // Create a new branch that points at HEAD
        var id = GitObjectID.Parse(CurrentMasterTip, GitObjectIDType.SHA1);
        this.Repository!.References.Create("refs/heads/new-dir/new-head", in id, false);

        string logPath = this.LogPath("refs/heads/new-dir/new-head");

        if (this.HasFilesFormat)
        {
            Assert.True(File.Exists(logPath));

            // delete the ref manually, leave the reflog
            File.Delete(Path.Combine(this.Repository.RepositoryPath!, "refs/heads/new-dir/new-head"));
        }

        // Creating the reference fails, since new-dir still contains reflogs
        Assert.Throws<GitDirectoryException>(() => this.Repository.References.Create("refs/heads/new-dir", in id, false));
    }

    private void AssertHasReflog(bool expected, string name)
    {
        Assert.Equal(expected, this.Repository!.References.HasLog(name));
    }

    [Fact]
    public void ReferenceHasReflog()
    {
        this.AssertHasReflog(true, "HEAD");
        this.AssertHasReflog(true, "refs/heads/master");
        this.AssertHasReflog(false, "refs/heads/subtrees");
    }

    [Fact]
    public void ReadingTheReflogFromAReferenceWithNoLogReturnsAnEmptyOne()
    {
        const string RefName = "refs/heads/subtrees";

        if (this.HasFilesFormat)
        {
            Assert.False(File.Exists(this.LogPath(RefName)));
        }

        var reflog = this.Repository!.ReferenceLogs.Read(RefName);

        Assert.Empty(reflog);
    }

    [Fact]
    public void ReadingAReflogWithInvalidFormatSucceeds()
    {
        const string RefName = "refs/heads/newline";
        const string RefMessage =
            "Reflog*message with a newline and enough content after it to pass the GIT_REFLOG_SIZE_MIN check inside reflog_parse.";

        Assert.SkipUnless(this.HasFilesFormat, "the files backend's reflog format only");

        // Create a new branch.
        var id = GitObjectID.Parse(CurrentMasterTip, GitObjectIDType.SHA1);
        this.Repository!.References.Create(RefName, in id, true, RefMessage);

        // Corrupt the branch reflog by putting a newline inside the reflog message,
        // replacing a '*' with a newline.
        string logPath = this.LogPath(RefName);
        string contents = File.ReadAllText(logPath);
        int star = contents.IndexOf('*');
        Assert.True(star >= 0);
        File.WriteAllText(logPath, string.Concat(contents.AsSpan(0, star), "\n", contents.AsSpan(star + 1)));

        // Check that the file was rewritten and now has a newline where expected
        Assert.Contains("Reflog\nmessage", File.ReadAllText(logPath));

        var reflog = this.Repository.ReferenceLogs.Read(RefName);
        Assert.NotEmpty(reflog);
        Assert.Equal("Reflog", reflog[0].Message);
    }

    [Fact]
    public void CannotWriteAMovedReflog()
    {
        Assert.SkipUnless(this.HasFilesFormat, "the files backend only");

        var master = this.Repository!.References.Lookup("refs/heads/master");
        var reflog = this.Repository.ReferenceLogs.Read("refs/heads/master");

        reflog.Write();

        master.Rename("refs/moved", false);

        Assert.ThrowsAny<GitException>(reflog.Write);
    }

    [Fact]
    public void RenamingWithAnInvalidNameThrowsInvalidSpec()
    {
        Assert.Throws<GitInvalidReferenceNameException>(
            () => this.Repository!.ReferenceLogs.Rename("refs/heads/master", "refs/heads/Inv@{id"));
    }

    [Fact]
    public void WriteOnlyStdLocations()
    {
        var id = GitObjectID.Parse(CurrentMasterTip, GitObjectIDType.SHA1);

        this.Repository!.References.Create("refs/heads/foo", in id, true);
        this.Repository.References.Create("refs/tags/foo", in id, true);
        this.Repository.References.Create("refs/notes/foo", in id, true);

        this.AssertHasReflog(true, "refs/heads/foo");
        this.AssertHasReflog(false, "refs/tags/foo");
        this.AssertHasReflog(true, "refs/notes/foo");
    }

    [Fact]
    public void WriteWhenExplicitlyActive()
    {
        Assert.SkipUnless(this.HasFilesFormat, "the files backend only");

        var id = GitObjectID.Parse(CurrentMasterTip, GitObjectIDType.SHA1);

        this.Repository!.References.EnsureLog("refs/tags/foo");

        this.Repository.References.Create("refs/tags/foo", in id, true);
        this.AssertHasReflog(true, "refs/tags/foo");
    }

    [Fact]
    public void AppendToHEADWhenChangingCurrentBranch()
    {
        int nlogs = ReflogHelpers.EntryCount(this.Repository!, "HEAD");

        // Move it back
        var id = GitObjectID.Parse("be3563ae3f795b2b4353bcce3a527ad0a4f7f644", GitObjectIDType.SHA1);
        this.Repository!.References.Create("refs/heads/master", in id, true);

        int nlogsAfter = ReflogHelpers.EntryCount(this.Repository, "HEAD");

        Assert.Equal(nlogs + 1, nlogsAfter);
    }

    [Fact]
    public void DoNotAppendWhenNoUpdate()
    {
        int nlogs = ReflogHelpers.EntryCount(this.Repository!, "HEAD");

        var reference = this.Repository!.References.Lookup("refs/heads/master");
        this.Repository.References.Create("refs/heads/master", in reference.DirectTarget, true);

        int nlogsAfter = ReflogHelpers.EntryCount(this.Repository, "HEAD");

        Assert.Equal(nlogs, nlogsAfter);
    }

    private void AssertNoReflogUpdate()
    {
        int nlogs = ReflogHelpers.EntryCount(this.Repository!, "HEAD");
        int nlogsMaster = ReflogHelpers.EntryCount(this.Repository!, "refs/heads/master");

        // Move it back
        var id = GitObjectID.Parse("be3563ae3f795b2b4353bcce3a527ad0a4f7f644", GitObjectIDType.SHA1);
        this.Repository!.References.Create("refs/heads/master", in id, true);

        int nlogsAfter = ReflogHelpers.EntryCount(this.Repository, "HEAD");
        int nlogsMasterAfter = ReflogHelpers.EntryCount(this.Repository, "refs/heads/master");

        Assert.Equal(nlogs, nlogsAfter);
        Assert.Equal(nlogsMaster, nlogsMasterAfter);
    }

    [Fact]
    public void LogAllRefUpdatesBareSetFalse()
    {
        this.Repository!.Config.Set("core.logallrefupdates", false);

        this.AssertNoReflogUpdate();
    }

    [Fact]
    public void LogAllRefUpdatesBareSetAlways()
    {
        this.Repository!.Config.Set("core.logallrefupdates", "always");

        var id = GitObjectID.Parse("be3563ae3f795b2b4353bcce3a527ad0a4f7f644", GitObjectIDType.SHA1);
        this.Repository.References.Create("refs/bork", in id, true, "message");

        var log = this.Repository.ReferenceLogs.Read("refs/bork");
        Assert.Single(log);
        Assert.Equal("message", log[0].Message);
    }

    [Fact]
    public void LogAllRefUpdatesBareUnset()
    {
        this.Repository!.Config.DeleteEntry("core.logallrefupdates");

        this.AssertNoReflogUpdate();
    }

    [Fact]
    public void LogAllRefUpdatesNonBareSetFalse()
    {
        this.CleanupSandbox();
        this.InitSandbox(nameof(ReflogTests), nameof(LogAllRefUpdatesNonBareSetFalse), "testrepo");

        this.Repository!.Config.Set("core.logallrefupdates", false);

        this.AssertNoReflogUpdate();
    }

    // Deleting a reflog, and a successful rename, through the public API
    [Fact]
    public void RenameAndDeleteMoveAndRemoveTheReflog()
    {
        int count = ReflogHelpers.EntryCount(this.Repository!, "refs/heads/master");
        Assert.True(count > 0);

        this.Repository!.ReferenceLogs.Rename("refs/heads/master", "refs/heads/renamed-log");

        Assert.False(this.Repository.References.HasLog("refs/heads/master"));
        Assert.True(this.Repository.References.HasLog("refs/heads/renamed-log"));
        Assert.Equal(count, ReflogHelpers.EntryCount(this.Repository, "refs/heads/renamed-log"));
        // Only the log moves
        Assert.True(this.Repository.References.Exists("refs/heads/master"));

        this.Repository.ReferenceLogs.Delete("refs/heads/renamed-log");

        Assert.False(this.Repository.References.HasLog("refs/heads/renamed-log"));
        Assert.Empty(this.Repository.ReferenceLogs.Read("refs/heads/renamed-log"));
    }
}
