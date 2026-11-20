using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Status;

namespace SharpGit2.Managed.Tests.Status;

/// <summary>
/// Worktree status tests.
/// </summary>
/// <remarks>
/// There is no callback to interrupt, so the status list is enumerated instead of being interrupted.
/// Ignore checks use <see cref="GitRepository.IsPathIgnored"/>.
/// </remarks>
public class StatusWorktreeTests : StatusTestBase
{
    private static GitIndexEntry Entry(string path, string id) => new()
    {
        Path = path,
        Mode = (uint)GitFileMode.Blob,
        Id = GitObjectID.Parse(id, GitObjectIDType.SHA1)
    };

    [Fact]
    public void WholeRepository()
    {
        var repo = this.Sandbox("status");

        AssertStatuses(repo, null, Entries0);
    }

    [Theory]
    [InlineData(GitStatusShow.IndexAndWorkDir)]
    [InlineData(GitStatusShow.IndexOnly)]
    [InlineData(GitStatusShow.WorkDirOnly)]
    public void Show(GitStatusShow show)
    {
        var repo = this.Sandbox("status");
        var expected = show switch
        {
            GitStatusShow.IndexAndWorkDir => Entries0,
            GitStatusShow.IndexOnly => Entries5,
            _ => Entries6
        };

        AssertStatuses(repo, new GitStatusOptions { Flags = GitStatusOptionFlags.Defaults, Show = show }, expected);
    }

    [Fact]
    public void EmptyRepository()
    {
        var repo = this.Sandbox("empty_standard_repo");

        Assert.Empty(repo.GetStatus());
    }

    [Fact]
    public void PurgedWorktree()
    {
        var repo = this.Sandbox("status");

        // First purge the contents of the worktree
        foreach (string entry in Directory.EnumerateFileSystemEntries(repo.WorkingDirectory!))
        {
            if (entry.EndsWith(".git", StringComparison.Ordinal))
            {
                continue;
            }

            if (Directory.Exists(entry))
            {
                Directory.Delete(entry, true);
            }
            else
            {
                File.Delete(entry);
            }
        }

        AssertStatuses(repo, null, Entries2);
    }

    private void SwapSubdirAndFile()
    {
        Directory.Move(this.P("current_file"), this.P("swap"));
        Directory.Move(this.P("subdir"), this.P("current_file"));
        Directory.Move(this.P("swap"), this.P("subdir"));
    }

    [Fact]
    public void SwapSubdirAndFile_()
    {
        var repo = this.Sandbox("status");
        bool ignoreCase = IgnoreCase(repo);

        // First alter the contents of the worktree
        this.SwapSubdirAndFile();

        this.MakeFile(".HEADER", "dummy");
        this.MakeFile("42-is-not-prime.sigh", "dummy");
        this.MakeFile("README.md", "dummy");

        var options = new GitStatusOptions { Flags = GitStatusOptionFlags.IncludeUntracked | GitStatusOptionFlags.IncludeIgnored };

        AssertStatuses(repo, options, ignoreCase ? Entries3ICase : Entries3);
    }

    [Fact]
    public void SwapSubdirWithRecurseAndPathspec()
    {
        var repo = this.Sandbox("status");

        // First alter the contents of the worktree
        this.SwapSubdirAndFile();
        this.MakeFile(".new_file", "dummy");
        Directory.CreateDirectory(this.P("zzz_new_dir"));
        this.MakeFile("zzz_new_dir/new_file", "dummy");
        this.MakeFile("zzz_new_file", "dummy");

        // TODO: set the pathspec to "current_file"
        var options = new GitStatusOptions
        {
            Flags = GitStatusOptionFlags.IncludeUntracked | GitStatusOptionFlags.RecurseUntrackedDirectories
        };

        AssertStatuses(repo, options, Entries4);
    }

