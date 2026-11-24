using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests;

public class GitTreeUpdateTests : SharpGit2RepositoryTestBase
{
    private readonly GitObjectID blobA;
    private readonly GitObjectID blobB;
    private readonly GitTree baseline;

    // Layout:
    //   a.txt
    //   dir/
    //     b.txt
    //     sub/
    //       c.txt
    //   z.txt
    public GitTreeUpdateTests()
    {
        this.InitSandbox(nameof(GitTreeUpdateTests), null, "testrepo.git");

        var repo = this.Repository!;
        this.blobA = repo.ObjectDatabase.Write("content a"u8, GitObjectType.Blob);
        this.blobB = repo.ObjectDatabase.Write("content b"u8, GitObjectType.Blob);

        var sub = new GitTree.Builder(repo);
        sub.Insert("c.txt", in this.blobA, GitFileMode.Blob);
        var subId = sub.Write();

        var dir = new GitTree.Builder(repo);
        dir.Insert("b.txt", in this.blobA, GitFileMode.Blob);
        dir.Insert("sub", in subId, GitFileMode.Tree);
        var dirId = dir.Write();

        var root = new GitTree.Builder(repo);
        root.Insert("a.txt", in this.blobA, GitFileMode.Blob);
        root.Insert("dir", in dirId, GitFileMode.Tree);
        root.Insert("z.txt", in this.blobA, GitFileMode.Blob);
        var rootId = root.Write();

        this.baseline = repo.Objects.LookupTree(in rootId);
    }

    private static GitTreeUpdate Upsert(string path, in GitObjectID id, GitFileMode mode = GitFileMode.Blob)
    {
        return new GitTreeUpdate { Action = GitTreeUpdateAction.InsertOrUpdate, Path = path, Id = id, FileMode = mode };
    }

    private static GitTreeUpdate Remove(string path)
    {
        return new GitTreeUpdate { Action = GitTreeUpdateAction.Remove, Path = path };
    }

    private GitTree Update(GitTree? from, params ReadOnlySpan<GitTreeUpdate> updates)
    {
        var id = GitTree.CreateUpdated(this.Repository!, from, updates);
        return this.Repository!.Objects.LookupTree(in id);
    }

    private static List<string> Paths(GitTree tree)
    {
        var paths = new List<string>();
        tree.Walk(GitTreeWalkMode.Pre, (path, entry) =>
        {
            paths.Add(path + entry.FileName);
            return 0;
        });
        return paths;
    }

    [Fact(DisplayName = "Tree update: no updates reproduces the baseline")]
    public void NoUpdates()
    {
        var result = this.Update(this.baseline);

        Assert.True(GitObjectID.Equals(in this.baseline.Oid, in result.Oid));
    }

    [Fact(DisplayName = "Tree update: inserting a file at the root")]
    public void InsertAtRoot()
    {
        var result = this.Update(this.baseline, Upsert("new.txt", in this.blobB));

        Assert.Equal(["a.txt", "dir", "dir/b.txt", "dir/sub", "dir/sub/c.txt", "new.txt", "z.txt"], Paths(result));
        // Untouched subtrees are reused.
        Assert.True(GitObjectID.Equals(in this.baseline.GetByName("dir")!.Oid, in result.GetByName("dir")!.Oid));
    }

    [Fact(DisplayName = "Tree update: replacing a file in a nested directory")]
    public void ReplaceNested()
    {
        var result = this.Update(this.baseline, Upsert("dir/sub/c.txt", in this.blobB));

        Assert.Equal(Paths(this.baseline), Paths(result));
        Assert.True(GitObjectID.Equals(in this.blobB, in result.GetEntryByPath("dir/sub/c.txt").Oid));
        Assert.True(GitObjectID.Equals(in this.blobA, in result.GetEntryByPath("dir/b.txt").Oid));
        Assert.False(GitObjectID.Equals(in this.baseline.GetByName("dir")!.Oid, in result.GetByName("dir")!.Oid));
    }

