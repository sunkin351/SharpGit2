using System.Globalization;
using System.Text;

using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Tree;

using static SharpGit2.Managed.Tests.Diff.DiffHelpers;

namespace SharpGit2.Managed.Tests.Diff;

/// <summary>
/// Tests of workdir diffs. The options version checks don't apply.
/// </summary>
/// <remarks>
/// Submodules are in <see cref="DiffSubmodulesTests"/> (they need the submodule fixtures). Not covered: the
/// test that only writes the index when necessary (it needs a reset).
/// </remarks>
public class DiffWorkDirTests : SharpGit2RepositoryTestBase
{
    // The current HEAD and the start of the status repository
    private const string HeadCommit = "26a125ee1bf";
    private const string StartCommit = "0017bd4ab1ec3";

    private GitRepository Sandbox(string fixture)
    {
        this.InitSandbox(nameof(DiffWorkDirTests), null, fixture);
        return this.Repository;
    }

    private string Sandboxed(string path) => Path.Combine(this.SandboxPath, path);

    private void WriteFile(string path, string content)
    {
        string fullPath = this.Sandboxed(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);
    }

    private static GitDiffOptions StatusOptions(GitDiffOptionFlags flags = 0, params string[]? pathspec) => new()
    {
        ContextLines = 3,
        InterhunkLines = 1,
        Flags = GitDiffOptionFlags.IncludeIgnored | GitDiffOptionFlags.IncludeUntracked | flags,
        Pathspec = pathspec
    };

    private static GitIndexEntry Entry(string path, string id) => new()
    {
        Path = path,
        Mode = (uint)GitFileMode.Blob,
        Id = GitObjectID.Parse(id, GitObjectIDType.SHA1)
    };

    [Fact]
    public void ToIndex()
    {
        var repo = this.Sandbox("status");

        var diff = GitDiff.IndexToWorkDir(repo, null, StatusOptions());

        // git diff --name-status, git diff
        var expects = ForEach(diff);
        AssertCounts(expects, 13, deleted: 4, modified: 4, ignored: 1, untracked: 4);
        AssertLines(expects, 8, 14, 5, 4, 5);

        // 13 in the root and 3 in subdir
        Assert.Equal(13 + 3, diff.PerformanceData.StatCalls);
        Assert.Equal(5, diff.PerformanceData.OidCalculations);
    }

    [Fact]
    public void ToIndexWithConflicts()
    {
        var repo = this.Sandbox("status");

        // A rename entry puts two files in conflict
        var ours = Entry("subdir/modified_file", "ee3fa1b8c00aff7fe02065fdb50864bb0d932ccf");
        var theirs = Entry("subdir/rename_conflict", "2bd0a343aeef7a2cf0d158478966a6e587ff3863");

        var index = repo.Index;
        index.AddConflict(null, ours, theirs);

        var diff = GitDiff.IndexToWorkDir(repo, index, new GitDiffOptions { ContextLines = 3, InterhunkLines = 1 });

        var expects = ForEach(diff);
        AssertCounts(expects, 9, deleted: 4, modified: 3, conflicted: 2);
        AssertLines(expects, 7, 12, 4, 3, 5);
    }

    [Fact]
    public void ToIndexWithAssumeUnchanged()
    {
        var repo = this.Sandbox("status");

        // The initial diff
        var diff = GitDiff.IndexToWorkDir(repo, null, new GitDiffOptions());
        AssertCounts(ForEach(diff), 8, deleted: 4, modified: 4);

        // Mark a couple of entries as assume-unchanged
        var index = repo.Index;

        foreach (string path in new[] { "modified_file", "file_deleted" })
        {
            Assert.True(index.TryFindPosition(path, 0, out int position));

            var entry = index[position];
            entry.Flags |= GitIndexEntryFlags.Valid;
            index.Add(in entry);
        }

        index.Write();

        // Diff again: the entries are skipped
        diff = GitDiff.IndexToWorkDir(repo, null, new GitDiffOptions());
        AssertCounts(ForEach(diff), 6, deleted: 3, modified: 3);
    }

    [Fact]
    public void ToTree()
    {
        var repo = this.Sandbox("status");

        var a = ResolveCommitToTree(repo, HeadCommit);
        var b = ResolveCommitToTree(repo, StartCommit);

        var options = StatusOptions();

        // There is no command line equivalent of a diff from a tree to the workdir: git wants to interpose the index
        var diff = GitDiff.TreeToWorkDir(repo, a, options);
        AssertCounts(ForEach(diff), 14, deleted: 4, modified: 4, ignored: 1, untracked: 5);

        // Stands in for "git diff <sha>": it resembles a workdir-to-tree comparison without being one.
        // Equivalent command: git diff --name-status 26a125ee1bf
        diff = GitDiff.TreeToIndex(repo, a, null, options);
        diff.Merge(GitDiff.IndexToWorkDir(repo, null, options));
        var expects = ForEach(diff);
        AssertCounts(expects, 15, added: 2, deleted: 5, modified: 4, ignored: 1, untracked: 3);
        AssertLines(expects, 11, 17, 4, 8, 5);

        // git diff --name-status 0017bd4ab1ec3
        diff = GitDiff.TreeToIndex(repo, b, null, options);
        diff.Merge(GitDiff.IndexToWorkDir(repo, null, options));
        expects = ForEach(diff);
        AssertCounts(expects, 16, added: 5, deleted: 4, modified: 3, ignored: 1, untracked: 3);
        AssertLines(expects, 12, 19, 3, 12, 4);

        // Once more, reversed
        options.Flags |= GitDiffOptionFlags.Reverse;

        diff = GitDiff.TreeToIndex(repo, b, null, options);
        diff.Merge(GitDiff.IndexToWorkDir(repo, null, options));
        expects = ForEach(diff);
        AssertCounts(expects, 16, added: 4, deleted: 5, modified: 3, ignored: 1, untracked: 3);
        AssertLines(expects, 12, 19, 3, 4, 12);

        // TreeToWorkDirWithIndex is the same merge
        options.Flags &= ~GitDiffOptionFlags.Reverse;
        diff = GitDiff.TreeToWorkDirWithIndex(repo, b, options);
        AssertCounts(ForEach(diff), 16, added: 5, deleted: 4, modified: 3, ignored: 1, untracked: 3);
    }

