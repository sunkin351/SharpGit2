using Mono.Unix.Native;

using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Tree;

using Xunit.Sdk;

namespace SharpGit2.Managed.Tests.Checkout;

/// <summary>
/// Tests checking out the index.
/// </summary>
public class CheckoutIndexTests : CheckoutTestBase
{
    public CheckoutIndexTests()
    {
        this.InitSandbox(nameof(CheckoutIndexTests), null, "testrepo");

        this.ResetIndexToTreeish(this.Repo.GetHeadTree());

        File.WriteAllText(this.P("testrepo/.gitattributes"), "* text eol=lf\n");
    }

    // Commits the current index with the given message
    private void CommitFromIndex(string message)
    {
        var index = this.Repo.Index;
        var treeId = index.WriteTree();
        var signature = new GitSignature("Libgit2 Tester", "libgit2-test@github.com", DateTimeOffset.UtcNow);

        GitObjectID[] parents = this.Repo.GetHead() is { } head ? [head.Peel(GitObjectType.Commit).ObjectID] : [];

        this.Repo.CreateCommitInternal("HEAD", signature, signature, message, null, in treeId, parents, true);
    }

    [Fact]
    public void CannotCheckoutABareRepository()
    {
        this.CleanupSandbox();
        this.InitSandbox(nameof(CheckoutIndexTests), null, "testrepo.git");

        Assert.ThrowsAny<GitException>(() => this.Repo.CheckoutIndex());
    }

    [Fact]
    public void CanCreateMissingFiles()
    {
        Assert.False(this.IsFile("testrepo/README"));
        Assert.False(this.IsFile("testrepo/branch_file.txt"));
        Assert.False(this.IsFile("testrepo/new.txt"));

        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.RecreateMissing };

        this.Repo.CheckoutIndex(null, options);

