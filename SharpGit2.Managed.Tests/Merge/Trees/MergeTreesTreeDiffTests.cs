using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Merge;

using static SharpGit2.Managed.Tests.Merge.MergeHelpers;

namespace SharpGit2.Managed.Tests.Merge.Trees;

/// <summary>
/// Tests of the tree diff used by tree merges.
/// </summary>
public class MergeTreesTreeDiffTests : SharpGit2RepositoryTestBase
{
    public MergeTreesTreeDiffTests()
    {
        this.InitSandbox(nameof(MergeTreesTreeDiffTests), null, "merge-resolve");
    }

    private void TestFindDifferences(
        string ancestorId,
        string oursId,
        string theirsId,
        MergeIndexConflictData[] treediffConflictData)
    {
        var repo = this.Repository!;
        var diffList = new GitMergeDiffList(repo);

        var opts = new GitMergeOptions
        {
            TargetLimit = 1000,
            RenameThreshold = 50,
            Metric = new GitMergeHashSignatureMetric()
        };
        opts.Flags |= GitMergeFlags.FindRenames;

        var ancestorTree = repo.Objects.LookupTree(GitObjectID.Parse(ancestorId, GitObjectIDType.SHA1));
        var oursTree = repo.Objects.LookupTree(GitObjectID.Parse(oursId, GitObjectIDType.SHA1));
        var theirsTree = repo.Objects.LookupTree(GitObjectID.Parse(theirsId, GitObjectIDType.SHA1));

        var iteratorOptions = new GitIteratorOptions { Flags = GitIteratorFlags.DontIgnoreCase };

        diffList.FindDifferences(
            GitIterator.ForTree(ancestorTree, in iteratorOptions),
            GitIterator.ForTree(oursTree, in iteratorOptions),
            GitIterator.ForTree(theirsTree, in iteratorOptions));
        diffList.FindRenames(opts);

        AssertMergeConflicts(diffList.Conflicts, treediffConflictData);
    }

    [Fact]
    public void Simple()
    {
        MergeIndexConflictData[] treediffConflictData =
        [
            new(
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                S(E(100644, "233c0919c998ed110a4b6ff36f353aec8b713487", 0, "added-in-master.txt"), GitDeltaType.Added),
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                GitMergeDiffType.None),

            new(
                S(E(100644, "6212c31dab5e482247d7977e4f0dd3601decf13b", 0, "automergeable.txt"), GitDeltaType.Unmodified),
                S(E(100644, "ee3fa1b8c00aff7fe02065fdb50864bb0d932ccf", 0, "automergeable.txt"), GitDeltaType.Modified),
                S(E(100644, "058541fc37114bfc1dddf6bd6bffc7fae5c2e6fe", 0, "automergeable.txt"), GitDeltaType.Modified),
                GitMergeDiffType.BothModified),

            new(
                S(E(100644, "ab6c44a2e84492ad4b41bb6bac87353e9d02ac8b", 0, "changed-in-branch.txt"), GitDeltaType.Unmodified),
                S(E(100644, "ab6c44a2e84492ad4b41bb6bac87353e9d02ac8b", 0, "changed-in-branch.txt"), GitDeltaType.Unmodified),
                S(E(100644, "4eb04c9e79e88f6640d01ff5b25ca2a60764f216", 0, "changed-in-branch.txt"), GitDeltaType.Modified),
                GitMergeDiffType.None),

            new(
                S(E(100644, "ab6c44a2e84492ad4b41bb6bac87353e9d02ac8b", 0, "changed-in-master.txt"), GitDeltaType.Unmodified),
                S(E(100644, "11deab00b2d3a6f5a3073988ac050c2d7b6655e2", 0, "changed-in-master.txt"), GitDeltaType.Modified),
                S(E(100644, "ab6c44a2e84492ad4b41bb6bac87353e9d02ac8b", 0, "changed-in-master.txt"), GitDeltaType.Unmodified),
                GitMergeDiffType.None),

            new(
                S(E(100644, "d427e0b2e138501a3d15cc376077a3631e15bd46", 0, "conflicting.txt"), GitDeltaType.Unmodified),
                S(E(100644, "4e886e602529caa9ab11d71f86634bd1b6e0de10", 0, "conflicting.txt"), GitDeltaType.Modified),
                S(E(100644, "2bd0a343aeef7a2cf0d158478966a6e587ff3863", 0, "conflicting.txt"), GitDeltaType.Modified),
                GitMergeDiffType.BothModified),

            new(
                S(E(100644, "dfe3f22baa1f6fce5447901c3086bae368de6bdd", 0, "removed-in-branch.txt"), GitDeltaType.Unmodified),
                S(E(100644, "dfe3f22baa1f6fce5447901c3086bae368de6bdd", 0, "removed-in-branch.txt"), GitDeltaType.Unmodified),
                S(E(0, "", 0, ""), GitDeltaType.Deleted),
                GitMergeDiffType.None),

            new(
                S(E(100644, "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5", 0, "removed-in-master.txt"), GitDeltaType.Unmodified),
                S(E(0, "", 0, ""), GitDeltaType.Deleted),
                S(E(100644, "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5", 0, "removed-in-master.txt"), GitDeltaType.Unmodified),
                GitMergeDiffType.None),
        ];

        this.TestFindDifferences("0d52e3a556e189ba0948ae56780918011c1b167d", "1f81433e3161efbf250576c58fede7f6b836f3d3", "eea9286df54245fea72c5b557291470eb825f38f", treediffConflictData);
    }