    [Fact]
    public void ToIndexWithPathspec()
    {
        var repo = this.Sandbox("status");

        // A single null pattern is ignored
        var diff = GitDiff.IndexToWorkDir(repo, null, StatusOptions(0, null!));
        AssertCounts(ForEach(diff), 13, deleted: 4, modified: 4, ignored: 1, untracked: 4);

        diff = GitDiff.IndexToWorkDir(repo, null, StatusOptions(0, "modified_file"));
        AssertCounts(ForEach(diff), 1, modified: 1);

        diff = GitDiff.IndexToWorkDir(repo, null, StatusOptions(0, "subdir"));
        AssertCounts(ForEach(diff), 3, deleted: 1, modified: 1, untracked: 1);

        diff = GitDiff.IndexToWorkDir(repo, null, StatusOptions(0, "*_deleted"));
        AssertCounts(ForEach(diff), 2, deleted: 2);
    }

    [Fact]
    public void ToIndexWithPathlistDisablingFnmatch()
    {
        var repo = this.Sandbox("status");
        const GitDiffOptionFlags literal = GitDiffOptionFlags.DisablePathSpecMatch;

        // An empty pathspec list is ignored
        var diff = GitDiff.IndexToWorkDir(repo, null, StatusOptions(literal));
        AssertCounts(ForEach(diff), 13, deleted: 4, modified: 4, ignored: 1, untracked: 4);

        // A single null pathspec is filtered out
        diff = GitDiff.IndexToWorkDir(repo, null, StatusOptions(literal, null!));
        AssertCounts(ForEach(diff), 13, deleted: 4, modified: 4, ignored: 1, untracked: 4);

        diff = GitDiff.IndexToWorkDir(repo, null, StatusOptions(literal, "modified_file"));
        AssertCounts(ForEach(diff), 1, modified: 1);

        // Subdirectories can be given, with or without a trailing slash
        diff = GitDiff.IndexToWorkDir(repo, null, StatusOptions(literal, "subdir"));
        AssertCounts(ForEach(diff), 3, deleted: 1, modified: 1, untracked: 1);

        diff = GitDiff.IndexToWorkDir(repo, null, StatusOptions(literal, "subdir/"));
        AssertCounts(ForEach(diff), 3, deleted: 1, modified: 1, untracked: 1);

        // Fnmatch is completely disabled
        diff = GitDiff.IndexToWorkDir(repo, null, StatusOptions(literal, "subdir/*"));
        AssertCounts(ForEach(diff), 0);

        // The prefix matching isn't braindead
        diff = GitDiff.IndexToWorkDir(repo, null, StatusOptions(literal, "subdi"));
        AssertCounts(ForEach(diff), 0);

        diff = GitDiff.IndexToWorkDir(repo, null, StatusOptions(literal, "*_deleted"));
        AssertCounts(ForEach(diff), 0);
    }

    private void ToggleFileMode(string path)
    {
        string fullPath = this.Sandboxed(path);
        var mode = File.GetUnixFileMode(fullPath);

        File.SetUnixFileMode(fullPath, mode ^ (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute));
    }

    [FactOnUnix]
    public void FileModeChanges()
    {
        var repo = this.Sandbox("issue_592");

        repo.Config.Set("core.filemode", true);

        // Once with no changes
        var diff = GitDiff.IndexToWorkDir(repo);
        AssertCounts(ForEach(diff), 0);

        // chmod the file and test again
        this.ToggleFileMode("a.txt");

        diff = GitDiff.IndexToWorkDir(repo);
        AssertCounts(ForEach(diff), 1, modified: 1);

        var delta = diff[0];
        Assert.Equal(GitFileMode.Blob, delta.OldFile.Mode);
        Assert.Equal(GitFileMode.BlobExecutable, delta.NewFile.Mode);
    }

    [FactOnUnix]
    public void FileModeChangesWithFileModeFalse()
    {
        var repo = this.Sandbox("issue_592");

        repo.Config.Set("core.filemode", false);

        // Once with no changes
        var diff = GitDiff.IndexToWorkDir(repo);
        AssertCounts(ForEach(diff), 0);

        // chmod the file and test again
        this.ToggleFileMode("a.txt");

        diff = GitDiff.IndexToWorkDir(repo);
        AssertCounts(ForEach(diff), 0);
    }

