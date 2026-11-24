using System.Text;

using SharpGit2.Managed.Merge;

using static SharpGit2.Managed.Tests.Merge.MergeHelpers;

namespace SharpGit2.Managed.Tests.Merge.Trees;

/// <summary>
/// Tests of merging the trees of commits.
/// </summary>
public class MergeTreesCommitsTests : SharpGit2RepositoryTestBase
{
    public MergeTreesCommitsTests()
    {
        this.InitSandbox(nameof(MergeTreesCommitsTests), null, "merge-resolve");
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
            R("removed-in-master.txt", 100644, 0, 100644, "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5", "", "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5"),
        ];

        var index = MergeCommitsFromBranches(this.Repository!, "master", "branch", opts);

        AssertIndex(index, mergeIndexEntries);
        AssertReuc(index, mergeReucEntries);

        Assert.True(index.TryGetByPath("automergeable.txt", 0, out var entry));
        Assert.Equal((uint)ConflictData.AutomergeableMergedFile.Length, entry.FileSize);
        Assert.Equal(ConflictData.AutomergeableMergedFile, Encoding.UTF8.GetString(this.Repository!.Objects.LookupBlob(in entry.Id).GetRawContent().Span));
    }

    [Fact]
    public void NoAncestor()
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

        var index = MergeCommitsFromBranches(this.Repository!, "master", "unrelated", opts);

        AssertIndex(index, mergeIndexEntries);
    }

    [Fact]
    public void DfConflict()
    {
        var opts = new GitMergeOptions();

        MergeIndexEntry[] mergeIndexEntries =
        [
            E(100644, "49130a28ef567af9a6a6104c38773fedfa5f9742", 2, "dir-10"),
            E(100644, "6c06dcd163587c2cc18be44857e0b71116382aeb", 3, "dir-10"),
            E(100644, "43aafd43bea779ec74317dc361f45ae3f532a505", 0, "dir-6"),
            E(100644, "a031a28ae70e33a641ce4b8a8f6317f1ab79dee4", 3, "dir-7"),
            E(100644, "5012fd565b1393bdfda1805d4ec38ce6619e1fd1", 1, "dir-7/file.txt"),
            E(100644, "a5563304ddf6caba25cb50323a2ea6f7dbfcadca", 2, "dir-7/file.txt"),
            E(100644, "e9ad6ec3e38364a3d07feda7c4197d4d845c53b5", 0, "dir-8"),
            E(100644, "3ef4d30382ca33fdeba9fda895a99e0891ba37aa", 2, "dir-9"),
            E(100644, "fc4c636d6515e9e261f9260dbcf3cc6eca97ea08", 1, "dir-9/file.txt"),
            E(100644, "76ab0e2868197ec158ddd6c78d8a0d2fd73d38f9", 3, "dir-9/file.txt"),
            E(100644, "5c2411f8075f48a6b2fdb85ebc0d371747c4df15", 0, "file-1/new"),
            E(100644, "a39a620dae5bc8b4e771cd4d251b7d080401a21e", 1, "file-2"),
            E(100644, "d963979c237d08b6ba39062ee7bf64c7d34a27f8", 2, "file-2"),
            E(100644, "5c341ead2ba6f2af98ce5ec3fe84f6b6d2899c0d", 0, "file-2/new"),
            E(100644, "9efe7723802d4305142eee177e018fee1572c4f4", 0, "file-3/new"),
            E(100644, "bacac9b3493509aa15e1730e1545fc0919d1dae0", 1, "file-4"),
            E(100644, "7663fce0130db092936b137cabd693ec234eb060", 3, "file-4"),
            E(100644, "e49f917b448d1340b31d76e54ba388268fd4c922", 0, "file-4/new"),
            E(100644, "cab2cf23998b40f1af2d9d9a756dc9e285a8df4b", 2, "file-5/new"),
            E(100644, "f5504f36e6f4eb797a56fc5bac6c6c7f32969bf2", 3, "file-5/new"),
        ];

        var index = MergeTreesFromBranches(this.Repository!, "df_side1", "df_side2", opts);

        AssertIndex(index, mergeIndexEntries);
    }

    [Fact]
    public void FailOnConflict()
    {
        var opts = new GitMergeOptions();

        opts.Flags |= GitMergeFlags.FailOnConflict;

        Assert.Throws<GitMergeConflictException>(() => MergeTreesFromBranches(this.Repository!, "df_side1", "df_side2", opts));

        Assert.Throws<GitMergeConflictException>(() => MergeCommitsFromBranches(this.Repository!, "master", "unrelated", opts));
        Assert.Throws<GitMergeConflictException>(() => MergeCommitsFromBranches(this.Repository!, "master", "branch", opts));
    }
}
