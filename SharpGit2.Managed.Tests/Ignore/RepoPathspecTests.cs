using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests.Ignore;

/// <summary>
/// Tests of pathspec matching in a repository.
/// </summary>
public class RepoPathspecTests : SharpGit2RepositoryTestBase
{
    private static readonly string[] Str0 = ["*_file", "new_file", "garbage"];
    private static readonly string[] Str1 = ["*_FILE", "NEW_FILE", "GARBAGE"];
    private static readonly string[] Str2 = ["staged_*"];
    private static readonly string[] Str3 = ["!subdir", "*_file", "new_file"];
    private static readonly string[] Str4 = ["*"];
    private static readonly string[] Str5 = ["S*"];

    public RepoPathspecTests()
    {
        this.InitSandbox(nameof(RepoPathspecTests), null, "status");
    }

    private GitRepository Repo => this.Repository!;

    [Fact]
    public void WorkDir0()
    {
        var ps = new GitPathspec(Str0);

        var m = ps.MatchWorkDir(this.Repo);
        Assert.Equal(10, m.Entries.Count);
        Assert.Empty(m.Failures);

        m = ps.MatchWorkDir(this.Repo, GitPathspecFlags.FindFailures);
        Assert.Equal(10, m.Entries.Count);
        Assert.Equal(["garbage"], m.Failures);

        m = ps.MatchWorkDir(this.Repo, GitPathspecFlags.FindFailures | GitPathspecFlags.FailuresOnly);
        Assert.Empty(m.Entries);
        Assert.Single(m.Failures);
    }

    [Fact]
    public void WorkDir1()
    {
        var ps = new GitPathspec(Str1);

        Assert.Equal(10, ps.MatchWorkDir(this.Repo, GitPathspecFlags.IgnoreCase).Entries.Count);
        Assert.Empty(ps.MatchWorkDir(this.Repo, GitPathspecFlags.UseCase).Entries);

        Assert.Throws<GitInvalidPathspecException>(() => ps.MatchWorkDir(this.Repo, GitPathspecFlags.UseCase | GitPathspecFlags.NoMatchError));

        var m = ps.MatchWorkDir(this.Repo, GitPathspecFlags.IgnoreCase | GitPathspecFlags.FindFailures);
        Assert.Equal(10, m.Entries.Count);
        Assert.Single(m.Failures);

        m = ps.MatchWorkDir(this.Repo, GitPathspecFlags.UseCase | GitPathspecFlags.FindFailures);
        Assert.Empty(m.Entries);
        Assert.Equal(3, m.Failures.Count);
    }

    [Fact]
    public void WorkDir2()
    {
        var ps = new GitPathspec(Str2);

        Assert.Equal(5, ps.MatchWorkDir(this.Repo).Entries.Count);

        var m = ps.MatchWorkDir(this.Repo, GitPathspecFlags.FindFailures);
        Assert.Equal(5, m.Entries.Count);
        Assert.Empty(m.Failures);

        Assert.Throws<GitInvalidPathspecException>(() => ps.MatchWorkDir(this.Repo, GitPathspecFlags.NoGlob | GitPathspecFlags.NoMatchError));

        m = ps.MatchWorkDir(this.Repo, GitPathspecFlags.NoGlob | GitPathspecFlags.FindFailures);
        Assert.Empty(m.Entries);
        Assert.Single(m.Failures);
    }

    [Fact]
    public void WorkDir3()
    {
        var ps = new GitPathspec(Str3);

        Assert.Equal(7, ps.MatchWorkDir(this.Repo).Entries.Count);

        var m = ps.MatchWorkDir(this.Repo, GitPathspecFlags.FindFailures);
        Assert.Empty(m.Failures);
        Assert.Equal(
            ["current_file", "modified_file", "new_file", "staged_changes_modified_file", "staged_delete_modified_file", "staged_new_file", "staged_new_file_modified_file"],
            m.Entries);
    }

    [Fact]
    public void WorkDir4()
    {
        var m = new GitPathspec(Str4).MatchWorkDir(this.Repo);

        Assert.Equal(13, m.Entries.Count);
        Assert.Equal("这", m.Entries[12]);
    }

    [Fact]
    public void Index0()
    {
        var ps = new GitPathspec(Str0);
        var index = this.Repo.Index;

        var m = ps.MatchIndex(index);
        Assert.Empty(m.Failures);
        Assert.Equal(
            [
                "current_file", "modified_file", "staged_changes_modified_file", "staged_new_file",
                "staged_new_file_deleted_file", "staged_new_file_modified_file", "subdir/current_file",
                "subdir/deleted_file", "subdir/modified_file"
            ],
            m.Entries);

        m = ps.MatchIndex(index, GitPathspecFlags.FindFailures);
        Assert.Equal(9, m.Entries.Count);
        Assert.Equal(["new_file", "garbage"], m.Failures);
    }

