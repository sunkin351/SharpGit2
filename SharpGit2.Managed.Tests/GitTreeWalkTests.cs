using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests;

public class GitTreeWalkTests : SharpGit2RepositoryTestBase
{
    private readonly GitTree tree;

    // Layout:
    //   a.txt
    //   dir/
    //     b.txt
    //     sub/
    //       c.txt
    //   z.txt
    public GitTreeWalkTests()
    {
        this.InitSandbox(nameof(GitTreeWalkTests), null, "testrepo.git");

        var repo = this.Repository!;
        var blob = repo.ObjectDatabase.Write("content"u8, GitObjectType.Blob);

        var sub = new GitTree.Builder(repo);
        sub.Insert("c.txt", in blob, GitFileMode.Blob);
        var subId = sub.Write();

        var dir = new GitTree.Builder(repo);
        dir.Insert("b.txt", in blob, GitFileMode.Blob);
        dir.Insert("sub", in subId, GitFileMode.Tree);
        var dirId = dir.Write();

        var root = new GitTree.Builder(repo);
        root.Insert("a.txt", in blob, GitFileMode.Blob);
        root.Insert("dir", in dirId, GitFileMode.Tree);
        root.Insert("z.txt", in blob, GitFileMode.Blob);
        var rootId = root.Write();

        this.tree = repo.Objects.LookupTree(in rootId);
    }

    private List<string> Walk(GitTreeWalkMode mode, Func<string, string, int>? decide = null)
    {
        var visited = new List<string>();

        this.tree.Walk(mode, (path, entry) =>
        {
            visited.Add(path + "|" + entry.FileName);
            return decide?.Invoke(path, entry.FileName) ?? 0;
        });

        return visited;
    }

    [Fact(DisplayName = "Tree walk: pre-order visits trees before their contents, with native-style paths")]
    public void PreOrder()
    {
        Assert.Equal(
            ["|a.txt", "|dir", "dir/|b.txt", "dir/|sub", "dir/sub/|c.txt", "|z.txt"],
            this.Walk(GitTreeWalkMode.Pre));
    }

    [Fact(DisplayName = "Tree walk: post-order visits trees after their contents")]
    public void PostOrder()
    {
        Assert.Equal(
            ["|a.txt", "dir/|b.txt", "dir/sub/|c.txt", "dir/|sub", "|dir", "|z.txt"],
            this.Walk(GitTreeWalkMode.Post));
    }

    [Fact(DisplayName = "Tree walk: a negative result in a nested subtree stops the whole pre-order walk")]
    public void PreOrderStopsEverywhere()
    {
        Assert.Equal(
            ["|a.txt", "|dir", "dir/|b.txt", "dir/|sub", "dir/sub/|c.txt"],
            this.Walk(GitTreeWalkMode.Pre, (_, name) => name == "c.txt" ? -1 : 0));
    }

    [Fact(DisplayName = "Tree walk: a negative result in a nested subtree stops the whole post-order walk")]
    public void PostOrderStopsEverywhere()
    {
        Assert.Equal(
            ["|a.txt", "dir/|b.txt", "dir/sub/|c.txt"],
            this.Walk(GitTreeWalkMode.Post, (_, name) => name == "c.txt" ? -1 : 0));
    }

    [Fact(DisplayName = "Tree walk: a positive result in pre-order skips a tree and its contents")]
    public void PreOrderSkip()
    {
        Assert.Equal(
            ["|a.txt", "|dir", "|z.txt"],
            this.Walk(GitTreeWalkMode.Pre, (_, name) => name == "dir" ? 1 : 0));
    }

    [Fact(DisplayName = "Tree walk: positive results are ignored in post-order")]
    public void PostOrderIgnoresPositive()
    {
        Assert.Equal(
            ["|a.txt", "dir/|b.txt", "dir/sub/|c.txt", "dir/|sub", "|dir", "|z.txt"],
            this.Walk(GitTreeWalkMode.Post, (_, _) => 1));
    }

    [Fact(DisplayName = "Tree walk: invalid arguments are rejected")]
    public void InvalidArguments()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => this.tree.Walk((GitTreeWalkMode)42, (_, _) => 0));
        Assert.Throws<ArgumentNullException>(() => this.tree.Walk(GitTreeWalkMode.Pre, null!));
    }
}