    [Fact]
    public void HeadIndexAndWorkDirAllDiffer()
    {
        var repo = this.Sandbox("status");

        var tree = ResolveCommitToTree(repo, "26a125ee1bfc5df1e1b2e9441bbe63c8a7ae989f");
        var options = new GitDiffOptions { Pathspec = ["staged_changes_modified_file"] };

        var indexToTree = GitDiff.TreeToIndex(repo, tree, null, options);
        var workDirToIndex = GitDiff.IndexToWorkDir(repo, null, options);

        var expects = ForEach(indexToTree);
        AssertCounts(expects, 1, modified: 1);
        AssertLines(expects, 1, 2, 1, 1, 0);

        expects = ForEach(workDirToIndex);
        AssertCounts(expects, 1, modified: 1);
        AssertLines(expects, 1, 3, 2, 1, 0);

        var headToIndex = indexToTree[0];
        var indexToWorkDir = workDirToIndex[0];

        indexToTree.Merge(workDirToIndex);

        expects = ForEach(indexToTree);
        AssertCounts(expects, 1, modified: 1);
        AssertLines(expects, 1, 3, 1, 2, 0);

        // The merged delta goes from HEAD to the workdir
        var merged = indexToTree[0];
        Assert.Equal(headToIndex.OldFile.Id, merged.OldFile.Id);
        Assert.Equal(indexToWorkDir.NewFile.Id, merged.NewFile.Id);
        Assert.NotEqual(headToIndex.NewFile.Id, merged.NewFile.Id);
    }

    [Fact]
    public void CannotDiffAgainstABareRepository()
    {
        var repo = this.Sandbox("testrepo.git");

        Assert.Throws<GitBareRepositoryException>(() => GitDiff.IndexToWorkDir(repo, null, new GitDiffOptions()));

        var tree = repo.GetHeadTree();

        Assert.Throws<GitBareRepositoryException>(() => GitDiff.TreeToWorkDir(repo, tree, new GitDiffOptions()));
    }

    [Fact]
    public void ToNullTree()
    {
        var repo = this.Sandbox("status");

        var options = new GitDiffOptions
        {
            Flags = GitDiffOptionFlags.IncludeUntracked | GitDiffOptionFlags.RecurseUntrackedDirectories
        };

        var expects = ForEach(GitDiff.TreeToWorkDir(repo, null, options));

        Assert.True(expects.Files > 0);
        Assert.Equal(expects.Files, expects[GitDeltaType.Untracked]);
    }

    [Fact]
    public void CanDiffEmptyUntrackedFile()
    {
        var repo = this.Sandbox("empty_standard_repo");

        this.WriteFile("emptyfile.txt", "");

        var options = new GitDiffOptions
        {
            ContextLines = 3,
            InterhunkLines = 1,
            Flags = GitDiffOptionFlags.IncludeUntracked | GitDiffOptionFlags.ShowUntrackedContent
        };

        var diff = GitDiff.IndexToWorkDir(repo, null, options);

        // Without filters
        var patch = diff.GetPatch(0);
        Assert.NotNull(patch);
        Assert.Equal(0, patch.Delta.NewFile.Size);
        Assert.Equal("emptyfile.txt", patch.Delta.NewFile.Path);

        // With a filter
        repo.Config.Set("core.autocrlf", true);

        patch = diff.GetPatch(0);
        Assert.NotNull(patch);
        Assert.Equal(0, patch.Delta.NewFile.Size);
        Assert.Equal("emptyfile.txt", patch.Delta.NewFile.Path);
    }

    [Fact]
    public void CanDiffEmptyFile()
    {
        var repo = this.Sandbox("attr_index");

        // HEAD
        var tree = ResolveCommitToTree(repo, "3812cfef3661");
        var options = new GitDiffOptions();

        // The baseline: no outstanding diffs
        Assert.Equal(2, GitDiff.TreeToWorkDir(repo, tree, options).Count);

        // Empty the file
        File.WriteAllText(this.Sandboxed("README.txt"), "");
        Assert.Equal(0, new FileInfo(this.Sandboxed("README.txt")).Length);

        // The deltas are .gitattributes, README.txt and sub/sub/.gitattributes
        var diff = GitDiff.TreeToWorkDir(repo, tree, options);
        Assert.Equal(3, diff.Count);
        Assert.NotNull(diff.GetPatch(1));

        // Remove the file altogether
        File.Delete(this.Sandboxed("README.txt"));

        diff = GitDiff.TreeToWorkDir(repo, tree, options);
        Assert.Equal(3, diff.Count);
        Assert.NotNull(diff.GetPatch(1));
    }

    [Fact]
    public void ToIndexIssue1397()
    {
        var repo = this.Sandbox("issue_1397");

        repo.Config.Set("core.autocrlf", true);

        var options = new GitDiffOptions { ContextLines = 3, InterhunkLines = 1 };

        var diff = GitDiff.IndexToWorkDir(repo, null, options);
        AssertCounts(ForEach(diff), 0);

        File.WriteAllText(this.Sandboxed("crlf_file.txt"), "first line\r\nsecond line modified\r\nboth with crlf");

        diff = GitDiff.IndexToWorkDir(repo, null, options);
        var expects = ForEach(diff);
        AssertCounts(expects, 1, modified: 1);
        AssertLines(expects, 1, 5, 3, 1, 1);
    }

    [Fact]
    public void ToTreeIssue1397()
    {
        var repo = this.Sandbox("issue_1397");

        repo.Config.Set("core.autocrlf", true);

        // The current HEAD
        var a = ResolveCommitToTree(repo, "7f483a738");
        var options = new GitDiffOptions { ContextLines = 3, InterhunkLines = 1 };

        var diff = GitDiff.TreeToWorkDir(repo, a, options);
        AssertCounts(ForEach(diff), 0);

        diff = GitDiff.TreeToIndex(repo, a, null, options);
        diff.Merge(GitDiff.IndexToWorkDir(repo, null, options));
        AssertCounts(ForEach(diff), 0);
    }