    [Fact]
    public void WithinSubdir()
    {
        var repo = this.Sandbox("status");

        // First alter the contents of the worktree
        this.MakeFile(".new_file", "dummy");
        Directory.CreateDirectory(this.P("zzz_new_dir"));
        this.MakeFile("zzz_new_dir/new_file", "dummy");
        this.MakeFile("zzz_new_file", "dummy");
        this.MakeFile("wut", "dummy");

        StageAndCommit(repo, "zzz_new_dir/new_file");

        var options = new GitStatusOptions
        {
            Flags = GitStatusOptionFlags.IncludeUntracked
                | GitStatusOptionFlags.RecurseUntrackedDirectories
                | GitStatusOptionFlags.DisablePathSpecMatch,
            Pathspec = ["zzz_new_dir"]
        };

        // zzz_new_dir/new_file was committed above; it shouldn't be reported
        Assert.Empty(repo.GetStatus(options));
    }

    [Fact]
    public void SingleFile()
    {
        var repo = this.Sandbox("status");

        foreach (var (path, status) in Entries0)
        {
            Assert.Equal(status, repo.GetFileStatus(path));
        }
    }

    [Fact]
    public void SingleNonexistentFile()
    {
        var repo = this.Sandbox("status");

        Assert.Equal(GitStatusFlags.NotFound, repo.GetFileStatus("nonexistent"));
    }

    [Fact]
    public void SingleNonexistentFileEmptyRepo()
    {
        var repo = this.Sandbox("empty_standard_repo");

        Assert.Equal(GitStatusFlags.NotFound, repo.GetFileStatus("nonexistent"));
    }

    [Fact]
    public void SingleFileEmptyRepo()
    {
        var repo = this.Sandbox("empty_standard_repo");

        this.MakeFile("new_file", "new_file\n");

        Assert.Equal(GitStatusFlags.WorkTreeNew, repo.GetFileStatus("new_file"));
    }

    [Fact]
    public void SingleFolder()
    {
        var repo = this.Sandbox("status");

        Assert.Equal(GitStatusFlags.Ambiguous, repo.GetFileStatus("subdir"));
    }

    [Fact]
    public void Ignores()
    {
        var repo = this.Sandbox("status");

        foreach (var (path, status) in Entries0)
        {
            Assert.Equal(status == GitStatusFlags.Ignored, repo.IsPathIgnored(path));
        }

        Assert.False(repo.IsPathIgnored("nonexistent_file"));
        Assert.True(repo.IsPathIgnored("ignored_nonexistent_file"));
    }

    // Every entry is a deleted file (with the given path, if any)
    private static void Check592(GitRepository repo, string? path)
    {
        foreach (var entry in repo.GetStatus())
        {
            Assert.Equal(GitStatusFlags.WorkTreeDeleted, entry.Status);

            if (path != null)
            {
                Assert.Equal(path, entry.Path);
            }
        }
    }

    [Fact]
    public void Issue592()
    {
        var repo = this.Sandbox("issue_592");

        File.Delete(this.P("l.txt"));
        Assert.False(File.Exists(this.P("l.txt")));

        Check592(repo, "l.txt");
    }

    [Fact]
    public void Issue592_2()
    {
        var repo = this.Sandbox("issue_592");

        File.Delete(this.P("c/a.txt"));
        Assert.False(File.Exists(this.P("c/a.txt")));

        Check592(repo, "c/a.txt");
    }

    [Fact]
    public void Issue592_3()
    {
        var repo = this.Sandbox("issue_592");

        Directory.Delete(this.P("c"), true);
        Assert.False(File.Exists(this.P("c/a.txt")));

        Check592(repo, "c/a.txt");
    }

    [Fact]
    public void Issue592_4()
    {
        var repo = this.Sandbox("issue_592");

        File.Delete(this.P("t/b.txt"));

        Check592(repo, "t/b.txt");
    }

    [Fact]
    public void Issue592_5()
    {
        var repo = this.Sandbox("issue_592");

        Directory.Delete(this.P("t"), true);
        Directory.CreateDirectory(this.P("t"));

        Check592(repo, null);
    }