    [Fact(DisplayName = "Tree update: inserting into directories that do not exist yet creates them")]
    public void InsertCreatesDirectories()
    {
        var result = this.Update(this.baseline, Upsert("newdir/deep/f.txt", in this.blobB));

        Assert.Contains("newdir/deep/f.txt", Paths(result));
        Assert.True(GitObjectID.Equals(in this.blobB, in result.GetEntryByPath("newdir/deep/f.txt").Oid));
    }

    [Fact(DisplayName = "Tree update: building from a null baseline")]
    public void NullBaseline()
    {
        var result = this.Update(null, Upsert("x/y.txt", in this.blobA), Upsert("top.txt", in this.blobB));

        Assert.Equal(["top.txt", "x", "x/y.txt"], Paths(result));
    }

    [Fact(DisplayName = "Tree update: removing a file")]
    public void RemoveFile()
    {
        var result = this.Update(this.baseline, Remove("dir/b.txt"));

        Assert.Equal(["a.txt", "dir", "dir/sub", "dir/sub/c.txt", "z.txt"], Paths(result));
    }

    [Fact(DisplayName = "Tree update: removing the last file in a directory prunes the directory")]
    public void RemovePrunesEmptyDirectories()
    {
        var result = this.Update(this.baseline, Remove("dir/sub/c.txt"));

        Assert.Equal(["a.txt", "dir", "dir/b.txt", "z.txt"], Paths(result));
    }

    [Fact(DisplayName = "Tree update: several updates in any order are applied together")]
    public void MultipleUpdatesUnordered()
    {
        var result = this.Update(
            this.baseline,
            Upsert("z.txt", in this.blobB),
            Remove("dir/b.txt"),
            Upsert("dir/sub/d.txt", in this.blobB),
            Upsert("a/new.txt", in this.blobB),
            Remove("a.txt"));

        Assert.Equal(["a", "a/new.txt", "dir", "dir/sub", "dir/sub/c.txt", "dir/sub/d.txt", "z.txt"], Paths(result));
        Assert.True(GitObjectID.Equals(in this.blobB, in result.GetByName("z.txt")!.Oid));
    }

    [Fact(DisplayName = "Tree update: removing something that is not in the tree fails")]
    public void RemoveMissingFails()
    {
        Assert.Throws<GitTreeException>(() => this.Update(this.baseline, Remove("nope.txt")));
        Assert.Throws<GitTreeException>(() => this.Update(this.baseline, Remove("dir/nope.txt")));
        Assert.Throws<GitTreeException>(() => this.Update(this.baseline, Remove("nodir/nope.txt")));
    }

    [Fact(DisplayName = "Tree update: using a file as a directory is a D/F conflict")]
    public void FileAsDirectoryConflicts()
    {
        Assert.Throws<GitTreeException>(() => this.Update(this.baseline, Upsert("a.txt/x", in this.blobB)));
    }

    [Fact(DisplayName = "Tree update: replacing a directory with a file (or the reverse) is rejected")]
    public void ReplacingAcrossTypesIsRejected()
    {
        Assert.Throws<GitTreeException>(() => this.Update(this.baseline, Upsert("dir", in this.blobB)));

        var subTreeId = this.baseline.GetEntryByPath("dir/sub").Oid;
        Assert.Throws<GitTreeException>(() => this.Update(this.baseline, Upsert("a.txt", in subTreeId, GitFileMode.Tree)));
    }

    [Fact(DisplayName = "Tree update: the same path twice is rejected")]
    public void DuplicatePathsAreRejected()
    {
        Assert.Throws<GitTreeException>(
            () => this.Update(this.baseline, Upsert("a.txt", in this.blobB), Remove("a.txt")));
    }

    [Fact(DisplayName = "Tree update: an empty path is rejected")]
    public void EmptyPathIsRejected()
    {
        Assert.Throws<ArgumentException>(() => this.Update(this.baseline, Upsert("", in this.blobB)));
    }
}
