using SharpGit2.Managed.Apply;

using static SharpGit2.Managed.Tests.Apply.ApplyHelpers;
using static SharpGit2.Managed.Tests.Merge.MergeHelpers;

namespace SharpGit2.Managed.Tests.Apply;

/// <summary>
/// Tests <see cref="GitApplyFlags.Check"/>: the patch is checked, and nothing is applied.
/// </summary>
public class ApplyCheckTests() : ApplyTestBase(nameof(ApplyCheckTests), resetHard: true)
{
    private static readonly GitApplyOptions CheckOptions = new() { Flags = GitApplyFlags.Check };

    [Fact]
    public void GenerateDiff()
    {
        Assert.True(this.Repo.Apply(this.TreeToTreeDiff(), GitApplyLocation.Both, CheckOptions));

        ValidateIndexUnchanged(this.Repo);
        ValidateWorkdirUnchanged(this.Repo);
    }

    [Fact]
    public void ParsedDiff()
    {
        Assert.True(this.Repo.Apply(DiffFromBuffer(DiffModifyTwoFiles), GitApplyLocation.Index, CheckOptions));

        ValidateIndexUnchanged(this.Repo);
        ValidateWorkdirUnchanged(this.Repo);
    }

    [Fact]
    public void Binary()
    {
        Assert.True(this.Repo.Apply(DiffFromBuffer(DiffModifyTwoFilesBinary), GitApplyLocation.Index, CheckOptions));

        ValidateIndexUnchanged(this.Repo);
        ValidateWorkdirUnchanged(this.Repo);
    }

    [Fact]
    public void DoesNotApply()
    {
        // Mutate the index
        Assert.True(this.Repo.Index.Remove("veal.txt", 0));
        this.Repo.Index.Write();

        Assert.Throws<GitApplyFailedException>(
            () => this.Repo.Apply(DiffFromBuffer(DiffModifyTwoFiles), GitApplyLocation.Index, CheckOptions));

        ValidateApplyIndex(this.Repo,
            E(100644, "f51658077d85f2264fa179b4d0848268cb3475c3", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"));
    }

    [Fact]
    public void DoesNotTakeTheIndexLock()
    {
        // A check does not lock the index, so it works while something else holds the lock
        File.WriteAllText(this.Repo.Index.Path + ".lock", "");

        Assert.True(this.Repo.Apply(DiffFromBuffer(DiffModifyTwoFiles), GitApplyLocation.Both, CheckOptions));
        Assert.Throws<GitIndexLockedException>(() => this.Repo.Apply(DiffFromBuffer(DiffModifyTwoFiles), GitApplyLocation.Both));

        ValidateIndexUnchanged(this.Repo);
        ValidateWorkdirUnchanged(this.Repo);
    }
}
