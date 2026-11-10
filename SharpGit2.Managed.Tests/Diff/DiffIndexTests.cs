using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Index;

using static SharpGit2.Managed.Tests.Diff.DiffHelpers;

namespace SharpGit2.Managed.Tests.Diff;

/// <summary>
/// Tests of index diffs. The options version checks don't apply.
/// </summary>
public class DiffIndexTests : SharpGit2RepositoryTestBase
{
    // The current HEAD and the start of the status repository
    private const string HeadCommit = "26a125ee1bf";
    private const string StartCommit = "0017bd4ab1ec3";

    public DiffIndexTests()
    {
        this.InitSandbox(nameof(DiffIndexTests), null, "status");
    }

    [Fact]
    public void Basic()
    {
        var repo = this.Repository!;
        var a = ResolveCommitToTree(repo, HeadCommit);
        var b = ResolveCommitToTree(repo, StartCommit);

        var options = new GitDiffOptions { ContextLines = 1, InterhunkLines = 1 };

        // git diff --name-status --cached 26a125ee1bf
        var diff = GitDiff.TreeToIndex(repo, a, null, options);
        var expects = ForEach(diff);
        AssertCounts(expects, 8, added: 3, deleted: 2, modified: 3);
        AssertLines(expects, 8, 11, 3, 6, 2);

        // git diff --name-status --cached 0017bd4ab1ec3
        diff = GitDiff.TreeToIndex(repo, b, null, options);
        expects = ForEach(diff);
        AssertCounts(expects, 12, added: 7, deleted: 2, modified: 3);
        AssertLines(expects, 12, 16, 3, 11, 2);
    }

    private DiffExpects DoConflictedDiff(GitDiffOptionFlags flags)
    {
        var repo = this.Repository!;
        var a = ResolveCommitToTree(repo, HeadCommit);

        var options = new GitDiffOptions { ContextLines = 1, InterhunkLines = 1, Flags = flags };

        var index = repo.Index;

        var ancestor = Entry("staged_changes", "d427e0b2e138501a3d15cc376077a3631e15bd46");
        var ours = Entry("staged_changes", "ee3fa1b8c00aff7fe02065fdb50864bb0d932ccf");
        var theirs = Entry("staged_changes", "2bd0a343aeef7a2cf0d158478966a6e587ff3863");

        index.AddConflict(ancestor, ours, theirs);

        return ForEach(GitDiff.TreeToIndex(repo, a, index, options));
    }

    private static GitIndexEntry Entry(string path, string id) => new()
    {
        Path = path,
        Mode = (uint)GitFileMode.Blob,
        Id = GitObjectID.Parse(id, GitObjectIDType.SHA1)
    };

    [Fact]
    public void ReportsConflicts()
    {
        var expects = this.DoConflictedDiff(0);

        AssertCounts(expects, 8, added: 3, deleted: 2, modified: 2, conflicted: 1);
        AssertLines(expects, 7, 9, 2, 5, 2);
    }

    [Fact]
    public void ReportsConflictsWhenReversed()
    {
        var expects = this.DoConflictedDiff(GitDiffOptionFlags.Reverse);

        AssertCounts(expects, 8, added: 2, deleted: 3, modified: 2, conflicted: 1);
        AssertLines(expects, 7, 9, 2, 2, 5);
    }

    [Fact]
    public void NotInHeadConflicted()
    {
        var repo = this.Repository!;
        var a = ResolveCommitToTree(repo, HeadCommit);

        var index = repo.Index;
        index.ReadTree(a);

        index.AddConflict(null, null, Entry("file_not_in_head", "2bd0a343aeef7a2cf0d158478966a6e587ff3863"));

        var diff = GitDiff.TreeToIndex(repo, a, index);

        var delta = Assert.Single(diff);
        Assert.Equal(GitDeltaType.Conflicted, delta.Status);
    }

    [Fact]
    public void ToIndex()
    {
        var repo = this.Repository!;

        var oldIndex = new GitIndex(GitObjectIDType.SHA1);
        oldIndex.ReadTree(ResolveCommitToTree(repo, HeadCommit));

        var diff = GitDiff.IndexToIndex(repo, oldIndex, repo.Index);

        AssertCounts(ForEach(diff), 8, added: 3, deleted: 2, modified: 3);
    }
}
