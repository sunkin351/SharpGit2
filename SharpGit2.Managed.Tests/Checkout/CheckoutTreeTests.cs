using System.Diagnostics.Metrics;
using System.Text;

using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Status;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests.Checkout;

/// <summary>
/// Tests checking out a tree.
/// </summary>
public class CheckoutTreeTests : CheckoutTestBase
{
    private GitCheckoutOptions opts = new() { Strategy = GitCheckoutStrategy.Force };

    public CheckoutTreeTests()
    {
        this.InitSandbox(nameof(CheckoutTreeTests), null, "testrepo");
    }

    private GitTree SubtreeOf(string commitish, string path)
    {
        var tree = (GitTree)this.RevParse(commitish).Peel(GitObjectType.Tree);

        return this.Repo.Objects.LookupTree(tree.GetEntryByPath(path).ObjectId);
    }

    [Fact]
    public void CannotCheckoutANonTreeish()
    {
        var blob = this.RevParse("a71586c1dfe8a71c6cbf6c129f404c5642ff31bd");

        Assert.ThrowsAny<GitException>(() => this.Repo.CheckoutTree(blob));
    }

    [Fact]
    public void CanCheckoutASubdirectoryFromACommit()
    {
        this.opts.Paths = ["ab/de/"];

        var obj = this.RevParse("subtrees");

        Assert.False(this.IsDirectory("testrepo/ab/"));

        Assert.True(this.Repo.CheckoutTree(obj, this.opts));

        Assert.True(this.IsFile("testrepo/ab/de/2.txt"));
        Assert.True(this.IsFile("testrepo/ab/de/fgh/1.txt"));
    }

    [Fact]
    public void CanCheckoutAndRemoveDirectory()
    {
        Assert.False(this.IsDirectory("testrepo/ab/"));

        // Check out the "subtrees" branch and update HEAD, so that HEAD matches the working tree
        this.Repo.CheckoutTree(this.RevParse("subtrees"), this.opts);
        this.Repo.SetHead("refs/heads/subtrees");

        Assert.True(this.IsDirectory("testrepo/ab/"));
        Assert.True(this.IsFile("testrepo/ab/de/2.txt"));
        Assert.True(this.IsFile("testrepo/ab/de/fgh/1.txt"));

        // Check out the "master" branch and update HEAD, so that HEAD matches the working tree
        this.Repo.CheckoutTree(this.RevParse("master"), this.opts);
        this.Repo.SetHead("refs/heads/master");

        // This directory should no longer exist
        Assert.False(this.IsDirectory("testrepo/ab/"));
    }

    [Fact]
    public void CanCheckoutASubdirectoryFromASubtree()
    {
        this.opts.Paths = ["de/"];

        // "subtrees:ab" (revspecs with a path aren't supported)
        var obj = this.SubtreeOf("subtrees", "ab");

        Assert.False(this.IsDirectory("testrepo/de/"));

        this.Repo.CheckoutTree(obj, this.opts);

        Assert.True(this.IsFile("testrepo/de/2.txt"));
        Assert.True(this.IsFile("testrepo/de/fgh/1.txt"));
    }

    [Fact]
    public void CallsProgressCallback()
    {
        bool wasCalled = false;

        this.opts.Progress = (_, _, _) => wasCalled = true;

        this.Repo.CheckoutTree(this.RevParse("master"), this.opts);

        Assert.True(wasCalled);
    }

    [Fact]
    public void DoesntWriteUnrequestedFilesToWorktree()
    {
        var chomped = this.Lookup("e90810b8df3e80c413d903f631643c716887138d");

        // Strategy None is a dry run: nothing is written from the index into the working tree
        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.None };
        this.Repo.CheckoutTree(chomped, options);

