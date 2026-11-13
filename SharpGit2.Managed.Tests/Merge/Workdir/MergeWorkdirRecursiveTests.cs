using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Merge;

using static SharpGit2.Managed.Tests.Merge.MergeHelpers;

namespace SharpGit2.Managed.Tests.Merge.Workdir;

/// <summary>
/// Tests of recursive merges in a work directory.
/// </summary>
public class MergeWorkdirRecursiveTests : MergeWorkdirTestBase
{
    public MergeWorkdirRecursiveTests() : base(nameof(MergeWorkdirRecursiveTests), "merge-recursive")
    {
    }

    [Fact]
    public void WritesConflictWithVirtualBase()
    {
        var opts = new GitMergeOptions();

        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "ffb36e513f5fdf8a6ba850a20142676a2ac4807d", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "fa567f568ed72157c0c617438d077695b99d9aac", 1, "veal.txt"),
            E(100644, "21950d5e4e4d1a871b4dfcf72ecb6b9c162c434e", 2, "veal.txt"),
            E(100644, "3855170cef875708da06ab9ad7fc6a73b531cda1", 3, "veal.txt"),
        ];

        MergeBranches(this.Repository!, "refs/heads/branchF-1", "refs/heads/branchF-2", opts, null);

        AssertIndex(this.RepoIndex, mergeIndexEntries);

        Assert.Equal(ConflictData.ConflictingRecursiveF1ToF2, this.ReadSandboxFile("veal.txt"));
    }

    [Fact]
    public void ConflictingMergeBaseWithDiff3()
    {
        var opts = new GitMergeOptions();
        var checkoutOpts = new GitCheckoutOptions();

        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "ffb36e513f5fdf8a6ba850a20142676a2ac4807d", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "0b01d2f70a1c6b9ab60c382f3f9cdc8173da6736", 1, "veal.txt"),
            E(100644, "37a5054a9f9b4628e3924c5cb8f2147c6e2a3efc", 2, "veal.txt"),
            E(100644, "d604c75019c282144bdbbf3fd3462ba74b240efc", 3, "veal.txt"),
        ];

        opts.FileFlags |= GitMergeFileFlags.StyleDiff3;
        checkoutOpts.Strategy |= GitCheckoutStrategy.ConflictStyleDiff3;

        MergeBranches(this.Repository!, "refs/heads/branchH-2", "refs/heads/branchH-1", opts, checkoutOpts);

        AssertIndex(this.RepoIndex, mergeIndexEntries);

        Assert.Equal(ConflictData.ConflictingRecursiveH2ToH1WithDiff3, this.ReadSandboxFile("veal.txt"));
    }
}
