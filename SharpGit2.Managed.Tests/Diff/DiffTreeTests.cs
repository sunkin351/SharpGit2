using SharpGit2.Managed.Tree;

using static SharpGit2.Managed.Tests.Diff.DiffHelpers;

namespace SharpGit2.Managed.Tests.Diff;

/// <summary>
/// Tests of tree diffs (the deltas; the hunks and lines come with patches). The options version checks
/// don't apply.
/// </summary>
public class DiffTreeTests : SharpGit2RepositoryTestBase
{
    private GitRepository Sandbox(string fixture)
    {
        this.InitSandbox(nameof(DiffTreeTests), null, fixture);
        return this.Repository;
    }

    [Fact]
    public void Basic()
    {
        // A couple of commits from the history of the attr repository
        var repo = this.Sandbox("attr");

        var a = ResolveCommitToTree(repo, "605812a");
        var b = ResolveCommitToTree(repo, "370fe9ec22");
        var c = ResolveCommitToTree(repo, "f5b0af1fb4f5c");

        var options = new GitDiffOptions { ContextLines = 1, InterhunkLines = 1 };

        var diff = GitDiff.TreeToTree(repo, a, b, options);
        AssertCounts(CountFiles(diff), 5, added: 2, deleted: 1, modified: 2);

        diff = GitDiff.TreeToTree(repo, c, b, options);
        AssertCounts(CountFiles(diff), 2, modified: 2);
    }

    public static TheoryData<int, GitDiffOptionFlags, int, int, int, int> OptionsData => new()
    {
        // a vs b tests
        { 0, GitDiffOptionFlags.Normal, 5, 3, 0, 2 },
        { 0, GitDiffOptionFlags.Reverse, 5, 0, 3, 2 },
        { 0, GitDiffOptionFlags.ForceText, 5, 3, 0, 2 },

        // c vs d tests
        { 1, GitDiffOptionFlags.Normal, 1, 0, 0, 1 },
        { 1, GitDiffOptionFlags.IgnoreWhitespace, 1, 0, 0, 1 },
        { 1, GitDiffOptionFlags.IgnoreWhitespaceChange, 1, 0, 0, 1 },
        { 1, GitDiffOptionFlags.IgnoreWhitespaceEOL, 1, 0, 0, 1 },
        { 1, GitDiffOptionFlags.IgnoreWhitespace | GitDiffOptionFlags.Reverse, 1, 0, 0, 1 }
    };

    [Theory]
    [MemberData(nameof(OptionsData))]
    public void Options(int abOrCd, GitDiffOptionFlags flags, int files, int added, int deleted, int modified)
    {
        var repo = this.Sandbox("attr");

        var a = ResolveCommitToTree(repo, "6bab5c79cd5140d0");
        var b = ResolveCommitToTree(repo, "605812ab7fe421fdd");
        var c = ResolveCommitToTree(repo, "f5b0af1fb4f5");
        var d = ResolveCommitToTree(repo, "a97cc019851");

        var options = new GitDiffOptions { Flags = flags, ContextLines = 3, InterhunkLines = 1 };

        var diff = abOrCd == 0
            ? GitDiff.TreeToTree(repo, a, b, options)
            : GitDiff.TreeToTree(repo, c, d, options);

        AssertCounts(CountFiles(diff), files, added: added, deleted: deleted, modified: modified);
    }

    [Fact]
    public void Bare()
    {
        var repo = this.Sandbox("testrepo.git");

        var a = ResolveCommitToTree(repo, "8496071c1b46c85");
        var b = ResolveCommitToTree(repo, "be3563ae3f79");

        var diff = GitDiff.TreeToTree(repo, a, b, new GitDiffOptions { ContextLines = 1, InterhunkLines = 1 });

        AssertCounts(CountFiles(diff), 3, added: 2, modified: 1);
    }

    [Fact]
    public void Merge()
    {
        var repo = this.Sandbox("attr");

        var a = ResolveCommitToTree(repo, "605812a");
        var b = ResolveCommitToTree(repo, "370fe9ec22");
        var c = ResolveCommitToTree(repo, "f5b0af1fb4f5c");

        var diff1 = GitDiff.TreeToTree(repo, a, b);
        var diff2 = GitDiff.TreeToTree(repo, c, b);

        diff1.Merge(diff2);

        AssertCounts(CountFiles(diff1), 6, added: 2, deleted: 1, modified: 3);
    }

    [Fact]
    public void LargerHunks()
    {
        var repo = this.Sandbox("diff");

        var a = ResolveCommitToTree(repo, "d70d245ed97ed2aa596dd1af6536e4bfdb047b69");
        var b = ResolveCommitToTree(repo, "7a9e0b02e63179929fed24f0a3e0f19168114d10");

        var diff = GitDiff.TreeToTree(repo, a, b, new GitDiffOptions { ContextLines = 1, InterhunkLines = 0 });

        Assert.Equal(2, diff.Count);
        Assert.Throws<ArgumentOutOfRangeException>(() => diff[2]);
    }