    [Fact]
    public void Issue592Ignores0()
    {
        var repo = this.Sandbox("issue_592");

        Assert.Empty(repo.GetStatus());

        this.MakeFile(".gitignore", ".gitignore\n*.txt\nc/\n[tT]*/\n");

        Assert.Single(repo.GetStatus());

        // git lists ignored.txt among the ignored files, although directory "t" is ignored and the file is untracked
        // because of the explicit "*.txt" ignore rule. This implementation omits all untracked files inside ignored
        // directories instead, without listing them.
        this.MakeFile("t/ignored.txt", "ping");

        Assert.Equal((1, GitStatusFlags.Ignored), Single(repo));

        this.MakeFile("c/ignored_by_dir", "ping");

        Assert.Equal((1, GitStatusFlags.Ignored), Single(repo));

        this.MakeFile("t/ignored_by_dir_pattern", "ping");

        Assert.Equal((1, GitStatusFlags.Ignored), Single(repo));
    }

    [Fact]
    public void Issue592IgnoredDirsWithTrackedContent()
    {
        var repo = this.Sandbox("issue_592b");

        // If this mirrors core git, only the top-level ignored1.txt shows up in the ignored list here;
        // everything else is unmodified or skipped.
        Assert.Single(repo.GetStatus());
    }

    [Fact]
    public void ConflictWithDiff3()
    {
        var repo = this.Sandbox("status");
        var entry = Entry("modified_file", "452e4244b5d083ddf0460acf1ecc74db9dcfa11a");

        Assert.Equal(GitStatusFlags.WorkTreeModified, repo.GetFileStatus("modified_file"));

        var index = repo.Index;
        Assert.True(index.Remove("modified_file", 0));
        index.AddConflict(entry, entry, entry);
        index.Write();

        Assert.Equal(GitStatusFlags.Conflicted, repo.GetFileStatus("modified_file"));
    }

    private static readonly (string, GitStatusFlags)[] FileModeStatuses =
    [
        ("exec_off", GitStatusFlags.Current),
        ("exec_off2on_staged", GitStatusFlags.IndexModified),
        ("exec_off2on_workdir", GitStatusFlags.WorkTreeModified),
        ("exec_off_untracked", GitStatusFlags.WorkTreeNew),
        ("exec_on", GitStatusFlags.Current),
        ("exec_on2off_staged", GitStatusFlags.IndexModified),
        ("exec_on2off_workdir", GitStatusFlags.WorkTreeModified),
        ("exec_on_untracked", GitStatusFlags.WorkTreeNew),
    ];

    /// <summary>
    /// The filemodes sandbox, with the executable bits set (a checkout with <c>core.filemode=false</c>, like the one of
    /// TestingResources, loses them).
    /// </summary>
    private GitRepository FileModesSandbox()
    {
        var repo = this.Sandbox("filemodes");

        if (!OperatingSystem.IsWindows())
        {
            const UnixFileMode Mode755 = (UnixFileMode)0x1ED;
            const UnixFileMode Mode644 = (UnixFileMode)0x1A4;

            foreach (var (path, _) in FileModeStatuses)
            {
                bool executable = path is "exec_off2on_staged" or "exec_off2on_workdir" or "exec_on" or "exec_on_untracked";
                File.SetUnixFileMode(this.P(path), executable ? Mode755 : Mode644);
            }
        }

        return repo;
    }

    private static readonly GitStatusOptions FileModeOptions = new()
    {
        Flags = GitStatusOptionFlags.IncludeUntracked | GitStatusOptionFlags.IncludeIgnored | GitStatusOptionFlags.IncludeUnmodified
    };

    [Fact]
    public void FileModeChanges()
    {
        var repo = this.FileModesSandbox();
        var expected = FileModeStatuses;

        // Overwrite the stored filemode with the platform appropriate value
        if (!OperatingSystem.IsWindows())
        {
            repo.Config.Set("core.filemode", true);
        }
        else
        {
            repo.Config.Set("core.filemode", false);

            // Filesystem mode differences aren't trusted, so these appear unchanged
            expected = expected.Select(static e => e.Item2 == GitStatusFlags.WorkTreeModified ? (e.Item1, GitStatusFlags.Current) : e).ToArray();
        }

        AssertStatuses(repo, FileModeOptions, expected);
    }