        Assert.False(this.IsFile("testrepo/readme.txt"));
    }

    [Fact]
    public void CanSwitchBranches()
    {
        this.AssertOnBranch("master");

        // Do the first checkout with Force because testrepo's base data may not be clean for a checkout
        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force };

        this.Repo.CheckoutTree(this.LookupReference("refs/heads/dir"), options);
        this.Repo.SetHead("refs/heads/dir");

        Assert.True(this.IsFile("testrepo/README"));
        Assert.True(this.IsFile("testrepo/branch_file.txt"));
        Assert.True(this.IsFile("testrepo/new.txt"));
        Assert.True(this.IsFile("testrepo/a/b.txt"));

        Assert.False(this.IsDirectory("testrepo/ab"));

        this.AssertOnBranch("dir");

        // Do the second checkout safe, because it should be clean after the first
        this.Repo.CheckoutTree(this.LookupReference("refs/heads/subtrees"), options);
        this.Repo.SetHead("refs/heads/subtrees");

        Assert.True(this.IsFile("testrepo/README"));
        Assert.True(this.IsFile("testrepo/branch_file.txt"));
        Assert.True(this.IsFile("testrepo/new.txt"));
        Assert.True(this.IsFile("testrepo/ab/4.txt"));
        Assert.True(this.IsFile("testrepo/ab/c/3.txt"));
        Assert.True(this.IsFile("testrepo/ab/de/2.txt"));
        Assert.True(this.IsFile("testrepo/ab/de/fgh/1.txt"));

        Assert.False(this.IsDirectory("testrepo/a"));

        this.AssertOnBranch("subtrees");
    }

    [Fact]
    public void CanRemoveUntracked()
    {
        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.RemoveUntracked };

        this.MakeFile("testrepo/untracked_file", "as you wish");
        Assert.True(this.IsFile("testrepo/untracked_file"));

        this.Repo.CheckoutHead(options);

        Assert.False(this.IsFile("testrepo/untracked_file"));
    }

    [Fact]
    public void CanRemoveIgnored()
    {
        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.RemoveIgnored };

        this.MakeFile("testrepo/ignored_file", "as you wish");

        this.Repo.AddIgnoreRules("ignored_file\n");

        Assert.True(this.Repo.IsPathIgnored("ignored_file"));

        Assert.True(this.IsFile("testrepo/ignored_file"));

        this.Repo.CheckoutHead(options);

        Assert.False(this.IsFile("testrepo/ignored_file"));
    }

    // Checks out a tree with a blob that is ignored in the working directory
    private void CheckoutTreeWithBlobIgnoredInWorkdir(GitCheckoutStrategy strategy, bool isDirectory)
    {
        this.AssertOnBranch("master");

        // Do the first checkout with Force because testrepo's base data may not be clean for a checkout
        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force };

        this.Repo.CheckoutTree(this.LookupReference("refs/heads/dir"), options);
        this.Repo.SetHead("refs/heads/dir");

        Assert.True(this.IsFile("testrepo/README"));
        Assert.True(this.IsFile("testrepo/branch_file.txt"));
        Assert.True(this.IsFile("testrepo/new.txt"));
        Assert.True(this.IsFile("testrepo/a/b.txt"));

        Assert.False(this.IsDirectory("testrepo/ab"));

        this.AssertOnBranch("dir");

        options.Strategy = strategy;

        if (isDirectory)
        {
            Directory.CreateDirectory(this.P("testrepo/ab"));
            Directory.CreateDirectory(this.P("testrepo/ab/4.txt"));

            this.MakeFile("testrepo/ab/4.txt/file1.txt", "as you wish");
            this.MakeFile("testrepo/ab/4.txt/file2.txt", "foo bar foo");
            this.MakeFile("testrepo/ab/4.txt/file3.txt", "inky blinky pinky clyde");

            Assert.True(this.IsDirectory("testrepo/ab/4.txt"));
        }
        else
        {
            Directory.CreateDirectory(this.P("testrepo/ab"));
            this.MakeFile("testrepo/ab/4.txt", "as you wish");

            Assert.True(this.IsFile("testrepo/ab/4.txt"));
        }

        this.Repo.AddIgnoreRules("ab/4.txt\n");

        Assert.True(this.Repo.IsPathIgnored("ab/4.txt"));

        this.Repo.CheckoutTree(this.LookupReference("refs/heads/subtrees"), options);
    }

    [Fact]
    public void ConflictOnIgnoredWhenNotOverwriting()
    {
        Assert.Throws<GitCheckoutConflictException>(
            () => this.CheckoutTreeWithBlobIgnoredInWorkdir(GitCheckoutStrategy.DontOverwriteIgnored, false));
    }

    [Fact]
    public void CanOverwriteIgnoredByDefault()
    {
        this.CheckoutTreeWithBlobIgnoredInWorkdir(GitCheckoutStrategy.Safe, false);

        this.Repo.SetHead("refs/heads/subtrees");

        Assert.True(this.IsFile("testrepo/ab/4.txt"));

        this.AssertOnBranch("subtrees");
    }

    [Fact]
    public void ConflictOnIgnoredFolderWhenNotOverwriting()
    {
        Assert.Throws<GitCheckoutConflictException>(
            () => this.CheckoutTreeWithBlobIgnoredInWorkdir(GitCheckoutStrategy.DontOverwriteIgnored, true));
    }

    [Fact]
    public void CanOverwriteIgnoredFolderByDefault()
    {
        this.CheckoutTreeWithBlobIgnoredInWorkdir(GitCheckoutStrategy.Safe, true);

        this.Repo.SetHead("refs/heads/subtrees");

        Assert.True(this.IsFile("testrepo/ab/4.txt"));

        this.AssertOnBranch("subtrees");
    }

    [Fact]
    public void CanUpdateOnly()
    {
        // First get things into a known state, by checking out HEAD
        this.AssertOnBranch("master");

        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force };
        this.Repo.CheckoutHead(options);

        Assert.False(this.IsDirectory("testrepo/a"));

        this.CheckFileContentsNoCr("testrepo/branch_file.txt", "hi\nbye!\n");

        // Now check out the branch, but with update only
        options.Strategy = GitCheckoutStrategy.UpdateOnly;

        this.Repo.CheckoutTree(this.LookupReference("refs/heads/dir"), options);
        this.Repo.SetHead("refs/heads/dir");

        this.AssertOnBranch("dir");

        // This would normally have been created (which CanSwitchBranches tests), but with UpdateOnly it isn't
        Assert.False(this.IsDirectory("testrepo/a"));

        // This file should still have been updated
        this.CheckFileContentsNoCr("testrepo/branch_file.txt", "hi\n");
    }

    [Fact]
    public void CanCheckoutWithPattern()
    {
        // Reset to the beginning of history (just a README file)
        this.opts.Strategy = GitCheckoutStrategy.Force | GitCheckoutStrategy.RemoveUntracked;

        var obj = this.RevParse("8496071c1b46c854b31185ea97743be6a8774479");

        this.Repo.CheckoutTree(obj, this.opts);
        this.Repo.SetHeadDetached(obj.ObjectID);

        Assert.True(this.Exists("testrepo/README"));
        Assert.False(this.Exists("testrepo/branch_file.txt"));
        Assert.False(this.Exists("testrepo/link_to_new.txt"));
        Assert.False(this.Exists("testrepo/new.txt"));

        // Now a narrow patterned checkout
        this.opts.Paths = ["[l-z]*.txt"];

        this.Repo.CheckoutTree(this.RevParse("refs/heads/master"), this.opts);

        Assert.True(this.Exists("testrepo/README"));
        Assert.False(this.Exists("testrepo/branch_file.txt"));
        Assert.True(this.Exists("testrepo/link_to_new.txt"));
        Assert.True(this.Exists("testrepo/new.txt"));
    }

    [Fact]
    public void PathlistCheckoutIgnoresNonMatches()
    {
        // Reset to the beginning of history (just a README file)
        this.opts.Strategy = GitCheckoutStrategy.Force | GitCheckoutStrategy.RemoveUntracked;

        this.Repo.CheckoutTree(this.RevParse("refs/heads/master"), this.opts);
        this.Repo.SetHead("refs/heads/master");

        Assert.True(this.Exists("testrepo/README"));
        Assert.True(this.Exists("testrepo/branch_file.txt"));
        Assert.True(this.Exists("testrepo/link_to_new.txt"));
        Assert.True(this.Exists("testrepo/new.txt"));

        var obj = this.RevParse("8496071c1b46c854b31185ea97743be6a8774479");

        this.opts.Strategy = GitCheckoutStrategy.Force | GitCheckoutStrategy.DisablePathspecMatch;
        this.opts.Paths = ["branch_file.txt", "link_to_new.txt"];

        this.Repo.CheckoutTree(obj, this.opts);

        Assert.True(this.Exists("testrepo/README"));
        Assert.False(this.Exists("testrepo/branch_file.txt"));
        Assert.False(this.Exists("testrepo/link_to_new.txt"));
        Assert.True(this.Exists("testrepo/new.txt"));
    }

    [Fact]
    public void CanDisablePatternMatch()
    {
        // Reset to the beginning of history (just a README file)
        this.opts.Strategy = GitCheckoutStrategy.Force | GitCheckoutStrategy.RemoveUntracked;

        var obj = this.RevParse("8496071c1b46c854b31185ea97743be6a8774479");

        this.Repo.CheckoutTree(obj, this.opts);
        this.Repo.SetHeadDetached(obj.ObjectID);

        Assert.False(this.IsFile("testrepo/branch_file.txt"));

        // Now a narrow patterned checkout, but with the pattern disabled
        this.opts.Strategy = GitCheckoutStrategy.DisablePathspecMatch;
        this.opts.Paths = ["b*.txt"];

        var master = this.RevParse("refs/heads/master");

        this.Repo.CheckoutTree(master, this.opts);

        Assert.False(this.IsFile("testrepo/branch_file.txt"));

        // Try again, but allow the pattern match
        this.opts.Strategy = GitCheckoutStrategy.Safe;

        this.Repo.CheckoutTree(master, this.opts);

        Assert.True(this.IsFile("testrepo/branch_file.txt"));
    }

    // Asserts that a conflict is reported for the entry
    private void AssertConflict(string entryPath, string newContent, string parentSha, string commitSha)
    {
        var index = this.Repo.Index;

        // Create a branch pointing at the parent
        var parent = this.RevParse(parentSha);
        var branch = this.Repo.Branches.Create("potential_conflict", (GitCommit)parent, false);

        // Make HEAD point to this branch
        this.Repo.References.Create("HEAD", branch.ReferenceName, true);

        // Check out the parent
        this.opts.Strategy = GitCheckoutStrategy.Force;
        this.Repo.CheckoutTree(parent, this.opts);

        // Makes every index entry match the tree content, as a workaround
        index.ReadTree((GitTree)parent.Peel(GitObjectType.Tree));
        index.Write();

        // Create a conflicting file
        this.MakeFile(Path.Combine("testrepo", entryPath), newContent);

        // Try to check out the original commit
        var commit = this.RevParse(commitSha);

        this.opts.Strategy = GitCheckoutStrategy.Safe;
        Assert.Throws<GitCheckoutConflictException>(() => this.Repo.CheckoutTree(commit, this.opts));

        // Stage the conflicting change
        index.AddByPath(entryPath);
        index.Write();

        Assert.Throws<GitCheckoutConflictException>(() => this.Repo.CheckoutTree(commit, this.opts));
    }

    [Fact]
    public void CheckingOutAConflictingTypeChangeReturnsConflict()
    {
        // The symlink 'link_to_new.txt' first appears in commit 099faba, whose parent is a65fedf
        this.AssertConflict("link_to_new.txt", "old.txt", "a65fedf", "099faba");
    }

    [Fact]
    public void CheckingOutAConflictingTypeChangeReturnsConflict2()
    {
        // Commit cf80f8d adds a directory named 'a/'; a4a7dce is its parent
        this.AssertConflict("a", "hello\n", "a4a7dce", "cf80f8d");
    }

    [Fact]
    public void CheckingOutAConflictingContentChangeReturnsConflict()
    {
        // c47800c adds a symlink named 'branch_file.txt'; 5b5b025 is the parent of 763d71a
        this.AssertConflict("branch_file.txt", "hello\n", "5b5b025", "c47800c");
    }

    [Fact]
    public void DonotUpdateDeletedFileByDefault()
    {
        var ct = new CheckoutCounts();
        var options = ct.Options(GitCheckoutStrategy.Safe);

        var index = this.Repo.Index;

        var oldCommit = this.Lookup("be3563ae3f795b2b4353bcce3a527ad0a4f7f644");
        this.Repo.Reset(oldCommit, GitResetType.Hard);

        File.Delete(this.P("testrepo/branch_file.txt"));
        index.RemoveByPath("branch_file.txt");
        index.Write();

        Assert.False(this.Exists("testrepo/branch_file.txt"));

        var newCommit = this.Lookup("099fabac3a9ea935598528c27f866e34089c2eff");

        Assert.ThrowsAny<GitException>(() => this.Repo.CheckoutTree(newCommit, options));

        Assert.Equal(1, ct.Conflicts);
        Assert.Equal(1, ct.Updates);
    }

    [Fact]
    public void CanCancelCheckoutFromNotify()
    {
        string filename = "new.txt";
        int count = 0;

        this.AssertOnBranch("master");

        var obj = this.LookupReference("refs/heads/dir");

        var options = new GitCheckoutOptions
        {
            NotifyFlags = GitCheckoutNotifyFlags.Updated,
            Notify = (_, path, _, _, _) =>
            {
                count++;
                return path != filename;
            },
            Strategy = GitCheckoutStrategy.Force
        };

        Assert.False(this.Exists("testrepo/new.txt"));

        Assert.False(this.Repo.CheckoutTree(obj, options));

        Assert.False(this.Exists("testrepo/new.txt"));

        // On a case-insensitive file system: a/b.txt, branch_file.txt, new.txt; on a case-sensitive one, README too
        bool caseInsensitive = this.Exists("testrepo/.git/CoNfIg");
        Assert.Equal(caseInsensitive ? 3 : 4, count);

        // And again with a different stopping point
        filename = "README";
        count = 0;

        Assert.False(this.Repo.CheckoutTree(obj, options));

        Assert.False(this.Exists("testrepo/new.txt"));

        Assert.Equal(caseInsensitive ? 4 : 1, count);
    }

    [Fact]
    public void CanCheckoutWithLastWorkdirItemMissing()
    {
        var index = this.Repo.Index;

        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force };

        this.Repo.CheckoutTree(this.LookupReference("refs/heads/master"), options);
        this.Repo.SetHead("refs/heads/master");

        Directory.CreateDirectory(this.P("testrepo/this-is-dir"));
        this.MakeFile("testrepo/this-is-dir/contained_file", "content\n");

        index.AddByPath("this-is-dir/contained_file");
        index.Write();

        var tree = this.Repo.Objects.LookupTree(index.WriteTree());

        File.Delete(this.P("testrepo/this-is-dir/contained_file"));

        // The strategy is set to 1 here, which is no flag (Force is 2)
        options.Strategy = (GitCheckoutStrategy)1;
        this.Repo.CheckoutTree(tree, options);
    }

    [Fact]
    public void Issue1397()
    {
        this.CleanupSandbox();
        this.InitSandbox(nameof(CheckoutTreeTests), null, "issue_1397");

        this.Repo.Config.Set("core.autocrlf", true);

        var tree = this.RevParse("8a7ef04");

        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force };

        this.Repo.CheckoutTree(tree, options);

        this.CheckFileContents("issue_1397/crlf_file.txt", "first line\r\nsecond line\r\nboth with crlf");
    }

    [Fact]
    public void CanWriteToEmptyDirs()
    {
        this.AssertOnBranch("master");

        Directory.CreateDirectory(this.P("testrepo/a"));

        // Do the first checkout with Force because testrepo's base data may not be clean for a checkout
        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force };

        this.Repo.CheckoutTree(this.LookupReference("refs/heads/dir"), options);

        Assert.True(this.IsFile("testrepo/a/b.txt"));
    }

    [Fact(Skip = "Windows only (a directory in use can't be removed there)")]
    public void FailsWhenDirInUse()
    {
    }

    [Fact(Skip = "Windows only (a directory in use can't be removed there)")]
    public void CanContinueWhenDirInUse()
    {
    }

    [Fact]
    public void TargetDirectoryFromBare()
    {
        this.CleanupSandbox();
        this.InitSandbox(nameof(CheckoutTreeTests), null, "testrepo.git");

        Assert.True(this.Repo.IsBare);

        var cts = new CheckoutCounts();
        var options = cts.Options(GitCheckoutStrategy.RecreateMissing);

        var obj = this.LookupReference("HEAD");

        Assert.ThrowsAny<GitException>(() => this.Repo.CheckoutTree(obj, options));

        options.TargetDirectory = this.P("alternative");
        Assert.False(this.IsDirectory("alternative"));

        this.Repo.CheckoutTree(obj, options);

        Assert.Equal(0, cts.Untracked);
        Assert.Equal(0, cts.Ignored);
        Assert.Equal(3, cts.Updates);

        this.CheckFileContentsNoCr("alternative/README", "hey there\n");
        this.CheckFileContentsNoCr("alternative/branch_file.txt", "hi\nbye!\n");
        this.CheckFileContentsNoCr("alternative/new.txt", "my new file\n");

        Directory.Delete(this.P("alternative"), true);
    }

    [Fact]
    public void ExtremelyLongFileName()
    {
        // A UTF-8 string of 83 characters, which takes 249 bytes
        string longName = string.Concat(Enumerable.Repeat("受", 83));
        Assert.Equal(249, Encoding.UTF8.GetByteCount(longName));

        this.opts.Strategy = GitCheckoutStrategy.Force;
        this.Repo.CheckoutTree(this.RevParse("long-file-name"), this.opts);

        string path = $"testrepo/{longName}.txt";
        Assert.True(this.Exists(path));

        this.Repo.CheckoutTree(this.RevParse("master"), this.opts);
        Assert.False(this.Exists(path));
    }

    // Creates a conflict on the given path
    private void CreateConflict(string path)
    {
        var index = this.Repo.Index;

        var entry = new GitIndexEntry { Mode = 0x81A4, Path = path };

        entry.Stage = 1;
        entry.Id = GitObjectID.Parse("d427e0b2e138501a3d15cc376077a3631e15bd46");
        index.Add(in entry);

        entry.Stage = 2;
        entry.Id = GitObjectID.Parse("ee3fa1b8c00aff7fe02065fdb50864bb0d932ccf");
        index.Add(in entry);

        entry.Stage = 3;
        entry.Id = GitObjectID.Parse("2bd0a343aeef7a2cf0d158478966a6e587ff3863");
        index.Add(in entry);

        index.Write();
    }

    [Fact]
    public void FailsWhenConflictsExistInIndex()
    {
        var obj = this.LookupReference("HEAD");

        this.CreateConflict("conflicts.txt");

        Assert.ThrowsAny<GitException>(() => this.Repo.CheckoutTree(obj, new GitCheckoutOptions()));
    }

    [Fact]
    public void FilemodePreservedInIndex()
    {
        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force };
        var index = this.Repo.Index;

        // A freshly added executable
        this.Repo.CheckoutTree(this.Lookup("afe4393b2b2a965f06acf2ca9658eaa01e0cd6b6"), options);
        Assert.True(index.TryGetByPath("executable.txt", 0, out var entry));
        Assert.True(IsExecutable(entry.Mode));

        // Start with a commit that has a text file
        this.Repo.CheckoutTree(this.Lookup("cf80f8de9f1185bf3a05f993f6121880dd0cfbc9"), options);
        Assert.True(index.TryGetByPath("a/b.txt", 0, out entry));
        Assert.False(IsExecutable(entry.Mode));

        // Then check out a commit that makes the text file executable
        this.Repo.CheckoutTree(this.Lookup("144344043ba4d4a405da03de3844aa829ae8be0e"), options);
        Assert.True(index.TryGetByPath("a/b.txt", 0, out entry));
        Assert.True(IsExecutable(entry.Mode));

        // Lastly, check out the text file once more and verify that the exec bit was cleared
        this.Repo.CheckoutTree(this.Lookup("cf80f8de9f1185bf3a05f993f6121880dd0cfbc9"), options);
        Assert.True(index.TryGetByPath("a/b.txt", 0, out entry));
        Assert.False(IsExecutable(entry.Mode));
    }

    // Checks the owner execute bit of a mode
    private static bool IsExecutable(uint mode) => (mode & 0x40) != 0;

    // Reads whether the file on disk is executable
    private bool ReadFileModeIsExecutable(string path)
    {
        return (File.GetUnixFileMode(this.P(Path.Combine("testrepo", path))) & UnixFileMode.UserExecute) != 0;
    }

    [FactOnUnix]
    public void FilemodePreservedInWorkdir()
    {
        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force };

        // A freshly added executable
        this.Repo.CheckoutTree(this.Lookup("afe4393b2b2a965f06acf2ca9658eaa01e0cd6b6"), options);
        Assert.True(this.ReadFileModeIsExecutable("executable.txt"));

        // Start with a commit that has a text file
        this.Repo.CheckoutTree(this.Lookup("cf80f8de9f1185bf3a05f993f6121880dd0cfbc9"), options);
        Assert.False(this.ReadFileModeIsExecutable("a/b.txt"));

        // Then check out a commit that makes the text file executable
        this.Repo.CheckoutTree(this.Lookup("144344043ba4d4a405da03de3844aa829ae8be0e"), options);
        Assert.True(this.ReadFileModeIsExecutable("a/b.txt"));

        // Lastly, check out the text file once more and verify that the exec bit was cleared
        this.Repo.CheckoutTree(this.Lookup("cf80f8de9f1185bf3a05f993f6121880dd0cfbc9"), options);
        Assert.False(this.ReadFileModeIsExecutable("a/b.txt"));
    }

    [Fact]
    public void RemovesConflicts()
    {
        var commit = this.Lookup("afe4393b2b2a965f06acf2ca9658eaa01e0cd6b6");
        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force };

        this.Repo.CheckoutTree(commit, options);

        var index = this.Repo.Index;
        index.Remove("executable.txt", 0);

        this.CreateConflict("executable.txt");
        this.MakeFile("testrepo/executable.txt", "This is the conflict file.\n");

        this.CreateConflict("other.txt");
        this.MakeFile("testrepo/other.txt", "This is another conflict file.\n");

        index.Write();

        this.Repo.CheckoutTree(commit, options);

        for (int stage = 1; stage <= 3; stage++)
        {
            Assert.False(index.TryGetByPath("executable.txt", stage, out _));
            Assert.False(index.TryGetByPath("other.txt", stage, out _));
        }

        Assert.False(this.Exists("testrepo/other.txt"));
    }

    [Fact]
    public void RemovesConflictsOnlyByPathscope()
    {
        var commit = this.Lookup("afe4393b2b2a965f06acf2ca9658eaa01e0cd6b6");
        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force, Paths = ["executable.txt"] };

        this.Repo.CheckoutTree(commit, options);

        var index = this.Repo.Index;
        index.Remove("executable.txt", 0);

        this.CreateConflict("executable.txt");
        this.MakeFile("testrepo/executable.txt", "This is the conflict file.\n");

        this.CreateConflict("other.txt");
        this.MakeFile("testrepo/other.txt", "This is another conflict file.\n");

        index.Write();

        this.Repo.CheckoutTree(commit, options);

        for (int stage = 1; stage <= 3; stage++)
        {
            Assert.False(index.TryGetByPath("executable.txt", stage, out _));
            Assert.True(index.TryGetByPath("other.txt", stage, out _));
        }

        Assert.True(this.Exists("testrepo/other.txt"));
    }

    [Fact]
    public void CaseChangingRename()
    {
        this.AssertOnBranch("master");

        var index = this.Repo.Index;

        // Switch branches, and perform a rename that only changes the case
        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force };

        var dirCommit = (GitCommit)this.LookupReference("refs/heads/dir");

        this.Repo.CheckoutTree(dirCommit, options);
        this.Repo.SetHead("refs/heads/dir");

        Assert.True(this.IsFile("testrepo/README"));
        bool caseSensitive = !this.IsFile("testrepo/readme");

        Assert.True(index.TryGetByPath("README", 0, out var entry));
        Assert.Equal("README", entry.Path);

        index.RemoveByPath("README");
        File.Move(this.P("testrepo/README"), this.P("testrepo/__readme__"));
        File.Move(this.P("testrepo/__readme__"), this.P("testrepo/readme"));
        this.AppendFile("testrepo/readme", "An addendum...");
        index.AddByPath("readme");

        index.Write();

        var treeId = index.WriteTree();
        var signature = new GitSignature("Renamer", "rename@contoso.com", DateTimeOffset.UtcNow);

        this.Repo.CreateCommitInternal(
            "refs/heads/dir",
            signature,
            signature,
            "case-changing rename",
            null,
            in treeId,
            [dirCommit.ObjectID],
            true);

        Assert.True(this.IsFile("testrepo/readme"));

        if (caseSensitive)
        {
            Assert.False(this.IsFile("testrepo/README"));
        }

        Assert.True(index.TryGetByPath("readme", 0, out entry));
        Assert.Equal("readme", entry.Path);

        // Switching back to master should rename readme to README
        options.Strategy = GitCheckoutStrategy.Safe;

        this.Repo.CheckoutTree(this.LookupReference("refs/heads/master"), options);
        this.Repo.SetHead("refs/heads/master");

        this.AssertOnBranch("master");

        Assert.True(this.IsFile("testrepo/README"));

        if (caseSensitive)
        {
            Assert.False(this.IsFile("testrepo/readme"));
        }

        Assert.True(index.TryGetByPath("README", 0, out entry));
        Assert.Equal("README", entry.Path);
    }

    [Fact]
    public void CanCollectPerfdata()
    {
        // The counters here are the sharpgit2.* ones. Other tests running at the same time can add to them too, so this
        // only shows that checkout counts at all.
        int mkdirCalls = 0, statCalls = 0;

        using var listener = new MeterListener();

        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == "SharpGit2"
                && instrument.Name is "sharpgit2.directory_creation_calls" or "sharpgit2.stat_calls")
            {
                l.EnableMeasurementEvents(instrument);
            }
        };

        listener.SetMeasurementEventCallback<int>((instrument, value, _, _) =>
        {
            if (instrument.Name == "sharpgit2.directory_creation_calls")
            {
                Interlocked.Add(ref mkdirCalls, value);
            }
            else
            {
                Interlocked.Add(ref statCalls, value);
            }
        });

        listener.Start();

        this.AssertOnBranch("master");

        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force };

        this.Repo.CheckoutTree(this.LookupReference("refs/heads/dir"), options);

        Assert.True(mkdirCalls > 0);
        Assert.True(statCalls > 0);
    }

    [Fact]
    public void CachesAttributesDuringCheckout()
    {
        var options = new GitCheckoutOptions
        {
            Progress = (path, _, _) =>
            {
                if (path == "ident1.txt")
                {
                    File.WriteAllText(this.P("testrepo/.gitattributes"), "*.txt ident\n");
                }
            },
            Strategy = GitCheckoutStrategy.Force,
            Paths = ["ident1.txt", "ident2.txt"]
        };

        this.AssertOnBranch("master");

        var obj = this.LookupReference("refs/heads/ident");

        this.Repo.CheckoutTree(obj, options);

        Assert.StartsWith("# $Id$", File.ReadAllText(this.P("testrepo/ident1.txt")));
        Assert.StartsWith("# $Id$", File.ReadAllText(this.P("testrepo/ident2.txt")));

        this.Repo.CheckoutTree(obj, options);

        Assert.StartsWith("# $Id: ", File.ReadAllText(this.P("testrepo/ident1.txt")));
        Assert.StartsWith("# $Id: ", File.ReadAllText(this.P("testrepo/ident2.txt")));
    }

    [Fact]
    public void CanNotUpdateIndex()
    {
        var options = new GitCheckoutOptions
        {
            Strategy = GitCheckoutStrategy.Force | GitCheckoutStrategy.DontUpdateIndex
        };

        var head = this.LookupReference("HEAD");

        this.Repo.Reset(head, GitResetType.Hard, this.opts);

        Assert.False(this.IsDirectory("testrepo/ab/"));

        this.Repo.CheckoutTree(this.RevParse("subtrees"), options);

        Assert.True(this.IsFile("testrepo/ab/de/2.txt"));
        Assert.Equal(GitStatusFlags.WorkTreeNew, this.Repo.GetFileStatus("ab/de/2.txt"));

        this.Repo.Index.Write();

        Assert.Equal(GitStatusFlags.WorkTreeNew, this.Repo.GetFileStatus("ab/de/2.txt"));
    }

    [Fact]
    public void CanUpdateButNotWriteIndex()
    {
        var options = new GitCheckoutOptions
        {
            Strategy = GitCheckoutStrategy.Force | GitCheckoutStrategy.DontWriteIndex
        };

        var head = this.LookupReference("HEAD");

        this.Repo.Reset(head, GitResetType.Hard, this.opts);

        Assert.False(this.IsDirectory("testrepo/ab/"));

        this.Repo.CheckoutTree(this.RevParse("subtrees"), options);

        Assert.True(this.IsFile("testrepo/ab/de/2.txt"));

        Assert.Equal(GitStatusFlags.IndexNew, this.Repo.GetFileStatus("ab/de/2.txt"));

        using (var other = GitRepository.Open(this.P("testrepo")))
        {
            Assert.Equal(GitStatusFlags.WorkTreeNew, other.GetFileStatus("ab/de/2.txt"));
        }

        this.Repo.Index.Write();

        using (var other = GitRepository.Open(this.P("testrepo")))
        {
            Assert.Equal(GitStatusFlags.IndexNew, other.GetFileStatus("ab/de/2.txt"));
        }
    }

    [Fact]
    public void SafeProceedsIfNoIndex()
    {
        // Emulates checking out in a repository made by clone --no-checkout, which doesn't write an index
        this.AssertOnBranch("master");
        File.Delete(this.P("testrepo/.git/index"));

        // Do the second checkout safe, because it should be clean after the first
        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Safe };

        this.Repo.CheckoutTree(this.LookupReference("refs/heads/subtrees"), options);
        this.Repo.SetHead("refs/heads/subtrees");

        Assert.True(this.IsFile("testrepo/README"));
        Assert.True(this.IsFile("testrepo/branch_file.txt"));
        Assert.True(this.IsFile("testrepo/new.txt"));
        Assert.True(this.IsFile("testrepo/ab/4.txt"));
        Assert.True(this.IsFile("testrepo/ab/c/3.txt"));
        Assert.True(this.IsFile("testrepo/ab/de/2.txt"));
        Assert.True(this.IsFile("testrepo/ab/de/fgh/1.txt"));

        Assert.False(this.IsDirectory("testrepo/a"));

        this.AssertOnBranch("subtrees");
    }

    [Fact]
    public void BaselineIsEmptyWhenNoIndex()
    {
        // A repository with a HEAD (even one that peels to a commit) but no index is treated as having an empty baseline
        this.AssertOnBranch("master");

        var obj = this.Repo.GetHead()!.Peel(GitObjectType.Commit);

        this.Repo.Reset(obj, GitResetType.Hard);

        File.Delete(this.P("testrepo/.git/index"));

        // For a safe checkout, there are conflicts with the existing untracked files
        int conflicts = 0;

        var options = new GitCheckoutOptions
        {
            NotifyFlags = GitCheckoutNotifyFlags.Conflict,
            Notify = (_, _, _, _, _) =>
            {
                conflicts++;
                return true;
            }
        };

        Assert.Throws<GitCheckoutConflictException>(() => this.Repo.CheckoutTree(obj, options));
        Assert.Equal(4, conflicts);

        // Force should still succeed, and update the index
        options.Strategy |= GitCheckoutStrategy.Force;
        this.Repo.CheckoutTree(obj, options);

        Assert.Equal(0, this.Repo.GetStatus().Count);
    }

    [FactOnUnix]
    public void ModeChangeIsForceUpdated()
    {
        this.AssertOnBranch("master");

        var index = this.Repo.Index;
        var obj = this.Repo.GetHead()!.Peel(GitObjectType.Commit);

        this.Repo.Reset(obj, GitResetType.Hard);
        Assert.Equal(0, this.Repo.GetStatus().Count);

        // Update the mode on disk
        File.SetUnixFileMode(this.P("testrepo/README"), (UnixFileMode)0x1ED); // 0755

        Assert.Equal(1, this.Repo.GetStatus().Count);
        this.Repo.CheckoutTree(obj, this.opts);
        Assert.Equal(0, this.Repo.GetStatus().Count);

        // Change the mode on disk and in the index
        File.SetUnixFileMode(this.P("testrepo/README"), (UnixFileMode)0x1ED);
        index.AddByPath("README");

        index.Write();
        Assert.Equal(1, this.Repo.GetStatus().Count);

        this.Repo.CheckoutTree(obj, this.opts);
        index.Write();

        Assert.Equal(0, this.Repo.GetStatus().Count);
    }

    [Fact]
    public void Nullopts()
    {
        this.Repo.CheckoutTree(null);
    }

    // Modifies the index on disk
    private void ModifyIndexOnDisk()
    {
        using var otherRepo = GitRepository.Open(this.Repo.WorkingDirectory!);
        var otherIndex = otherRepo.Index;

        var entry = new GitIndexEntry
        {
            Id = GitObjectID.Parse("1385f264afb75a56a5bec74243be9b367ba4ca08"),
            Mode = 0x81A4,
            Path = "README"
        };

        otherIndex.Add(in entry);
        otherIndex.Write();
    }

    // Modifies the index, then checks out the tree
    private void ModifyIndexAndCheckoutTree(GitCheckoutOptions options)
    {
        // External changes to the index are kept by default
        var obj = this.Repo.GetHead()!.Peel(GitObjectType.Commit);

        this.Repo.Reset(obj, GitResetType.Hard);
        Assert.Equal(0, this.Repo.GetStatus().Count);

        this.ModifyIndexOnDisk();

        // The file in the index stays modified
        this.Repo.CheckoutTree(obj, options);
    }

    [Fact]
    public void RetainsExternalIndexChanges()
    {
        this.ModifyIndexAndCheckoutTree(new GitCheckoutOptions());
        Assert.Equal(1, this.Repo.GetStatus().Count);
    }

    [Fact]
    public void NoIndexRefresh()
    {
        this.ModifyIndexAndCheckoutTree(new GitCheckoutOptions { Strategy = GitCheckoutStrategy.NoRefresh });
        Assert.Equal(0, this.Repo.GetStatus().Count);
    }

    [Fact]
    public void DryRun()
    {
        // First get things into a known state, by checking out HEAD
        this.AssertOnBranch("master");

        var options = new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force };
        this.Repo.CheckoutHead(options);

        Assert.False(this.IsDirectory("testrepo/a"));

        this.CheckFileContentsNoCr("testrepo/branch_file.txt", "hi\nbye!\n");

        // Now check out the branch, but with a dry run
        var ct = new CheckoutCounts();
        options = ct.Options(GitCheckoutStrategy.DryRun);

        this.Repo.CheckoutTree(this.LookupReference("refs/heads/dir"), options);
        this.Repo.SetHead("refs/heads/dir");

        this.AssertOnBranch("dir");

        // These would normally have been created and updated, but with DryRun they are unchanged
        Assert.False(this.IsDirectory("testrepo/a"));
        this.CheckFileContentsNoCr("testrepo/branch_file.txt", "hi\nbye!\n");

        // Check that the notify callback was called
        Assert.Equal(2, ct.Updates);
    }
}
