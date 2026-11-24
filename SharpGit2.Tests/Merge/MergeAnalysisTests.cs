using SharpGit2.Managed.Merge;

namespace SharpGit2.Managed.Tests.Merge;

/// <summary>
/// Tests of merge analysis, in a bare repository (trees) and in a work directory.
/// </summary>
public abstract class MergeAnalysisTests : SharpGit2RepositoryTestBase
{
    private const string UpToDateBranch = "master";
    private const string PreviousBranch = "previous";
    private const string FastForwardBranch = "ff_branch";
    private const string NoFastForwardBranch = "branch";

    private readonly GitRepository repo;

    protected MergeAnalysisTests(string name, bool bare)
    {
        this.InitSandbox(name, null, "merge-resolve");

        var sandbox = this.Repository!;

        this.repo = bare
            ? GitRepository.Open(sandbox.RepositoryPath, GitRepositoryOpenFlags.Bare)
            : GitRepository.Open(sandbox.WorkingDirectory!, 0);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            this.repo.Dispose();
        }

        base.Dispose(disposing);
    }

    private GitMergeAnalysis AnalysisFromBranch(out GitMergePreference preference, string? ourBranchName, string theirBranchName)
    {
        var ourRef = ourBranchName != null
            ? this.repo.References.Lookup("refs/heads/" + ourBranchName)
            : this.repo.References.Lookup("HEAD");

        var theirRef = this.repo.References.Lookup("refs/heads/" + theirBranchName);
        var theirHead = this.repo.GetAnnotatedCommit(theirRef);

        return this.repo.AnalyzeMerge(ourRef, [theirHead], out preference);
    }

    [Fact]
    public void FastForward()
    {
        Assert.Equal(GitMergeAnalysis.Normal | GitMergeAnalysis.FastForward, this.AnalysisFromBranch(out _, null, FastForwardBranch));
    }

    [Fact]
    public void NoFastForward()
    {
        Assert.Equal(GitMergeAnalysis.Normal, this.AnalysisFromBranch(out _, null, NoFastForwardBranch));
    }

    [Fact]
    public void UpToDate()
    {
        Assert.Equal(GitMergeAnalysis.UpToDate, this.AnalysisFromBranch(out _, null, UpToDateBranch));
    }

    [Fact]
    public void UpToDateMergingPrevCommit()
    {
        Assert.Equal(GitMergeAnalysis.UpToDate, this.AnalysisFromBranch(out _, null, PreviousBranch));
    }

    [Fact]
    public void Unborn()
    {
        this.repo.References.Remove("refs/heads/master");

        Assert.Equal(GitMergeAnalysis.FastForward | GitMergeAnalysis.Unborn, this.AnalysisFromBranch(out _, null, NoFastForwardBranch));
    }

    [Fact]
    public void FastForwardWithConfigNoFf()
    {
        this.repo.Config.Set("merge.ff", "false");

        Assert.Equal(GitMergeAnalysis.Normal | GitMergeAnalysis.FastForward, this.AnalysisFromBranch(out var preference, null, FastForwardBranch));
        Assert.Equal(GitMergePreference.NoFastForward, preference & GitMergePreference.NoFastForward);
    }

    [Fact]
    public void NoFastForwardWithConfigFfOnly()
    {
        this.repo.Config.Set("merge.ff", "only");

        Assert.Equal(GitMergeAnalysis.Normal, this.AnalysisFromBranch(out var preference, null, NoFastForwardBranch));
        Assert.Equal(GitMergePreference.FastForwardOnly, preference & GitMergePreference.FastForwardOnly);
    }

    [Fact]
    public void BetweenUpToDateRefs()
    {
        Assert.Equal(GitMergeAnalysis.UpToDate, this.AnalysisFromBranch(out _, NoFastForwardBranch, PreviousBranch));
    }

    [Fact]
    public void BetweenNoFfRefs()
    {
        Assert.Equal(GitMergeAnalysis.Normal, this.AnalysisFromBranch(out _, "branch", FastForwardBranch));
    }

    // Managed extras

    [Fact]
    public void AnalyzeMergeUsesHead()
    {
        var theirHead = this.repo.GetAnnotatedCommit(this.repo.References.Lookup("refs/heads/" + FastForwardBranch));

        Assert.Equal(GitMergeAnalysis.Normal | GitMergeAnalysis.FastForward, this.repo.AnalyzeMerge([theirHead], out var preference));
        Assert.Equal(GitMergePreference.None, preference);
    }

    [Fact]
    public void SeveralHeadsThrow()
    {
        var head = this.repo.GetAnnotatedCommit(this.repo.References.Lookup("refs/heads/" + FastForwardBranch));

        var ex = Assert.Throws<GitMergeException>(() => this.repo.AnalyzeMerge([head, head], out _));

        Assert.Equal("can only merge a single branch", ex.Message);
    }
}

/// <summary>
/// Tests of merge analysis of trees, in a bare repository.
/// </summary>
public class MergeTreesAnalysisTests() : MergeAnalysisTests(nameof(MergeTreesAnalysisTests), true);

/// <summary>
/// Tests of merge analysis in a work directory.
/// </summary>
public class MergeWorkdirAnalysisTests() : MergeAnalysisTests(nameof(MergeWorkdirAnalysisTests), false);
