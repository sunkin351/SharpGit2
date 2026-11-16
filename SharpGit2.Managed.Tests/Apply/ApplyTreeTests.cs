using static SharpGit2.Managed.Tests.Apply.ApplyHelpers;
using static SharpGit2.Managed.Tests.Merge.MergeHelpers;

namespace SharpGit2.Managed.Tests.Apply;

/// <summary>
/// Tests applying a patch to a tree.
/// </summary>
public class ApplyTreeTests() : ApplyTestBase(nameof(ApplyTreeTests), resetHard: false)
{
    [Fact]
    public void One()
    {
        var diff = this.TreeToTreeDiff();
        var index = this.Repo.ApplyToTree(this.Commit(CommitA).GetTree(), diff);

        Assert.NotNull(index);
        AssertIndex(index,
            E(100644, "ffb36e513f5fdf8a6ba850a20142676a2ac4807d", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "a7b066537e6be7109abfe4ff97b675d4e077da20", 0, "veal.txt"));
    }

    [Fact]
    public void AddsFile()
    {
        var diff = DiffFromBuffer(DiffAddFile);
        var index = this.Repo.ApplyToTree(this.Commit(CommitA).GetTree(), diff);

        Assert.NotNull(index);
        AssertIndex(index,
            E(100644, "f51658077d85f2264fa179b4d0848268cb3475c3", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "6370543fcfedb3e6516ec53b06158f3687dc1447", 0, "newfile.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "94d2c01087f48213bd157222d54edfefd77c9bba", 0, "veal.txt"));
    }
}
