using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Status;
using SharpGit2.Managed.Submodule;

namespace SharpGit2.Managed.Tests.Submodule;

/// <summary>
/// Submodule status, on the "submod2" fixture.
/// </summary>
public class SubmoduleStatusTests : SubmoduleTestBase
{
    private const GitSubmoduleStatus InAll = GitSubmoduleStatus.InHead | GitSubmoduleStatus.InIndex
                                             | GitSubmoduleStatus.InConfig | GitSubmoduleStatus.InWorkDir;

    public SubmoduleStatusTests()
    {
        this.SetupFixtureSubmod2();
    }

    [Fact]
    public void Unchanged()
    {
        var status = GetSubmoduleStatus(this.Repo, "sm_unchanged");

        Assert.True(status.IsUnmodified);
        Assert.Equal(InAll, status);
    }

    // Removes a submodule
    private void RemoveSubmodule(string name) => Directory.Delete(Path.Combine(this.Repo.WorkingDirectory!, name), true);

    // Adds a submodule to the index
    private void AddSubmoduleToIndex(string name) => this.Repo.Submodules.Lookup(name).AddToIndex(true);

    // Removes a submodule from the index
    private void RemoveSubmoduleFromIndex(string name)
    {
        var index = this.Repo.Index;

        Assert.True(index.TryFind(name, out _));
        Assert.True(index.Remove(name, 0));
        index.Write();
    }

    private GitSubmoduleStatus Status(string name, GitSubmoduleIgnoreType ignore)
        => this.Repo.Submodules.GetStatus(name, ignore);

    // The start of the 4 ignore tests
    private void RemoveUnchangedAndCheckNotSubmodules()
    {
        this.RemoveSubmodule("sm_unchanged");

        RefuteSubmoduleExists<GitSubmoduleNotFoundException>(this.Repo, "just_a_dir");
        RefuteSubmoduleExists<GitSubmoduleExistsException>(this.Repo, "not-submodule");
        RefuteSubmoduleExists<GitSubmoduleExistsException>(this.Repo, "not");
    }

    // End of the four ignore tests: sm_unchanged deleted, then uninitialized, then sm_changed_head updated in the index
    private void CheckUnchangedAndChangedHead(GitSubmoduleIgnoreType ignore)
    {
        bool all = ignore == GitSubmoduleIgnoreType.All;

        // Removes sm_unchanged for a deleted working directory
        var status = this.Status("sm_unchanged", ignore);
        Assert.True(all ? status.IsUnmodified : status.HasFlag(GitSubmoduleStatus.WorkDirDeleted));

        // Makes the directory sm_unchanged, to test an uninitialized submodule
        Directory.CreateDirectory(this.R("submod2/sm_unchanged"));
        status = this.Status("sm_unchanged", ignore);
        Assert.True(all ? status.IsUnmodified : status.HasFlag(GitSubmoduleStatus.WorkDirUninitialized));

        // Updates sm_changed_head in the index
        this.AddSubmoduleToIndex("sm_changed_head");
        status = this.Status("sm_changed_head", ignore);
        Assert.True(all ? status.IsUnmodified : status.HasFlag(GitSubmoduleStatus.IndexModified));
    }

    // The four values of the ignore setting to check

    [Fact]
    public void IgnoreNone()
    {
        this.RemoveUnchangedAndCheckNotSubmodules();

        var status = GetSubmoduleStatus(this.Repo, "sm_changed_index");
        Assert.True(status.HasFlag(GitSubmoduleStatus.WorkDirIndexModified));

        status = GetSubmoduleStatus(this.Repo, "sm_changed_head");
        Assert.True(status.HasFlag(GitSubmoduleStatus.WorkDirModified));

        status = GetSubmoduleStatus(this.Repo, "sm_changed_file");
        Assert.True(status.HasFlag(GitSubmoduleStatus.WorkDirWorkDirModified));

        status = GetSubmoduleStatus(this.Repo, "sm_changed_untracked_file");
        Assert.True(status.HasFlag(GitSubmoduleStatus.WorkDirUntracked));

        status = GetSubmoduleStatus(this.Repo, "sm_missing_commits");
        Assert.True(status.HasFlag(GitSubmoduleStatus.WorkDirModified));

        status = GetSubmoduleStatus(this.Repo, "sm_added_and_uncommited");
        Assert.True(status.HasFlag(GitSubmoduleStatus.IndexAdded));

        this.CheckUnchangedAndChangedHead(GitSubmoduleIgnoreType.Unspecified);

        // Removes sm_changed_head from the index
        this.RemoveSubmoduleFromIndex("sm_changed_head");
        status = GetSubmoduleStatus(this.Repo, "sm_changed_head");
        Assert.True(status.HasFlag(GitSubmoduleStatus.IndexDeleted));
    }