    [Fact]
    public void UntrackedDirectoryScenarios()
    {
        var repo = this.Sandbox("status");
        this.WriteFile(".gitignore", "ignored\n");

        string[] files0 = ["subdir/deleted_file", "subdir/modified_file", "subdir/new_file"];
        string[] files1 = ["subdir/deleted_file", "subdir/directory/", "subdir/modified_file", "subdir/new_file"];
        string[] files2 = ["subdir/deleted_file", "subdir/directory/more/notignored", "subdir/modified_file", "subdir/new_file"];

        var options = StatusOptions(0, "subdir");

        // The baseline for the "subdir" pathspec
        var expects = ForEach(GitDiff.IndexToWorkDir(repo, null, options), files0);
        AssertCounts(expects, 3, deleted: 1, modified: 1, untracked: 1);

        // An empty directory
        Directory.CreateDirectory(this.Sandboxed("subdir/directory"));

        expects = ForEach(GitDiff.IndexToWorkDir(repo, null, options), files1);
        AssertCounts(expects, 4, deleted: 1, modified: 1, ignored: 1, untracked: 1);

        // An empty directory in an empty directory
        Directory.CreateDirectory(this.Sandboxed("subdir/directory/empty"));

        expects = ForEach(GitDiff.IndexToWorkDir(repo, null, options), files1);
        AssertCounts(expects, 4, deleted: 1, modified: 1, ignored: 1, untracked: 1);

        // A directory with only ignored files
        this.WriteFile("subdir/directory/deeper/ignored", "ignore me\n");
        this.WriteFile("subdir/directory/another/ignored", "ignore me\n");

        expects = ForEach(GitDiff.IndexToWorkDir(repo, null, options), files1);
        AssertCounts(expects, 4, deleted: 1, modified: 1, ignored: 1, untracked: 1);

        // A directory with an ignored directory (the contents are irrelevant)
        this.WriteFile("subdir/directory/more/ignored/notignored", "inside ignored dir\n");

        expects = ForEach(GitDiff.IndexToWorkDir(repo, null, options), files1);
        AssertCounts(expects, 4, deleted: 1, modified: 1, ignored: 1, untracked: 1);

        // The quick version avoids the directory scan
        options.Flags |= GitDiffOptionFlags.EnableFastUntrackedDirectories;

        expects = ForEach(GitDiff.IndexToWorkDir(repo, null, options), files1);
        AssertCounts(expects, 4, deleted: 1, modified: 1, untracked: 2);

        // A directory with nested non-ignored content
        options.Flags &= ~GitDiffOptionFlags.EnableFastUntrackedDirectories;

        this.WriteFile("subdir/directory/more/notignored", "not ignored deep under untracked\n");

        expects = ForEach(GitDiff.IndexToWorkDir(repo, null, options), files1);
        AssertCounts(expects, 4, deleted: 1, modified: 1, untracked: 2);

        // Recursing into untracked directories gets the actual untracked files (no ignores)
        options.Flags &= ~GitDiffOptionFlags.IncludeIgnored;
        options.Flags |= GitDiffOptionFlags.RecurseUntrackedDirectories;

        expects = ForEach(GitDiff.IndexToWorkDir(repo, null, options), files2);
        AssertCounts(expects, 4, deleted: 1, modified: 1, untracked: 2);
    }

    [Fact]
    public void UntrackedDirectoryComesLast()
    {
        var repo = this.Sandbox("renames");

        this.WriteFile(".gitignore", "*.ign\n");
        this.WriteFile("zzz_untracked/an.ign", "ignore me please");
        this.WriteFile("zzz_untracked/skip.ign", "ignore me really");
        this.WriteFile("zzz_untracked/test.ign", "ignore me now");

        var diff = GitDiff.IndexToWorkDir(repo, null, StatusOptions());

        Assert.NotNull(diff);
    }

    [Fact]
    public void UntrackedWithBom()
    {
        var repo = this.Sandbox("empty_standard_repo");

        repo.Config.Set("core.autocrlf", true);

        File.WriteAllBytes(this.Sandboxed("bom.txt"), [0xFF, 0xFE, 0x31, 0x00, 0x32, 0x00, 0x33, 0x00, 0x34, 0x00]);

        var options = new GitDiffOptions
        {
            Flags = GitDiffOptionFlags.IncludeUntracked | GitDiffOptionFlags.ShowUntrackedContent
        };

        var diff = GitDiff.IndexToWorkDir(repo, null, options);

        Assert.Equal(GitDeltaType.Untracked, Assert.Single(diff).Status);
    }

    [Fact]
    public void WithStaleIndex()
    {
        var repo = this.Sandbox("status");
        var index = repo.Index;

        // Make the in-memory index stale
        using (var other = GitRepository.Open(this.SandboxPath))
        {
            var otherIndex = other.Index;
            otherIndex.AddByPath("new_file");
            otherIndex.AddByPath("subdir/new_file");
            otherIndex.RemoveByPath("staged_new_file");
            otherIndex.RemoveByPath("staged_changes_file_deleted");
            otherIndex.Write();
        }

        var options = new GitDiffOptions
        {
            ContextLines = 3,
            InterhunkLines = 1,
            Flags = GitDiffOptionFlags.IncludeUntracked | GitDiffOptionFlags.IncludeUnmodified
        };

        // First with the index object, which prevents a reload
        var diff = GitDiff.IndexToWorkDir(repo, index, options);
        AssertCounts(ForEach(diff), 17, deleted: 4, modified: 4, untracked: 4, unmodified: 5);

        // Now without the index object, which triggers a reload: two files that were untracked become unmodified,
        // one that was unmodified becomes untracked, and one that was deleted is gone completely
        diff = GitDiff.IndexToWorkDir(repo, null, options);
        AssertCounts(ForEach(diff), 16, deleted: 3, modified: 4, untracked: 3, unmodified: 6);
    }

