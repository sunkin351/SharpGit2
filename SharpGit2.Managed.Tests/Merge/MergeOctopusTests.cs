using SharpGit2.Managed.Checkout;

using static SharpGit2.Managed.Tests.Merge.MergeHelpers;

namespace SharpGit2.Managed.Tests.Merge;

/// <summary>
/// Tests of octopus merges. HEAD is <c>t</c>.
/// </summary>
public class MergeOctopusTests : SharpGit2RepositoryTestBase
{
    public MergeOctopusTests()
    {
        this.InitSandbox(nameof(MergeOctopusTests), null, "merge-octopus");

        // The user's merge.conflictstyle must not interfere
        this.Repository!.Config.Set("merge.conflictstyle", "merge");
    }

    private void Merge(params string[] theirIds)
    {
        var repo = this.Repository!;
        var theirs = theirIds.Select(id => repo.GetAnnotatedCommit(GitObjectID.Parse(id, GitObjectIDType.SHA1))).ToArray();

        repo.Merge(theirs, new(), new GitCheckoutOptions { Strategy = GitCheckoutStrategy.AllowConflicts });
    }

    [Fact]
    public void Simple()
    {
        this.Merge(
            "ab409242f7ade0f4823a51fa0a87a553cafd1c14", // branch1
            "1ae815cbcbf1cc17bb338bf584de73bd9241ee84", // branch1-b
            "53a65eaa4ff1167f183e2dd91b6cde4d9d3200ce", // branch2
            "e6678029e2f92db6539e161cf43d467aff87157f"); // branch3

        AssertIndex(
            this.Repository!.Index,
            E(100644, "2c6e75856f24a210d21973441874bb1512fc5edd", 0, "1.txt"),
            E(100644, "374cd34a4752890de19d6c8a39510dbbe69406a5", 0, "added-in-branch1.txt"),
            E(100644, "527a828f16ab91bc9004269d2e3e3f30cbc8a854", 0, "added-in-branch2.txt"),
            E(100644, "dc61ca12000e7be2c4ea40398e783086428d053e", 0, "added-in-branch3.txt"),
            E(100644, "1f7391f92b6a3792204e07e99f71f643cc35e7e1", 0, "master.txt"),
            E(100644, "4b4d41231929d23b3f1de89c00b339831ebaa2b4", 0, "t.txt"),
            E(100644, "f15c1d17d1ebef8adbdb7379cc3dcf7f48fa9cb5", 0, "t1.txt"));
    }

    [Fact]
    public void Complex()
    {
        this.Merge(
            "5136b71930b78146dfbe5f4c080c54e05b1f884a", // 1
            "e2161c7b0ef124afe04c553fbd6f8e8156b947f5", // 1a
            "6d7a0948633012aa9038274538f76c968497b2ea", // 1b
            "1b7ad0f7343ff9ce03703cc40cf775b0e9cc57fe", // 2
            "a49a6a4c527b223a1bdc1ae45e1260e1d041bf12", // 2a
            "75f1c450c1196e953e1dbfab827765a19623c856", // 3
            "026a849d3c17944b00bd2de4840591df30852769", // t1
            "96e602252e180110495f303b6164a7d1158de595"); // t2

        AssertIndex(
            this.Repository!.Index,
            E(100644, "e7c1228a15149b7459531590842ff5e610e1a5c5", 0, "1.txt"),
            E(100644, "5ba15720d00755ff42ae0b7a3628c08326958ca7", 0, "1a.txt"),
            E(100644, "2481a2cc662ce05a7f0e52bd283403654a24d61c", 0, "1b.txt"),
            E(100644, "b2b120f3b488e6f80674f6b5c89aaec152485c66", 0, "2.txt"),
            E(100644, "09f4002ed8b3d379ac0f9322f9679c1006172bc3", 0, "2a.txt"),
            E(100644, "88a56d9ad6353e551de6d5025348e413b1c5d13f", 0, "3.txt"),
            E(100644, "1f7391f92b6a3792204e07e99f71f643cc35e7e1", 0, "master.txt"),
            E(100644, "4b4d41231929d23b3f1de89c00b339831ebaa2b4", 0, "t.txt"),
            E(100644, "ccfe29d825cb6476a3b1bf27d68a3edd4fd86c0b", 0, "t1.txt"),
            E(100644, "5fe609a987f5e38b5145ca136d5a0768629da47c", 0, "t2.txt"));
    }

