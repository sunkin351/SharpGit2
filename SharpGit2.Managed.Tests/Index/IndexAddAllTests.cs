using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests.Index;

/// <summary>
/// Tests of adding all matching paths to the index.
/// </summary>
/// <remarks>
/// The status is computed from a HEAD-to-index and an index-to-workdir diff, walked together. The tests that need
/// a merge to create their conflicts are replaced by tests that make the conflict directly.
/// </remarks>
public class IndexAddAllTests : SharpGit2RepositoryTestBase
{
    private const string TestDir = "addall";

    private string workDir = "";

    private GitRepository SandboxInitNew()
    {
        this.CreateSandbox(nameof(IndexAddAllTests), null);

        this.Repository = GitRepository.InitRepository(Path.Combine(this.SandboxPath, TestDir), false);
        this.workDir = this.Repository.WorkingDirectory!;

        return this.Repository;
    }

    private string P(string path) => Path.Combine(this.workDir, path);

    private void WriteFile(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(this.P(path))!);
        File.WriteAllText(this.P(path), content);
    }

    private record struct StatusCounts(
        int IndexAdds,
        int IndexDels,
        int IndexMods,
        int WtAdds,
        int WtDels,
        int WtMods,
        int Ignores,
        int Conflicts);

    /// <summary>
    /// Counts the status entries with the default options (ignored and untracked files, recursing into untracked
    /// directories).
    /// </summary>
    private static StatusCounts GetStatus(GitRepository repo)
    {
        GitTree? head = repo.IsHeadUnborn ? null : repo.GetHeadTree();

        var headToIndex = GitDiff.TreeToIndex(repo, head, null, new GitDiffOptions
        {
            Flags = GitDiffOptionFlags.IncludeTypeChange
        });

        var indexToWorkDir = GitDiff.IndexToWorkDir(repo, null, new GitDiffOptions
        {
            Flags = GitDiffOptionFlags.IncludeTypeChange
                | GitDiffOptionFlags.IncludeUntracked
                | GitDiffOptionFlags.IncludeIgnored
                | GitDiffOptionFlags.RecurseUntrackedDirectories
        });

        var counts = new StatusCounts();

        foreach (var (h2i, i2w) in GitDiff.PairedEnumerate(headToIndex, indexToWorkDir))
        {
            if (h2i?.Status == GitDeltaType.Conflicted || i2w?.Status == GitDeltaType.Conflicted)
            {
                counts.Conflicts++;
                continue;
            }

            switch (h2i?.Status)
            {
                case GitDeltaType.Added:
                    counts.IndexAdds++;
                    break;
                case GitDeltaType.Deleted:
                    counts.IndexDels++;
                    break;
                case GitDeltaType.Modified:
                case GitDeltaType.TypeChange:
                    counts.IndexMods++;
                    break;
            }

            switch (i2w?.Status)
            {
                case GitDeltaType.Untracked:
                    counts.WtAdds++;
                    break;
                case GitDeltaType.Deleted:
                    counts.WtDels++;
                    break;
                case GitDeltaType.Modified:
                case GitDeltaType.TypeChange:
                    counts.WtMods++;
                    break;
                case GitDeltaType.Ignored:
                    counts.Ignores++;
                    break;
            }
        }

        return counts;
    }

    private static void CheckStatus(
        GitRepository repo,
        int indexAdds,
        int indexDels,
        int indexMods,
        int wtAdds,
        int wtDels,
        int wtMods,
        int ignores,
        int conflicts)
    {
        Assert.Equal(new StatusCounts(indexAdds, indexDels, indexMods, wtAdds, wtDels, wtMods, ignores, conflicts), GetStatus(repo));
    }

    private void CheckStatData(GitIndex index, string path, bool match)
    {
        FileSystemHelpers.p_lstat(this.P(path), out var stat, true);

        Assert.True(index.TryGetByPath(path, 0, out var entry));

        if (match)
        {
            Assert.Equal(stat.st_ctime, entry.ChangeTime.Seconds);
            Assert.Equal(stat.st_mtime, entry.ModifiedTime.Seconds);
            Assert.Equal((uint)stat.st_size, entry.FileSize);
            Assert.Equal(stat.st_uid, entry.UserId);
            Assert.Equal(stat.st_gid, entry.GroupId);
            Assert.Equal((uint)stat.st_mode & 0xF000, entry.Mode & 0xF000);

            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(((uint)stat.st_mode & 0x40) != 0, (entry.Mode & 0x40) != 0);
            }
        }
        else
        {
            // Most things will still match
            Assert.NotEqual((uint)stat.st_size, entry.FileSize);
        }
    }

    private GitRepository AddAllCreateTestRepo(bool checkEveryStep)
    {
        var repo = this.SandboxInitNew();

        if (checkEveryStep)
        {
            CheckStatus(repo, 0, 0, 0, 0, 0, 0, 0, 0);
        }

        this.WriteFile("file.foo", "a file");

        if (checkEveryStep)
        {
            CheckStatus(repo, 0, 0, 0, 1, 0, 0, 0, 0);
        }

        this.WriteFile(".gitignore", "*.foo\n");

        if (checkEveryStep)
        {
            CheckStatus(repo, 0, 0, 0, 1, 0, 0, 1, 0);
        }

        this.WriteFile("file.bar", "another file");

        if (checkEveryStep)
        {
            CheckStatus(repo, 0, 0, 0, 2, 0, 0, 1, 0);
        }

        return repo;
    }

    // Commits the current index with the given message
    private static void CommitFromIndex(GitRepository repo, string message)
    {
        var tree = repo.Index.WriteTree();
        var sig = new GitSignature("Test", "test@example.com", DateTimeOffset.FromUnixTimeSeconds(1700000000));

        GitObjectID[] parents = repo.GetHead() is { } head ? [head.DirectTarget] : [];

        repo.CreateCommitInternal(Constants.GitHeadFile, sig, sig, message, null, in tree, parents, true);
    }

    [Fact]
    public void RepoLifecycle()
    {
        var repo = this.AddAllCreateTestRepo(true);
        var index = repo.Index;

        var paths = new GitPathspec("file.*");

        index.AddAll(paths);
        index.Write();
        this.CheckStatData(index, "file.bar", true);
        CheckStatus(repo, 1, 0, 0, 1, 0, 0, 1, 0);

        File.WriteAllText(this.P("file.bar"), "new content for file");
        this.CheckStatData(index, "file.bar", false);
        CheckStatus(repo, 1, 0, 0, 1, 0, 1, 1, 0);

        this.WriteFile("file.zzz", "yet another one");
        this.WriteFile("other.zzz", "yet another one");
        this.WriteFile("more.zzz", "yet another one");
        CheckStatus(repo, 1, 0, 0, 4, 0, 1, 1, 0);

        index.UpdateAll();
        this.CheckStatData(index, "file.bar", true);
        CheckStatus(repo, 1, 0, 0, 4, 0, 0, 1, 0);

        index.AddAll(paths);
        index.Write();
        this.CheckStatData(index, "file.zzz", true);
        CheckStatus(repo, 2, 0, 0, 3, 0, 0, 1, 0);

        CommitFromIndex(repo, "first commit");
        CheckStatus(repo, 0, 0, 0, 3, 0, 0, 1, 0);

        if (repo.Config.GetBoolean("core.filemode") ?? true)
        {
            index.UpdateAll();
            File.SetUnixFileMode(this.P("file.zzz"), (UnixFileMode)0x1FF);
            index.UpdateAll();
            CheckStatus(repo, 0, 0, 1, 3, 0, 0, 1, 0);

            // Go back to what there was before
            File.SetUnixFileMode(this.P("file.zzz"), (UnixFileMode)0x1B6);
            index.UpdateAll();
            CheckStatus(repo, 0, 0, 0, 3, 0, 0, 1, 0);
        }

        // Trying to add an ignored file does nothing
        paths = new GitPathspec("file.foo");
        index.AddAll(paths);
        index.Write();
        CheckStatus(repo, 0, 0, 0, 3, 0, 0, 1, 0);

        // Adding with the check fails
        Assert.Throws<GitInvalidPathspecException>(() => index.AddAll(paths, GitIndexAddOptions.CheckPathspec));
        index.Write();
        CheckStatus(repo, 0, 0, 0, 3, 0, 0, 1, 0);

        // Adding with force works
        index.AddAll(paths, GitIndexAddOptions.Force);
        index.Write();
        this.CheckStatData(index, "file.foo", true);
        CheckStatus(repo, 1, 0, 0, 3, 0, 0, 0, 0);

        // Now it's in the index, so a regular add works
        File.WriteAllText(this.P("file.foo"), "new content for file");
        this.CheckStatData(index, "file.foo", false);
        CheckStatus(repo, 1, 0, 0, 3, 0, 1, 0, 0);

        index.AddAll(paths);
        index.Write();
        this.CheckStatData(index, "file.foo", true);
        CheckStatus(repo, 1, 0, 0, 3, 0, 0, 0, 0);

        index.AddByPath("more.zzz");
        this.CheckStatData(index, "more.zzz", true);
        CheckStatus(repo, 2, 0, 0, 2, 0, 0, 0, 0);

        File.WriteAllText(this.P("file.zzz"), "new content for file");
        CheckStatus(repo, 2, 0, 0, 2, 0, 1, 0, 0);

        index.AddByPath("file.zzz");
        this.CheckStatData(index, "file.zzz", true);
        CheckStatus(repo, 2, 0, 1, 2, 0, 0, 0, 0);

        paths = new GitPathspec("*.zzz");
        index.RemoveAll(paths);
        CheckStatus(repo, 1, 1, 0, 4, 0, 0, 0, 0);

        index.AddByPath("file.zzz");
        CheckStatus(repo, 1, 0, 1, 3, 0, 0, 0, 0);

        CommitFromIndex(repo, "second commit");
        CheckStatus(repo, 0, 0, 0, 3, 0, 0, 0, 0);

        File.Delete(this.P("file.zzz"));
        CheckStatus(repo, 0, 0, 0, 3, 1, 0, 0, 0);

        // UpdateAll can remove entries
        index.UpdateAll();
        CheckStatus(repo, 0, 1, 0, 3, 0, 0, 0, 0);

        paths = new GitPathspec("*");
        index.AddAll(paths);
        index.Write();
        CheckStatus(repo, 3, 1, 0, 0, 0, 0, 0, 0);

        // Entries can be removed at any position while other files are updated
        File.Delete(this.P(".gitignore"));
        File.WriteAllText(this.P("file.zzz"), "reconstructed file");
        File.WriteAllText(this.P("more.zzz"), "altered file reality");
        CheckStatus(repo, 3, 1, 0, 1, 1, 1, 0, 0);

        index.UpdateAll();
        CheckStatus(repo, 2, 1, 0, 1, 0, 0, 0, 0);

        // This matches 'git add -u': "file.zzz" was removed from the index, so it isn't added again even though it's
        // in HEAD, leaving it deleted from HEAD to the index and added from the index to the worktree
    }

    [Fact]
    public void FilesInFolders()
    {
        var repo = this.AddAllCreateTestRepo(true);
        var index = repo.Index;

        index.AddAll();
        index.Write();
        this.CheckStatData(index, "file.bar", true);
        CheckStatus(repo, 2, 0, 0, 0, 0, 0, 1, 0);

        this.WriteFile("subdir/file", "hello!\n");
        CheckStatus(repo, 2, 0, 0, 1, 0, 0, 1, 0);

        index.AddAll();
        index.Write();
        CheckStatus(repo, 3, 0, 0, 0, 0, 0, 1, 0);
    }

    private static GitIndexMatchedPathCallback MatchPrefix(string prefix) =>
        (path, _) => path.StartsWith(prefix, StringComparison.Ordinal) ? GitIndexMatchResult.Apply : GitIndexMatchResult.Skip;

    private static GitIndexMatchedPathCallback MatchSuffix(string suffix) =>
        (path, _) => path.EndsWith(suffix, StringComparison.Ordinal) ? GitIndexMatchResult.Apply : GitIndexMatchResult.Skip;

    private static GitIndexMatchedPathCallback CancelAt(string stopPath) =>
        (path, _) => path == stopPath ? GitIndexMatchResult.Stop : GitIndexMatchResult.Apply;

    [Fact]
    public void CallbackFiltering()
    {
        var repo = this.AddAllCreateTestRepo(false);
        var index = repo.Index;

        Assert.True(index.AddAll(null, 0, MatchPrefix("file.")));
        index.Write();
        this.CheckStatData(index, "file.bar", true);
        CheckStatus(repo, 1, 0, 0, 1, 0, 0, 1, 0);

        this.WriteFile("file.zzz", "yet another one");
        this.WriteFile("more.zzz", "yet another one");
        this.WriteFile("other.zzz", "yet another one");

        index.UpdateAll();
        this.CheckStatData(index, "file.bar", true);
        CheckStatus(repo, 1, 0, 0, 4, 0, 0, 1, 0);

        index.AddAll(null, 0, MatchPrefix("other"));
        index.Write();
        this.CheckStatData(index, "other.zzz", true);
        CheckStatus(repo, 2, 0, 0, 3, 0, 0, 1, 0);

        index.AddAll(null, 0, MatchSuffix(".zzz"));
        index.Write();
        CheckStatus(repo, 4, 0, 0, 1, 0, 0, 1, 0);

        index.RemoveAll(null, MatchSuffix(".zzz"));
        CheckStatus(repo, 1, 0, 0, 4, 0, 0, 1, 0);

        Assert.False(index.AddAll(null, 0, CancelAt("more.zzz")));
        CheckStatus(repo, 3, 0, 0, 2, 0, 0, 1, 0);

        Assert.False(index.AddAll(null, 0, CancelAt("other.zzz")));
        CheckStatus(repo, 4, 0, 0, 1, 0, 0, 1, 0);

        index.AddAll(null, 0, MatchSuffix(".zzz"));
        index.Write();
        CheckStatus(repo, 5, 0, 0, 0, 0, 0, 1, 0);

        File.Delete(this.P("file.zzz"));
        File.Delete(this.P("more.zzz"));
        File.Delete(this.P("other.zzz"));

        // file.zzz is removed from the index (index adds 5 -> 4), and more.zzz and other.zzz show as deleted
        // (worktree dels 0 -> 2)
        Assert.False(index.UpdateAll(null, CancelAt("more.zzz")));
        CheckStatus(repo, 4, 0, 0, 0, 2, 0, 1, 0);

        // more.zzz is removed from the index (4 entries become 3), and only other.zzz shows as deleted (2 become 1)
        Assert.False(index.UpdateAll(null, CancelAt("other.zzz")));
        CheckStatus(repo, 3, 0, 0, 0, 1, 0, 1, 0);
    }

    [Fact]
    public void HandlesIgnoredFilesInDirectory()
    {
        var repo = this.SandboxInitNew();

        this.WriteFile("file.foo", "a file");
        this.WriteFile("file.bar", "another file");
        this.WriteFile("folder/asdf", "yet another file");
        this.WriteFile(".gitignore", "folder/\n");

        CheckStatus(repo, 0, 0, 0, 3, 0, 0, 1, 0);

        repo.Index.AddAll();

        CheckStatus(repo, 3, 0, 0, 0, 0, 0, 1, 0);
    }

    [Fact]
    public void ForceAddsIgnoredDirectories()
    {
        var repo = this.SandboxInitNew();

        this.WriteFile("file.foo", "a file");
        this.WriteFile("file.bar", "another file");
        this.WriteFile("folder/asdf", "yet another file");
        this.WriteFile(".gitignore", "folder/\n");

        CheckStatus(repo, 0, 0, 0, 3, 0, 0, 1, 0);

        repo.Index.AddAll(null, GitIndexAddOptions.Force);

        CheckStatus(repo, 4, 0, 0, 0, 0, 0, 0, 0);
    }

    [Fact]
    public void ForceWithCheckPathspecAddsIgnoredFiles()
    {
        // Combined with another flag, FORCE still adds ignored files here
        var repo = this.AddAllCreateTestRepo(false);

        repo.Index.AddAll(new GitPathspec("file.foo"), GitIndexAddOptions.Force | GitIndexAddOptions.CheckPathspec);

        Assert.True(repo.Index.TryGetByPath("file.foo", 0, out _));
    }

    // Commits a.txt and conflicting.txt, then conflicts conflicting.txt in the index (the state a merge leaves)
    private GitRepository CreateConflictedRepo()
    {
        var repo = this.SandboxInitNew();

        this.WriteFile("a.txt", "a\n");
        this.WriteFile("conflicting.txt", "base\n");

        var index = repo.Index;
        index.AddAll();
        index.Write();
        CommitFromIndex(repo, "initial");

        var ancestor = repo.CreateBlob("base\n"u8);
        var ours = repo.CreateBlob("ours\n"u8);
        var theirs = repo.CreateBlob("theirs\n"u8);

        GitIndexEntry Entry(in GitObjectID id) => new() { Path = "conflicting.txt", Mode = (uint)GitFileMode.Blob, Id = id };

        index.AddConflict(Entry(in ancestor), Entry(in ours), Entry(in theirs));
        index.Write();

        this.WriteFile("conflicting.txt", "<<<<<<< ours\nours\n=======\ntheirs\n>>>>>>> theirs\n");

        CheckStatus(repo, 0, 0, 0, 0, 0, 0, 0, 1);

        return repo;
    }

    [Fact]
    public void AddsConflicts()
    {
        var repo = this.CreateConflictedRepo();
        var index = repo.Index;

        index.AddAll();
        index.Write();

        // The conflict is resolved with the file's contents
        Assert.False(index.HasConflicts());
        Assert.True(index.TryGetByPath("conflicting.txt", 0, out _));
        CheckStatus(repo, 0, 0, 1, 0, 0, 0, 0, 0);
    }

    [Fact]
    public void RemovesDeletedConflictedFiles()
    {
        var repo = this.CreateConflictedRepo();
        var index = repo.Index;

        File.Delete(this.P("conflicting.txt"));

        index.AddAll();
        index.Write();

        // The conflicted file is gone from the index
        Assert.False(index.HasConflicts());
        Assert.False(index.TryGetByPath("conflicting.txt", 0, out _));
        CheckStatus(repo, 0, 1, 0, 0, 0, 0, 0, 0);
    }

    [Fact]
    public void BareRepository()
    {
        this.InitSandbox(nameof(IndexAddAllTests), null, "testrepo.git");

        Assert.Throws<GitBareRepositoryException>(() => this.Repository!.Index.AddAll());
    }

    [Fact]
    public void IndexWithoutRepository()
    {
        var index = new GitIndex();

        Assert.Throws<GitIndexException>(() => index.AddAll());
        Assert.Throws<GitIndexException>(() => index.UpdateAll());
    }
}