    [Fact]
    public void DirectoryFileConflicts()
    {
        MergeIndexConflictData[] treediffConflictData =
        [
            new(
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                S(E(100644, "49130a28ef567af9a6a6104c38773fedfa5f9742", 0, "dir-10"), GitDeltaType.Added),
                S(E(100644, "6c06dcd163587c2cc18be44857e0b71116382aeb", 0, "dir-10"), GitDeltaType.Added),
                GitMergeDiffType.BothAdded),

            new(
                S(E(100644, "242591eb280ee9eeb2ce63524b9a8b9bc4cb515d", 0, "dir-10/file.txt"), GitDeltaType.Unmodified),
                S(E(0, "", 0, ""), GitDeltaType.Deleted),
                S(E(0, "", 0, ""), GitDeltaType.Deleted),
                GitMergeDiffType.BothDeleted),

            new(
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                S(E(100644, "43aafd43bea779ec74317dc361f45ae3f532a505", 0, "dir-6"), GitDeltaType.Added),
                GitMergeDiffType.None),

            new(
                S(E(100644, "cf8c5cc8a85a1ff5a4ba51e0bc7cf5665669924d", 0, "dir-6/file.txt"), GitDeltaType.Unmodified),
                S(E(100644, "cf8c5cc8a85a1ff5a4ba51e0bc7cf5665669924d", 0, "dir-6/file.txt"), GitDeltaType.Unmodified),
                S(E(0, "", 0, ""), GitDeltaType.Deleted),
                GitMergeDiffType.None),

            new(
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                S(E(100644, "a031a28ae70e33a641ce4b8a8f6317f1ab79dee4", 0, "dir-7"), GitDeltaType.Added),
                GitMergeDiffType.DirectoryFile),

            new(
                S(E(100644, "5012fd565b1393bdfda1805d4ec38ce6619e1fd1", 0, "dir-7/file.txt"), GitDeltaType.Unmodified),
                S(E(100644, "a5563304ddf6caba25cb50323a2ea6f7dbfcadca", 0, "dir-7/file.txt"), GitDeltaType.Modified),
                S(E(0, "", 0, ""), GitDeltaType.Deleted),
                GitMergeDiffType.DirectoryFileChild),

            new(
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                S(E(100644, "e9ad6ec3e38364a3d07feda7c4197d4d845c53b5", 0, "dir-8"), GitDeltaType.Added),
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                GitMergeDiffType.None),

            new(
                S(E(100644, "f20c9063fa0bda9a397c96947a7b687305c49753", 0, "dir-8/file.txt"), GitDeltaType.Unmodified),
                S(E(0, "", 0, ""), GitDeltaType.Deleted),
                S(E(100644, "f20c9063fa0bda9a397c96947a7b687305c49753", 0, "dir-8/file.txt"), GitDeltaType.Unmodified),
                GitMergeDiffType.None),

            new(
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                S(E(100644, "3ef4d30382ca33fdeba9fda895a99e0891ba37aa", 0, "dir-9"), GitDeltaType.Added),
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                GitMergeDiffType.DirectoryFile),

            new(
                S(E(100644, "fc4c636d6515e9e261f9260dbcf3cc6eca97ea08", 0, "dir-9/file.txt"), GitDeltaType.Unmodified),
                S(E(0, "", 0, ""), GitDeltaType.Deleted),
                S(E(100644, "76ab0e2868197ec158ddd6c78d8a0d2fd73d38f9", 0, "dir-9/file.txt"), GitDeltaType.Modified),
                GitMergeDiffType.DirectoryFileChild),

            new(
                S(E(100644, "1e4ff029aee68d0d69ef9eb6efa6cbf1ec732f99", 0, "file-1"), GitDeltaType.Unmodified),
                S(E(100644, "1e4ff029aee68d0d69ef9eb6efa6cbf1ec732f99", 0, "file-1"), GitDeltaType.Unmodified),
                S(E(0, "", 0, ""), GitDeltaType.Deleted),
                GitMergeDiffType.None),

            new(
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                S(E(100644, "5c2411f8075f48a6b2fdb85ebc0d371747c4df15", 0, "file-1/new"), GitDeltaType.Added),
                GitMergeDiffType.None),

            new(
                S(E(100644, "a39a620dae5bc8b4e771cd4d251b7d080401a21e", 0, "file-2"), GitDeltaType.Unmodified),
                S(E(100644, "d963979c237d08b6ba39062ee7bf64c7d34a27f8", 0, "file-2"), GitDeltaType.Modified),
                S(E(0, "", 0, ""), GitDeltaType.Deleted),
                GitMergeDiffType.DirectoryFile),

            new(
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                S(E(100644, "5c341ead2ba6f2af98ce5ec3fe84f6b6d2899c0d", 0, "file-2/new"), GitDeltaType.Added),
                GitMergeDiffType.DirectoryFileChild),

            new(
                S(E(100644, "032ebc5ab85d9553bb187d3cd40875ff23a63ed0", 0, "file-3"), GitDeltaType.Unmodified),
                S(E(0, "", 0, ""), GitDeltaType.Deleted),
                S(E(100644, "032ebc5ab85d9553bb187d3cd40875ff23a63ed0", 0, "file-3"), GitDeltaType.Unmodified),
                GitMergeDiffType.None),

            new(
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                S(E(100644, "9efe7723802d4305142eee177e018fee1572c4f4", 0, "file-3/new"), GitDeltaType.Added),
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                GitMergeDiffType.None),

            new(
                S(E(100644, "bacac9b3493509aa15e1730e1545fc0919d1dae0", 0, "file-4"), GitDeltaType.Unmodified),
                S(E(0, "", 0, ""), GitDeltaType.Deleted),
                S(E(100644, "7663fce0130db092936b137cabd693ec234eb060", 0, "file-4"), GitDeltaType.Modified),
                GitMergeDiffType.DirectoryFile),

            new(
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                S(E(100644, "e49f917b448d1340b31d76e54ba388268fd4c922", 0, "file-4/new"), GitDeltaType.Added),
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                GitMergeDiffType.DirectoryFileChild),

            new(
                S(E(100644, "ac4045f965119e6998f4340ed0f411decfb3ec05", 0, "file-5"), GitDeltaType.Unmodified),
                S(E(0, "", 0, ""), GitDeltaType.Deleted),
                S(E(0, "", 0, ""), GitDeltaType.Deleted),
                GitMergeDiffType.BothDeleted),

            new(
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                S(E(100644, "cab2cf23998b40f1af2d9d9a756dc9e285a8df4b", 0, "file-5/new"), GitDeltaType.Added),
                S(E(100644, "f5504f36e6f4eb797a56fc5bac6c6c7f32969bf2", 0, "file-5/new"), GitDeltaType.Added),
                GitMergeDiffType.BothAdded),
        ];

        this.TestFindDifferences("b8a3a806d3950e8c0a03a34f234a92eff0e2c68d", "ee1d6f164893c1866a323f072eeed36b855656be", "6178885b38fe96e825ac0f492c0a941f288b37f6", treediffConflictData);
    }