        this.CheckFileContents("testrepo/README", "hey there\n");
        this.CheckFileContents("testrepo/branch_file.txt", "hi\nbye!\n");
        this.CheckFileContents("testrepo/new.txt", "my new file\n");
    }

    [Fact]
    public void CanRemoveUntrackedFiles()
    {
        Directory.CreateDirectory(this.P("testrepo/dir/subdir/subsubdir"));
        this.MakeFile("testrepo/dir/one", "one\n");
        this.MakeFile("testrepo/dir/subdir/two", "two\n");

        Assert.True(this.IsDirectory("testrepo/dir/subdir/subsubdir"));

        var options = new GitCheckoutOptions
        {
            Strategy = GitCheckoutStrategy.RecreateMissing | GitCheckoutStrategy.RemoveUntracked
        };

        this.Repo.CheckoutIndex(null, options);

        Assert.False(this.IsDirectory("testrepo/dir"));
    }

    [Fact]
    public void CanDisablePathspecMatch()
    {
        // Reset to the beginning of history (just a README file)
        var options = new GitCheckoutOptions
        {
            Strategy = GitCheckoutStrategy.Force | GitCheckoutStrategy.RemoveUntracked
        };

        var obj = this.RevParse("8496071c1b46c854b31185ea97743be6a8774479");
        this.Repo.CheckoutTree(obj, options);
        this.Repo.SetHeadDetached(obj.ObjectID);

        var index = this.Repo.Index;

        // Create 4 files and commit them
        this.MakeFile("testrepo/test9.txt", "original\n");
        this.MakeFile("testrepo/test10.txt", "original\n");
        this.MakeFile("testrepo/test11.txt", "original\n");
        this.MakeFile("testrepo/test12.txt", "original\n");

        index.AddByPath("test9.txt");
        index.AddByPath("test10.txt");
        index.AddByPath("test11.txt");
        index.AddByPath("test12.txt");
        index.Write();

        this.CommitFromIndex("commit our test files");

        // Modify the content of the 4 files
        this.MakeFile("testrepo/test9.txt", "modified\n");
        this.MakeFile("testrepo/test10.txt", "modified\n");
        this.MakeFile("testrepo/test11.txt", "modified\n");
        this.MakeFile("testrepo/test12.txt", "modified\n");

        // Check out only test10.txt and test11.txt
        options.Strategy = GitCheckoutStrategy.Force | GitCheckoutStrategy.DisablePathspecMatch;
        options.Paths = ["test10.txt", "test11.txt"];
        this.Repo.CheckoutIndex(null, options);

        // Only test10.txt and test11.txt should be reverted to their original content
        this.CheckFileContents("testrepo/test9.txt", "modified\n");
        this.CheckFileContents("testrepo/test10.txt", "original\n");
        this.CheckFileContents("testrepo/test11.txt", "original\n");
        this.CheckFileContents("testrepo/test12.txt", "modified\n");
    }

    [Fact]
    public void HonorTheSpecifiedPathspecs()
    {
        var options = new GitCheckoutOptions { Paths = ["*.txt"] };

        Assert.False(this.IsFile("testrepo/README"));
        Assert.False(this.IsFile("testrepo/branch_file.txt"));
        Assert.False(this.IsFile("testrepo/new.txt"));

        options.Strategy = GitCheckoutStrategy.RecreateMissing;

        this.Repo.CheckoutIndex(null, options);

        Assert.False(this.IsFile("testrepo/README"));
        this.CheckFileContents("testrepo/branch_file.txt", "hi\nbye!\n");
        this.CheckFileContents("testrepo/new.txt", "my new file\n");
    }

    [Fact]
    public void HonorTheGitattributesDirectives()
    {
        this.MakeFile("testrepo/.gitattributes", "branch_file.txt text eol=crlf\nnew.txt text eol=lf\n");
        this.Repo.Config.Set("core.autocrlf", false);

        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.RecreateMissing };

        this.Repo.CheckoutIndex(null, options);

        this.CheckFileContents("testrepo/README", "hey there\n");
        this.CheckFileContents("testrepo/new.txt", "my new file\n");
        this.CheckFileContents("testrepo/branch_file.txt", "hi\r\nbye!\r\n");
    }

    [Fact(Skip = "Windows only (core.autocrlf true only converts there)")]
    public void HonorCoreautocrlfSettingSetToTrue()
    {
    }

    // Populates the working directory with symlinks
    private void PopulateSymlinkWorkdir()
    {
        string url = this.Repo.RepositoryPath!;

        using var repo = GitRepository.InitRepository(this.P("symlink.git"), true);
        repo.SetWorkingDirectory(this.P("symlink"), true);

        // Delete the origin remote (if it exists) so it can be made again
        try
        {
            repo.Remotes.Delete("origin");
        }
        catch (GitException)
        {
        }

        var origin = repo.Remotes.Create("origin", url);
        origin.FetchAsync().GetAwaiter().GetResult();

        var target = repo.RevParseSingle("remotes/origin/master")!;
        repo.Reset(target, GitResetType.Hard);
    }

    [Fact]
    public void HonorCoresymlinksDefaultTrue()
    {
        Directory.CreateDirectory(this.P("symlink"));

        Assert.SkipUnless(GitPath.SupportsSymlinks(this.P("symlink/test")), "Symbolic links aren't supported");

        this.PopulateSymlinkWorkdir();

        var link = new FileInfo(this.P("symlink/link_to_new.txt"));

        Assert.Equal("new.txt", link.LinkTarget);
        this.CheckFileContents("symlink/link_to_new.txt", "my new file\n");
    }

    [Fact]
    public void HonorCoresymlinksDefaultFalse()
    {
        Directory.CreateDirectory(this.P("symlink"));

        // This test is mostly for Windows, to ensure that an unset core.symlinks is respected even when the platform
        // supports links. Bail on POSIX platforms that support links.
        Assert.SkipWhen(
            !OperatingSystem.IsWindows() && GitPath.SupportsSymlinks(this.P("symlink/test")),
            "Symbolic links are supported");

        this.PopulateSymlinkWorkdir();
        this.CheckFileContents("symlink/link_to_new.txt", "new.txt");
    }

    [Fact]
    public void CoresymlinksSetToTrueFailsWhenUnsupported()
    {
        Assert.SkipWhen(GitPath.SupportsSymlinks(this.P("testrepo/test")), "Symbolic links are supported");

        this.Repo.Config.Set("core.symlinks", true);

        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.RecreateMissing };
        Assert.ThrowsAny<Exception>(() => this.Repo.CheckoutIndex(null, options));
    }

    [Fact]
    public void HonorCoresymlinksSettingSetToTrue()
    {
        Assert.SkipUnless(GitPath.SupportsSymlinks(this.P("testrepo/test")), "Symbolic links aren't supported");

        this.Repo.Config.Set("core.symlinks", true);

        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.RecreateMissing };

        this.Repo.CheckoutIndex(null, options);

        var link = new FileInfo(this.P("testrepo/link_to_new.txt"));

        Assert.Equal("new.txt", link.LinkTarget);
        this.CheckFileContents("testrepo/link_to_new.txt", "my new file\n");
    }

    [Fact]
    public void HonorCoresymlinksSettingSetToFalse()
    {
        this.Repo.Config.Set("core.symlinks", false);

        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.RecreateMissing };

        this.Repo.CheckoutIndex(null, options);

        this.CheckFileContents("testrepo/link_to_new.txt", "new.txt");
    }

    [Fact]
    public void DonotOverwriteModifiedFileByDefault()
    {
        this.MakeFile("testrepo/new.txt", "This isn't what's stored!");

        // Set this up to not fail on conflicts; it still won't have permission to overwrite anything...
        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.AllowConflicts };

        this.Repo.CheckoutIndex(null, options);

        this.CheckFileContents("testrepo/new.txt", "This isn't what's stored!");
    }

    [Fact]
    public void CanOverwriteModifiedFile()
    {
        this.MakeFile("testrepo/new.txt", "This isn't what's stored!");

        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force };

        this.Repo.CheckoutIndex(null, options);

        this.CheckFileContents("testrepo/new.txt", "my new file\n");
    }

    [Fact]
    public void OptionsDisableFilters()
    {
        this.MakeFile("testrepo/.gitattributes", "*.txt text eol=crlf\n");

        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.RecreateMissing, DisableFilters = false };

        this.Repo.CheckoutIndex(null, options);

        this.CheckFileContents("testrepo/new.txt", "my new file\r\n");

        File.Delete(this.P("testrepo/new.txt"));

        options.DisableFilters = true;
        this.Repo.CheckoutIndex(null, options);

        this.CheckFileContents("testrepo/new.txt", "my new file\n");
    }

    // The directory modes test is in CheckoutIndexDirModeTests, as it reads the umask

    [FactOnUnix]
    public void OptionsOverrideFileModes()
    {
        var options = new GitCheckoutOptions
        {
            Strategy = GitCheckoutStrategy.RecreateMissing,
            FileMode = (UnixFileMode)0x1C0 // 0700
        };

        this.Repo.CheckoutIndex(null, options);

        Assert.Equal((UnixFileMode)0x1C0, File.GetUnixFileMode(this.P("testrepo/new.txt")));
    }

    [Fact]
    public void OptionsOpenFlags()
    {
        this.MakeFile("testrepo/new.txt", "hi\n");

        var options = new GitCheckoutOptions
        {
            Strategy = GitCheckoutStrategy.Force | GitCheckoutStrategy.DontRemoveExisting,
            FileOpenMode = FileMode.Append // Create if missing, open for writing, and append
        };

        this.Repo.CheckoutIndex(null, options);

        this.CheckFileContents("testrepo/new.txt", "hi\nmy new file\n");
    }

    [Fact]
    public void CanNotifyOfSkippedFiles()
    {
        this.MakeFile("testrepo/new.txt", "This isn't what's stored!");

        // Tree of HEAD, from git ls-tree:
        // 100644 blob a8233120f6ad708f843d861ce2b7228ec4e3dec6    README
        // 100644 blob 3697d64be941a53d4ae8f6a271e4e3fa56b022cc    branch_file.txt
        // 100644 blob a71586c1dfe8a71c6cbf6c129f404c5642ff31bd    new.txt
        const string file = "new.txt";
        var sha = GitObjectID.Parse("a71586c1dfe8a71c6cbf6c129f404c5642ff31bd");

        var options = new GitCheckoutOptions
        {
            Strategy = GitCheckoutStrategy.RecreateMissing | GitCheckoutStrategy.AllowConflicts,
            NotifyFlags = GitCheckoutNotifyFlags.Conflict,
            Notify = (why, path, baseline, target, _) =>
            {
                Assert.Equal(GitCheckoutNotifyFlags.Conflict, why);
                Assert.Equal(file, path);
                Assert.Equal(sha, baseline!.Value.Id);
                Assert.Equal(sha, target!.Value.Id);
                return true;
            }
        };

        this.Repo.CheckoutIndex(null, options);
    }

    [Fact]
    public void WontNotifyOfExpectedLineEndingChanges()
    {
        File.Delete(this.P("testrepo/.gitattributes"));
        this.Repo.Config.Set("core.autocrlf", true);

        this.MakeFile("testrepo/new.txt", "my new file\r\n");

        var options = new GitCheckoutOptions
        {
            Strategy = GitCheckoutStrategy.RecreateMissing | GitCheckoutStrategy.AllowConflicts,
            NotifyFlags = GitCheckoutNotifyFlags.Conflict,
            Notify = (_, _, _, _, _) => throw new XunitException("No notification expected")
        };

        this.Repo.CheckoutIndex(null, options);
    }

    [Fact]
    public void CallsProgressCallback()
    {
        int calls = 0;

        var options = new GitCheckoutOptions
        {
            Strategy = GitCheckoutStrategy.RecreateMissing,
            Progress = (_, _, _) => calls++
        };

        this.Repo.CheckoutIndex(null, options);
        Assert.True(calls > 0);
    }

    [Fact]
    public void CanOvercomeNameClashes()
    {
        var index = this.Repo.Index;
        index.Clear();

        this.MakeFile("testrepo/path0", "content\r\n");
        Directory.CreateDirectory(this.P("testrepo/path1"));
        this.MakeFile("testrepo/path1/file1", "content\r\n");

        index.AddByPath("path0");
        index.AddByPath("path1/file1");

        File.Delete(this.P("testrepo/path0"));
        Directory.Delete(this.P("testrepo/path1"), true);

        this.MakeFile("testrepo/path1", "content\r\n");
        Directory.CreateDirectory(this.P("testrepo/path0"));
        this.MakeFile("testrepo/path0/file0", "content\r\n");

        Assert.True(this.IsFile("testrepo/path1"));
        Assert.True(this.IsFile("testrepo/path0/file0"));

        var options = new GitCheckoutOptions
        {
            Strategy = GitCheckoutStrategy.RecreateMissing | GitCheckoutStrategy.AllowConflicts
        };
        this.Repo.CheckoutIndex(index, options);

        Assert.True(this.IsFile("testrepo/path1"));
        Assert.True(this.IsFile("testrepo/path0/file0"));

        options.Strategy = GitCheckoutStrategy.Force;
        this.Repo.CheckoutIndex(index, options);

        Assert.True(this.IsFile("testrepo/path0"));
        Assert.True(this.IsFile("testrepo/path1/file1"));
    }

    // The options have no version here

    [Fact]
    public void CanUpdatePrefixedFiles()
    {
        Assert.False(this.IsFile("testrepo/README"));
        Assert.False(this.IsFile("testrepo/branch_file.txt"));
        Assert.False(this.IsFile("testrepo/new.txt"));

        this.MakeFile("testrepo/READ", "content\n");
        this.MakeFile("testrepo/README.after", "content\n");
        Directory.CreateDirectory(this.P("testrepo/branch_file"));
        Directory.CreateDirectory(this.P("testrepo/branch_file/contained_dir"));
        this.MakeFile("testrepo/branch_file/contained_file", "content\n");
        Directory.CreateDirectory(this.P("testrepo/branch_file.txt.after"));

        var options = new GitCheckoutOptions
        {
            Strategy = GitCheckoutStrategy.RecreateMissing | GitCheckoutStrategy.RemoveUntracked
        };

        this.Repo.CheckoutIndex(null, options);

        // RemoveUntracked removes the .gitattributes file before the blobs are written, so they have had CRLF
        // filtering applied on Windows
        this.CheckFileContentsNoCr("testrepo/README", "hey there\n");
        this.CheckFileContentsNoCr("testrepo/branch_file.txt", "hi\nbye!\n");
        this.CheckFileContentsNoCr("testrepo/new.txt", "my new file\n");

        Assert.False(this.Exists("testrepo/READ"));
        Assert.False(this.Exists("testrepo/README.after"));
        Assert.False(this.Exists("testrepo/branch_file"));
        Assert.False(this.Exists("testrepo/branch_file.txt.after"));
    }

    [Fact]
    public void CanCheckoutANewlyInitializedRepository()
    {
        this.CleanupSandbox();
        this.InitSandbox(nameof(CheckoutIndexTests), null, "empty_standard_repo");

        foreach (string file in Directory.EnumerateFiles(this.Repo.RepositoryPath!, "dummy-marker.txt", SearchOption.AllDirectories))
        {
            File.Delete(file);
        }

        this.Repo.CheckoutIndex();
    }

    [Fact]
    public void Issue1397()
    {
        this.CleanupSandbox();
        this.InitSandbox(nameof(CheckoutIndexTests), null, "issue_1397");

        this.Repo.Config.Set("core.autocrlf", true);

        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force };

        this.Repo.CheckoutIndex(null, options);

        this.CheckFileContents("issue_1397/crlf_file.txt", "first line\r\nsecond line\r\nboth with crlf");
    }

    [Fact]
    public void TargetDirectory()
    {
        var cts = new CheckoutCounts();
        var options = cts.Options(GitCheckoutStrategy.RecreateMissing);

        options.TargetDirectory = this.P("alternative");
        Assert.False(this.IsDirectory("alternative"));

        // Create some files that *would* conflict when using the working directory
        this.MakeFile("testrepo/README", "I'm in the way!\n");
        this.MakeFile("testrepo/new.txt", "my new file\n");

        this.Repo.CheckoutIndex(null, options);

        Assert.Equal(0, cts.Untracked);
        Assert.Equal(0, cts.Ignored);
        Assert.Equal(4, cts.Updates);

        this.CheckFileContents("alternative/README", "hey there\n");
        this.CheckFileContents("alternative/branch_file.txt", "hi\nbye!\n");
        this.CheckFileContents("alternative/new.txt", "my new file\n");
    }

    [Fact]
    public void TargetDirectoryFromBare()
    {
        this.CleanupSandbox();
        this.InitSandbox(nameof(CheckoutIndexTests), null, "testrepo.git");

        Assert.True(this.Repo.IsBare);

        var index = this.Repo.Index;
        var head = (GitTree)this.RevParse("HEAD^{tree}");
        index.ReadTree(head);
        index.Write();

        var cts = new CheckoutCounts();
        var options = cts.Options(GitCheckoutStrategy.RecreateMissing);

        // Fail to check out a bare repository
        Assert.ThrowsAny<GitException>(() => this.Repo.CheckoutIndex(null, options));

        options.TargetDirectory = this.P("alternative");
        Assert.False(this.IsDirectory("alternative"));

        this.Repo.CheckoutIndex(null, options);

        Assert.Equal(0, cts.Untracked);
        Assert.Equal(0, cts.Ignored);
        Assert.Equal(3, cts.Updates);

        // The files are filtered where needed, so the CRs are stripped
        this.CheckFileContentsNoCr("alternative/README", "hey there\n");
        this.CheckFileContentsNoCr("alternative/branch_file.txt", "hi\nbye!\n");
        this.CheckFileContentsNoCr("alternative/new.txt", "my new file\n");
    }

    [Fact]
    public void CanGetRepoFromIndex()
    {
        Assert.False(this.IsFile("testrepo/README"));
        Assert.False(this.IsFile("testrepo/branch_file.txt"));
        Assert.False(this.IsFile("testrepo/new.txt"));

        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.RecreateMissing };

        // The index is always checked out from a repository here
        this.Repo.CheckoutIndex(this.Repo.Index, options);

        this.CheckFileContents("testrepo/README", "hey there\n");
        this.CheckFileContents("testrepo/branch_file.txt", "hi\nbye!\n");
        this.CheckFileContents("testrepo/new.txt", "my new file\n");
    }

    // Adds a conflict to the index
    private static void AddConflict(GitIndex index, string path)
    {
        var entry = new GitIndexEntry { Mode = 0x81A4, Path = path };

        entry.Id = GitObjectID.Parse("d427e0b2e138501a3d15cc376077a3631e15bd46");
        entry.Stage = 1;
        index.Add(in entry);

        entry.Id = GitObjectID.Parse("4e886e602529caa9ab11d71f86634bd1b6e0de10");
        entry.Stage = 2;
        index.Add(in entry);

        entry.Id = GitObjectID.Parse("2bd0a343aeef7a2cf0d158478966a6e587ff3863");
        entry.Stage = 3;
        index.Add(in entry);
    }

    [Fact]
    public void WritesConflictFile()
    {
        var index = this.Repo.Index;

        AddConflict(index, "conflicting.txt");
        index.Write();

        this.Repo.CheckoutIndex();

        Assert.Equal(
            "<<<<<<< ours\n"
            + "this file is changed in master and branch\n"
            + "=======\n"
            + "this file is changed in branch and master\n"
            + ">>>>>>> theirs\n",
            File.ReadAllText(this.P("testrepo/conflicting.txt")));
    }

    [Fact]
    public void AddingConflictRemovesStage0()
    {
        var newIndex = new GitIndex(GitObjectIDType.SHA1);

        AddConflict(newIndex, "new.txt");
        this.Repo.CheckoutIndex(newIndex);

        var index = this.Repo.Index;

        Assert.False(index.TryGetByPath("new.txt", 0, out _));
        Assert.True(index.TryGetByPath("new.txt", 1, out _));
        Assert.True(index.TryGetByPath("new.txt", 2, out _));
        Assert.True(index.TryGetByPath("new.txt", 3, out _));
    }

    // core.autocrlf true only converts on Windows
    [FactOnWin32]
    public void ConflictsHonorCoreautocrlf()
    {
        File.Delete(this.P("testrepo/.gitattributes"));
        this.Repo.Config.Set("core.autocrlf", true);

        var index = this.Repo.Index;

        AddConflict(index, "conflicting.txt");
        index.Write();

        this.Repo.CheckoutIndex();

        Assert.Equal(
            "<<<<<<< ours\r\n"
            + "this file is changed in master and branch\r\n"
            + "=======\r\n"
            + "this file is changed in branch and master\r\n"
            + ">>>>>>> theirs\r\n",
            File.ReadAllText(this.P("testrepo/conflicting.txt")));
    }
}

