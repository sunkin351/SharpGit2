using SharpGit2.Managed.Status;

namespace SharpGit2.Managed.Tests.Status;

/// <summary>
/// <see cref="GitRepository.HasStatusEntries"/>: it must agree with <c>GetStatus(options).Count &gt; 0</c>.
/// </summary>
public class StatusHasEntriesTests : StatusTestBase
{
    private const GitStatusOptionFlags Uncommitted = GitStatusOptionFlags.IncludeUntracked;

    private static GitStatusOptions Options(GitStatusOptionFlags flags, GitStatusShow show = GitStatusShow.IndexAndWorkDir)
        => new() { Flags = flags, Show = show };

    private static void AssertHasEntries(GitRepository repo, GitStatusOptions? options, bool expected)
    {
        Assert.Equal(expected, repo.GetStatus(options).Count > 0);
        Assert.Equal(expected, repo.HasStatusEntries(options));
    }

    [Theory]
    [InlineData(GitStatusShow.IndexAndWorkDir)]
    [InlineData(GitStatusShow.IndexOnly)]
    [InlineData(GitStatusShow.WorkDirOnly)]
    public void ChangedRepository(GitStatusShow show)
    {
        var repo = this.Sandbox("status");

        AssertHasEntries(repo, null, true);
        AssertHasEntries(repo, Options(GitStatusOptionFlags.None, show), true);
        AssertHasEntries(repo, Options(GitStatusOptionFlags.Defaults | GitStatusOptionFlags.RenamesHeadToIndex
            | GitStatusOptionFlags.RenamesIndexToWorkDir | GitStatusOptionFlags.SortCaseInsensitively, show), true);
    }

    [Fact]
    public void EmptyRepository()
    {
        var repo = this.Sandbox("empty_standard_repo");

        AssertHasEntries(repo, null, false);
        AssertHasEntries(repo, Options(GitStatusOptionFlags.IncludeUnmodified), false);
    }

    [Fact]
    public void CleanRepository()
    {
        var repo = this.Sandbox("issue_592");

        AssertHasEntries(repo, null, false);
        AssertHasEntries(repo, Options(Uncommitted), false);
        AssertHasEntries(repo, Options(Uncommitted | GitStatusOptionFlags.RecurseUntrackedDirectories), false);

        // Unmodified files are entries when asked for
        AssertHasEntries(repo, Options(GitStatusOptionFlags.IncludeUnmodified), true);
    }

    [Fact]
    public void IgnoredFiles()
    {
        var repo = this.Sandbox("issue_592");

        this.MakeFile(".git/info/exclude", "*.ign\n");
        this.MakeFile("x.ign", "ignored");

        AssertHasEntries(repo, Options(Uncommitted), false);
        AssertHasEntries(repo, null, true);
    }

    [Fact]
    public void UntrackedFile()
    {
        var repo = this.Sandbox("issue_592");

        this.MakeFile("new_file", "new");

        AssertHasEntries(repo, Options(Uncommitted), true);
        AssertHasEntries(repo, Options(GitStatusOptionFlags.None), false);
        AssertHasEntries(repo, Options(Uncommitted, GitStatusShow.IndexOnly), false);
    }

    [Fact]
    public void UntrackedDirectoryOfIgnoredFilesThenModifiedFile()
    {
        var repo = this.Sandbox("issue_592");

        // Without recursing, the diff first adds an untracked record for "b_dir", then removes it when it finds only
        // ignored files inside: that record must not stop the search before the modified "l.txt".
        this.MakeFile(".git/info/exclude", "*.ign\n");
        Directory.CreateDirectory(this.P("b_dir"));
        this.MakeFile("b_dir/x.ign", "ignored");

        AssertHasEntries(repo, Options(Uncommitted), false);
        AssertHasEntries(repo, Options(Uncommitted | GitStatusOptionFlags.RecurseUntrackedDirectories), false);

        this.MakeFile("l.txt", "a modified file with other contents\n");

        AssertHasEntries(repo, Options(Uncommitted), true);
        AssertHasEntries(repo, Options(Uncommitted | GitStatusOptionFlags.RecurseUntrackedDirectories), true);
        AssertHasEntries(repo, Options(Uncommitted, GitStatusShow.IndexOnly), false);
    }

    [Fact]
    public void StagedChange()
    {
        var repo = this.Sandbox("issue_592");

        this.MakeFile("new_file", "new");
        repo.Index.AddByPath("new_file");
        repo.Index.Write();

        AssertHasEntries(repo, Options(GitStatusOptionFlags.None), true);
        AssertHasEntries(repo, Options(GitStatusOptionFlags.None, GitStatusShow.IndexOnly), true);
        AssertHasEntries(repo, Options(GitStatusOptionFlags.None, GitStatusShow.WorkDirOnly), false);
    }

    [Fact]
    public void UpdateIndexStillUpdatesTheIndex()
    {
        var repo = this.Sandbox("issue_592");

        // A staged change is found first, but the working directory must still be compared to update the index
        this.MakeFile("new_file", "new");
        repo.Index.AddByPath("new_file");
        repo.Index.Write();

        // Touch a tracked file without changing it: its stat data is outdated
        var later = File.GetLastWriteTimeUtc(this.P("l.txt")).AddSeconds(10);
        File.SetLastWriteTimeUtc(this.P("l.txt"), later);

        Assert.True(repo.HasStatusEntries(Options(GitStatusOptionFlags.UpdateIndex)));

        repo.Index.Read(true);

        Assert.True(repo.Index.TryGetByPath("l.txt", 0, out var entry));
        Assert.Equal(new DateTimeOffset(later).ToUnixTimeSeconds(), entry.ModifiedTime.Seconds);
    }

    [Fact]
    public void InvalidOptions()
    {
        var repo = this.Sandbox("issue_592");

        Assert.Throws<ArgumentOutOfRangeException>(() => repo.HasStatusEntries(Options(GitStatusOptionFlags.None, (GitStatusShow)3)));
        Assert.Throws<ArgumentException>(() => repo.HasStatusEntries(Options(GitStatusOptionFlags.UpdateIndex | GitStatusOptionFlags.NoRefresh)));
    }
}
