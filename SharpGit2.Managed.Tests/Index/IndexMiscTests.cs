using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Tests.Index;

/// <summary>
/// Tests of split index files.
/// </summary>
public class IndexSplitIndexTests : SharpGit2RepositoryTestBase
{
    [Fact]
    public void FailOnOpen()
    {
        this.InitSandbox(nameof(IndexSplitIndexTests), null, "splitindex");

        var e = Assert.Throws<GitIndexException>(() => this.Repository.Index);

        Assert.Equal("unsupported mandatory extension: 'link'", e.Message);
    }
}

/// <summary>
/// Tests of the in-memory index.
/// </summary>
public class IndexInMemoryTests
{
    [Fact]
    public void CanCreateAnInMemoryIndex()
    {
        var index = new GitIndex();

        Assert.Equal(0, index.EntryCount);
        Assert.Null(index.Path);
        Assert.False(index.IsOnDisk);
    }

    [Fact]
    public void CannotAddByPathToAnInMemoryIndex()
    {
        var index = new GitIndex();

        Assert.Throws<GitIndexException>(() => index.AddByPath("test.txt"));
    }

    [Fact]
    public void CanAddEntriesToAnInMemoryIndex()
    {
        // No repository, so the ids aren't checked
        var index = new GitIndex();

        var entry = new GitIndexEntry
        {
            Path = "test.txt",
            Mode = (uint)GitFileMode.Blob,
            Id = GitObjectID.Parse("1234567890123456789012345678901234567890", GitObjectIDType.SHA1)
        };

        index.Add(in entry);

        Assert.Equal(1, index.EntryCount);
        Assert.True(index.IsDirty);
        Assert.Throws<GitIndexException>(() => index.AddFromBuffer(in entry, "data"u8));
    }

    [Fact]
    public void CannotReadOrWriteAnInMemoryIndex()
    {
        var index = new GitIndex();

        Assert.Throws<GitIndexException>(() => index.Read(true));
        Assert.Throws<GitIndexException>(index.Write);
    }

    [Fact]
    public void CannotTakeCapabilitiesFromAMissingOwner()
    {
        var index = new GitIndex();

        Assert.Throws<GitIndexException>(() => index.Capabilities = GitIndexCapabilities.FromOwner);
    }
}

/// <summary>
/// Tests of the nanosecond timestamps of index entries.
/// </summary>
public class IndexNsecTests : SharpGit2RepositoryTestBase
{
    [Fact]
    public void HasNanos()
    {
        this.InitSandbox(nameof(IndexNsecTests), null, "nsecs");

        bool hasNanos = false;

        foreach (ref readonly var entry in this.Repository.Index)
        {
            if (entry.ChangeTime.Nanoseconds != 0 || entry.ModifiedTime.Nanoseconds != 0)
            {
                hasNanos = true;
                break;
            }
        }

        Assert.True(hasNanos);
    }

    private static bool TryCreateFileWithNsecTimestamp(string path)
    {
        // Retry a few times, in case the nanoseconds really are 0
        for (int i = 0; i < 3; i++)
        {
            File.WriteAllText(path, "This is hopefully a file with nanoseconds!");

            FileSystemHelpers.p_stat(path, out var stat, true);

            if (stat.st_ctime_nsec != 0 && stat.st_mtime_nsec != 0)
            {
                return true;
            }
        }

        return false;
    }

    [Fact]
    public void StagingMaintainsOtherNanos()
    {
        this.InitSandbox(nameof(IndexNsecTests), null, "nsecs");

        var index = this.Repository.Index;

        string probe = Path.Combine(this.SandboxPath, "../nsec_test");
        bool expectNsec = TryCreateFileWithNsecTimestamp(probe);
        File.Delete(probe);

        Assert.Equal(expectNsec, TryCreateFileWithNsecTimestamp(Path.Combine(this.SandboxPath, "a.txt")));

        index.AddByPath("a.txt");
        index.Write();
        index.Write();

        index.Read(true);
        Assert.Contains(index, e => e.ChangeTime.Nanoseconds != 0 || e.ModifiedTime.Nanoseconds != 0);

        Assert.True(index.TryGetByPath("a.txt", 0, out var entry));

        if (expectNsec)
        {
            Assert.NotEqual(0u, entry.ChangeTime.Nanoseconds);
            Assert.NotEqual(0u, entry.ModifiedTime.Nanoseconds);
        }
        else
        {
            Assert.Equal(0u, entry.ChangeTime.Nanoseconds);
            Assert.Equal(0u, entry.ModifiedTime.Nanoseconds);
        }
    }

    [Fact]
    public void StatusDoesntClearNsecs()
    {
        this.InitSandbox(nameof(IndexNsecTests), null, "nsecs");
        var repo = this.Repository;

        // The status list isn't implemented: run the two diffs it does (HEAD to index, index to workdir)
        GitDiff.TreeToIndex(repo, repo.GetHeadTree(), null, new GitDiffOptions { Flags = GitDiffOptionFlags.IncludeTypeChange });
        GitDiff.IndexToWorkDir(repo, null, new GitDiffOptions
        {
            Flags = GitDiffOptionFlags.IncludeTypeChange
                | GitDiffOptionFlags.IncludeUntracked
                | GitDiffOptionFlags.IncludeIgnored
                | GitDiffOptionFlags.RecurseUntrackedDirectories
        });

        repo.Index.Read(true);

        bool hasNanos = false;

        foreach (ref readonly var entry in repo.Index)
        {
            if (entry.ChangeTime.Nanoseconds != 0 || entry.ModifiedTime.Nanoseconds != 0)
            {
                hasNanos = true;
                break;
            }
        }

        Assert.True(hasNanos);
    }
}

/// <summary>
/// Tests of the stage of index entries: 0 for a merged entry, 1 to 3 for the sides of a conflict.
/// </summary>
public class IndexStageTests : SharpGit2RepositoryTestBase
{
    [Fact]
    public void AddAlwaysAddsStage0()
    {
        this.InitSandbox(nameof(IndexStageTests), null, "mergedrepo");

        var index = this.Repository.Index;

        File.WriteAllText(Path.Combine(this.SandboxPath, "new-file.txt"), "new-file\n");

        index.AddByPath("new-file.txt");

        Assert.True(index.TryFind("new-file.txt", out int position));
        Assert.Equal(0, index[position].Stage);
    }

    [Fact]
    public void FindGetsFirstStage()
    {
        this.InitSandbox(nameof(IndexStageTests), null, "mergedrepo");

        var index = this.Repository.Index;

        Assert.True(index.TryFind("one.txt", out int position));
        Assert.Equal(0, index[position].Stage);

        Assert.True(index.TryFind("two.txt", out position));
        Assert.Equal(0, index[position].Stage);

        Assert.True(index.TryFind("conflicts-one.txt", out position));
        Assert.Equal(1, index[position].Stage);

        Assert.True(index.TryFind("conflicts-two.txt", out position));
        Assert.Equal(1, index[position].Stage);
    }

    [Fact]
    public void ConflictsAreDetected()
    {
        this.InitSandbox(nameof(IndexStageTests), null, "mergedrepo");

        var index = this.Repository.Index;

        Assert.True(index.HasConflicts());
        Assert.True(index.TryGetByPath("conflicts-one.txt", GitIndexStage.Theirs, out var entry));
        Assert.True(entry.IsConflict);
        Assert.False(index.TryGetByPath("conflicts-one.txt", GitIndexStage.Normal, out _));
    }
}