/// <summary>
/// Tests the directory modes of checking out the index, which depend on the umask.
/// </summary>
[Collection(UmaskCollection.Name)]
public class CheckoutIndexDirModeTests : CheckoutTestBase
{
    public CheckoutIndexDirModeTests()
    {
        this.InitSandbox(nameof(CheckoutIndexDirModeTests), null, "testrepo");

        this.ResetIndexToTreeish(this.Repo.GetHeadTree());

        File.WriteAllText(this.P("testrepo/.gitattributes"), "* text eol=lf\n");
    }

    [FactOnUnix]
    public void OptionsDirModes()
    {
        var commit = this.LookupReference("refs/heads/dir");

        this.ResetIndexToTreeish(commit);

        var options = new GitCheckoutOptions
        {
            Strategy = GitCheckoutStrategy.RecreateMissing,
            DirectoryMode = (UnixFileMode)0x1C1 // 0701
        };

        this.Repo.CheckoutIndex(null, options);

        // The umask influences the mode directories are made with
        var previous = Syscall.umask((FilePermissions)0);
        Syscall.umask(previous);
        var umask = (UnixFileMode)(int)previous;

        Assert.Equal((UnixFileMode)0x1C1 & ~umask, File.GetUnixFileMode(this.P("testrepo/a")));

        // File mode test, since this is the 'dir' branch
        Assert.Equal((UnixFileMode)0x1ED & ~umask, File.GetUnixFileMode(this.P("testrepo/a/b.txt")));
    }
}
