using System.Collections.Immutable;

using SharpGit2.Managed.Index;
using SharpGit2.Managed.Tests.Network.Http;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests.Index;

/// <summary>
/// Tests of the tree cache of the index.
/// </summary>
public class IndexCacheTests : SharpGit2RepositoryTestBase
{
    private const string TreeId = "45dd856fdd4d89b884c340ba0e047752d9b085d6";

    public IndexCacheTests()
    {
        this.InitSandbox(nameof(IndexCacheTests), null, "testrepo");
    }

    private static GitObjectID Id(string id) => GitObjectID.Parse(id, GitObjectIDType.SHA1);

    private GitTree LookupTree(string id) => this.Repository!.Objects.LookupTree(Id(id));

    [Fact]
    public void WriteExtensionAtRoot()
    {
        string indexFile = Path.Combine(this.SandboxPath, "index-tree");

        var index = GitIndex.Open(indexFile);
        Assert.Null(index.Tree);

        index.ReadTree(this.LookupTree(TreeId));
        Assert.NotNull(index.Tree);

        index.Write();

        index = GitIndex.Open(indexFile);
        Assert.NotNull(index.Tree);

        Assert.Equal(index.EntryCount, index.Tree.EntryCount);
        Assert.Empty(index.Tree.Children);
        Assert.Equal(Id(TreeId), index.Tree.Oid);
    }

    [Fact]
    public void WriteExtensionInvalidatedRoot()
    {
        string indexFile = Path.Combine(this.SandboxPath, "index-tree-invalidated");

        var index = GitIndex.Open(indexFile);
        Assert.Null(index.Tree);

        index.ReadTree(this.LookupTree(TreeId));
        Assert.NotNull(index.Tree);

        var entry = new GitIndexEntry { Id = index[0].Id, Mode = (uint)GitFileMode.Blob, Path = "some-new-file.txt" };
        index.Add(in entry);

        Assert.Equal(-1, index.Tree.EntryCount);

        index.Write();

        index = GitIndex.Open(indexFile, GitObjectIDType.SHA1);
        Assert.NotNull(index.Tree);

        Assert.Equal(-1, index.Tree.EntryCount);
        Assert.Empty(index.Tree.Children);
        Assert.NotEqual(Id(TreeId), index.Tree.Oid);
    }

    [Fact]
    public void ReadTreeNoChildren()
    {
        var index = new GitIndex();
        Assert.Null(index.Tree);

        index.ReadTree(this.LookupTree(TreeId));

        Assert.NotNull(index.Tree);
        Assert.Equal(Id(TreeId), index.Tree.Oid);
        Assert.Empty(index.Tree.Children);
        Assert.Equal(index.EntryCount, index.Tree.EntryCount);

        var entry = new GitIndexEntry
        {
            Path = "new.txt",
            Mode = (uint)GitFileMode.Blob,
            Id = Id("d4bcc68acd4410bf836a39f20afb2c2ece09584e")
        };

        index.Add(in entry);
        Assert.Equal(-1, index.Tree.EntryCount);
    }

    [Fact]
    public void TwoLevels()
    {
        var index = this.Repository!.Index;
        index.Clear();

        var entry = new GitIndexEntry
        {
            Mode = (uint)GitFileMode.Blob,
            Id = Id("a8233120f6ad708f843d861ce2b7228ec4e3dec6"),
            Path = "top-level.txt"
        };

        index.Add(in entry);

        entry.Path = "subdir/file.txt";
        index.Add(in entry);

        // The read-tree fills the tree cache
        var treeId = index.WriteTree();
        index.ReadTree(this.Repository.Objects.LookupTree(in treeId));
        index.Write();

        // There are cache entries for "" and "subdir"
        Assert.NotNull(index.Tree);
        Assert.NotNull(index.Tree.Get("subdir"));

        index.Read(true);

        // Still there, since they were written out
        Assert.NotNull(index.Tree);
        Assert.NotNull(index.Tree.Get("subdir"));

        entry.Path = "top-level.txt";
        entry.Id = Id("3697d64be941a53d4ae8f6a271e4e3fa56b022cc");
        index.Add(in entry);

        // Write out the index after invalidating the root
        index.Write();
        index.Read(true);

        // The cache of the subtree is still valid, even if the root isn't
        Assert.NotNull(index.Tree);
        Assert.Equal(-1, index.Tree.EntryCount);
        Assert.Single(index.Tree.Children);

        var cache = index.Tree.Get("subdir");
        Assert.NotNull(cache);
        Assert.Equal(1, cache.EntryCount);
    }

