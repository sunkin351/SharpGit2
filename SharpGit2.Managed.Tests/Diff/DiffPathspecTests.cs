using SharpGit2.Managed.Diff;

using static SharpGit2.Managed.Tests.Diff.DiffHelpers;

namespace SharpGit2.Managed.Tests.Diff;

/// <summary>
/// Tests of diff pathspecs.
/// </summary>
public class DiffPathspecTests : SharpGit2RepositoryTestBase
{
    public DiffPathspecTests()
    {
        this.InitSandbox(nameof(DiffPathspecTests), null, "status");
    }

    [Fact]
    public void Basic()
    {
        var repo = this.Repository!;
        var a = ResolveCommitToTree(repo, "26a125ee"); // the current HEAD
        var b = ResolveCommitToTree(repo, "0017bd4a"); // the start

        var ps = new GitPathspec("*_file");

        var matches = ps.MatchTree(a);
        Assert.Equal(7, matches.Entries.Count);
        Assert.Equal("current_file", matches.Entries[0]);
        Assert.Empty(matches.DiffEntries);

        var diff = GitDiff.TreeToTree(repo, null, a);

        matches = ps.MatchDiff(diff);
        Assert.Equal(7, matches.DiffEntries.Count);
        Assert.Empty(matches.Entries);
        Assert.Equal("current_file", matches.DiffEntries[0].NewFile.Path);
        Assert.Equal(GitDeltaType.Added, matches.DiffEntries[0].Status);

        diff = GitDiff.TreeToTree(repo, a, b);

        matches = ps.MatchDiff(diff);
        Assert.Equal(3, matches.DiffEntries.Count);
        Assert.Equal("subdir/current_file", matches.DiffEntries[0].NewFile.Path);
        Assert.Equal(GitDeltaType.Deleted, matches.DiffEntries[0].Status);

        diff = GitDiff.TreeToWorkDir(repo, a);

        matches = ps.MatchDiff(diff);
        Assert.Equal(4, matches.DiffEntries.Count);
        Assert.Equal("modified_file", matches.DiffEntries[0].NewFile.Path);
        Assert.Equal(GitDeltaType.Modified, matches.DiffEntries[0].Status);
    }

    [Fact]
    public void Failures()
    {
        var repo = this.Repository!;
        var diff = GitDiff.TreeToTree(repo, null, ResolveCommitToTree(repo, "26a125ee"));

        var ps = new GitPathspec("*_file", "nothing*");

        var matches = ps.MatchDiff(diff, GitPathspecFlags.FindFailures);
        Assert.Equal(["nothing*"], matches.Failures);
        Assert.Equal(7, matches.DiffEntries.Count);

        matches = ps.MatchDiff(diff, GitPathspecFlags.FailuresOnly | GitPathspecFlags.FindFailures);
        Assert.Empty(matches.DiffEntries);
        Assert.Equal(["nothing*"], matches.Failures);

        Assert.Throws<GitInvalidPathspecException>(() => new GitPathspec("nothing*").MatchDiff(diff, GitPathspecFlags.NoMatchError));
    }
}