    [Fact]
    public void IgnoreUntracked()
    {
        const GitSubmoduleIgnoreType Ignore = GitSubmoduleIgnoreType.Untracked;

        this.RemoveUnchangedAndCheckNotSubmodules();

        Assert.True(this.Status("sm_changed_index", Ignore).HasFlag(GitSubmoduleStatus.WorkDirIndexModified));
        Assert.True(this.Status("sm_changed_head", Ignore).HasFlag(GitSubmoduleStatus.WorkDirModified));
        Assert.True(this.Status("sm_changed_file", Ignore).HasFlag(GitSubmoduleStatus.WorkDirWorkDirModified));
        Assert.True(this.Status("sm_changed_untracked_file", Ignore).IsUnmodified);
        Assert.True(this.Status("sm_missing_commits", Ignore).HasFlag(GitSubmoduleStatus.WorkDirModified));
        Assert.True(this.Status("sm_added_and_uncommited", Ignore).HasFlag(GitSubmoduleStatus.IndexAdded));

        this.CheckUnchangedAndChangedHead(Ignore);
    }

    [Fact]
    public void IgnoreDirty()
    {
        const GitSubmoduleIgnoreType Ignore = GitSubmoduleIgnoreType.Dirty;

        this.RemoveUnchangedAndCheckNotSubmodules();

        Assert.True(this.Status("sm_changed_index", Ignore).IsUnmodified);
        Assert.True(this.Status("sm_changed_head", Ignore).HasFlag(GitSubmoduleStatus.WorkDirModified));
        Assert.True(this.Status("sm_changed_file", Ignore).IsUnmodified);
        Assert.True(this.Status("sm_changed_untracked_file", Ignore).IsUnmodified);
        Assert.True(this.Status("sm_missing_commits", Ignore).HasFlag(GitSubmoduleStatus.WorkDirModified));
        Assert.True(this.Status("sm_added_and_uncommited", Ignore).HasFlag(GitSubmoduleStatus.IndexAdded));

        this.CheckUnchangedAndChangedHead(Ignore);
    }

    [Fact]
    public void IgnoreAll()
    {
        const GitSubmoduleIgnoreType Ignore = GitSubmoduleIgnoreType.All;

        this.RemoveUnchangedAndCheckNotSubmodules();

        Assert.True(this.Status("sm_changed_index", Ignore).IsUnmodified);
        Assert.True(this.Status("sm_changed_head", Ignore).IsUnmodified);
        Assert.True(this.Status("sm_changed_file", Ignore).IsUnmodified);
        Assert.True(this.Status("sm_changed_untracked_file", Ignore).IsUnmodified);
        Assert.True(this.Status("sm_missing_commits", Ignore).IsUnmodified);
        Assert.True(this.Status("sm_added_and_uncommited", Ignore).IsUnmodified);

        this.CheckUnchangedAndChangedHead(Ignore);
    }