    [Fact]
    public void StrictRenames()
    {
        MergeIndexConflictData[] treediffConflictData =
        [
            new(
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                S(E(100644, "233c0919c998ed110a4b6ff36f353aec8b713487", 0, "added-in-master.txt"), GitDeltaType.Added),
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                GitMergeDiffType.None),

            new(
                S(E(100644, "6212c31dab5e482247d7977e4f0dd3601decf13b", 0, "automergeable.txt"), GitDeltaType.Unmodified),
                S(E(100644, "ee3fa1b8c00aff7fe02065fdb50864bb0d932ccf", 0, "automergeable.txt"), GitDeltaType.Modified),
                S(E(100644, "6212c31dab5e482247d7977e4f0dd3601decf13b", 0, "automergeable.txt"), GitDeltaType.Unmodified),
                GitMergeDiffType.None),

            new(
                S(E(100644, "ab6c44a2e84492ad4b41bb6bac87353e9d02ac8b", 0, "changed-in-master.txt"), GitDeltaType.Unmodified),
                S(E(100644, "11deab00b2d3a6f5a3073988ac050c2d7b6655e2", 0, "changed-in-master.txt"), GitDeltaType.Modified),
                S(E(100644, "ab6c44a2e84492ad4b41bb6bac87353e9d02ac8b", 0, "changed-in-master.txt"), GitDeltaType.Unmodified),
                GitMergeDiffType.None),

            new(
                S(E(100644, "d427e0b2e138501a3d15cc376077a3631e15bd46", 0, "conflicting.txt"), GitDeltaType.Unmodified),
                S(E(100644, "4e886e602529caa9ab11d71f86634bd1b6e0de10", 0, "conflicting.txt"), GitDeltaType.Modified),
                S(E(100644, "d427e0b2e138501a3d15cc376077a3631e15bd46", 0, "conflicting.txt"), GitDeltaType.Unmodified),
                GitMergeDiffType.None),

            new(
                S(E(100644, "dfe3f22baa1f6fce5447901c3086bae368de6bdd", 0, "removed-in-branch.txt"), GitDeltaType.Unmodified),
                S(E(100644, "dfe3f22baa1f6fce5447901c3086bae368de6bdd", 0, "removed-in-branch.txt"), GitDeltaType.Unmodified),
                S(E(100644, "dfe3f22baa1f6fce5447901c3086bae368de6bdd", 0, "renamed-in-branch.txt"), GitDeltaType.Renamed),
                GitMergeDiffType.None),

            new(
                S(E(100644, "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5", 0, "removed-in-master.txt"), GitDeltaType.Unmodified),
                S(E(0, "", 0, ""), GitDeltaType.Deleted),
                S(E(100644, "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5", 0, "removed-in-master.txt"), GitDeltaType.Unmodified),
                GitMergeDiffType.None),

            new(
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                S(E(100644, "c8f06f2e3bb2964174677e91f0abead0e43c9e5d", 0, "renamed.txt"), GitDeltaType.Added),
                GitMergeDiffType.None),

            new(
                S(E(100644, "c8f06f2e3bb2964174677e91f0abead0e43c9e5d", 0, "unchanged.txt"), GitDeltaType.Unmodified),
                S(E(100644, "c8f06f2e3bb2964174677e91f0abead0e43c9e5d", 0, "unchanged.txt"), GitDeltaType.Unmodified),
                S(E(100644, "c8f06f2e3bb2964174677e91f0abead0e43c9e5d", 0, "copied.txt"), GitDeltaType.Renamed),
                GitMergeDiffType.None),
        ];

        this.TestFindDifferences("0d52e3a556e189ba0948ae56780918011c1b167d", "1f81433e3161efbf250576c58fede7f6b836f3d3", "f5f9dd5886a6ee20272be0aafc790cba43b31931", treediffConflictData);
    }

