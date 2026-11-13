using SharpGit2.Managed.Merge;

using static SharpGit2.Managed.Tests.Merge.MergeHelpers;

namespace SharpGit2.Managed.Tests.Merge.Trees;

/// <summary>
/// Tests of tree merges with whitespace changes.
/// </summary>
public class MergeTreesWhitespaceTests : SharpGit2RepositoryTestBase
{
    public MergeTreesWhitespaceTests()
    {
        this.InitSandbox(nameof(MergeTreesWhitespaceTests), null, "merge-whitespace");
    }

    [Fact]
    public void Conflict()
    {
        var opts = new GitMergeOptions();

        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "4026a6c83f39c56881c9ac62e7582db9e3d33a4f", 1, "test.txt"),
            E(100644, "c3b1fb31424c98072542cc8e42b48c92e52f494a", 2, "test.txt"),
            E(100644, "262f67de0de2e535a59ae1bc3c739601e98c354d", 3, "test.txt"),
        ];

        var index = MergeTreesFromBranches(this.Repository!, "branch_a_eol", "branch_b_eol", opts);

        AssertIndex(index, mergeIndexEntries);
    }

    [Fact]
    public void Eol()
    {
        var opts = new GitMergeOptions();

        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "ee3c2aac8e03224c323b58ecb1f9eef616745467", 0, "test.txt"),
        ];

        opts.FileFlags |= GitMergeFileFlags.IgnoreWhitespaceEol;

        var index = MergeTreesFromBranches(this.Repository!, "branch_a_eol", "branch_b_eol", opts);

        AssertIndex(index, mergeIndexEntries);
    }

    [Fact]
    public void Change()
    {
        var opts = new GitMergeOptions();

        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "a827eab4fd66ab37a6ebcfaa7b7e341abfd55947", 0, "test.txt"),
        ];

        opts.FileFlags |= GitMergeFileFlags.IgnoreWhitespaceChange;

        var index = MergeTreesFromBranches(this.Repository!, "branch_a_change", "branch_b_change", opts);

        AssertIndex(index, mergeIndexEntries);
    }
}