    [Fact]
    public void Iterator()
    {
        string[] expected =
        [
            ".gitmodules",
            "just_a_dir/",
            "just_a_dir/contents",
            "just_a_file",
            "not-submodule/",
            "not-submodule/README.txt",
            "not/",
            "not/README.txt",
            "README.txt",
            "sm_added_and_uncommited",
            "sm_changed_file",
            "sm_changed_head",
            "sm_changed_index",
            "sm_changed_untracked_file",
            "sm_missing_commits",
            "sm_unchanged"
        ];

        // -1: not reported by the status
        int[] expectedFlags =
        [
            (int)(GitStatusFlags.IndexModified | GitStatusFlags.WorkTreeModified), // ".gitmodules"
            -1, // "just_a_dir/" will be skipped
            (int)GitStatusFlags.Current, // "just_a_dir/contents"
            (int)GitStatusFlags.Current, // "just_a_file"
            (int)GitStatusFlags.WorkTreeNew, // "not-submodule/" untracked item
            -1, // "not-submodule/README.txt"
            (int)GitStatusFlags.WorkTreeNew, // "not/" untracked item
            -1, // "not/README.txt"
            (int)GitStatusFlags.Current, // "README.txt
            (int)GitStatusFlags.IndexNew, // "sm_added_and_uncommited"
            (int)GitStatusFlags.WorkTreeModified, // "sm_changed_file"
            (int)GitStatusFlags.WorkTreeModified, // "sm_changed_head"
            (int)GitStatusFlags.WorkTreeModified, // "sm_changed_index"
            (int)GitStatusFlags.WorkTreeModified, // "sm_changed_untracked_file"
            (int)GitStatusFlags.WorkTreeModified, // "sm_missing_commits"
            (int)GitStatusFlags.Current // "sm_unchanged"
        ];

        var iterator = GitIterator.ForWorkDir(
            this.Repo,
            this.Repo.Index,
            null,
            new GitIteratorOptions { Flags = GitIteratorFlags.IgnoreCase | GitIteratorFlags.IncludeTrees });

        Assert.Equal(expected, iterator.Enumerate().Select(static e => e.Path).ToArray());

        var options = new GitStatusOptions
        {
            Flags = GitStatusOptionFlags.IncludeUntracked | GitStatusOptionFlags.IncludeUnmodified
                    | GitStatusOptionFlags.IncludeIgnored | GitStatusOptionFlags.RecurseUntrackedDirectories
                    | GitStatusOptionFlags.SortCaseInsensitively
        };

        // Confirms the submodule status
        int counter = 0;

        foreach (var entry in this.Repo.GetStatus(options))
        {
            while (expectedFlags[counter] < 0)
            {
                counter++;
            }

            Assert.Equal(expectedFlags[counter], (int)entry.Status);
            Assert.Equal(expected[counter++], entry.Path);
        }
    }

    [Fact]
    public void UntrackedDirsContainingIgnoredFiles()
    {
        this.AppendFile("submod2/.git/modules/sm_unchanged/info/exclude", "\n*.ignored\n");

        Directory.CreateDirectory(this.R("submod2/sm_unchanged/directory"));
        this.MakeFile("submod2/sm_unchanged/directory/i_am.ignored", "ignore this file, please\n");

        var status = GetSubmoduleStatus(this.Repo, "sm_unchanged");
        Assert.True(status.IsUnmodified);
        Assert.Equal(InAll, status);
    }

    [Fact]
    public void AddToIndexUsesTheCommitTime()
    {
        // Adding to the index takes the times of the entry from the submodule's HEAD commit
        var sm = this.Repo.Submodules.Lookup("sm_changed_head");

        sm.AddToIndex(true);

        Assert.True(this.Repo.Index.TryGetByPath("sm_changed_head", 0, out var entry));
        Assert.Equal("3d9386c507f6b093471a3e324085657a3c2b4247", entry.Id.ToString());
        Assert.Equal((uint)GitFileMode.Commit, entry.Mode);

        using var subRepository = sm.Open();
        long commitTime = subRepository.Objects.LookupCommit(entry.Id).CommitTime.ToUnixTimeSeconds();

        Assert.Equal(new GitIndexTime((int)commitTime, 0), entry.ModifiedTime);
        Assert.Equal(new GitIndexTime((int)commitTime, 0), entry.ChangeTime);
        Assert.Equal(entry.Id, sm.IndexId);
    }

    [Fact]
    public void LocationOnly()
    {
        // The location is only the In* flags, without looking at the working directory
        Assert.Equal(InAll, this.Repo.Submodules.Lookup("sm_changed_file").Location);
        Assert.Equal(
            GitSubmoduleStatus.InIndex | GitSubmoduleStatus.InConfig | GitSubmoduleStatus.InWorkDir,
            this.Repo.Submodules.Lookup("sm_added_and_uncommited").Location);
        Assert.Equal(GitSubmoduleStatus.InConfig, this.Repo.Submodules.Lookup("sm_gitmodules_only").Location);
    }
}