    // Moves the times of every file in the working directory 3 seconds ahead
    private void TouchFiles()
    {
        foreach (string path in Directory.EnumerateFiles(this.SandboxPath, "*", SearchOption.TopDirectoryOnly))
        {
            var time = File.GetLastWriteTimeUtc(path);
            var touched = new DateTime(time.Ticks - (time.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Utc).AddSeconds(3);

            File.SetLastAccessTimeUtc(path, touched);
            File.SetLastWriteTimeUtc(path, touched);
        }
    }

    // Moves the index file 5 seconds ahead, and reads it again
    private static void TickIndex(GitIndex index)
    {
        Assert.True(index.IsOnDisk);
        Assert.NotNull(index.Path);

        index.Read(true);

        var time = DateTime.UnixEpoch
            .AddSeconds(index.Stamp.ModifiedSeconds + 5)
            .AddTicks(index.Stamp.ModifiedNanoseconds / 100);

        File.SetLastWriteTimeUtc(index.Path, time);

        index.Read(true);
    }

    private static GitDiff BasicDiffStatus(GitRepository repo, GitDiffOptions options)
    {
        var diff = GitDiff.IndexToWorkDir(repo, null, options);

        AssertCounts(ForEach(diff), 13, deleted: 4, modified: 4, ignored: 1, untracked: 4);

        return diff;
    }

    [Fact]
    public void CanUpdateIndex()
    {
        var repo = this.Sandbox("status");

        // Touch all the files so the stat times differ
        this.TouchFiles();

        var options = StatusOptions();

        var diff = BasicDiffStatus(repo, options);
        Assert.Equal(13 + 3, diff.PerformanceData.StatCalls);
        Assert.Equal(5, diff.PerformanceData.OidCalculations);

        // Now let the diff update the stat cache
        options.Flags |= GitDiffOptionFlags.UpdateIndex;

        // Advance a tick for the index, so the racily-clean entries aren't calculated again
        var index = repo.Index;
        TickIndex(index);

        diff = BasicDiffStatus(repo, options);
        Assert.Equal(13 + 3, diff.PerformanceData.StatCalls);
        Assert.Equal(5, diff.PerformanceData.OidCalculations);

        // Doing it again gives fewer id calculations (tick again, as updating the index may have reset the timestamp)
        TickIndex(index);

        diff = BasicDiffStatus(repo, options);
        Assert.Equal(13 + 3, diff.PerformanceData.StatCalls);
        Assert.Equal(0, diff.PerformanceData.OidCalculations);
    }

    [Fact]
    public void ToIndexConflicted()
    {
        var repo = this.Sandbox("status");
        var a = ResolveCommitToTree(repo, HeadCommit);

        var index = repo.Index;

        index.AddConflict(
            Entry("_file", "d427e0b2e138501a3d15cc376077a3631e15bd46"),
            Entry("_file", "ee3fa1b8c00aff7fe02065fdb50864bb0d932ccf"),
            Entry("_file", "2bd0a343aeef7a2cf0d158478966a6e587ff3863"));

        var diff1 = GitDiff.TreeToIndex(repo, a, index);
        var diff2 = GitDiff.IndexToWorkDir(repo, index);
        diff1.Merge(diff2);

        Assert.Equal(12, diff1.Count);

        var delta = diff1[0];
        Assert.Equal("_file", delta.OldFile.Path);
        Assert.Equal(1, delta.FileCount);
        Assert.Equal(GitDeltaType.Conflicted, delta.Status);
    }

    [Fact]
    public void ToIndexPathlist()
    {
        var repo = this.Sandbox("status");

        this.WriteFile(".gitignore", ".gitignore\nignored/\n");
        this.WriteFile("foobar/one", "one\n");
        this.WriteFile("ignored/one", "one\n");
        this.WriteFile("ignored/two", "two\n");
        this.WriteFile("ignored/three", "three\n");

        var index = repo.Index;
        var options = new GitDiffOptions
        {
            Flags = GitDiffOptionFlags.IncludeIgnored,
            Pathspec = ["foobar/asdf", "subdir/asdf", "ignored/asdf"]
        };

        Assert.Empty(GitDiff.IndexToWorkDir(repo, index, options));

        options.Flags |= GitDiffOptionFlags.DisablePathSpecMatch;

        Assert.Empty(GitDiff.IndexToWorkDir(repo, index, options));
    }

    [Fact]
    public void SymlinkChangedOnNonSymlinkPlatform()
    {
        var repo = this.Sandbox("unsymlinked.git");

        // Pretend to be a platform without symlinks
        repo.Config.Set("core.symlinks", false);

        string workDir = this.Sandboxed("symlink");
        Directory.CreateDirectory(workDir);
        repo.SetWorkingDirectory(workDir, false);

        var tree = ResolveCommitToTree(repo, "7fccd7");
        var options = new GitDiffOptions { Pathspec = ["include/Nu/Nu.h"] };

        // First, the diff with the original contents
        Directory.CreateDirectory(Path.Combine(workDir, "include/Nu"));
        File.WriteAllText(Path.Combine(workDir, "include/Nu/Nu.h"), "../../objc/Nu.h");

        Assert.Empty(GitDiff.TreeToWorkDir(repo, tree, options));

        // Now update the contents: a difference, but the file mode stays a symbolic link
        File.WriteAllText(Path.Combine(workDir, "include/Nu/Nu.h"), "awesome content\n");

        var diff = GitDiff.TreeToWorkDir(repo, tree, options);

        var delta = Assert.Single(diff);
        Assert.Equal(GitFileMode.Link, delta.OldFile.Mode);
        Assert.Equal(GitFileMode.Link, delta.NewFile.Mode);
    }

    [Fact]
    public void Order()
    {
        var repo = this.Sandbox("empty_standard_repo");

        // A tree with a single file "abc.txt"
        var blob = repo.CreateBlob("foo\n"u8);
        var builder = new GitTree.Builder(repo);
        builder.Insert("abc.txt", in blob, GitFileMode.Blob);
        var treeId = builder.Write();
        var tree = repo.Objects.LookupTree(in treeId);

        // Directories that sort before and after "abc.txt"
        this.WriteFile("abc.txt", "bar\n");
        Directory.CreateDirectory(this.Sandboxed("abb"));
        Directory.CreateDirectory(this.Sandboxed("abd"));

        var diff = GitDiff.TreeToWorkDir(repo, tree, new GitDiffOptions { Flags = GitDiffOptionFlags.IncludeUntracked });

        var delta = Assert.Single(diff);
        Assert.Equal("abc.txt", delta.NewFile.Path);
        Assert.Equal(GitDeltaType.Modified, delta.Status);
        Assert.Equal(blob, delta.OldFile.Id);

        Assert.Equal(
            "diff --git a/abc.txt b/abc.txt\n"
            + "index 257cc56..5716ca5 100644\n"
            + "--- a/abc.txt\n"
            + "+++ b/abc.txt\n"
            + "@@ -1 +1 @@\n"
            + "-foo\n"
            + "+bar\n",
            diff.ToText(GitDiffFormat.Patch));
    }

    [Fact]
    public void PatienceDiff()
    {
        const string expectedNormal = "diff --git a/test.txt b/test.txt\nindex 34a5acc..d52725f 100644\n--- a/test.txt\n+++ b/test.txt\n@@ -1,10 +1,7 @@\n When I wrote this\n I did not know\n-how to create\n-a patience diff\n I did not know\n how to create\n+a patience diff\n another problem\n-I did not know\n-how to create\n a minimal diff\n";
        const string expectedPatience = "diff --git a/test.txt b/test.txt\nindex 34a5acc..d52725f 100644\n--- a/test.txt\n+++ b/test.txt\n@@ -1,10 +1,7 @@\n When I wrote this\n I did not know\n+I did not know\n how to create\n a patience diff\n-I did not know\n-how to create\n another problem\n-I did not know\n-how to create\n a minimal diff\n";

        var repo = this.Sandbox("empty_standard_repo");
        repo.Config.Set("core.autocrlf", true);

        // The index is committed too, which an index-to-workdir diff doesn't use
        this.WriteFile("test.txt", "When I wrote this\nI did not know\nhow to create\na patience diff\nI did not know\nhow to create\nanother problem\nI did not know\nhow to create\na minimal diff\n");
        repo.Index.AddByPath("test.txt");
        repo.Index.Write();

        this.WriteFile("test.txt", "When I wrote this\nI did not know\nI did not know\nhow to create\na patience diff\nanother problem\na minimal diff\n");

        var options = new GitDiffOptions();

        var diff = GitDiff.IndexToWorkDir(repo, null, options);
        Assert.Single(diff);
        Assert.Equal(expectedNormal, diff.GetPatch(0)!.ToText());

        options.Flags |= GitDiffOptionFlags.Patience;

        diff = GitDiff.IndexToWorkDir(repo, null, options);
        Assert.Single(diff);
        Assert.Equal(expectedPatience, diff.GetPatch(0)!.ToText());
    }

    [Fact]
    public void IgnoreBlankLines()
    {
        var repo = this.Sandbox("rebase");
        this.WriteFile("gravy.txt", "GRAVY SOUP.\n\n\nGet eight pounds of coarse lean beef--wash it clean and lay it in your\n\npot, put in the same ingredients as for the shin soup, with the same\nquantity of water, and follow the process directed for that. Strain the\nsoup through a sieve, and serve it up clear, with nothing more than\ntoasted bread in it; two table-spoonsful of mushroom catsup will add a\nfine flavour to the soup!\n");

        var options = new GitDiffOptions();

        // The diff, normally
        var patch = GitDiff.IndexToWorkDir(repo, null, options).GetPatch(0)!;
        Assert.Equal("diff --git a/gravy.txt b/gravy.txt\nindex c4e6cca..3c617e6 100644\n--- a/gravy.txt\n+++ b/gravy.txt\n@@ -1,8 +1,10 @@\n GRAVY SOUP.\n \n+\n Get eight pounds of coarse lean beef--wash it clean and lay it in your\n+\n pot, put in the same ingredients as for the shin soup, with the same\n quantity of water, and follow the process directed for that. Strain the\n soup through a sieve, and serve it up clear, with nothing more than\n toasted bread in it; two table-spoonsful of mushroom catsup will add a\n-fine flavour to the soup.\n+fine flavour to the soup!\n", patch.ToText());

        // Ignoring blank lines
        options.Flags |= GitDiffOptionFlags.IgnoreBlankLines;

        patch = GitDiff.IndexToWorkDir(repo, null, options).GetPatch(0)!;
        Assert.Equal("diff --git a/gravy.txt b/gravy.txt\nindex c4e6cca..3c617e6 100644\n--- a/gravy.txt\n+++ b/gravy.txt\n@@ -5,4 +7,4 @@ pot, put in the same ingredients as for the shin soup, with the same\n quantity of water, and follow the process directed for that. Strain the\n soup through a sieve, and serve it up clear, with nothing more than\n toasted bread in it; two table-spoonsful of mushroom catsup will add a\n-fine flavour to the soup.\n+fine flavour to the soup!\n", patch.ToText());
    }

    [Fact]
    public void ToIndexReversedContentLoads()
    {
        var repo = this.Sandbox("status");

        var options = new GitDiffOptions
        {
            ContextLines = 3,
            InterhunkLines = 1,
            Flags = GitDiffOptionFlags.IncludeIgnored
                | GitDiffOptionFlags.IncludeUntracked
                | GitDiffOptionFlags.ShowUntrackedContent
                | GitDiffOptionFlags.Reverse,
            Pathspec = ["new_file"]
        };

        var expects = ForEach(GitDiff.IndexToWorkDir(repo, null, options));

        // Reversed, the untracked file's content is on the old side
        AssertCounts(expects, 1, untracked: 1);
        AssertLines(expects, 1, 1, 0, 0, 1);
    }

    [Fact]
    public void ReversedSwapsAddedAndDeleted()
    {
        var repo = this.Sandbox("status");

        var options = new GitDiffOptions
        {
            ContextLines = 3,
            InterhunkLines = 1,
            Flags = GitDiffOptionFlags.IncludeIgnored | GitDiffOptionFlags.IncludeUntracked | GitDiffOptionFlags.Reverse
        };

        var diff = GitDiff.IndexToWorkDir(repo, null, options);

        // Reversed: the deleted files are added
        AssertCounts(ForEach(diff), 13, added: 4, modified: 4, ignored: 1, untracked: 4);

        foreach (var delta in diff)
        {
            if (delta.Status == GitDeltaType.Added)
            {
                Assert.True(delta.OldFile.Id.IsZero);
                Assert.Equal(GitDiffFlags.Exists, delta.NewFile.Flags & GitDiffFlags.Exists);
            }
        }
    }

    [Fact]
    public void EofNewlineChanges()
    {
        var repo = this.Sandbox("status");
        var options = new GitDiffOptions { Pathspec = ["current_file"] };

        var expects = ForEach(GitDiff.IndexToWorkDir(repo, null, options));
        AssertCounts(expects, 0);
        AssertLines(expects, 0, 0, 0, 0, 0);

        File.AppendAllText(this.Sandboxed("current_file"), "\n");

        expects = ForEach(GitDiff.IndexToWorkDir(repo, null, options));
        AssertCounts(expects, 1, modified: 1);
        AssertLines(expects, 1, 2, 1, 1, 0);

        File.WriteAllText(this.Sandboxed("current_file"), "current_file");

        // The "no newline at end of file" line counts as a deletion
        expects = ForEach(GitDiff.IndexToWorkDir(repo, null, options));
        AssertCounts(expects, 1, modified: 1);
        AssertLines(expects, 1, 3, 0, 1, 2);
    }

    [Fact]
    public void LargerHunks()
    {
        var repo = this.Sandbox("diff");

        var a = ResolveCommitToTree(repo, "d70d245ed97ed2aa596dd1af6536e4bfdb047b69");
        var b = ResolveCommitToTree(repo, "7a9e0b02e63179929fed24f0a3e0f19168114d10");
        var options = new GitDiffOptions { ContextLines = 1, InterhunkLines = 0 };

        foreach (var diff in new[]
        {
            GitDiff.IndexToWorkDir(repo, null, options),
            GitDiff.TreeToWorkDir(repo, a, options),
            GitDiff.TreeToWorkDir(repo, b, options)
        })
        {
            Assert.Equal(2, diff.Count);

            for (int d = 0; d < diff.Count; d++)
            {
                var patch = diff.GetPatch(d);
                Assert.NotNull(patch);

                foreach (var hunk in patch.Hunks)
                {
                    Assert.All(hunk.Lines, line => Assert.False(line.Content.IsEmpty));
                }
            }
        }
    }

    [Fact]
    public void BinaryDetection()
    {
        const string str7 = "0123456";
        const string str8 = "01234567";
        string str40 = string.Concat(Enumerable.Repeat(str8, 5));
        string str200 = string.Concat(Enumerable.Repeat(str40, 5));
        string str999Z = str200 + str200 + str200 + str200 + str40 + str40 + str40 + str40 + str8 + str8 + str8 + str8 + str7 + "\0";
        string str1000 = string.Concat(Enumerable.Repeat(str200, 5));
        string str3999Z = str1000 + str1000 + str1000 + str999Z;
        string str4000 = str1000 + str1000 + str1000 + str1000;

        byte[][] data =
        [
            "1234567890"u8.ToArray(),                                                      // 0 - all ascii text control
            [0xC3, 0x85, 0xC3, 0xBC, 0xE2, 0x80, 0xA0, 0x48, 0xC3, 0xB8, 0xCF, 0x80, 0xCE, 0xA9], // 1 - UTF-8 multibyte text
            [0xEF, 0xBB, 0xBF, 0xC3, 0x9C, 0xE2, 0xA4, 0x92, 0xC6, 0x92, 0x38, 0xC2, 0xA3, 0xE2, 0x82, 0xAC], // 2 - UTF-8 with BOM
            Encoding.Latin1.GetBytes(str999Z),                                             // 3 - ASCII with NUL at 1000
            Encoding.Latin1.GetBytes(str3999Z),                                            // 4 - ASCII with NUL at 4000
            Encoding.Latin1.GetBytes(str4000 + str3999Z + "x"),                            // 5 - ASCII with NUL at 8000
            Encoding.Latin1.GetBytes(str4000 + str4000 + "\0"),                            // 6 - ASCII with NUL at 8001
            [0x00, 0xDC, 0x00, 0x6E, 0x21, 0x39, 0xFE, 0x0E, 0x00, 0x63, 0x00, 0xF8, 0x00, 0x64, 0x00, 0x65, 0x20, 0x48], // 7 - UTF-16 text
            [0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0a, 0x0b, 0x0c, 0x0d,
             0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0a, 0x0b, 0x0c, 0x0d], // 8 - all non-printable (no NUL)
            [.. "Hello "u8, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, .. " World!"u8, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07] // 9 - 50-50 non-printable
        ];

        bool[] binary = [false, false, false, true, true, true, false, true, false, false];

        var repo = this.Sandbox("empty_standard_repo");
        var index = repo.Index;

        // ASCII in the index and the test data in the workdir...
        for (int i = 0; i < 10; i++)
        {
            string name = i.ToString(CultureInfo.InvariantCulture);
            this.WriteFile(name, "baseline");
            index.AddByPath(name);
            File.WriteAllBytes(this.Sandboxed(name), data[i]);
        }

        index.Write();

        var diff = GitDiff.IndexToWorkDir(repo);
        Assert.Equal(10, diff.Count);

        // Using the diff binary detection (looking for a NUL byte); checked to match command-line git
        for (int i = 0; i < 10; i++)
        {
            Assert.Equal(binary[i], (diff.GetPatch(i)!.Delta.Flags & GitDiffFlags.Binary) != 0);
        }

        // ...then the test data in the index and ASCII in the workdir
        for (int i = 0; i < 10; i++)
        {
            string name = i.ToString(CultureInfo.InvariantCulture);
            index.AddByPath(name);
            File.WriteAllText(this.Sandboxed(name), "baseline\n");
        }

        index.Write();

        diff = GitDiff.IndexToWorkDir(repo);
        Assert.Equal(10, diff.Count);

        for (int i = 0; i < 10; i++)
        {
            Assert.Equal(binary[i], (diff.GetPatch(i)!.Delta.Flags & GitDiffFlags.Binary) != 0);
        }
    }

    [Fact]
    public void CompletelyIgnoredShowsEmptyDiff()
    {
        var repo = this.Sandbox("status");
        File.WriteAllText(this.Sandboxed("subdir.txt"), "Is it a bird?\n\nIs it a plane?\n");

        var options = new GitDiffOptions { Pathspec = ["subdir.txt"] };

        // The diff, normally
        var patch = GitDiff.IndexToWorkDir(repo, null, options).GetPatch(0)!;
        Assert.Equal("diff --git a/subdir.txt b/subdir.txt\nindex e8ee89e..53c8db5 100644\n--- a/subdir.txt\n+++ b/subdir.txt\n@@ -1,2 +1,3 @@\n Is it a bird?\n+\n Is it a plane?\n", patch.ToText());

        // Ignoring blank lines, there's nothing (not even the file header)
        options.Flags |= GitDiffOptionFlags.IgnoreBlankLines;

        patch = GitDiff.IndexToWorkDir(repo, null, options).GetPatch(0)!;
        Assert.Empty(patch.Hunks);
        Assert.Equal("", patch.ToText());
    }

    [Fact]
    public void UpdateIndexWritesStatData()
    {
        var repo = this.Sandbox("status");

        this.TouchFiles();
        TickIndex(repo.Index);

        var options = new GitDiffOptions { Flags = GitDiffOptionFlags.UpdateIndex };
        var diff = GitDiff.IndexToWorkDir(repo, null, options);
        Assert.Equal(GitDiffOptionFlags.UpdateIndex, diff.Options.Flags & GitDiffOptionFlags.UpdateIndex);

        // The update-index option only applies to diffs between the workdir and the index
        var tree = ResolveCommitToTree(repo, HeadCommit);
        Assert.Equal(GitDiffOptionFlags.Normal, GitDiff.TreeToIndex(repo, tree, null, options).Options.Flags & GitDiffOptionFlags.UpdateIndex);
        Assert.Equal(GitDiffOptionFlags.Normal, GitDiff.TreeToWorkDir(repo, tree, options).Options.Flags & GitDiffOptionFlags.UpdateIndex);

        // The updated entries match their files now
        var reread = GitIndex.Open(repo.Index.Path!);
        Assert.True(reread.TryFindPosition("current_file", 0, out int position));

        FileSystemHelpersStat(this.Sandboxed("current_file"), out long mtime);
        Assert.Equal(mtime, reread[position].ModifiedTime.Seconds);
    }

    [Fact]
    public void UpdateIndexUpdatesTheComparedIndex()
    {
        var repo = this.Sandbox("status");

        this.TouchFiles();
        TickIndex(repo.Index);

        // Another index object for the same file
        var index = GitIndex.Open(repo.Index.Path!);
        Assert.NotSame(repo.Index, index);

        var before = File.ReadAllBytes(index.Path!);

        var diff = GitDiff.IndexToWorkDir(repo, index, new GitDiffOptions { Flags = GitDiffOptionFlags.UpdateIndex });
        AssertCounts(ForEach(diff), 8, deleted: 4, modified: 4);

        // The compared index got the stat data, and was written
        Assert.False(index.IsDirty);
        Assert.NotEqual(before, File.ReadAllBytes(index.Path!));

        // Fewer files have to be hashed now
        int hashed = diff.PerformanceData.OidCalculations;
        TickIndex(index);

        diff = GitDiff.IndexToWorkDir(repo, index, new GitDiffOptions { Flags = GitDiffOptionFlags.UpdateIndex });
        AssertCounts(ForEach(diff), 8, deleted: 4, modified: 4);
        Assert.True(diff.PerformanceData.OidCalculations < hashed);
    }

    private static void FileSystemHelpersStat(string path, out long modifiedSeconds)
    {
        FileSystemHelpers.p_stat(path, out var stat, true);
        modifiedSeconds = stat.st_mtime;
    }
}
