using SharpGit2.Managed.Diff;

using static SharpGit2.Managed.Tests.Diff.DiffHelpers;

namespace SharpGit2.Managed.Tests.Diff;

/// <summary>
/// Tests of diff notifications. Aborting from a callback (a negative return) raises an exception.
/// </summary>
public class DiffNotifyTests : SharpGit2RepositoryTestBase
{
    private sealed class AbortException : Exception;

    public DiffNotifyTests()
    {
        this.InitSandbox(nameof(DiffNotifyTests), null, "status");
    }

    private void TestNotify(string[] searchedPathspecs, (string Path, string? MatchedPathspec)[] expected, int expectedDiffedFiles)
    {
        var options = new GitDiffOptions
        {
            Flags = GitDiffOptionFlags.IncludeIgnored | GitDiffOptionFlags.IncludeUntracked,
            Pathspec = searchedPathspecs,
            Notify = (_, delta, matchedPathspec) =>
            {
                var match = Assert.Single(expected, e => e.Path == delta.NewFile.Path);
                Assert.Equal(match.MatchedPathspec, matchedPathspec);
                return true;
            }
        };

        var diff = GitDiff.IndexToWorkDir(this.Repository!, null, options);

        Assert.Equal(expectedDiffedFiles, CountFiles(diff).Files);
    }

    [Fact]
    public void NotifySinglePathspec()
    {
        this.TestNotify(
            ["*_deleted"],
            [("file_deleted", "*_deleted"), ("staged_changes_file_deleted", "*_deleted")],
            2);
    }

    [Fact]
    public void NotifyMultiplePathspec()
    {
        this.TestNotify(
            ["staged_changes_cant_find_me", "subdir/modified_cant_find_me", "subdir/*", "staged*"],
            [
                ("staged_changes_file_deleted", "staged*"),
                ("staged_changes_modified_file", "staged*"),
                ("staged_delete_modified_file", "staged*"),
                ("staged_new_file_deleted_file", "staged*"),
                ("staged_new_file_modified_file", "staged*"),
                ("subdir/deleted_file", "subdir/*"),
                ("subdir/modified_file", "subdir/*"),
                ("subdir/new_file", "subdir/*")
            ],
            8);
    }

    private static readonly string[] AllFiles =
    [
        "file_deleted",
        "ignored_file",
        "modified_file",
        "new_file",
        "这",
        "staged_changes_file_deleted",
        "staged_changes_modified_file",
        "staged_delete_modified_file",
        "staged_new_file_deleted_file",
        "staged_new_file_modified_file",
        "subdir/deleted_file",
        "subdir/modified_file",
        "subdir/new_file"
    ];

    [Fact]
    public void NotifyCatchallWithEmptyPathspecs()
    {
        // A count of 1 is passed, so only the first empty pattern
        this.TestNotify([""], [.. AllFiles.Select(f => (f, (string?)null))], 13);
    }

    [Fact]
    public void NotifyCatchall()
    {
        this.TestNotify(["*"], [.. AllFiles.Select(f => (f, (string?)"*"))], 13);
    }

    [Theory]
    [InlineData("file_deleted")]
    [InlineData("staged_changes_modified_file")]
    public void NotifyCallbackCanAbortDiff(string pathspec)
    {
        var options = new GitDiffOptions
        {
            Flags = GitDiffOptionFlags.IncludeIgnored | GitDiffOptionFlags.IncludeUntracked,
            Pathspec = [pathspec],
            Notify = (_, _, _) => throw new AbortException()
        };

        Assert.Throws<AbortException>(() => GitDiff.IndexToWorkDir(this.Repository!, null, options));
    }

    [Fact]
    public void NotifyCallbackCanBeUsedAsFilteringFunction()
    {
        var options = new GitDiffOptions
        {
            Flags = GitDiffOptionFlags.IncludeIgnored | GitDiffOptionFlags.IncludeUntracked,
            Pathspec = ["*_deleted"],
            Notify = (_, _, _) => false
        };

        var diff = GitDiff.IndexToWorkDir(this.Repository!, null, options);

        Assert.Equal(0, CountFiles(diff).Files);
    }

    [Fact]
    public void ProgressCallbackCanAbortDiff()
    {
        var options = new GitDiffOptions
        {
            Flags = GitDiffOptionFlags.IncludeIgnored | GitDiffOptionFlags.IncludeUntracked,
            Progress = (_, _, _) => throw new AbortException()
        };

        Assert.Throws<AbortException>(() => GitDiff.IndexToWorkDir(this.Repository!, null, options));
    }

    [Fact]
    public void ProgressCallbackSeesEachComparison()
    {
        var calls = new List<(string? Old, string? New)>();

        var options = new GitDiffOptions { Progress = (_, oldPath, newPath) => calls.Add((oldPath, newPath)) };

        GitDiff.IndexToWorkDir(this.Repository!, null, options);

        Assert.NotEmpty(calls);
        Assert.All(calls, c => Assert.True(c.Old != null || c.New != null));
        Assert.Contains(calls, c => c is { Old: "modified_file", New: "modified_file" });
    }
}