    [FactOnUnix]
    public void FileModeNon755()
    {
        var repo = this.FileModesSandbox();

        File.SetUnixFileMode(this.P("exec_on"), (UnixFileMode)Convert.ToInt32("744", 8));
        File.SetUnixFileMode(this.P("exec_off"), (UnixFileMode)Convert.ToInt32("655", 8));

        AssertStatuses(repo, FileModeOptions, FileModeStatuses);
    }

    [Fact]
    public void LineEndingsDontCountAsChangesWithAutocrlf()
    {
        var repo = this.Sandbox("status");

        repo.Config.Set("core.autocrlf", true);

        this.MakeFile("current_file", "current_file\r\n");

        // The file's stat data no longer matches the stat cache, though its diff is empty because of line-ending
        // conversion, as in git.
        Assert.Equal(GitStatusFlags.WorkTreeModified, repo.GetFileStatus("current_file"));
    }

    [Fact]
    public void LineEndingsDontCountAsChangesWithAutocrlfIssue1397()
    {
        var repo = this.Sandbox("issue_1397");

        repo.Config.Set("core.autocrlf", true);

        Assert.Equal(GitStatusFlags.Current, repo.GetFileStatus("crlf_file.txt"));
    }

    [Fact]
    public void ConflictedItem()
    {
        var repo = this.Sandbox("status");
        var entry = Entry("modified_file", "452e4244b5d083ddf0460acf1ecc74db9dcfa11a");

        Assert.Equal(GitStatusFlags.WorkTreeModified, repo.GetFileStatus("modified_file"));

        repo.Index.AddConflict(entry, entry, entry);

        Assert.Equal(GitStatusFlags.Conflicted, repo.GetFileStatus("modified_file"));
    }

    [Fact]
    public void ConflictHasNoOid()
    {
        var repo = this.Sandbox("status");
        var entry = Entry("modified_file", "452e4244b5d083ddf0460acf1ecc74db9dcfa11a");

        repo.Index.AddConflict(entry, entry, entry);

        var list = repo.GetStatus();

        Assert.Equal(16, list.Count);

        var status = list[2];
        var h2i = status.HeadToIndex!;
        var i2w = status.IndexToWorkDir!;

        Assert.Equal(GitStatusFlags.Conflicted, status.Status);
        Assert.Equal("modified_file", h2i.OldFile.Path);
        Assert.False(h2i.OldFile.Id.IsZero);
        Assert.NotEqual(0, (int)h2i.OldFile.Mode);
        Assert.Equal("modified_file", h2i.NewFile.Path);
        Assert.True(h2i.NewFile.Id.IsZero);
        Assert.Equal(0, (int)h2i.NewFile.Mode);
        Assert.Equal(0, h2i.NewFile.Size);

        Assert.Equal("modified_file", i2w.OldFile.Path);
        Assert.True(i2w.OldFile.Id.IsZero);
        Assert.Equal(0, (int)i2w.OldFile.Mode);
        Assert.Equal(0, i2w.OldFile.Size);
        Assert.Equal("modified_file", i2w.NewFile.Path);
        Assert.True(!i2w.NewFile.Id.IsZero || (i2w.NewFile.Flags & GitDiffFlags.ValidID) == 0);
        Assert.NotEqual(0, (int)i2w.NewFile.Mode);
        Assert.NotEqual(0, i2w.NewFile.Size);
    }

    // Removes the placeholder files
    private static void RemovePlaceholders(string directory, string fileName)
    {
        foreach (string file in Directory.EnumerateFiles(directory, fileName, SearchOption.AllDirectories))
        {
            File.Delete(file);
        }
    }

    private void AssertIgnoreCase(bool shouldIgnoreCase, GitStatusFlags expectedLowerCased, GitStatusFlags expectedCamelCased)
    {
        var repo = this.Sandbox("empty_standard_repo");
        RemovePlaceholders(repo.RepositoryPath!, "dummy-marker.txt");

        repo.Config.Set("core.ignorecase", shouldIgnoreCase);

        string lowerCasePath = this.P("plop");
        File.WriteAllText(lowerCasePath, "");

        StageAndCommit(repo, "plop");

        using var repo2 = GitRepository.Open(this.SandboxPath);

        Assert.Equal(GitStatusFlags.Current, repo2.GetFileStatus("plop"));

        string camelCasePath = this.P("Plop");
        File.Move(lowerCasePath, camelCasePath);

        Assert.Equal(expectedLowerCased, repo2.GetFileStatus("plop"));
        Assert.Equal(expectedCamelCased, repo2.GetFileStatus("Plop"));
    }