    [Fact]
    public void RenameConflicts()
    {
        MergeIndexConflictData[] treediffConflictData =
        [
            new(
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                S(E(100644, "f0ce2b8e4986084d9b308fb72709e414c23eb5e6", 0, "0b-duplicated-in-ours.txt"), GitDeltaType.Added),
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                GitMergeDiffType.None),

            new(
                S(E(100644, "f0ce2b8e4986084d9b308fb72709e414c23eb5e6", 0, "0b-rewritten-in-ours.txt"), GitDeltaType.Unmodified),
                S(E(100644, "e376fbdd06ebf021c92724da9f26f44212734e3e", 0, "0b-rewritten-in-ours.txt"), GitDeltaType.Modified),
                S(E(100644, "b2d399ae15224e1d58066e3c8df70ce37de7a656", 0, "0b-rewritten-in-ours.txt"), GitDeltaType.Modified),
                GitMergeDiffType.BothModified),

            new(
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                S(E(100644, "2f56120107d680129a5d9791b521cb1e73a2ed31", 0, "0c-duplicated-in-theirs.txt"), GitDeltaType.Added),
                GitMergeDiffType.None),

            new(
                S(E(100644, "2f56120107d680129a5d9791b521cb1e73a2ed31", 0, "0c-rewritten-in-theirs.txt"), GitDeltaType.Unmodified),
                S(E(100644, "efc9121fdedaf08ba180b53ebfbcf71bd488ed09", 0, "0c-rewritten-in-theirs.txt"), GitDeltaType.Modified),
                S(E(100644, "712ebba6669ea847d9829e4f1059d6c830c8b531", 0, "0c-rewritten-in-theirs.txt"), GitDeltaType.Modified),
                GitMergeDiffType.BothModified),

            new(
                S(E(100644, "c3d02eeef75183df7584d8d13ac03053910c1301", 0, "1a-renamed-in-ours-edited-in-theirs.txt"), GitDeltaType.Unmodified),
                S(E(100644, "c3d02eeef75183df7584d8d13ac03053910c1301", 0, "1a-newname-in-ours-edited-in-theirs.txt"), GitDeltaType.Renamed),
                S(E(100644, "0d872f8e871a30208305978ecbf9e66d864f1638", 0, "1a-renamed-in-ours-edited-in-theirs.txt"), GitDeltaType.Modified),
                GitMergeDiffType.RenamedModified),

            new(
                S(E(100644, "d0d4594e16f2e19107e3fa7ea63e7aaaff305ffb", 0, "1a-renamed-in-ours.txt"), GitDeltaType.Unmodified),
                S(E(100644, "d0d4594e16f2e19107e3fa7ea63e7aaaff305ffb", 0, "1a-newname-in-ours.txt"), GitDeltaType.Renamed),
                S(E(100644, "d0d4594e16f2e19107e3fa7ea63e7aaaff305ffb", 0, "1a-renamed-in-ours.txt"), GitDeltaType.Unmodified),
                GitMergeDiffType.None),

            new(
                S(E(100644, "241a1005cd9b980732741b74385b891142bcba28", 0, "1b-renamed-in-theirs-edited-in-ours.txt"), GitDeltaType.Unmodified),
                S(E(100644, "ed9523e62e453e50dd9be1606af19399b96e397a", 0, "1b-renamed-in-theirs-edited-in-ours.txt"), GitDeltaType.Modified),
                S(E(100644, "241a1005cd9b980732741b74385b891142bcba28", 0, "1b-newname-in-theirs-edited-in-ours.txt"), GitDeltaType.Renamed),
                GitMergeDiffType.RenamedModified),

            new(
                S(E(100644, "2b5f1f181ee3b58ea751f5dd5d8f9b445520a136", 0, "1b-renamed-in-theirs.txt"), GitDeltaType.Unmodified),
                S(E(100644, "2b5f1f181ee3b58ea751f5dd5d8f9b445520a136", 0, "1b-renamed-in-theirs.txt"), GitDeltaType.Unmodified),
                S(E(100644, "2b5f1f181ee3b58ea751f5dd5d8f9b445520a136", 0, "1b-newname-in-theirs.txt"), GitDeltaType.Renamed),
                GitMergeDiffType.None),

            new(
                S(E(100644, "178940b450f238a56c0d75b7955cb57b38191982", 0, "2-renamed-in-both.txt"), GitDeltaType.Unmodified),
                S(E(100644, "178940b450f238a56c0d75b7955cb57b38191982", 0, "2-newname-in-both.txt"), GitDeltaType.Renamed),
                S(E(100644, "178940b450f238a56c0d75b7955cb57b38191982", 0, "2-newname-in-both.txt"), GitDeltaType.Renamed),
                GitMergeDiffType.BothRenamed),

            new(
                S(E(100644, "18cb316b1cefa0f8a6946f0e201a8e1a6f845ab9", 0, "3a-renamed-in-ours-deleted-in-theirs.txt"), GitDeltaType.Unmodified),
                S(E(100644, "18cb316b1cefa0f8a6946f0e201a8e1a6f845ab9", 0, "3a-newname-in-ours-deleted-in-theirs.txt"), GitDeltaType.Renamed),
                S(E(0, "", 0, ""), GitDeltaType.Deleted),
                GitMergeDiffType.RenamedDeleted),

            new(
                S(E(100644, "36219b49367146cb2e6a1555b5a9ebd4d0328495", 0, "3b-renamed-in-theirs-deleted-in-ours.txt"), GitDeltaType.Unmodified),
                S(E(0, "", 0, ""), GitDeltaType.Deleted),
                S(E(100644, "36219b49367146cb2e6a1555b5a9ebd4d0328495", 0, "3b-newname-in-theirs-deleted-in-ours.txt"), GitDeltaType.Renamed),
                GitMergeDiffType.RenamedDeleted),

            new(
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                S(E(100644, "8b5b53cb2aa9ceb1139f5312fcfa3cc3c5a47c9a", 0, "4a-newname-in-ours-added-in-theirs.txt"), GitDeltaType.Added),
                GitMergeDiffType.RenamedAdded),

            new(
                S(E(100644, "227792b52aaa0b238bea00ec7e509b02623f168c", 0, "4a-renamed-in-ours-added-in-theirs.txt"), GitDeltaType.Unmodified),
                S(E(100644, "227792b52aaa0b238bea00ec7e509b02623f168c", 0, "4a-newname-in-ours-added-in-theirs.txt"), GitDeltaType.Renamed),
                S(E(0, "", 0, ""), GitDeltaType.Deleted),
                GitMergeDiffType.RenamedAdded),

            new(
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                S(E(100644, "de872ee3618b894992e9d1e18ba2ebe256a112f9", 0, "4b-newname-in-theirs-added-in-ours.txt"), GitDeltaType.Added),
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                GitMergeDiffType.RenamedAdded),

            new(
                S(E(100644, "98d52d07c0b0bbf2b46548f6aa521295c2cb55db", 0, "4b-renamed-in-theirs-added-in-ours.txt"), GitDeltaType.Unmodified),
                S(E(0, "", 0, ""), GitDeltaType.Deleted),
                S(E(100644, "98d52d07c0b0bbf2b46548f6aa521295c2cb55db", 0, "4b-newname-in-theirs-added-in-ours.txt"), GitDeltaType.Renamed),
                GitMergeDiffType.RenamedAdded),

            new(
                S(E(100644, "d8fa77b6833082c1ea36b7828a582d4c43882450", 0, "5-both-renamed-1-to-2.txt"), GitDeltaType.Unmodified),
                S(E(100644, "d8fa77b6833082c1ea36b7828a582d4c43882450", 0, "5-both-renamed-1-to-2-ours.txt"), GitDeltaType.Renamed),
                S(E(100644, "d8fa77b6833082c1ea36b7828a582d4c43882450", 0, "5-both-renamed-1-to-2-theirs.txt"), GitDeltaType.Renamed),
                GitMergeDiffType.BothRenamed1To2),

            new(
                S(E(100644, "b42712cfe99a1a500b2a51fe984e0b8a7702ba11", 0, "6-both-renamed-side-1.txt"), GitDeltaType.Unmodified),
                S(E(100644, "b42712cfe99a1a500b2a51fe984e0b8a7702ba11", 0, "6-both-renamed.txt"), GitDeltaType.Renamed),
                S(E(100644, "b42712cfe99a1a500b2a51fe984e0b8a7702ba11", 0, "6-both-renamed-side-1.txt"), GitDeltaType.Unmodified),
                GitMergeDiffType.BothRenamed2To1),

            new(
                S(E(100644, "b69fe837e4cecfd4c9a40cdca7c138468687df07", 0, "6-both-renamed-side-2.txt"), GitDeltaType.Unmodified),
                S(E(100644, "b69fe837e4cecfd4c9a40cdca7c138468687df07", 0, "6-both-renamed-side-2.txt"), GitDeltaType.Unmodified),
                S(E(100644, "b69fe837e4cecfd4c9a40cdca7c138468687df07", 0, "6-both-renamed.txt"), GitDeltaType.Renamed),
                GitMergeDiffType.BothRenamed2To1),
        ];
        this.TestFindDifferences("476dbb3e207313d1d8aaa120c6ad204bf1295e53", "c4efe31e9decccc8b2b4d3df9aac2cdfe2995618", "9e7f4359c469f309b6057febf4c6e80742cbed5b", treediffConflictData);
    }