    private DiffExpects ProcessTreeToTreeDiffing(string oldCommit, string newCommit, GitDiffOptions? options = null)
    {
        var repo = this.Sandbox("unsymlinked.git");

        var a = ResolveCommitToTree(repo, oldCommit);
        var b = ResolveCommitToTree(repo, newCommit);

        return CountFiles(GitDiff.TreeToTree(repo, a, b, options ?? new GitDiffOptions()));
    }

    [Fact]
    public void SymlinkBlobModeChangedToRegularFile()
    {
        // git diff 7fccd7..806999: include/Nu/Nu.h deleted (a link) and added (a file), objc/Nu.h deleted
        var expects = this.ProcessTreeToTreeDiffing("7fccd7", "806999");

        AssertCounts(expects, 3, added: 1, deleted: 2);
    }

    [Fact]
    public void SymlinkBlobModeChangedToRegularFileAsTypeChange()
    {
        var expects = this.ProcessTreeToTreeDiffing(
            "7fccd7",
            "a8595c",
            new GitDiffOptions { Flags = GitDiffOptionFlags.IncludeTypeChange });

        AssertCounts(expects, 2, deleted: 1, typeChange: 1);
    }

    [Fact]
    public void RegularBlobModeChangedToExecutableFile()
    {
        // git diff 806999..a8595c: include/Nu/Nu.h old mode 100644, new mode 100755
        var expects = this.ProcessTreeToTreeDiffing("806999", "a8595c");

        AssertCounts(expects, 1, modified: 1);
    }

    [Fact]
    public void Issue1397()
    {
        // This test shows that it isn't needed
        var repo = this.Sandbox("issue_1397");

        repo.Config.Set("core.autocrlf", true);

        var a = ResolveCommitToTree(repo, "8a7ef04");
        var b = ResolveCommitToTree(repo, "7f483a7");

        AssertCounts(CountFiles(GitDiff.TreeToTree(repo, a, b)), 1, modified: 1);
    }

    [Fact]
    public void DiffConfigs()
    {
        var repo = this.Sandbox("diff");

        var a = ResolveCommitToTree(repo, "d70d245e");
        var b = ResolveCommitToTree(repo, "7a9e0b02");

        var diff = GitDiff.TreeToTree(repo, a, b);
        AssertCounts(CountFiles(diff), 2, modified: 2);
        Assert.Equal(3, diff.Options.ContextLines);
        Assert.Equal("a/", diff.Options.OldPrefix);
        Assert.Equal("b/", diff.Options.NewPrefix);

        repo.Config.Set("diff.context", 1);

        diff = GitDiff.TreeToTree(repo, a, b);
        AssertCounts(CountFiles(diff), 2, modified: 2);
        Assert.Equal(1, diff.Options.ContextLines);

        repo.Config.Set("diff.context", 0);
        repo.Config.Set("diff.noprefix", true);

        diff = GitDiff.TreeToTree(repo, a, b);
        AssertCounts(CountFiles(diff), 2, modified: 2);
        Assert.Equal(0, diff.Options.ContextLines);
        Assert.Equal("", diff.Options.OldPrefix);
        Assert.Equal("", diff.Options.NewPrefix);

        // Explicit options don't read diff.context
        diff = GitDiff.TreeToTree(repo, a, b, new GitDiffOptions());
        Assert.Equal(3, diff.Options.ContextLines);
    }

    [Fact]
    public void MnemonicPrefix()
    {
        var repo = this.Sandbox("diff");

        var a = ResolveCommitToTree(repo, "d70d245e");
        var b = ResolveCommitToTree(repo, "7a9e0b02");

        repo.Config.Set("diff.mnemonicprefix", true);

        var diff = GitDiff.TreeToTree(repo, a, b);
        Assert.Equal("c/", diff.Options.OldPrefix);
        Assert.Equal("c/", diff.Options.NewPrefix);

        // Explicit prefixes win, and get a trailing '/'
        diff = GitDiff.TreeToTree(repo, a, b, new GitDiffOptions { OldPrefix = "old", NewPrefix = "new/" });
        Assert.Equal("old/", diff.Options.OldPrefix);
        Assert.Equal("new/", diff.Options.NewPrefix);

        // Reversed diffs swap them
        diff = GitDiff.TreeToTree(repo, a, b, new GitDiffOptions { OldPrefix = "old", NewPrefix = "new", Flags = GitDiffOptionFlags.Reverse });
        Assert.Equal("new/", diff.Options.OldPrefix);
        Assert.Equal("old/", diff.Options.NewPrefix);
    }

