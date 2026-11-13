using SharpGit2.Managed.Merge;

using static SharpGit2.Managed.Tests.Merge.MergeHelpers;

namespace SharpGit2.Managed.Tests.Merge.Trees;

/// <summary>
/// Tests of recursive tree merges, with criss-cross histories.
/// </summary>
public class MergeTreesRecursiveTests : SharpGit2RepositoryTestBase
{
    public MergeTreesRecursiveTests()
    {
        this.InitSandbox(nameof(MergeTreesRecursiveTests), null, "merge-recursive");
    }
    [Fact]
    public void OneBaseCommit()
    {
        var opts = new GitMergeOptions();

        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "dea7215f259b2cced87d1bda6c72f8b4ce37a2ff", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "94d2c01087f48213bd157222d54edfefd77c9bba", 0, "veal.txt"),
        ];

        var index = MergeCommitsFromBranches(this.Repository!, "branchA-1", "branchA-2", opts);

        AssertIndex(index, mergeIndexEntries);
    }

    [Fact]
    public void OneBaseCommitNorecursive()
    {
        var opts = new GitMergeOptions();

        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "dea7215f259b2cced87d1bda6c72f8b4ce37a2ff", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "94d2c01087f48213bd157222d54edfefd77c9bba", 0, "veal.txt"),
        ];

        opts.Flags |= GitMergeFlags.NoRecursive;

        var index = MergeCommitsFromBranches(this.Repository!, "branchA-1", "branchA-2", opts);

        AssertIndex(index, mergeIndexEntries);
    }

    [Fact]
    public void TwoBaseCommits()
    {
        var opts = new GitMergeOptions();

        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "ffb36e513f5fdf8a6ba850a20142676a2ac4807d", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "666ffdfcf1eaa5641fa31064bf2607327e843c09", 0, "veal.txt"),
        ];

        var index = MergeCommitsFromBranches(this.Repository!, "branchB-1", "branchB-2", opts);

        AssertIndex(index, mergeIndexEntries);
    }

    [Fact]
    public void TwoBaseCommitsNorecursive()
    {
        var opts = new GitMergeOptions();

        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "ffb36e513f5fdf8a6ba850a20142676a2ac4807d", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "cb49ad76147f5f9439cbd6133708b76142660660", 1, "veal.txt"),
            E(100644, "b2a81ead9e722af0099fccfb478cea88eea749a2", 2, "veal.txt"),
            E(100644, "4e21d2d63357bde5027d1625f5ec6b430cdeb143", 3, "veal.txt"),
        ];

        opts.Flags |= GitMergeFlags.NoRecursive;

        var index = MergeCommitsFromBranches(this.Repository!, "branchB-1", "branchB-2", opts);

        AssertIndex(index, mergeIndexEntries);
    }

    [Fact]
    public void TwoLevelsOfMultipleBases()
    {
        var opts = new GitMergeOptions();

        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "ffb36e513f5fdf8a6ba850a20142676a2ac4807d", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "15faa0c9991f2d65686e844651faa2ff9827887b", 0, "veal.txt"),
        ];

        var index = MergeCommitsFromBranches(this.Repository!, "branchC-1", "branchC-2", opts);

        AssertIndex(index, mergeIndexEntries);
    }

    [Fact]
    public void TwoLevelsOfMultipleBasesNorecursive()
    {
        var opts = new GitMergeOptions();

        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "ffb36e513f5fdf8a6ba850a20142676a2ac4807d", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "b2a81ead9e722af0099fccfb478cea88eea749a2", 1, "veal.txt"),
            E(100644, "898d12687fb35be271c27c795a6b32c8b51da79e", 2, "veal.txt"),
            E(100644, "68a2e1ee61a23a4728fe6b35580fbbbf729df370", 3, "veal.txt"),
        ];

        opts.Flags |= GitMergeFlags.NoRecursive;

        var index = MergeCommitsFromBranches(this.Repository!, "branchC-1", "branchC-2", opts);

        AssertIndex(index, mergeIndexEntries);
    }

    [Fact]
    public void ThreeLevelsOfMultipleBases()
    {
        var opts = new GitMergeOptions();

        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "ffb36e513f5fdf8a6ba850a20142676a2ac4807d", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "d55e5dc038c52f1a36548625bcb666cbc06db9e6", 0, "veal.txt"),
        ];

        var index = MergeCommitsFromBranches(this.Repository!, "branchD-2", "branchD-1", opts);

        AssertIndex(index, mergeIndexEntries);
    }

    [Fact]
    public void ThreeLevelsOfMultipleBasesNorecursive()
    {
        var opts = new GitMergeOptions();

        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "ffb36e513f5fdf8a6ba850a20142676a2ac4807d", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "898d12687fb35be271c27c795a6b32c8b51da79e", 1, "veal.txt"),
            E(100644, "f1b44c04989a3a1c14b036cfadfa328d53a7bc5e", 2, "veal.txt"),
            E(100644, "5e8747f5200fac0f945a07daf6163ca9cb1a8da9", 3, "veal.txt"),
        ];

        opts.Flags |= GitMergeFlags.NoRecursive;

        var index = MergeCommitsFromBranches(this.Repository!, "branchD-2", "branchD-1", opts);

        AssertIndex(index, mergeIndexEntries);
    }

    [Fact]
    public void ThreeBaseCommits()
    {
        var opts = new GitMergeOptions();

        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "ffb36e513f5fdf8a6ba850a20142676a2ac4807d", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4f7269b07c76d02755d75ccaf05c0b4c36cdc6c", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "a7b066537e6be7109abfe4ff97b675d4e077da20", 0, "veal.txt"),
        ];

        var index = MergeCommitsFromBranches(this.Repository!, "branchE-1", "branchE-2", opts);

        AssertIndex(index, mergeIndexEntries);
    }

    [Fact]
    public void ThreeBaseCommitsNorecursive()
    {
        var opts = new GitMergeOptions();

        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "ffb36e513f5fdf8a6ba850a20142676a2ac4807d", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "9e12bce04446d097ae1782967a5888c2e2a0d35b", 1, "gravy.txt"),
            E(100644, "d8dd349b78f19a4ebe3357bacb8138f00bf5ed41", 2, "gravy.txt"),
            E(100644, "e50fbbd701458757bdfe9815f58ed717c588d1b5", 3, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "a7b066537e6be7109abfe4ff97b675d4e077da20", 0, "veal.txt"),
        ];

        opts.Flags |= GitMergeFlags.NoRecursive;

        var index = MergeCommitsFromBranches(this.Repository!, "branchE-1", "branchE-2", opts);

        AssertIndex(index, mergeIndexEntries);
    }

    [Fact]
    public void Conflict()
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

        var index = MergeCommitsFromBranches(this.Repository!, "branchF-1", "branchF-2", opts);

        AssertIndex(index, mergeIndexEntries);
    }

    // Branches G-1 and G-2 have three merge-base candidates: 815b5a1, ad2ace9 and 483065d.
    // Merging the first two candidates gives a virtual base: 723181f and a34e5a1 have the merge bases 8f35f30
    // and 3a3f5a6, which share the ancestor 7c7bf85. That virtual base is merged with 483065d, which also has
    // 7c7bf85 as an ancestor.
    [Fact]
    public void OhSoManyLevelsOfRecursion()
    {
        var opts = new GitMergeOptions();

        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "ffb36e513f5fdf8a6ba850a20142676a2ac4807d", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "7c7e08f9559d9e1551b91e1cf68f1d0066109add", 0, "oyster.txt"),
            E(100644, "898d12687fb35be271c27c795a6b32c8b51da79e", 0, "veal.txt"),
        ];

        var index = MergeCommitsFromBranches(this.Repository!, "branchG-1", "branchG-2", opts);

        AssertIndex(index, mergeIndexEntries);
    }

    // Two merge bases, aa9e263 and 6ef31d3, exist between H-1 and H-2, and they conflict with each other.
    [Fact]
    public void ConflictingMergeBase()
    {
        var opts = new GitMergeOptions();

        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "ffb36e513f5fdf8a6ba850a20142676a2ac4807d", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "cfc01b0976122eae42a82064440bbf534eddd7a0", 1, "veal.txt"),
            E(100644, "d604c75019c282144bdbbf3fd3462ba74b240efc", 2, "veal.txt"),
            E(100644, "37a5054a9f9b4628e3924c5cb8f2147c6e2a3efc", 3, "veal.txt"),
        ];

        var index = MergeCommitsFromBranches(this.Repository!, "branchH-1", "branchH-2", opts);

        AssertIndex(index, mergeIndexEntries);
    }

    // The two merge bases of H-1 and H-2 (aa9e263, 6ef31d3) conflict. The synthesized base file contains
    // diff3-style conflict markers.
    [Fact]
    public void ConflictingMergeBaseWithDiff3()
    {
        var opts = new GitMergeOptions();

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

        var index = MergeCommitsFromBranches(this.Repository!, "branchH-2", "branchH-1", opts);

        AssertIndex(index, mergeIndexEntries);
    }

    // I-1 and I-2 share the merge bases aa9e263 and 6ef31d3, which conflict. Each conflict was resolved
    // identically when merged, so merging I-1 into I-2 is clean.
    [Fact]
    public void ConflictingMergeBaseSinceResolved()
    {
        var opts = new GitMergeOptions();

        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "ffb36e513f5fdf8a6ba850a20142676a2ac4807d", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "a02d4fd126e0cc8fb46ee48cf38bad36d44f2dbc", 0, "veal.txt"),
        ];

        var index = MergeCommitsFromBranches(this.Repository!, "branchI-1", "branchI-2", opts);

        AssertIndex(index, mergeIndexEntries);
    }

    // There are multiple levels of criss-cross merges. Building a single virtual base and stopping there produces a
    // conflicting merge, while further recursive merges would produce a common ancestor that lets the merge complete.
    [Fact]
    public void Recursionlimit()
    {
        var opts = new GitMergeOptions();

        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "ffb36e513f5fdf8a6ba850a20142676a2ac4807d", 0, "asparagus.txt"),
            E(100644, "68f6182f4c85d39e1309d97c7e456156dc9c0096", 0, "beef.txt"),
            E(100644, "4b7c5650008b2e747fe1809eeb5a1dde0e80850a", 0, "bouilli.txt"),
            E(100644, "c4e6cca3ec6ae0148ed231f97257df8c311e015f", 0, "gravy.txt"),
            E(100644, "68af1fc7407fd9addf1701a87eb1c95c7494c598", 0, "oyster.txt"),
            E(100644, "53217e8ac3f52bccf7603b8fff0ed0f4817f9bb7", 1, "veal.txt"),
            E(100644, "898d12687fb35be271c27c795a6b32c8b51da79e", 2, "veal.txt"),
            E(100644, "68a2e1ee61a23a4728fe6b35580fbbbf729df370", 3, "veal.txt"),
        ];

        opts.RecursionLimit = 1;

        var index = MergeCommitsFromBranches(this.Repository!, "branchC-1", "branchC-2", opts);

        AssertIndex(index, mergeIndexEntries);
    }

    // Multiple levels of criss-cross merges. The virtual merge base's parents must be in the same order as git
    // orders them: in that order, targetfile.txt is automerged; otherwise it conflicts because of the virtual merge base.
    [Fact]
    public void MergeBaseForVirtualCommit()
    {
        var opts = new GitMergeOptions();

        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "1bde1883de4977ea3e664b315da951d1f614c3b1", 0, "targetfile.txt"),
            E(100644, "b7de2b52ba055688061355fad1599a5d214ce8f8", 1, "version.txt"),
            E(100644, "358efd6f589384fa8baf92234db9c7899a53916e", 2, "version.txt"),
            E(100644, "a664873b1c0b9a1ed300f8644dde536fdaa3a34f", 3, "version.txt"),
        ];

        var index = MergeCommitsFromBranches(this.Repository!, "branchJ-1", "branchJ-2", opts);

        AssertIndex(index, mergeIndexEntries);
    }

    // This test's graph orders the first-level merge bases of the two heads differently from the test above.
    [Fact]
    public void MergeBaseForVirtualCommit2()
    {
        var opts = new GitMergeOptions();

        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "4a06b258fed8a4d15967ec4253ae7366b70f727d", 0, "targetfile.txt"),
            E(100644, "b6bd0f9952f396e757d3f91e08c59a7e91707201", 1, "version.txt"),
            E(100644, "f0856993e005c0d8ed2dc7cdc222cc1d89fb3c77", 2, "version.txt"),
            E(100644, "2cba583804a4a6fad1baf97c959be447238d1489", 3, "version.txt"),
        ];

        var index = MergeCommitsFromBranches(this.Repository!, "branchK-1", "branchK-2", opts);

        AssertIndex(index, mergeIndexEntries);
    }
}
