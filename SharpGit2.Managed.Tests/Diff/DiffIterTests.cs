using static SharpGit2.Managed.Tests.Diff.DiffHelpers;

namespace SharpGit2.Managed.Tests.Diff;

/// <summary>
/// Tests of the deltas of diff iteration (the hunk, line and patch tests come with patches), including
/// racy file timestamps.
/// </summary>
public class DiffIterTests : SharpGit2RepositoryTestBase
{
    private GitRepository Sandbox(string fixture)
    {
        this.InitSandbox(nameof(DiffIterTests), null, fixture);
        return this.Repository;
    }

    [Fact]
    public void Create()
    {
        var repo = this.Sandbox("attr");

        var diff = GitDiff.IndexToWorkDir(repo);

        for (int d = 0; d < diff.Count; d++)
        {
            Assert.NotNull(diff[d]);
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => diff[diff.Count]);
    }

    [Fact]
    public void IterateFiles1()
    {
        var repo = this.Sandbox("attr");

        var diff = GitDiff.IndexToWorkDir(repo);

        Assert.Equal(6, diff.Count);
        Assert.Equal(6, CountFiles(diff).Files);
    }

    [Fact]
    public void IterateFiles2()
    {
        var repo = this.Sandbox("status");

        var diff = GitDiff.IndexToWorkDir(repo);

        Assert.Equal(8, diff.Count);
        Assert.Equal(8, diff.Count());
    }

    [Fact]
    public void IterateFilesProgress()
    {
        var repo = this.Sandbox("status");

        var diff = GitDiff.IndexToWorkDir(repo);

        Assert.True(diff.Count > 1);
        Assert.Equal(diff.Count, CountFiles(diff).Files);
    }

    private static GitDiffNotifyCallback ExpectStatuses((string Path, GitDeltaType Status)[] expected, Action? first = null)
    {
        return (_, delta, _) =>
        {
            first?.Invoke();
            first = null;

            var match = Assert.Single(expected, e => e.Path == delta.NewFile.Path);
            Assert.Equal(match.Status, delta.Status);
            return true;
        };
    }

    [Fact]
    public void RaceBasic()
    {
        var repo = this.Sandbox("diff");

        Directory.CreateDirectory(Path.Combine(this.SandboxPath, "zzzzz"));

        var options = new GitDiffOptions
        {
            Flags = GitDiffOptionFlags.IncludeIgnored | GitDiffOptionFlags.RecurseUntrackedDirectories,
            Notify = ExpectStatuses([
                ("another.txt", GitDeltaType.Modified),
                ("readme.txt", GitDeltaType.Modified),
                ("zzzzz/", GitDeltaType.Ignored)])
        };

        GitDiff.IndexToWorkDir(repo, null, options);
    }

    [Fact]
    public void RaceRacy()
    {
        // Deleting a directory after the initial read, before it's visited, must not break the walk
        var repo = this.Sandbox("diff");

        string directory = Path.Combine(this.SandboxPath, "zzzzz");
        Directory.CreateDirectory(directory);

        var options = new GitDiffOptions
        {
            Flags = GitDiffOptionFlags.IncludeIgnored | GitDiffOptionFlags.RecurseUntrackedDirectories,
            Notify = ExpectStatuses(
                [("another.txt", GitDeltaType.Modified), ("readme.txt", GitDeltaType.Modified)],
                () => Directory.Delete(directory))
        };

        GitDiff.IndexToWorkDir(repo, null, options);
    }
}