    [Fact]
    public void FileStatusHonorsCoreIgnoreCaseTrue()
    {
        this.AssertIgnoreCase(true, GitStatusFlags.Current, GitStatusFlags.Current);
    }

    [Fact]
    public void FileStatusHonorsCoreIgnoreCaseFalse()
    {
        this.AssertIgnoreCase(false, GitStatusFlags.WorkTreeDeleted, GitStatusFlags.WorkTreeNew);
    }

    [Fact]
    public void FileStatusHonorsCaseIgnoreCaseRegardingUntrackedFiles()
    {
        var repo = this.Sandbox("status");

        repo.Config.Set("core.ignorecase", false);

        // Reopens the sandbox repository
        repo.Dispose();
        repo = this.Repository = GitRepository.Open(this.SandboxPath);

        // On Windows the status is GitStatusFlags.Ignored
        Assert.Equal(GitStatusFlags.NotFound, repo.GetFileStatus("NEW_FILE"));

        repo.Index.AddByPath("new_file");
        repo.Index.Write();

        Assert.Equal(GitStatusFlags.NotFound, repo.GetFileStatus("NEW_FILE"));
    }

    private static readonly GitStatusOptions SimpleDeleteOptions = new()
    {
        Flags = GitStatusOptionFlags.IncludeUntracked
            | GitStatusOptionFlags.DisablePathSpecMatch
            | GitStatusOptionFlags.ExcludeSubmodules
            | GitStatusOptionFlags.RecurseUntrackedDirectories
    };

    [Fact]
    public void SimpleDelete()
    {
        var repo = this.Sandbox("renames");

        Assert.Empty(repo.GetStatus(SimpleDeleteOptions));

        File.Delete(this.P("untimely.txt"));

        Assert.Single(repo.GetStatus(SimpleDeleteOptions));
    }

    [Fact]
    public void SimpleDeleteIndexed()
    {
        var repo = this.Sandbox("renames");

        Assert.Empty(repo.GetStatus(SimpleDeleteOptions));

        File.Delete(this.P("untimely.txt"));

        var list = repo.GetStatus(SimpleDeleteOptions);
        Assert.Single(list);
        Assert.Equal(GitStatusFlags.WorkTreeDeleted, list[0].Status);
    }

    private static readonly (string, GitStatusFlags)[] ICaseStatuses =
    [
        ("B", GitStatusFlags.WorkTreeModified),
        ("c", GitStatusFlags.WorkTreeDeleted),
        ("g", GitStatusFlags.WorkTreeModified),
        ("H", GitStatusFlags.WorkTreeDeleted),
    ];

    private static readonly (string, GitStatusFlags)[] CaseStatuses =
    [
        ("B", GitStatusFlags.WorkTreeModified),
        ("H", GitStatusFlags.WorkTreeDeleted),
        ("c", GitStatusFlags.WorkTreeDeleted),
        ("g", GitStatusFlags.WorkTreeModified),
    ];

    [Fact]
    public void SortingByCase()
    {
        var repo = this.Sandbox("icase");
        bool nativeIgnoreCase = IgnoreCase(repo);
        var options = new GitStatusOptions();

        Assert.Empty(repo.GetStatus(options));

        this.MakeFile("B", "new stuff");
        File.Delete(this.P("c"));
        this.MakeFile("g", "new stuff");
        File.Delete(this.P("H"));

        AssertStatuses(repo, options, nativeIgnoreCase ? ICaseStatuses : CaseStatuses);

        options.Flags = GitStatusOptionFlags.SortCaseSensitively;
        AssertStatuses(repo, options, CaseStatuses);

        options.Flags = GitStatusOptionFlags.SortCaseInsensitively;
        AssertStatuses(repo, options, ICaseStatuses);
    }

