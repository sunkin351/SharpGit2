using SharpGit2.Managed.Merge;

using static SharpGit2.Managed.Tests.Merge.MergeHelpers;

namespace SharpGit2.Managed.Tests.CherryPick;

/// <summary>
/// Tests cherry-picking commits in memory, without a working directory, plus the mainline (merge) parent cases.
/// </summary>
public class CherryPickBareTests : SharpGit2RepositoryTestBase
{
    public CherryPickBareTests()
    {
        this.InitSandbox(nameof(CherryPickBareTests), null, "cherrypick");
    }

    private GitCommit Commit(string hex) => this.Repository!.Objects.LookupCommit(GitObjectID.Parse(hex, GitObjectIDType.SHA1));

    [Fact]
    public void Automerge()
    {
        var head = this.Commit("d3d77487660ee3c0194ee01dc5eaf478782b1c7e");
        var commit = this.Commit("cfc4f0999a8367568e049af4f72e452d40828a15");

        var index = this.Repository!.CherryPickCommit(commit, head);

        AssertIndex(index,
            E(100644, "38c05a857e831a7e759d83778bfc85d003e21c45", 0, "file1.txt"),
            E(100644, "a661b5dec1004e2c62654ded3762370c27cf266b", 0, "file2.txt"),
            E(100644, "df6b290e0bd6a89b01d69f66687e8abf385283ca", 0, "file3.txt"));
    }

    [Fact]
    public void Conflicts()
    {
        var head = this.Commit("bafbf6912c09505ac60575cd43d3f2aba3bd84d8");
        var commit = this.Commit("e9b63f3655b2ad80c0ff587389b5a9589a3a7110");

        var index = this.Repository!.CherryPickCommit(commit, head);

        AssertIndex(index,
            E(100644, "242e7977ba73637822ffb265b46004b9b0e5153b", 0, "file1.txt"),
            E(100644, "a58ca3fee5eb68b11adc2703e5843f968c9dad1e", 1, "file2.txt"),
            E(100644, "bd6ffc8c6c41f0f85ff9e3d61c9479516bac0024", 2, "file2.txt"),
            E(100644, "563f6473a3858f99b80e5f93c660512ed38e1e6f", 3, "file2.txt"),
            E(100644, "28d9eb4208074ad1cc84e71ccc908b34573f05d2", 1, "file3.txt"),
            E(100644, "1124c2c1ae07b26fded662d6c3f3631d9dc16f88", 2, "file3.txt"),
            E(100644, "e233b9ed408a95e9d4b65fec7fc34943a556deb2", 3, "file3.txt"));
    }

    [Fact]
    public void Orphan()
    {
        var head = this.Commit("d3d77487660ee3c0194ee01dc5eaf478782b1c7e");
        var commit = this.Commit("74f06b5bfec6d33d7264f73606b57a7c0b963819");

        var index = this.Repository!.CherryPickCommit(commit, head);

        AssertIndex(index,
            E(100644, "38c05a857e831a7e759d83778bfc85d003e21c45", 0, "file1.txt"),
            E(100644, "a661b5dec1004e2c62654ded3762370c27cf266b", 0, "file2.txt"),
            E(100644, "85a4a1d791973644f24c72f5e89420d3064cc452", 0, "file3.txt"),
            E(100644, "9ccb9bf50c011fd58dcbaa65df917bf79539717f", 0, "orphan.txt"));
    }

    // In-memory mainline cherry-picks, as git cherry-pick -m does with the first and second parent
    [Theory]
    [InlineData(1, "f90f9dcbdac2cce5cc166346160e19cb693ef4e8", "563f6473a3858f99b80e5f93c660512ed38e1e6f", "e233b9ed408a95e9d4b65fec7fc34943a556deb2")]
    [InlineData(2, "487434cace79238a7091e2220611d4f20a765690", "e5183bfd18e3a0a691fadde2f0d5610b73282d31", "409a1bec58bf35348e8b62b72bb9c1f45cf5a587")]
    public void MergeCommitWithMainline(int mainline, string file1, string file2, string file3)
    {
        var head = this.Commit("cfc4f0999a8367568e049af4f72e452d40828a15");
        var commit = this.Commit("abe4603bc7cd5b8167a267e0e2418fd2348f8cff");

        var index = this.Repository!.CherryPickCommit(commit, head, mainline);

        AssertIndex(index,
            E(100644, file1, 0, "file1.txt"),
            E(100644, file2, 0, "file2.txt"),
            E(100644, file3, 0, "file3.txt"));
    }

    [Fact]
    public void MergeCommitWithoutMainlineFails()
    {
        var head = this.Commit("cfc4f0999a8367568e049af4f72e452d40828a15");
        var commit = this.Commit("abe4603bc7cd5b8167a267e0e2418fd2348f8cff");

        var e = Assert.Throws<GitCherryPickException>(() => this.Repository!.CherryPickCommit(commit, head));
        Assert.Equal("mainline branch is not specified but abe4603bc7cd5b8167a267e0e2418fd2348f8cff is a merge commit", e.Message);
    }

    [Fact]
    public void NonMergeCommitWithMainlineFails()
    {
        var head = this.Commit("d3d77487660ee3c0194ee01dc5eaf478782b1c7e");
        var commit = this.Commit("cfc4f0999a8367568e049af4f72e452d40828a15");

        var e = Assert.Throws<GitCherryPickException>(() => this.Repository!.CherryPickCommit(commit, head, 1));
        Assert.Equal("mainline branch specified but cfc4f0999a8367568e049af4f72e452d40828a15 is not a merge commit", e.Message);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    public void MainlineOutOfRangeFails(int mainline)
    {
        var head = this.Commit("cfc4f0999a8367568e049af4f72e452d40828a15");
        var commit = this.Commit("abe4603bc7cd5b8167a267e0e2418fd2348f8cff");

        Assert.Throws<ArgumentOutOfRangeException>(() => this.Repository!.CherryPickCommit(commit, head, mainline));
    }

    [Fact]
    public void FailOnConflict()
    {
        var head = this.Commit("bafbf6912c09505ac60575cd43d3f2aba3bd84d8");
        var commit = this.Commit("e9b63f3655b2ad80c0ff587389b5a9589a3a7110");

        Assert.Throws<GitMergeConflictException>(() => this.Repository!.CherryPickCommit(commit, head, 0,
            new GitMergeOptions { Flags = GitMergeFlags.FailOnConflict }));
    }
}