    [Fact]
    public void ReadTreeChildren()
    {
        var index = this.Repository!.Index;
        index.Clear();
        Assert.Null(index.Tree);

        // Entries at different levels
        var entry = new GitIndexEntry
        {
            Path = "top-level",
            Mode = (uint)GitFileMode.Blob,
            Id = Id("ee3fa1b8c00aff7fe02065fdb50864bb0d932ccf")
        };

        GitOptions.OverrideForThread(new OptionOverrides { StrictInputValidation = false });
        try
        {
            index.Add(in entry);

            entry.Path = "subdir/some-file";
            index.Add(in entry);

            entry.Path = "subdir/even-deeper/some-file";
            index.Add(in entry);

            entry.Path = "subdir2/some-file";
            index.Add(in entry);

            var treeId = index.WriteTree();
            index.Clear();
            Assert.Null(index.Tree);

            index.ReadTree(this.Repository.Objects.LookupTree(in treeId));

            Assert.NotNull(index.Tree);
            Assert.Equal(2, index.Tree.Children.Length);

            // Override with another dummy id that differs slightly
            entry.Path = "subdir/some-file";
            index.Add(in entry);
        }
        finally
        {
            GitOptions.OverrideForThread(null);
        }

        Assert.Equal(-1, index.Tree.EntryCount);

        var cache = index.Tree.Get("subdir");
        Assert.NotNull(cache);
        Assert.Equal(-1, cache.EntryCount);

        cache = index.Tree.Get("subdir/even-deeper");
        Assert.NotNull(cache);
        Assert.Equal(1, cache.EntryCount);

        cache = index.Tree.Get("subdir2");
        Assert.NotNull(cache);
        Assert.Equal(1, cache.EntryCount);
    }

    [Fact]
    public void InvalidatingAFileOnlyInvalidatesItsDirectories()
    {
        // A tree named like the file (a directory replaced by a file) keeps its cache
        var cache = new GitTreeCache("", GitObjectIDType.SHA1)
        {
            Children = [new GitTreeCache("a", GitObjectIDType.SHA1) { Children = [new GitTreeCache("b", GitObjectIDType.SHA1)] }]
        };

        cache.InvalidatePath("a/b");

        Assert.Equal(-1, cache.EntryCount);
        Assert.Equal(-1, cache.Children[0].EntryCount);
        Assert.Equal(0, cache.Children[0].Children[0].EntryCount);
    }

    private sealed class OptionOverrides : GitOptions.IOverride
    {
        public bool? StrictInputValidation { get; set; }
    }
}

/// <summary>
/// Tests of reading trees into the index, plus more checks of reading and writing trees.
/// </summary>
public class IndexReadTreeTests : SharpGit2RepositoryTestBase
{
    private GitRepository InitRepo()
    {
        this.CreateSandbox(nameof(IndexReadTreeTests), null);

        return this.Repository = GitRepository.InitRepository(Path.Combine(this.SandboxPath, "read_tree"), false);
    }

    [Fact]
    public void ReadWriteInvolution()
    {
        var repo = this.InitRepo();
        string workDir = repo.WorkingDirectory!;
        var index = repo.Index;

        Assert.Equal(0, index.EntryCount);

        // Sort order: '-' < '/' < '_'
        Directory.CreateDirectory(Path.Combine(workDir, "abc"));
        File.WriteAllText(Path.Combine(workDir, "abc-d"), "");
        File.WriteAllText(Path.Combine(workDir, "abc/d"), "");
        File.WriteAllText(Path.Combine(workDir, "abc_d"), "");

        index.AddByPath("abc-d");
        index.AddByPath("abc_d");
        index.AddByPath("abc/d");

        var expected = index.WriteTree();

        index.ReadTree(repo.Objects.LookupTree(in expected));

        Assert.Equal(expected, index.WriteTree());
    }

    [Fact]
    public void UnchangedEntriesKeepTheirData()
    {
        var repo = this.InitRepo();
        string workDir = repo.WorkingDirectory!;
        var index = repo.Index;

        File.WriteAllText(Path.Combine(workDir, "same"), "same\n");
        File.WriteAllText(Path.Combine(workDir, "changed"), "before\n");

        index.AddByPath("same");
        index.AddByPath("changed");
        var treeId = index.WriteTree();

        File.WriteAllText(Path.Combine(workDir, "changed"), "after, longer\n");
        index.AddByPath("changed");

        Assert.True(index.TryGetByPath("same", 0, out var same));

        index.ReadTree(repo.Objects.LookupTree(in treeId));

        // Same path, mode and id: the stat data is kept, but the entry isn't up to date anymore
        Assert.True(index.TryGetByPath("same", 0, out var reread));
        Assert.Equal(same.ModifiedTime, reread.ModifiedTime);
        Assert.Equal(same.FileSize, reread.FileSize);
        Assert.Equal(same.INode, reread.INode);
        Assert.Equal((GitIndexEntryExtendedFlags)0, reread.ExtendedFlags);

        // A different id: nothing but the mode and id
        Assert.True(index.TryGetByPath("changed", 0, out var changed));
        Assert.Equal(0u, changed.FileSize);
        Assert.Equal(default, changed.ModifiedTime);
        Assert.Equal(GitObjectID.Parse("90be1f3056c4f471f977a28497b8d4b392c55a02", GitObjectIDType.SHA1), changed.Id);

        Assert.True(index.IsDirty);
    }