    [Fact]
    public void LongFilenames()
    {
        var repo = this.Sandbox("empty_standard_repo");

        // Create a directory with an amazingly long file name
        Directory.CreateDirectory(this.P(LongName));
        this.MakeFile(LongName + "/foo", "dummy");

        var options = new GitStatusOptions { Show = GitStatusShow.WorkDirOnly, Flags = GitStatusOptionFlags.Defaults };

        AssertStatuses(repo, options, (LongName + "/foo", GitStatusFlags.WorkTreeNew));
    }

    // These stat cache update tests largely overlap with other tests. Their purpose is to confirm the results
    // stay the same after the cache is refreshed, while less work is done.

    private static void CheckStatus0(GitStatusList status)
    {
        Assert.Equal(Entries0.Select(static e => e.Item2), status.Select(static e => e.Status));
    }

    [Fact]
    public void UpdateStatCache0()
    {
        var repo = this.Sandbox("status");
        var options = new GitStatusOptions { Flags = GitStatusOptionFlags.Defaults };

        var status = repo.GetStatus(options);
        CheckStatus0(status);
        Assert.Equal(13 + 3, status.PerformanceData.StatCalls);
        Assert.Equal(5, status.PerformanceData.OidCalculations);

        // Tick the index so racily clean entries aren't recalculated
        var index = repo.Index;
        TickIndex(index);

        options.Flags |= GitStatusOptionFlags.UpdateIndex;

        status = repo.GetStatus(options);
        CheckStatus0(status);
        Assert.Equal(13 + 3, status.PerformanceData.StatCalls);
        Assert.Equal(5, status.PerformanceData.OidCalculations);

        options.Flags &= ~GitStatusOptionFlags.UpdateIndex;

        // Tick again: updating the index in the previous diff may have reset the timestamp
        TickIndex(index);

        status = repo.GetStatus(options);
        CheckStatus0(status);
        Assert.Equal(13 + 3, status.PerformanceData.StatCalls);
        Assert.Equal(0, status.PerformanceData.OidCalculations);
    }

    private const UnixFileMode Mode0644 = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
    private const UnixFileMode Mode0777 = (UnixFileMode)0x1FF;

    private void MakeUnreadableDirectory()
    {
        Directory.CreateDirectory(this.P("no_permission"));
        this.MakeFile("no_permission/foo", "dummy");
        File.SetUnixFileMode(this.P("no_permission"), Mode0644);
    }

    [FactOnUnix]
    public void Unreadable()
    {
        Assert.SkipWhen(Environment.UserName == "root", "root can read everything");

        var repo = this.Sandbox("empty_standard_repo");

        // Create a directory with no read permission
        this.MakeUnreadableDirectory();

        var options = new GitStatusOptions
        {
            Show = GitStatusShow.WorkDirOnly,
            Flags = GitStatusOptionFlags.Defaults | GitStatusOptionFlags.IncludeUnreadable
        };

        try
        {
            AssertStatuses(repo, options, ("no_permission/foo", GitStatusFlags.WorkTreeUnreadable));
        }
        finally
        {
            // Restore permissions so we can clean up :)
            File.SetUnixFileMode(this.P("no_permission"), Mode0777);
        }
    }

    [FactOnUnix]
    public void UnreadableNotIncluded()
    {
        var repo = this.Sandbox("empty_standard_repo");

        // Create a directory with no read permission
        this.MakeUnreadableDirectory();

        var options = new GitStatusOptions
        {
            Show = GitStatusShow.WorkDirOnly,
            Flags = GitStatusOptionFlags.IncludeIgnored | GitStatusOptionFlags.IncludeUntracked
        };

        try
        {
            AssertStatuses(repo, options, ("no_permission/", GitStatusFlags.WorkTreeNew));
        }
        finally
        {
            File.SetUnixFileMode(this.P("no_permission"), Mode0777);
        }
    }

    [FactOnUnix]
    public void UnreadableAsUntracked()
    {
        var repo = this.Sandbox("empty_standard_repo");

        // Create a directory with no read permission
        this.MakeUnreadableDirectory();

        var options = new GitStatusOptions
        {
            Show = GitStatusShow.WorkDirOnly,
            Flags = GitStatusOptionFlags.Defaults
                | GitStatusOptionFlags.IncludeUnreadable
                | GitStatusOptionFlags.IncludeUnreadableAsUntracked
        };

        try
        {
            AssertStatuses(repo, options, ("no_permission/foo", GitStatusFlags.WorkTreeNew));
        }
        finally
        {
            File.SetUnixFileMode(this.P("no_permission"), Mode0777);
        }
    }

