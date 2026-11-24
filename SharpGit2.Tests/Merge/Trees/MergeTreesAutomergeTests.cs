using System.Text;

using SharpGit2.Managed.Merge;

using static SharpGit2.Managed.Tests.Merge.MergeHelpers;

namespace SharpGit2.Managed.Tests.Merge.Trees;

/// <summary>
/// Tests of automatic merging of trees.
/// </summary>
public class MergeTreesAutomergeTests : SharpGit2RepositoryTestBase
{
    public MergeTreesAutomergeTests()
    {
        this.InitSandbox(nameof(MergeTreesAutomergeTests), null, "merge-resolve");
    }

    [Fact]
    public void Automerge()
    {
        var opts = new GitMergeOptions();

        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "233c0919c998ed110a4b6ff36f353aec8b713487", 0, "added-in-master.txt"),
            E(100644, "f2e1550a0c9e53d5811175864a29536642ae3821", 0, "automergeable.txt"),
            E(100644, "4eb04c9e79e88f6640d01ff5b25ca2a60764f216", 0, "changed-in-branch.txt"),
            E(100644, "11deab00b2d3a6f5a3073988ac050c2d7b6655e2", 0, "changed-in-master.txt"),

            E(100644, "d427e0b2e138501a3d15cc376077a3631e15bd46", 1, "conflicting.txt"),
            E(100644, "4e886e602529caa9ab11d71f86634bd1b6e0de10", 2, "conflicting.txt"),
            E(100644, "2bd0a343aeef7a2cf0d158478966a6e587ff3863", 3, "conflicting.txt"),

