using SharpGit2.Managed.Merge;

using static SharpGit2.Managed.Tests.Merge.MergeHelpers;

namespace SharpGit2.Managed.Tests.Revert;

/// <summary>
/// Reverting commits in memory, plus mainline tests of the in-memory revert.
/// </summary>
public class RevertBareTests : SharpGit2RepositoryTestBase
{
    public RevertBareTests()
    {
        this.InitSandbox(nameof(RevertBareTests), null, "revert");
    }

    private GitCommit Commit(string hex) => this.Repository!.Objects.LookupCommit(GitObjectID.Parse(hex, GitObjectIDType.SHA1));

    private GitCommit Head => (GitCommit)this.Repository!.GetHead()!.Peel(GitObjectType.Commit);

    [Fact]
    public void Automerge()
    {
        var head = this.Commit("72333f47d4e83616630ff3b0ffe4c0faebcc3c45");
        var commit = this.Commit("d1d403d22cbe24592d725f442835cf46fe60c8ac");

        var index = this.Repository!.RevertCommit(commit, head);

        AssertIndex(index,
            E(100644, "caf99de3a49827117bb66721010eac461b06a80c", 0, "file1.txt"),
            E(100644, "0ab09ea6d4c3634bdf6c221626d8b6f7dd890767", 0, "file2.txt"),
            E(100644, "f4e107c230d08a60fb419d19869f1f282b272d9c", 0, "file3.txt"),
            E(100644, "0f5bfcf58c558d865da6be0281d7795993646cee", 0, "file6.txt"));
    }

    [Fact]
    public void Conflicts()
    {
        var commit = this.Commit("72333f47d4e83616630ff3b0ffe4c0faebcc3c45");

        var index = this.Repository!.RevertCommit(commit, this.Head);

        Assert.True(index.HasConflicts());
        AssertIndex(index,
            E(100644, "7731926a337c4eaba1e2187d90ebfa0a93659382", 1, "file1.txt"),
            E(100644, "4b8fcff56437e60f58e9a6bc630dd242ebf6ea2c", 2, "file1.txt"),
            E(100644, "3a3ef367eaf3fe79effbfb0a56b269c04c2b59fe", 3, "file1.txt"),
            E(100644, "0ab09ea6d4c3634bdf6c221626d8b6f7dd890767", 0, "file2.txt"),
            E(100644, "f4e107c230d08a60fb419d19869f1f282b272d9c", 0, "file3.txt"),
            E(100644, "0f5bfcf58c558d865da6be0281d7795993646cee", 0, "file6.txt"));
    }

    [Fact]
    public void Orphan()
    {
        var head = this.Commit("39467716290f6df775a91cdb9a4eb39295018145");
        var commit = this.Commit("ebb03002cee5d66c7732dd06241119fe72ab96a5");

        var index = this.Repository!.RevertCommit(commit, head);

        AssertIndex(index,
            E(100644, "296a6d3be1dff05c5d1f631d2459389fa7b619eb", 0, "file-mainline.txt"));
    }

    // In-memory mainline reverts (git revert -m), first and second parent
    [Theory]
    [InlineData(1, "296a6d3be1dff05c5d1f631d2459389fa7b619eb", "file-mainline.txt")]
    [InlineData(2, "33c6fd981c49a2abf2971482089350bfc5cda8ea", "file-branch.txt")]
    public void MergeCommitWithMainline(int mainline, string keptId, string keptPath)
    {
        var commit = this.Commit("5acdc74af27172ec491d213ee36cea7eb9ef2579");

        var index = this.Repository!.RevertCommit(commit, commit, mainline);

        AssertIndex(index,
            E(100644, keptId, 0, keptPath),
            E(100644, "0cdb66192ee192f70f891f05a47636057420e871", 0, "file1.txt"),
            E(100644, "73ec36fa120f8066963a0bc9105bb273dbd903d7", 0, "file2.txt"));
    }

    [Fact]
    public void MergeCommitWithoutMainlineFails()
    {
        var commit = this.Commit("5acdc74af27172ec491d213ee36cea7eb9ef2579");

        var e = Assert.Throws<GitRevertException>(() => this.Repository!.RevertCommit(commit, commit));
        Assert.Equal("mainline branch is not specified but 5acdc74af27172ec491d213ee36cea7eb9ef2579 is a merge commit", e.Message);
    }

    [Fact]
    public void NonMergeCommitWithMainlineFails()
    {
        var commit = this.Commit("72333f47d4e83616630ff3b0ffe4c0faebcc3c45");

        var e = Assert.Throws<GitRevertException>(() => this.Repository!.RevertCommit(commit, this.Head, 1));
        Assert.Equal("mainline branch specified but 72333f47d4e83616630ff3b0ffe4c0faebcc3c45 is not a merge commit", e.Message);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    public void MainlineOutOfRangeFails(int mainline)
    {
        var commit = this.Commit("5acdc74af27172ec491d213ee36cea7eb9ef2579");

        Assert.Throws<ArgumentOutOfRangeException>(() => this.Repository!.RevertCommit(commit, commit, mainline));
    }

    [Fact]
    public void FailOnConflict()
    {
        var commit = this.Commit("72333f47d4e83616630ff3b0ffe4c0faebcc3c45");

        Assert.Throws<GitMergeConflictException>(() => this.Repository!.RevertCommit(commit, this.Head, 0,
            new GitMergeOptions { Flags = GitMergeFlags.FailOnConflict }));
    }
}

/// <summary>
/// Reverting a commit that renames files.
/// </summary>
public class RevertRenameTests : SharpGit2RepositoryTestBase
{
    public RevertRenameTests()
    {
        this.InitSandbox(nameof(RevertRenameTests), null, "revert-rename.git");
    }

    // Revert a commit that both renames a file and changes its mode, where the contents stay the same.
    // The file mode must not change after the revert.
    [Fact]
    public void Automerge()
    {
        var repo = this.Repository!;
        var head = (GitCommit)repo.GetHead()!.Peel(GitObjectType.Commit);
        var commit = repo.Objects.LookupCommit(GitObjectID.Parse("7b4d7c3789b3581973c04087cb774c3c3576de2f", GitObjectIDType.SHA1));

        var index = repo.RevertCommit(commit, head);

        AssertIndex(index, E(100644, "f0f64c618e1646d2948a456ed7c4bcfad5536d68", 0, "goodmode"));
    }
}