    [Fact]
    public void BestRenames()
    {
        MergeIndexConflictData[] treediffConflictData =
        [
            new(
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                S(E(100644, "233c0919c998ed110a4b6ff36f353aec8b713487", 0, "added-in-master.txt"), GitDeltaType.Added),
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                GitMergeDiffType.None),

            new(
                S(E(100644, "6212c31dab5e482247d7977e4f0dd3601decf13b", 0, "automergeable.txt"), GitDeltaType.Unmodified),
                S(E(100644, "ee3fa1b8c00aff7fe02065fdb50864bb0d932ccf", 0, "automergeable.txt"), GitDeltaType.Modified),
                S(E(100644, "45299c1ca5e07bba1fd90843056fb559f96b1f5a", 0, "renamed-90.txt"), GitDeltaType.Renamed),
                GitMergeDiffType.RenamedModified),

            new(
                S(E(100644, "ab6c44a2e84492ad4b41bb6bac87353e9d02ac8b", 0, "changed-in-master.txt"), GitDeltaType.Unmodified),
                S(E(100644, "11deab00b2d3a6f5a3073988ac050c2d7b6655e2", 0, "changed-in-master.txt"), GitDeltaType.Modified),
                S(E(100644, "ab6c44a2e84492ad4b41bb6bac87353e9d02ac8b", 0, "changed-in-master.txt"), GitDeltaType.Unmodified),
                GitMergeDiffType.None),

            new(
                S(E(100644, "d427e0b2e138501a3d15cc376077a3631e15bd46", 0, "conflicting.txt"), GitDeltaType.Unmodified),
                S(E(100644, "4e886e602529caa9ab11d71f86634bd1b6e0de10", 0, "conflicting.txt"), GitDeltaType.Modified),
                S(E(100644, "d427e0b2e138501a3d15cc376077a3631e15bd46", 0, "conflicting.txt"), GitDeltaType.Unmodified),
                GitMergeDiffType.None),

            new(
                S(E(100644, "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5", 0, "removed-in-master.txt"), GitDeltaType.Unmodified),
                S(E(0, "", 0, ""), GitDeltaType.Deleted),
                S(E(100644, "5c3b68a71fc4fa5d362fd3875e53137c6a5ab7a5", 0, "removed-in-master.txt"), GitDeltaType.Unmodified),
                GitMergeDiffType.ModifiedDeleted),

            new(
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                S(E(100644, "5843febcb23480df0b5edb22a21c59c772bb8e29", 0, "renamed-50.txt"), GitDeltaType.Added),
                GitMergeDiffType.None),

            new(
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                S(E(0, "", 0, ""), GitDeltaType.Unmodified),
                S(E(100644, "a77a56a49f8f3ae242e02717f18ebbc60c5cc543", 0, "renamed-75.txt"), GitDeltaType.Added),
                GitMergeDiffType.None),
        ];

        this.TestFindDifferences("0d52e3a556e189ba0948ae56780918011c1b167d", "1f81433e3161efbf250576c58fede7f6b836f3d3", "5fbfbdc04b4eca46f54f4853a3c5a1dce28f5165", treediffConflictData);
    }
}