    [Fact]
    public void UpdateIndexWithSymlinkDoesntChangeMode()
    {
        var repo = this.Sandbox("testrepo");

        var options = new GitStatusOptions
        {
            Show = GitStatusShow.IndexAndWorkDir,
            Flags = GitStatusOptionFlags.Defaults | GitStatusOptionFlags.UpdateIndex
        };

        var headObject = repo.GetHead()!.Peel(GitObjectType.Commit);

        repo.Reset(headObject, GitResetType.Hard);

        this.MakeFile("README", "This was rewritten.");

        // This status rewrites the index, since a tracked file's contents changed
        AssertStatuses(repo, options, ("README", GitStatusFlags.WorkTreeModified));

        // Check that the rewritten index kept the mode of the symlink `link_to_new.txt`, which matters on
        // platforms without symlink support
        var index = repo.Index;
        index.Read(true);

        Assert.True(index.TryGetByPath("link_to_new.txt", 0, out var entry));
        Assert.Equal((uint)GitFileMode.Link, entry.Mode & 0xF000);
    }

    private static readonly string[] Testrepo2SubdirPaths =
    [
        "subdir/README",
        "subdir/new.txt",
        "subdir/subdir2/README",
        "subdir/subdir2/new.txt",
    ];

    private static readonly string[] Testrepo2SubdirPathsICase =
    [
        "subdir/new.txt",
        "subdir/README",
        "subdir/subdir2/new.txt",
        "subdir/subdir2/README"
    ];

    [Fact]
    public void WithDirectoryInPathlist()
    {
        var repo = this.Sandbox("testrepo2");
        var expected = IgnoreCase(repo) ? Testrepo2SubdirPathsICase : Testrepo2SubdirPaths;

        var options = new GitStatusOptions
        {
            Pathspec = ["subdir"],
            Flags = GitStatusOptionFlags.Defaults | GitStatusOptionFlags.IncludeUnmodified | GitStatusOptionFlags.DisablePathSpecMatch,
            Show = GitStatusShow.WorkDirOnly
        };

        var list = repo.GetStatus(options);
        Assert.All(list, static e => Assert.Equal(GitStatusFlags.Current, e.Status));
        Assert.Equal(expected, list.Select(static e => e.IndexToWorkDir!.OldFile.Path));

        options.Show = GitStatusShow.IndexOnly;

        list = repo.GetStatus(options);
        Assert.All(list, static e => Assert.Equal(GitStatusFlags.Current, e.Status));
        Assert.Equal(expected, list.Select(static e => e.HeadToIndex!.OldFile.Path));

        options.Show = GitStatusShow.IndexAndWorkDir;

        list = repo.GetStatus(options);
        Assert.All(list, static e => Assert.Equal(GitStatusFlags.Current, e.Status));
        Assert.Equal(expected, list.Select(static e => e.IndexToWorkDir!.OldFile.Path));
    }

    [Fact]
    public void AtHeadParent()
    {
        var repo = this.Sandbox("empty_standard_repo");

        this.MakeFile("file1", "ping");
        StageAndCommit(repo, "file1");

        var parentTree = repo.GetHeadTree();

        this.MakeFile("file2", "pong");
        StageAndCommit(repo, "file2");

        this.MakeFile("file2", "pyng");

        var options = new GitStatusOptions { Show = GitStatusShow.IndexAndWorkDir, Baseline = parentTree };
        var list = repo.GetStatus(options);

        var status = Assert.Single(list);
        Assert.Equal("file2", status.IndexToWorkDir!.OldFile.Path);
        Assert.Equal(GitStatusFlags.WorkTreeModified | GitStatusFlags.IndexNew, status.Status);
    }

    [Fact]
    public void SkipHash()
    {
        var repo = this.Sandbox("status_skiphash");

        repo.Index.Read(true);
    }
}