    [Fact]
    public void DiffTreeWithEmptyDirEntrySucceeds()
    {
        var repo = this.Sandbox("empty_standard_repo");

        var blob = repo.CreateBlob("This is a blob\n"u8);

        var builder = new GitTree.Builder(repo);
        var emptyTree = builder.Write();
        builder.Insert("empty_tree", in emptyTree, GitFileMode.Tree);
        builder.Insert("blob", in blob, GitFileMode.Blob);
        var invalidTree = builder.Write();

        var a = repo.Objects.LookupTree(in emptyTree);
        var b = repo.Objects.LookupTree(in invalidTree);

        var diff = GitDiff.TreeToTree(repo, a, b);

        AssertCounts(CountFiles(diff), 1, added: 1);

        Assert.Single(diff);
        Assert.Equal("blob", diff[0].NewFile.Path);
        Assert.Equal(GitDeltaType.Added, diff[0].Status);
        Assert.Equal(blob, diff[0].NewFile.Id);
    }

    [Fact]
    public void DeltaFields()
    {
        var repo = this.Sandbox("testrepo.git");

        var a = ResolveCommitToTree(repo, "8496071c1b46c85");
        var b = ResolveCommitToTree(repo, "be3563ae3f79");

        var diff = GitDiff.TreeToTree(repo, a, b);

        foreach (var delta in diff)
        {
            Assert.Equal(delta.OldFile.Path, delta.NewFile.Path);
            Assert.Equal(GitObjectID.SHA1HexSize, delta.Status == GitDeltaType.Added ? delta.NewFile.IdAbbreviation : delta.OldFile.IdAbbreviation);

            switch (delta.Status)
            {
                case GitDeltaType.Added:
                    Assert.Equal(1, delta.FileCount);
                    Assert.True(delta.OldFile.Id.IsZero);
                    Assert.Equal(GitDiffFlags.ValidID, delta.OldFile.Flags);
                    Assert.Equal(GitDiffFlags.ValidID | GitDiffFlags.Exists, delta.NewFile.Flags & ~GitDiffFlags.ValidSize);
                    Assert.Equal(GitFileMode.Blob, delta.NewFile.Mode);
                    break;
                case GitDeltaType.Modified:
                    Assert.Equal(2, delta.FileCount);
                    Assert.NotEqual(delta.OldFile.Id, delta.NewFile.Id);
                    Assert.Equal(GitDiffFlags.ValidID | GitDiffFlags.Exists, delta.OldFile.Flags & ~GitDiffFlags.ValidSize);
                    Assert.Equal(GitDiffFlags.ValidID | GitDiffFlags.Exists, delta.NewFile.Flags & ~GitDiffFlags.ValidSize);
                    break;
                default:
                    Assert.Fail($"unexpected {delta}");
                    break;
            }
        }

        // The deltas are sorted by path
        Assert.Equal(diff.Select(d => d.NewFile.Path).Order(StringComparer.Ordinal), diff.Select(d => d.NewFile.Path));
    }

    [Fact]
    public void NullTreesAreEmpty()
    {
        var repo = this.Sandbox("testrepo.git");

        var a = ResolveCommitToTree(repo, "8496071c1b46c85");

        Assert.Empty(GitDiff.TreeToTree(repo, null, null));

        var added = GitDiff.TreeToTree(repo, null, a);
        Assert.All(added, d => Assert.Equal(GitDeltaType.Added, d.Status));

        var deleted = GitDiff.TreeToTree(repo, a, null);
        Assert.All(deleted, d => Assert.Equal(GitDeltaType.Deleted, d.Status));
        Assert.Equal(added.Count, deleted.Count);
        Assert.Equal(added.Count, added.CountOf(GitDeltaType.Added));
    }

    [Fact]
    public void MergeRejectsConflictingOptions()
    {
        var repo = this.Sandbox("testrepo.git");

        var a = ResolveCommitToTree(repo, "8496071c1b46c85");
        var b = ResolveCommitToTree(repo, "be3563ae3f79");

        var diff1 = GitDiff.TreeToTree(repo, a, b);
        var diff2 = GitDiff.TreeToTree(repo, a, b, new GitDiffOptions { Flags = GitDiffOptionFlags.Reverse });

        Assert.Throws<ArgumentException>(() => diff1.Merge(diff2));
    }

    [Fact]
    public void Pathspec()
    {
        var repo = this.Sandbox("attr");

        var a = ResolveCommitToTree(repo, "605812a");
        var b = ResolveCommitToTree(repo, "370fe9ec22");

        var all = GitDiff.TreeToTree(repo, a, b);
        string first = all[0].NewFile.Path;

        var one = GitDiff.TreeToTree(repo, a, b, new GitDiffOptions { Pathspec = [first] });
        Assert.Equal(first, Assert.Single(one).NewFile.Path);

        var literal = GitDiff.TreeToTree(repo, a, b, new GitDiffOptions { Pathspec = [first], Flags = GitDiffOptionFlags.DisablePathSpecMatch });
        Assert.Equal(first, Assert.Single(literal).NewFile.Path);

        var none = GitDiff.TreeToTree(repo, a, b, new GitDiffOptions { Pathspec = ["does-not-exist*"] });
        Assert.Empty(none);
    }
}