            E(100644, "c8f06f2e3bb2964174677e91f0abead0e43c9e5d", 0, "unchanged.txt"),
        ];

        MergeReucEntry[] mergeReucEntries =
        [
            R("automergeable.txt", 100644, 100644, 100644, "6212c31dab5e482247d7977e4f0dd3601decf13b", "ee3fa1b8c00aff7fe02065fdb50864bb0d932ccf", "058541fc37114bfc1dddf6bd6bffc7fae5c2e6fe"),
            R("removed-in-branch.txt", 100644, 100644, 0, "dfe3f22baa1f6fce5447901c3086bae368de6bdd", "dfe3f22baa1f6fce5447901c3086bae368de6bdd", ""),
            R("removed-in-master.txt", 100644, 0, 100644, "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5", "", "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5")
        ];

        var index = MergeTreesFromBranches(this.Repository!, "master", "branch", opts);

        AssertIndex(index, mergeIndexEntries);
        AssertReuc(index, mergeReucEntries);

        Assert.True(index.TryGetByPath("automergeable.txt", 0, out var entry));
        Assert.Equal((uint)ConflictData.AutomergeableMergedFile.Length, entry.FileSize);

        var blob = this.Repository!.Objects.LookupBlob(in entry.Id);
        Assert.Equal(ConflictData.AutomergeableMergedFile, Encoding.UTF8.GetString(blob.GetRawContent().Span));
    }

    [Fact]
    public void FavorOurs()
    {
        var opts = new GitMergeOptions();

        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "233c0919c998ed110a4b6ff36f353aec8b713487", 0, "added-in-master.txt"),
            E(100644, "f2e1550a0c9e53d5811175864a29536642ae3821", 0, "automergeable.txt"),
            E(100644, "4eb04c9e79e88f6640d01ff5b25ca2a60764f216", 0, "changed-in-branch.txt"),
            E(100644, "11deab00b2d3a6f5a3073988ac050c2d7b6655e2", 0, "changed-in-master.txt"),
            E(100644, "4e886e602529caa9ab11d71f86634bd1b6e0de10", 0, "conflicting.txt"),
            E(100644, "c8f06f2e3bb2964174677e91f0abead0e43c9e5d", 0, "unchanged.txt"),
        ];

        MergeReucEntry[] mergeReucEntries =
        [
            R("automergeable.txt", 100644, 100644, 100644, "6212c31dab5e482247d7977e4f0dd3601decf13b", "ee3fa1b8c00aff7fe02065fdb50864bb0d932ccf", "058541fc37114bfc1dddf6bd6bffc7fae5c2e6fe"),
            R("conflicting.txt", 100644, 100644, 100644, "d427e0b2e138501a3d15cc376077a3631e15bd46", "4e886e602529caa9ab11d71f86634bd1b6e0de10", "2bd0a343aeef7a2cf0d158478966a6e587ff3863"),
            R("removed-in-branch.txt", 100644, 100644, 0, "dfe3f22baa1f6fce5447901c3086bae368de6bdd", "dfe3f22baa1f6fce5447901c3086bae368de6bdd", ""),
            R("removed-in-master.txt", 100644, 0, 100644, "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5", "", "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5"),
        ];

        opts.FileFavor = GitMergeFileFavor.Ours;

        var index = MergeTreesFromBranches(this.Repository!, "master", "branch", opts);

        AssertIndex(index, mergeIndexEntries);
        AssertReuc(index, mergeReucEntries);
    }

    [Fact]
    public void FavorTheirs()
    {
        var opts = new GitMergeOptions();

        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "233c0919c998ed110a4b6ff36f353aec8b713487", 0, "added-in-master.txt"),
            E(100644, "f2e1550a0c9e53d5811175864a29536642ae3821", 0, "automergeable.txt"),
            E(100644, "4eb04c9e79e88f6640d01ff5b25ca2a60764f216", 0, "changed-in-branch.txt"),
            E(100644, "11deab00b2d3a6f5a3073988ac050c2d7b6655e2", 0, "changed-in-master.txt"),
            E(100644, "2bd0a343aeef7a2cf0d158478966a6e587ff3863", 0, "conflicting.txt"),
            E(100644, "c8f06f2e3bb2964174677e91f0abead0e43c9e5d", 0, "unchanged.txt"),
        ];

        MergeReucEntry[] mergeReucEntries =
        [
            R("automergeable.txt", 100644, 100644, 100644, "6212c31dab5e482247d7977e4f0dd3601decf13b", "ee3fa1b8c00aff7fe02065fdb50864bb0d932ccf", "058541fc37114bfc1dddf6bd6bffc7fae5c2e6fe"),
            R("conflicting.txt", 100644, 100644, 100644, "d427e0b2e138501a3d15cc376077a3631e15bd46", "4e886e602529caa9ab11d71f86634bd1b6e0de10", "2bd0a343aeef7a2cf0d158478966a6e587ff3863"),
            R("removed-in-branch.txt", 100644, 100644, 0, "dfe3f22baa1f6fce5447901c3086bae368de6bdd", "dfe3f22baa1f6fce5447901c3086bae368de6bdd", ""),
            R("removed-in-master.txt", 100644, 0, 100644, "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5", "", "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5"),
        ];

        opts.FileFavor = GitMergeFileFavor.Theirs;

        var index = MergeTreesFromBranches(this.Repository!, "master", "branch", opts);

        AssertIndex(index, mergeIndexEntries);
        AssertReuc(index, mergeReucEntries);
    }

    [Fact]
    public void Unrelated()
    {
        var opts = new GitMergeOptions();

        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "233c0919c998ed110a4b6ff36f353aec8b713487", 0, "added-in-master.txt"),
            E(100644, "ee3fa1b8c00aff7fe02065fdb50864bb0d932ccf", 2, "automergeable.txt"),
            E(100644, "d07ec190c306ec690bac349e87d01c4358e49bb2", 3, "automergeable.txt"),
            E(100644, "ab6c44a2e84492ad4b41bb6bac87353e9d02ac8b", 0, "changed-in-branch.txt"),
            E(100644, "11deab00b2d3a6f5a3073988ac050c2d7b6655e2", 0, "changed-in-master.txt"),
            E(100644, "4e886e602529caa9ab11d71f86634bd1b6e0de10", 2, "conflicting.txt"),
            E(100644, "4b253da36a0ae8bfce63aeabd8c5b58429925594", 3, "conflicting.txt"),
            E(100644, "ef58fdd8086c243bdc81f99e379acacfd21d32d6", 0, "new-in-unrelated1.txt"),
            E(100644, "948ba6e701c1edab0c2d394fb7c5538334129793", 0, "new-in-unrelated2.txt"),
            E(100644, "dfe3f22baa1f6fce5447901c3086bae368de6bdd", 0, "removed-in-branch.txt"),
            E(100644, "c8f06f2e3bb2964174677e91f0abead0e43c9e5d", 0, "unchanged.txt"),
        ];

        var index = MergeTreesFromBranches(this.Repository!, "master", "unrelated", opts);

        AssertIndex(index, mergeIndexEntries);
    }
}