    private GitTree Tree(string spec) => (GitTree)this.Repo.RevParseSingle(spec)!;

    [Fact]
    public void Tree0()
    {
        var ps = new GitPathspec(Str0);

        var m = ps.MatchTree(this.Tree("HEAD~2^{tree}"), GitPathspecFlags.FindFailures);
        Assert.Equal(["current_file", "modified_file", "staged_changes_modified_file", "staged_delete_modified_file"], m.Entries);
        Assert.Equal(["new_file", "garbage"], m.Failures);

        m = ps.MatchTree(this.Tree("HEAD^{tree}"), GitPathspecFlags.FindFailures);
        Assert.Equal(
            [
                "current_file", "modified_file", "staged_changes_modified_file", "staged_delete_modified_file",
                "subdir/current_file", "subdir/deleted_file", "subdir/modified_file"
            ],
            m.Entries);
        Assert.Equal(["new_file", "garbage"], m.Failures);
    }

    [Fact]
    public void Tree5()
    {
        var ps = new GitPathspec(Str5);

        var m = ps.MatchTree(this.Tree("HEAD~2^{tree}"), GitPathspecFlags.UseCase | GitPathspecFlags.FindFailures);
        Assert.Empty(m.Entries);
        Assert.Single(m.Failures);

        m = ps.MatchTree(this.Tree("HEAD~2^{tree}"), GitPathspecFlags.IgnoreCase | GitPathspecFlags.FindFailures);
        Assert.Equal(5, m.Entries.Count);
        Assert.Equal("staged_changes", m.Entries[0]);
        Assert.Equal("staged_delete_modified_file", m.Entries[4]);
        Assert.Empty(m.Failures);

        m = ps.MatchTree(this.Tree("HEAD^{tree}"), GitPathspecFlags.IgnoreCase | GitPathspecFlags.FindFailures);
        Assert.Equal(9, m.Entries.Count);
        Assert.Equal("staged_changes", m.Entries[0]);
        Assert.Equal("subdir.txt", m.Entries[5]);
        Assert.Equal("subdir/current_file", m.Entries[6]);
        Assert.Empty(m.Failures);
    }

    [Fact]
    public void InMemory()
    {
        var ps = new GitPathspec("one", "two*", "!three*", "*four");

        Assert.True(ps.MatchesPath("one"));
        Assert.False(ps.MatchesPath("ONE"));
        Assert.True(ps.MatchesPath("ONE", GitPathspecFlags.IgnoreCase));
        Assert.True(ps.MatchesPath("two"));
        Assert.True(ps.MatchesPath("two.txt"));
        Assert.False(ps.MatchesPath("three.txt"));
        Assert.True(ps.MatchesPath("anything.four"));
        Assert.False(ps.MatchesPath("three.four"));
        Assert.False(ps.MatchesPath("nomatch"));
        Assert.False(ps.MatchesPath("two", GitPathspecFlags.NoGlob));
        Assert.True(ps.MatchesPath("two*", GitPathspecFlags.NoGlob));
        Assert.False(ps.MatchesPath("anyfour", GitPathspecFlags.NoGlob));
        Assert.True(ps.MatchesPath("*four", GitPathspecFlags.NoGlob));
    }

    [Fact]
    public void StarStar()
    {
        var ps = new GitPathspec("**/foo", "**/bar/baz");

        // "**" "/foo" does *not* match a top-level "foo"
        Assert.False(ps.MatchesPath("foo"));
        Assert.False(ps.MatchesPath("fooz"));
        Assert.False(ps.MatchesPath("bar"));

        Assert.True(ps.MatchesPath("asdf/foo"));
        Assert.False(ps.MatchesPath("asdf/fooz"));
        Assert.True(ps.MatchesPath("a/b/c/foo"));
        Assert.False(ps.MatchesPath("a/b/c/fooz"));

        Assert.True(ps.MatchesPath("bar/foo"));
        Assert.False(ps.MatchesPath("bar/baz"));
        Assert.False(ps.MatchesPath("bar/foo/baz"));

        Assert.False(ps.MatchesPath("asdf/foo", GitPathspecFlags.NoGlob));
        Assert.False(ps.MatchesPath("a/b/c/foo", GitPathspecFlags.NoGlob));
        Assert.False(ps.MatchesPath("bar/foo", GitPathspecFlags.NoGlob));
        Assert.False(ps.MatchesPath("bar/baz", GitPathspecFlags.NoGlob));
    }
}