    [Fact]
    public void FastForwardAndSkip()
    {
        this.Merge(
            "6c9e78d45edf0797f6b5af9a3e3241230c8ce65a", // ff
            "3e25ef4341e1ba0013f2fa65a9bf7298923180c5"); // skippable

        AssertIndex(
            this.Repository!.Index,
            E(100644, "2c6e75856f24a210d21973441874bb1512fc5edd", 0, "1.txt"),
            E(100644, "3852122c84437abfb91b03df90677d3f1e3dbcd6", 0, "ff.txt"),
            E(100644, "1f7391f92b6a3792204e07e99f71f643cc35e7e1", 0, "master.txt"),
            E(100644, "4b4d41231929d23b3f1de89c00b339831ebaa2b4", 0, "t.txt"),
            E(100644, "f15c1d17d1ebef8adbdb7379cc3dcf7f48fa9cb5", 0, "t1.txt"));
    }

    [Fact]
    public void FastForwardSkipAndMerge()
    {
        this.Merge(
            "6c9e78d45edf0797f6b5af9a3e3241230c8ce65a", // ff
            "3e25ef4341e1ba0013f2fa65a9bf7298923180c5", // skippable
            "5136b71930b78146dfbe5f4c080c54e05b1f884a"); // 1

        AssertIndex(
            this.Repository!.Index,
            E(100644, "e7c1228a15149b7459531590842ff5e610e1a5c5", 0, "1.txt"),
            E(100644, "67e43930989305efbe75ac598126259707078305", 0, "1b.txt"),
            E(100644, "3852122c84437abfb91b03df90677d3f1e3dbcd6", 0, "ff.txt"),
            E(100644, "1f7391f92b6a3792204e07e99f71f643cc35e7e1", 0, "master.txt"),
            E(100644, "4b4d41231929d23b3f1de89c00b339831ebaa2b4", 0, "t.txt"),
            E(100644, "f15c1d17d1ebef8adbdb7379cc3dcf7f48fa9cb5", 0, "t1.txt"));
    }

    [Fact]
    public void ConflictsFailToMerge()
    {
        Assert.Throws<GitMergeConflictException>(() => this.Merge(
            "39e46a1032fdba5ab3876942af0b1959029c6b68", // f1
            "56c73e2c30b2a5580821456409b8624ae4442495", // f2
            "d5340b76365ef4f593a09428fcd155299b5c4523")); // f3
    }

    // Managed extras

    [Fact]
    public void FailedMergeRemovesTheMergeState()
    {
        Assert.Throws<GitMergeConflictException>(() => this.Merge(
            "39e46a1032fdba5ab3876942af0b1959029c6b68", // f1
            "56c73e2c30b2a5580821456409b8624ae4442495", // f2
            "d5340b76365ef4f593a09428fcd155299b5c4523")); // f3

        Assert.Equal(GitRepositoryState.None, this.Repository!.State);
        Assert.False(File.Exists(Path.Join(this.Repository.RepositoryPath, "MERGE_MSG")));
    }

    [Fact]
    public void MergeStateListsEveryHead()
    {
        string[] heads =
        [
            "6c9e78d45edf0797f6b5af9a3e3241230c8ce65a", // ff
            "3e25ef4341e1ba0013f2fa65a9bf7298923180c5", // skippable
            "5136b71930b78146dfbe5f4c080c54e05b1f884a" // 1
        ];

        this.Merge(heads);

        var repo = this.Repository!;

        Assert.Equal(GitRepositoryState.Merge, repo.State);
        Assert.Equal(heads.Select(h => GitObjectID.Parse(h, GitObjectIDType.SHA1)), repo.EnumerateMergeHeads());
        Assert.Equal(
            $"Merge commit '{heads[0]}'; commit '{heads[1]}'; commit '{heads[2]}'\n",
            File.ReadAllText(Path.Join(repo.RepositoryPath, "MERGE_MSG")));
    }
}