    [Fact]
    public void ReadTreeDropsResolveUndoData()
    {
        this.CreateSandbox(nameof(IndexReadTreeTests), null);
        this.InitSandbox("mergedrepo");

        var index = this.Repository.Index;
        index.AddReuc("some-path", 0x81A4, default, 0x81A4, default, 0x81A4, default);
        index.AddName("ancestor", "ours", null);

        var head = this.Repository.Objects.LookupCommit(this.Repository.GetHead()!.DirectTarget);

        index.ReadTree(head.GetTree());

        Assert.Equal(0, index.ReucEntryCount);
        Assert.Equal(0, index.NameEntryCount);
        Assert.False(index.HasConflicts());
    }

    [Fact]
    public void WriteTreeOfACaseInsensitiveIndex()
    {
        var repo = this.InitRepo();
        var index = repo.Index;
        index.Capabilities |= GitIndexCapabilities.IgnoreCase;

        var id = repo.CreateBlob("x"u8);

        foreach (string path in new[] { "b", "A/x", "a_", "C" })
        {
            var entry = new GitIndexEntry { Path = path, Mode = (uint)GitFileMode.Blob, Id = id };
            index.Add(in entry);
        }

        // Ordered without case in the index
        Assert.Equal(["A/x", "a_", "b", "C"], index.Select(e => e.Path));

        var treeId = index.WriteTree();
        var tree = repo.Objects.LookupTree(in treeId);

        // Case-sensitive in the tree
        Assert.Equal(["A", "C", "a_", "b"], Enumerable.Range(0, tree.EntryCount).Select(i => tree[i].FileName));

        // The index itself didn't change
        Assert.Equal(GitIndexCapabilities.IgnoreCase, index.Capabilities & GitIndexCapabilities.IgnoreCase);
        Assert.Equal(["A/x", "a_", "b", "C"], index.Select(e => e.Path));
        Assert.True(index.TryGetByPath("a/X", 0, out _));
    }

    [Fact]
    public void NamesThatArentUtf8RoundTrip()
    {
        var repo = this.InitRepo();
        var blob = repo.CreateBlob("x"u8);

        // "caf\xe9/menu" in Latin-1
        ImmutableArray<byte> directoryName = [(byte)'c', (byte)'a', (byte)'f', 0xE9];

        var subtree = new GitTree.Builder(repo);
        subtree.Insert("menu", in blob, GitFileMode.Blob);
        var subtreeId = subtree.Write();

        var root = new GitTree.Builder(repo);
        root.Append(new GitTree.GitTreeEntryName("caf�", directoryName), in subtreeId, GitFileMode.Tree, true);
        var rootId = root.Write();

        var index = repo.Index;
        index.ReadTree(repo.Objects.LookupTree(in rootId));

        Assert.Equal(1, index.EntryCount);
        Assert.Equal([0x63, 0x61, 0x66, 0xE9, (byte)'/', (byte)'m', (byte)'e', (byte)'n', (byte)'u'], index[0].RawPath);

        // Through the index file and back, with the tree cache
        index.Write();
        index.Read(true);
        Assert.NotNull(index.Tree);
        Assert.Equal(directoryName, index.Tree.Children[0].RawName);

        // Written again, without the cache, to the same tree
        index.Tree = null;
        Assert.Equal(rootId, index.WriteTree());
    }

    [Fact]
    public void GitWritesTheSameTree()
    {
        Assert.SkipUnless(GitHttpBackendHandler.IsGitAvailable, "git is not available");

        this.CreateSandbox(nameof(IndexReadTreeTests), null);
        this.InitSandbox("testrepo");

        var index = this.Repository.Index;

        // Nested directories, and an update that only invalidates part of the tree cache
        var entry = new GitIndexEntry
        {
            Path = "deep/er/still/file.txt",
            Mode = (uint)GitFileMode.BlobExecutable,
            Id = this.Repository.CreateBlob("contents\n"u8)
        };

        index.Add(in entry);
        index.Write();

        string expected = IndexVersionTests.RunGit(this.SandboxPath, index.Path!, "write-tree").Trim();

        Assert.Equal(expected, index.WriteTree().ToString());

        // And without the tree cache at all
        index.Tree = null;
        Assert.Equal(expected, index.WriteTree().ToString());
    }

    [Fact]
    public void InvalidPathsInATreeAreRefused()
    {
        var repo = this.InitRepo();
        var blob = repo.CreateBlob("x"u8);

        var subtree = new GitTree.Builder(repo);
        subtree.Insert("config", in blob, GitFileMode.Blob);
        var subtreeId = subtree.Write();

        // A tree that git itself wouldn't write
        var root = new GitTree.Builder(repo);
        root.Append(".git", in subtreeId, GitFileMode.Tree, false);
        var rootId = root.Write();

        var index = repo.Index;

        Assert.Throws<GitIndexException>(() => index.ReadTree(repo.Objects.LookupTree(in rootId)));
        Assert.Equal(0, index.EntryCount);
    }
}
