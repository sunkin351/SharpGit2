using SharpGit2.Managed.Apply;

using static SharpGit2.Managed.Tests.Apply.ApplyHelpers;
using static SharpGit2.Managed.Tests.Merge.MergeHelpers;

namespace SharpGit2.Managed.Tests.Apply;

/// <summary>
/// Tests the apply callbacks. A negative callback result is <see cref="GitApplyCallbackResult.Abort"/>, the same as
/// a <see langword="false"/> result.
/// </summary>
public class ApplyCallbacksTests() : ApplyTestBase(nameof(ApplyCallbacksTests), resetHard: true)
{
    [Fact]
    public void DeltaAborts()
    {
        var options = new GitApplyOptions
        {
            DeltaCallback = delta => delta.OldFile.Path == "veal.txt" ? GitApplyCallbackResult.Abort : GitApplyCallbackResult.Apply
        };

        Assert.False(this.Repo.Apply(DiffFromBuffer(DiffModifyTwoFiles), GitApplyLocation.Index, options));

        ValidateIndexUnchanged(this.Repo);
        ValidateWorkdirUnchanged(this.Repo);
    }

    [Fact]
    public void DeltaCanSkip()
    {
        var options = new GitApplyOptions
        {
            DeltaCallback = delta => delta.OldFile.Path == "asparagus.txt" ? GitApplyCallbackResult.Skip : GitApplyCallbackResult.Apply
        };

        Assert.True(this.Repo.Apply(DiffFromBuffer(DiffModifyTwoFiles), GitApplyLocation.WorkDir, options));

        ValidateIndexUnchanged(this.Repo);
        ValidateApplyWorkdir(this.Repo,
            E(100644, "f51658077d85f2264fa179b4d0848268cb3475c3", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "a7b066537e6be7109abfe4ff97b675d4e077da20", 0, "veal.txt"));
    }

    [Fact]
    public void HunkCanSkip()
    {
        // A hunk callback that skips the odd-numbered hunks
        int count = 0;
        var options = new GitApplyOptions
        {
            HunkCallback = _ => count++ % 2 == 1 ? GitApplyCallbackResult.Skip : GitApplyCallbackResult.Apply
        };

        Assert.True(this.Repo.Apply(DiffFromBuffer(DiffManyChangesOne), GitApplyLocation.WorkDir, options));

        ValidateIndexUnchanged(this.Repo);
        ValidateApplyWorkdir(this.Repo,
            E(100644, "f51658077d85f2264fa179b4d0848268cb3475c3", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "06f751b6ba4f017ddbf4248015768300268e092a", 0, "veal.txt"));
    }

    [Fact]
    public void HunkAbortsInWorkdir()
    {
        // Managed-only: a hunk callback's abort leaves everything alone too
        var options = new GitApplyOptions { HunkCallback = _ => GitApplyCallbackResult.Abort };

        Assert.False(this.Repo.Apply(DiffFromBuffer(DiffModifyTwoFiles), GitApplyLocation.Both, options));

        ValidateIndexUnchanged(this.Repo);
        ValidateWorkdirUnchanged(this.Repo);
    }

    [Fact]
    public void ApplyToTreeCallbacks()
    {
        // ApplyToTree gives null when a callback aborts. A skipped hunk is handled the way git apply handles it.
        var tree = this.Commit(CommitA).GetTree();
        var abort = new GitApplyOptions { DeltaCallback = _ => GitApplyCallbackResult.Abort };
        var skipVeal = new GitApplyOptions
        {
            DeltaCallback = delta => delta.OldFile.Path == "veal.txt" ? GitApplyCallbackResult.Skip : GitApplyCallbackResult.Apply
        };

        Assert.Null(this.Repo.ApplyToTree(tree, DiffFromBuffer(DiffModifyTwoFiles), abort));

        var index = this.Repo.ApplyToTree(tree, DiffFromBuffer(DiffModifyTwoFiles), skipVeal);

        Assert.NotNull(index);
        AssertIndex(index,
            E(100644, "ffb36e513f5fdf8a6ba850a20142676a2ac4807d", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "94d2c01087f48213bd157222d54edfefd77c9bba", 0, "veal.txt"));
    }
}
