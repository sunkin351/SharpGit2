using System.Text;

using SharpGit2.Managed.Index;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests.Objects;

/// <summary>
/// Helpers shared by the tree tests.
/// </summary>
public abstract class TreeTestBase : SharpGit2RepositoryTestBase
{
    protected GitRepository Repo => this.Repository!;

    protected static GitObjectID Id(string hex) => GitObjectID.Parse(hex, GitObjectIDType.SHA1);

    protected GitTree LookupTree(string hex) => this.Repo.Objects.LookupTree(Id(hex));
}

/// <summary>
/// Tree entry attributes.
/// </summary>
public class TreeAttributesTests : TreeTestBase
{
    private const string BlobOid = "3d0970ec547fc41ef8a5882dde99c6adce65b021";
    private const string TreeOid = "1b05fdaa881ee45b48cbaa5e9b037d667a47745e";

    public TreeAttributesTests()
    {
        this.InitSandbox(nameof(TreeAttributesTests), null, "deprecated-mode.git");
    }

    [Theory]
    [InlineData(0x3FFFF)] // 0777777
    [InlineData(0x81B6)] // 0100666
    [InlineData(0x1)] // 0000001
    public void EnsureCorrectnessOfAttributesOnInsertion(int mode)
    {
        var builder = new GitTree.Builder(this.Repo);

        Assert.Throws<GitObjectDatabaseException>(() => builder.Insert("one.txt", Id(BlobOid), (GitFileMode)mode));
    }

    [Fact]
    public void GroupWritableEntriesCanStillBeAccessed()
    {
        var entry = this.LookupTree(TreeOid).GetByName("old_mode.txt");

        Assert.NotNull(entry);
        Assert.Equal(GitFileMode.Blob, entry.FileMode);
    }

    [Fact]
    public void TreeBuilderRejectsInvalidFileMode()
    {
        var builder = new GitTree.Builder(this.Repo);

        // Group-writable blob mode, 0100664
        Assert.Throws<GitObjectDatabaseException>(() => builder.Insert("normalized.txt", Id(BlobOid), (GitFileMode)0x81B4));
    }

    [Fact]
    public void NormalizeAttributesWhenCreatingATreeFromAnExistingOne()
    {
        var builder = new GitTree.Builder(this.Repo, this.LookupTree(TreeOid));

        var entry = builder.Get("old_mode.txt");
        Assert.NotNull(entry);
        Assert.Equal(GitFileMode.Blob, entry.FileMode);

        var written = this.Repo.Objects.LookupTree(builder.Write());

        entry = written.GetByName("old_mode.txt");
        Assert.NotNull(entry);
        Assert.Equal(GitFileMode.Blob, entry.FileMode);
    }

    [Fact]
    public void Normalize600()
    {
        var entry = this.LookupTree("0810fb7818088ff5ac41ee49199b51473b1bd6c7").GetByName("ListaTeste.xml");

        Assert.NotNull(entry);
        Assert.Equal(GitFileMode.Blob, entry.FileMode);
        Assert.Equal(0x8180u, (uint)entry.FileModeRaw); // 0100600
    }
}

/// <summary>
/// Trees with duplicate entries.
/// </summary>
public class TreeDuplicateEntriesTests : TreeTestBase
{
    public TreeDuplicateEntriesTests()
    {
        this.InitSandbox(nameof(TreeDuplicateEntriesTests), null, "testrepo");
    }

    private void TreeChecker(in GitObjectID treeId, string expectedSha, GitFileMode expectedMode)
    {
        var tree = this.Repo.Objects.LookupTree(in treeId);

        Assert.Equal(1, tree.EntryCount);
        Assert.Equal(expectedSha, tree[0].ObjectId.ToString());
        Assert.Equal(expectedMode, tree[0].FileMode);
    }

    [Fact]
    public void CannotCreateADuplicateEntryThroughTheTreeBuilder()
    {
        // two blobs
        var builder = new GitTree.Builder(this.Repo);
        builder.Insert("duplicate", Id("a8233120f6ad708f843d861ce2b7228ec4e3dec6"), GitFileMode.Blob); // README
        builder.Insert("duplicate", Id("a71586c1dfe8a71c6cbf6c129f404c5642ff31bd"), GitFileMode.Blob); // new.txt
        this.TreeChecker(builder.Write(), "a71586c1dfe8a71c6cbf6c129f404c5642ff31bd", GitFileMode.Blob);

        // one blob and one tree
        builder = new GitTree.Builder(this.Repo);
        builder.Insert("duplicate", Id("a8233120f6ad708f843d861ce2b7228ec4e3dec6"), GitFileMode.Blob); // README
        builder.Insert("duplicate", Id("4e0883eeeeebc1fb1735161cea82f7cb5fab7e63"), GitFileMode.Tree); // a
        this.TreeChecker(builder.Write(), "4e0883eeeeebc1fb1735161cea82f7cb5fab7e63", GitFileMode.Tree);
    }

    [Fact]
    public void CannotCreateADuplicateEntryBuildingATreeFromAnIndexWithConflicts()
    {
        var index = this.Repo.Index;

        index.AddConflict(
            new GitIndexEntry { Path = "duplicate", Mode = (uint)GitFileMode.Blob, Id = Id("a8233120f6ad708f843d861ce2b7228ec4e3dec6") },
            new GitIndexEntry { Path = "duplicate", Mode = (uint)GitFileMode.Blob, Id = Id("45b983be36b73c0788dc9cbcb76cbb80fc7bb057") },
            new GitIndexEntry { Path = "duplicate", Mode = (uint)GitFileMode.Blob, Id = Id("a71586c1dfe8a71c6cbf6c129f404c5642ff31bd") });

        Assert.Throws<GitUnmergedException>(() => index.WriteTree());
    }
}

/// <summary>
/// Looking up tree entries by path (<see cref="GitTree.GetEntryByPath"/>). A path that isn't found is a
/// <see cref="GitTreeException"/>.
/// </summary>
public class TreeFromPathTests : TreeTestBase
{
    private readonly GitTree tree;

    public TreeFromPathTests()
    {
        this.InitSandbox(nameof(TreeFromPathTests), null, "testrepo.git");
        this.tree = this.LookupTree("ae90f12eea699729ed24555e40b9fd669da12a12");
    }

    [Theory]
    [InlineData("README", "README")]
    [InlineData("ab/de/fgh/1.txt", "1.txt")]
    [InlineData("ab/de/fgh", "fgh")]
    [InlineData("ab/de/fgh/", "fgh")]
    [InlineData("ab/de", "de")]
    [InlineData("ab/", "ab")]
    [InlineData("ab/de/", "de")]
    public void RetrieveTreeEntryFromPath(string path, string expectedName)
    {
        Assert.Equal(expectedName, this.tree.GetEntryByPath(path).FileName);
    }

    // The missing paths
    [Theory]
    [InlineData("i-do-not-exist.txt")]
    [InlineData("README/")]
    [InlineData("ab/de/fgh/i-do-not-exist.txt")]
    [InlineData("nope/de/fgh/1.txt")]
    [InlineData("ab/me-neither/fgh/2.txt")]
    [InlineData("ab/me-neither/fgh/2.txt/")]
    public void MissingPathsAreNotFound(string path)
    {
        Assert.Throws<GitTreeException>(() => this.tree.GetEntryByPath(path));
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/ab")]
    [InlineData("/ab/de")]
    [InlineData("ab//de")]
    public void FailWhenProcessingAnInvalidPath(string path)
    {
        Assert.ThrowsAny<Exception>(() => this.tree.GetEntryByPath(path));
    }
}

/// <summary>
/// Parsing trees. The contents are parsed into an unattached <see cref="GitTree"/>, a tree that isn't in any database.
/// </summary>
public class TreeParseTests : TreeTestBase
{
    private const string Oid1 = "ae90f12eea699729ed24555e40b9fd669da12a12";
    private const string Oid2 = "e8bfe5af39579a7e4898bb23f3a76a72c368cee6";

    private static readonly byte[] Oid1Raw = Convert.FromHexString(Oid1);
    private static readonly byte[] Oid2Raw = Convert.FromHexString(Oid2);

    public TreeParseTests()
    {
        this.InitSandbox(nameof(TreeParseTests), null, "testrepo.git");
    }

    private static byte[] Raw(string text, byte[]? oid = null, string? more = null, byte[]? oid2 = null)
    {
        return [.. Encoding.ASCII.GetBytes(text), .. oid ?? [], .. Encoding.ASCII.GetBytes(more ?? ""), .. oid2 ?? []];
    }

    private void AssertTreeParses(ReadOnlySpan<byte> data, params (string Name, uint Mode, string Oid)[] expected)
    {
        var tree = new GitTree(Id(new string('1', 40)), this.Repo);
        tree.Parse(data, GitObjectIDType.SHA1);

        Assert.Equal(expected.Length, tree.EntryCount);

        foreach (var (name, mode, oid) in expected)
        {
            var entry = tree.GetByName(name);

            Assert.NotNull(entry);
            Assert.Equal(name, entry.FileName);
            Assert.Equal(mode, (uint)entry.FileModeRaw);
            Assert.Equal(oid, entry.ObjectId.ToString());
        }
    }

    private GitObjectDatabaseException AssertTreeFails(ReadOnlySpan<byte> data)
    {
        var tree = new GitTree(Id(new string('1', 40)), this.Repo);

        try
        {
            tree.Parse(data, GitObjectIDType.SHA1);
        }
        catch (GitObjectDatabaseException ex)
        {
            Assert.False(GitObject.IsRawContentValid(data, GitObjectType.Tree, GitObjectIDType.SHA1));
            return ex;
        }

        Assert.Fail("The tree parsed");
        return null!;
    }

    [Fact]
    public void SingleBlobParses() => this.AssertTreeParses(Raw("100644 foo\0", Oid1Raw), ("foo", 0x81A4, Oid1));

    [Fact]
    public void SingleTreeParses() => this.AssertTreeParses(Raw("040000 foo\0", Oid1Raw), ("foo", 0x4000, Oid1));

    [Fact]
    public void LeadingFilenameSpacesParse() => this.AssertTreeParses(Raw("100644        bar\0", Oid1Raw), ("       bar", 0x81A4, Oid1));

    [Fact]
    public void MultipleEntriesParse()
    {
        this.AssertTreeParses(
            Raw("100644 bar\0", Oid1Raw, "040000 foo\0", Oid2Raw),
            ("bar", 0x81A4, Oid1),
            ("foo", 0x4000, Oid2));
    }

    [Fact]
    public void InvalidModeFails() => this.AssertTreeFails(Raw("10x644 bar\0", Oid1Raw));

    [Fact]
    public void MissingModeFails() => this.AssertTreeFails(Raw(" bar\0", Oid1Raw));

    [Fact]
    public void ModeDoesNotCauseOutOfBoundsRead()
    {
        // An out of bounds read would parse the file name and fail on the ID instead
        var exception = this.AssertTreeFails(Raw("100644 bar\0", Oid1Raw).AsSpan(0, 2));

        // The error says the space after the filemode is missing
        Assert.Contains("missing space after file", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void UnreasonablyLargeModeFails() => this.AssertTreeFails(Raw("10000000000000000000000000 bar\0", Oid1Raw));

    [Fact]
    public void MissingFilenameSeparatorFails() => this.AssertTreeFails(Raw("100644bar\0", Oid1Raw));

    [Fact]
    public void MissingFilenameTerminatorFails() => this.AssertTreeFails(Raw("100644 bar", Oid1Raw));

    [Fact]
    public void EmptyFilenameFails() => this.AssertTreeFails(Raw("100644 \0", Oid1Raw));

    [Fact]
    public void TrailingGarbageFails() => this.AssertTreeFails(Raw("100644 bar\0", Oid1Raw, "x"));

    [Fact]
    public void LeadingSpaceFails() => this.AssertTreeFails(Raw(" 100644 bar\0", Oid1Raw));

    [Fact]
    public void TruncatedOidFails()
    {
        byte[] data = Raw(" 100644 bar\0", Oid1Raw);
        this.AssertTreeFails(data.AsSpan(0, data.Length - 1));

        // Also without the leading space: the truncated ID is what fails
        data = Raw("100644 bar\0", Oid1Raw);
        this.AssertTreeFails(data.AsSpan(0, data.Length - 1));
    }
}

/// <summary>
/// Reading trees.
/// </summary>
public class TreeReadTests : TreeTestBase
{
    private const string TreeOid = "1810dff58d8a660512d4832e740f692884338ccd";

    public TreeReadTests()
    {
        this.InitSandbox(nameof(TreeReadTests), null, "testrepo");
    }

    [Fact]
    public void Loaded()
    {
        var tree = this.LookupTree(TreeOid);

        Assert.NotNull(tree.GetByName("README"));
        Assert.Null(tree.GetByName("NOTEXISTS"));
        Assert.Null(tree.GetByName(""));
        Assert.NotNull(tree[0]);
        Assert.NotNull(tree[2]);
        Assert.ThrowsAny<ArgumentOutOfRangeException>(() => tree[3]);
        Assert.ThrowsAny<ArgumentOutOfRangeException>(() => tree[-1]);
    }

    [Fact]
    public void Two()
    {
        var id = Id(TreeOid);
        var tree = this.Repo.Objects.LookupTree(in id);

        Assert.Equal(3, tree.EntryCount);

        // GH-86: the type is checked when the object comes from the cache too
        Assert.IsType<GitTree>(this.Repo.Objects.Lookup(in id, GitObjectType.Tree));
        Assert.Throws<GitObjectDatabaseException>(() => this.Repo.Objects.Lookup(in id, GitObjectType.Blob));

        var entry = tree.GetByName("README");
        Assert.NotNull(entry);
        Assert.Equal("README", entry.FileName);

        Assert.IsType<GitBlob>(entry.ToObject(this.Repo));
    }

    [Fact(Skip = "Invasive file size test (GITTEST_INVASIVE_FS_SIZE in libgit2): a 4 GiB blob")]
    public void LargeFile()
    {
    }
}

/// <summary>
/// Updating trees (<see cref="GitTree.CreateUpdated"/>).
/// </summary>
public class TreeUpdateTests : TreeTestBase
{
    private const string BaseId = "c4dc1555e4d4fa0e0c9c3fc46734c7c35b3ce90b";
    private const string BlobId = "fa49b077972391ad58037050f2a75f74e3671e92";

    public TreeUpdateTests()
    {
        this.InitSandbox(nameof(TreeUpdateTests), null, "testrepo2");
    }

    private static GitTreeUpdate Remove(string path) => new() { Action = GitTreeUpdateAction.Remove, FileMode = GitFileMode.Blob, Path = path };

    private static GitTreeUpdate Upsert(string path, string id, GitFileMode mode = GitFileMode.Blob) =>
        new() { Action = GitTreeUpdateAction.InsertOrUpdate, Id = Id(id), FileMode = mode, Path = path };

    private GitIndex IndexOf(GitTree? baseTree)
    {
        var index = new GitIndex(GitObjectIDType.SHA1);

        if (baseTree != null)
        {
            index.ReadTree(baseTree);
        }

        return index;
    }

    // Removing a blob, a blob deeper in the tree, and all entries
    [Theory]
    [InlineData("README")]
    [InlineData("subdir/README")]
    [InlineData("subdir/subdir2/README", "subdir/subdir2/new.txt")]
    public void RemoveBlob(params string[] paths)
    {
        var baseTree = this.LookupTree(BaseId);

        // Create it with an index
        var index = this.IndexOf(baseTree);
        foreach (string path in paths)
        {
            Assert.True(index.Remove(path, 0));
        }

        var fromIndex = index.WriteTree(this.Repo);

        // Does the same through the tree updater
        var fromUpdater = GitTree.CreateUpdated(this.Repo, baseTree, [.. paths.Select(Remove)]);

        Assert.Equal(fromIndex, fromUpdater);
    }

    [Fact]
    public void ReplaceBlob()
    {
        var baseTree = this.LookupTree(BaseId);

        var index = this.IndexOf(baseTree);
        index.Add(new GitIndexEntry { Path = "README", Mode = (uint)GitFileMode.Blob, Id = Id(BlobId) });
        var fromIndex = index.WriteTree(this.Repo);

        var fromUpdater = GitTree.CreateUpdated(this.Repo, baseTree, Upsert("README", BlobId));

        Assert.Equal(fromIndex, fromUpdater);
    }

    // Adding blobs, in sorted and unsorted order
    [Theory]
    [InlineData("some/deep/path", "some/other/path", "a/path/elsewhere")]
    [InlineData("some/deep/path", "a/path/elsewhere", "some/other/path")]
    public void AddBlobs(params string[] paths)
    {
        for (int i = 0; i < 2; i++)
        {
            var baseTree = i == 1 ? this.LookupTree(BaseId) : null;

            var index = this.IndexOf(baseTree);
            foreach (string path in paths)
            {
                index.Add(new GitIndexEntry { Path = path, Mode = (uint)GitFileMode.Blob, Id = Id(BlobId) });
            }

            var fromIndex = index.WriteTree(this.Repo);

            var fromUpdater = GitTree.CreateUpdated(this.Repo, baseTree, [.. paths.Select(p => Upsert(p, BlobId))]);

            Assert.Equal(fromIndex, fromUpdater);
        }
    }

    [Fact]
    public void AddConflict()
    {
        Assert.Throws<GitTreeException>(() => GitTree.CreateUpdated(
            this.Repo,
            null,
            Upsert("a/dir/blob", "a71586c1dfe8a71c6cbf6c129f404c5642ff31bd"),
            Upsert("a/dir", "a71586c1dfe8a71c6cbf6c129f404c5642ff31bd")));
    }

    [Fact]
    public void AddConflict2()
    {
        Assert.ThrowsAny<GitException>(() => GitTree.CreateUpdated(
            this.Repo,
            null,
            Upsert("a/dir/blob", "a71586c1dfe8a71c6cbf6c129f404c5642ff31bd"),
            Upsert("a/dir/blob", "a71586c1dfe8a71c6cbf6c129f404c5642ff31bd", GitFileMode.Tree)));
    }

    [Fact]
    public void RemoveInvalidSubmodule()
    {
        // This tree has a submodule named 'submodule' with an all-zero commit
        var baseline = this.LookupTree("396c7f1adb7925f51ba13a75f48252f44c5a14a2");

        var updated = this.Repo.Objects.LookupTree(GitTree.CreateUpdated(this.Repo, baseline, Remove("submodule")));

        Assert.Null(updated.GetByName("submodule"));
    }
}

/// <summary>
/// Walking trees. <see cref="GitTree.Walk"/> returns nothing, so where the walk is expected to return the stopping
/// callback's value, this checks that it stopped.
/// </summary>
public class TreeWalkTests : TreeTestBase
{
    private const string TreeOid = "1810dff58d8a660512d4832e740f692884338ccd";

    public TreeWalkTests()
    {
        this.InitSandbox(nameof(TreeWalkTests), null, "testrepo");
    }

    [Theory]
    [InlineData(GitTreeWalkMode.Pre)]
    [InlineData(GitTreeWalkMode.Post)]
    public void CountsEntries(GitTreeWalkMode mode)
    {
        int count = 0;

        this.LookupTree(TreeOid).Walk(mode, (_, _) =>
        {
            count++;
            return 0;
        });

        Assert.Equal(3, count);
    }

    [Theory]
    [InlineData(GitTreeWalkMode.Pre)]
    [InlineData(GitTreeWalkMode.Post)]
    public void Stops(GitTreeWalkMode mode)
    {
        var tree = this.LookupTree(TreeOid);

        int count = 0;
        tree.Walk(mode, (_, _) => ++count == 2 ? -123 : 0);
        Assert.Equal(2, count);

        count = 0;
        tree.Walk(mode, (_, _) =>
        {
            count++;
            return -100;
        });
        Assert.Equal(1, count);
    }

    [Theory]
    [InlineData("de", null, 5, 3)]
    [InlineData(null, "3.txt", 3, 2)]
    [InlineData("new.txt", null, 7, 4)]
    [InlineData(null, "new.txt", 7, 4)]
    public void SkipsAndStops(string? skip, string? stop, int expectedFiles, int expectedDirs)
    {
        // look up a deep tree
        var tree = this.LookupTree("ae90f12eea699729ed24555e40b9fd669da12a12");

        int files = 0, dirs = 0;

        tree.Walk(GitTreeWalkMode.Pre, (_, entry) =>
        {
            if (entry.Type == GitObjectType.Tree)
            {
                dirs++;
            }
            else
            {
                files++;
            }

            return entry.FileName == skip ? 1 : entry.FileName == stop ? -1 : 0;
        });

        Assert.Equal(expectedFiles, files);
        Assert.Equal(expectedDirs, dirs);
    }
}

/// <summary>
/// Writing trees with a builder (<see cref="GitTree.Builder"/>).
/// </summary>
public class TreeWriteTests : TreeTestBase
{
    private const string BlobOid = "fa49b077972391ad58037050f2a75f74e3671e92";
    private const string FirstTree = "181037049a54a1eb5fab404658a3a250b44335d7";
    private const string SecondTree = "f60079018b664e4e79329a7ef9559c8d9e0378d1";
    private const string ThirdTree = "eb86d8b81d6adbd5290a935d6c9976882de98488";

    public TreeWriteTests()
    {
        this.InitSandbox(nameof(TreeWriteTests), null, "testrepo");
    }

    [Fact]
    public void FromMemory()
    {
        var builder = new GitTree.Builder(this.Repo, this.LookupTree(FirstTree));
        var blob = Id(BlobOid);

        string[] accepted = [.. ((string[])["", "/", ".git", "..", ".", "folder/new.txt"]).Where(name =>
        {
            try
            {
                builder.Insert(name, in blob, GitFileMode.Blob);
                return true;
            }
            catch (GitObjectDatabaseException)
            {
                return false;
            }
        })];

        Assert.Empty(accepted);

        builder.Insert("new.txt", in blob, GitFileMode.Blob);

        Assert.Equal(SecondTree, builder.Write().ToString());
    }

    [Fact]
    public void Subtree()
    {
        // create subtree
        var builder = new GitTree.Builder(this.Repo);
        builder.Insert("new.txt", Id(BlobOid), GitFileMode.Blob);
        var subtree = builder.Write();

        // create parent tree
        builder = new GitTree.Builder(this.Repo, this.LookupTree(FirstTree));
        builder.Insert("new", in subtree, GitFileMode.Tree);
        var hierarchy = builder.Write();

        Assert.Equal(ThirdTree, hierarchy.ToString());

        // check data is correct
        Assert.Equal(2, this.Repo.Objects.LookupTree(in hierarchy).EntryCount);
    }

    [Fact]
    public void SortedSubtrees()
    {
        (GitFileMode Mode, string Name)[] entries =
        [
            (GitFileMode.Blob, ".gitattributes"),
            (GitFileMode.Blob, ".gitignore"),
            (GitFileMode.Blob, ".htaccess"),
            (GitFileMode.Blob, "Capfile"),
            (GitFileMode.Blob, "Makefile"),
            (GitFileMode.Blob, "README"),
            (GitFileMode.Tree, "app"),
            (GitFileMode.Tree, "cake"),
            (GitFileMode.Tree, "config"),
            (GitFileMode.Blob, "c"),
            (GitFileMode.Blob, "git_test.txt"),
            (GitFileMode.Blob, "htaccess.htaccess"),
            (GitFileMode.Blob, "index.php"),
            (GitFileMode.Tree, "plugins"),
            (GitFileMode.Tree, "schemas"),
            (GitFileMode.Tree, "ssl-certs"),
            (GitFileMode.Tree, "vendors"),
        ];

        var blob = Id(BlobOid);
        var tree = Id(FirstTree);
        var builder = new GitTree.Builder(this.Repo);

        foreach (var (mode, name) in entries)
        {
            builder.Insert(name, mode == GitFileMode.Tree ? tree : blob, mode);
        }

        var written = this.Repo.Objects.LookupTree(builder.Write());

        int positionC = -1, positionCake = -1, positionConfig = -1;

        for (int i = 0; i < written.EntryCount; i++)
        {
            switch (written[i].FileName)
            {
                case "c":
                    positionC = i;
                    break;
                case "cake":
                    positionCake = i;
                    break;
                case "config":
                    positionConfig = i;
                    break;
            }
        }

        Assert.NotEqual(-1, positionC);
        Assert.NotEqual(-1, positionCake);
        Assert.NotEqual(-1, positionConfig);

        Assert.True(positionC < positionCake);
        Assert.True(positionCake < positionConfig);
    }

    private static readonly string[] Entries = ["aardvark", ".first", "apple", "last", "apple_after", "after_aardvark"];

    [Fact]
    public void RemovingAndReAddingInTreeBuilder()
    {
        var entryId = Id(BlobOid);
        var builder = new GitTree.Builder(this.Repo);

        Assert.Equal(0, builder.Count);

        foreach (string name in Entries)
        {
            builder.Insert(name, in entryId, GitFileMode.Blob);
        }

        Assert.Equal(6, builder.Count);

        Assert.True(builder.Remove("apple"));
        Assert.Equal(5, builder.Count);

        Assert.True(builder.Remove("apple_after"));
        Assert.Equal(4, builder.Count);

        builder.Insert("before_last", in entryId, GitFileMode.Blob);
        Assert.Equal(5, builder.Count);

        // reinsert apple_after
        builder.Insert("apple_after", in entryId, GitFileMode.Blob);
        Assert.Equal(6, builder.Count);

        Assert.True(builder.Remove("last"));
        Assert.Equal(5, builder.Count);

        // reinsert last
        builder.Insert("last", in entryId, GitFileMode.Blob);
        Assert.Equal(6, builder.Count);

        builder.Insert("apple_extra", in entryId, GitFileMode.Blob);
        Assert.Equal(7, builder.Count);

        var tree = this.Repo.Objects.LookupTree(builder.Write());

        Assert.Equal(7, tree.EntryCount);

        Assert.NotNull(tree.GetByName(".first"));
        Assert.Null(tree.GetByName("apple"));
        Assert.NotNull(tree.GetByName("apple_after"));
        Assert.NotNull(tree.GetByName("apple_extra"));
        Assert.NotNull(tree.GetByName("last"));

        string[] names = [.. Enumerable.Range(0, 7).Select(i => tree[i].FileName)];

        Assert.Equal(6, Array.IndexOf(names, "last"));
        Assert.True(Array.IndexOf(names, "aardvark") < Array.IndexOf(names, "apple_after"));
        Assert.True(Array.IndexOf(names, "apple_after") < Array.IndexOf(names, "apple_extra"));
    }

    [Fact]
    public void Filtering()
    {
        var entryId = Id(BlobOid);
        var builder = new GitTree.Builder(this.Repo);

        foreach (string name in Entries)
        {
            builder.Insert(name, in entryId, GitFileMode.Blob);
        }

        Assert.Equal(6, builder.Count);

        Assert.NotNull(builder.Get("apple"));
        Assert.NotNull(builder.Get("aardvark"));
        Assert.NotNull(builder.Get("last"));

        builder.RemoveAll(entry => entry.FileName.StartsWith("apple", StringComparison.Ordinal));

        Assert.Equal(4, builder.Count);

        Assert.Null(builder.Get("apple"));
        Assert.NotNull(builder.Get("aardvark"));
        Assert.NotNull(builder.Get("last"));

        builder.RemoveAll(entry => entry.FileName.StartsWith('a'));

        Assert.Equal(2, builder.Count);

        Assert.Null(builder.Get("aardvark"));
        Assert.NotNull(builder.Get("last"));

        Assert.Equal(2, this.Repo.Objects.LookupTree(builder.Write()).EntryCount);
    }

    [Fact]
    public void CruelPaths()
    {
        string[] paths =
        [
            "C:\\",
            " : * ? \" \n < > |",
            "a\\b",
            "\\\\b\a",
            ":\\",
            "COM1",
            "foo.aux",
            string.Concat(Enumerable.Repeat("1234", 1024)), // 4096 char string
            string.Concat(Enumerable.Repeat("12345678", 1024)), // 8192 char string
            "\u016An\u012Dc\u014Dde\u033D", // Ūnĭcōde̽
        ];

        var blob = Id(BlobOid);

        // create tree
        var builder = new GitTree.Builder(this.Repo);
        foreach (string path in paths)
        {
            builder.Insert(path, in blob, GitFileMode.Blob);
        }

        var id = builder.Write();

        // check data is correct
        var tree = this.Repo.Objects.LookupTree(in id);

        Assert.Equal(paths.Length, tree.EntryCount);

        foreach (string path in paths)
        {
            Assert.Equal(path, tree.GetByName(path)?.FileName);
            Assert.Equal(path, tree.GetEntryByPath(path).FileName);
        }

        // let's try longer paths
        builder = new GitTree.Builder(this.Repo);
        foreach (string path in paths)
        {
            builder.Insert(path, in id, GitFileMode.Tree);
        }

        tree = this.Repo.Objects.LookupTree(builder.Write());

        Assert.Equal(paths.Length, tree.EntryCount);

        foreach (string outer in paths)
        {
            foreach (string inner in paths)
            {
                Assert.Equal(inner, tree.GetEntryByPath(outer + "/" + inner).FileName);
            }
        }
    }

    [Fact]
    public void ProtectFilesystems()
    {
        var blob = Id(BlobOid);

        // By default, objects with unusual names can be written on platforms that aren't affected
        var builder = new GitTree.Builder(this.Repo);

        Assert.ThrowsAny<Exception>(() => builder.Insert(".git.", in blob, GitFileMode.Blob));
        Assert.ThrowsAny<Exception>(() => builder.Insert("git~1", in blob, GitFileMode.Blob));

        if (!OperatingSystem.IsMacOS())
        {
            builder.Insert(".git\uFEFF", in blob, GitFileMode.Blob);
            builder.Insert(".git\u202D", in blob, GitFileMode.Blob);
        }

        // With core.protectHFS and core.protectNTFS on, these paths are rejected
        this.Repo.Config.Set("core.protectHFS", true);
        this.Repo.Config.Set("core.protectNTFS", true);

        builder = new GitTree.Builder(this.Repo);

        Assert.ThrowsAny<Exception>(() => builder.Insert(".git.", in blob, GitFileMode.Blob));
        Assert.ThrowsAny<Exception>(() => builder.Insert("git~1", in blob, GitFileMode.Blob));
        Assert.ThrowsAny<Exception>(() => builder.Insert(".git\uFEFF", in blob, GitFileMode.Blob));
        Assert.ThrowsAny<Exception>(() => builder.Insert(".git\u202D", in blob, GitFileMode.Blob));
        Assert.ThrowsAny<Exception>(() => builder.Insert(".git::$INDEX_ALLOCATION/dummy-file", in blob, GitFileMode.Blob));
    }

    private void TestInvalidObjects(bool shouldAllowInvalid)
    {
        var validBlob = Id(BlobOid);
        var invalidBlob = Id("1234567890123456789012345678901234567890");
        var validTree = Id(FirstTree);

        var builder = new GitTree.Builder(this.Repo);

        // Valid blobs and trees always pass
        builder.Insert("file.txt", in validBlob, GitFileMode.Blob);
        builder.Insert("folder", in validTree, GitFileMode.Tree);

        void AssertAllowed(Action insert)
        {
            if (shouldAllowInvalid)
            {
                insert();
            }
            else
            {
                Assert.Throws<GitObjectDatabaseException>(insert);
            }
        }

        // Valid files and folders replaced with invalid ones
        AssertAllowed(() => builder.Insert("file.txt", in invalidBlob, GitFileMode.Blob));
        AssertAllowed(() => builder.Insert("folder", in invalidBlob, GitFileMode.Blob));

        // insert new invalid files and folders
        AssertAllowed(() => builder.Insert("invalid_file.txt", in invalidBlob, GitFileMode.Blob));
        AssertAllowed(() => builder.Insert("invalid_folder", in invalidBlob, GitFileMode.Blob));

        // Valid blobs inserted as trees, and trees as blobs
        AssertAllowed(() => builder.Insert("file_as_folder", in validBlob, GitFileMode.Tree));
        AssertAllowed(() => builder.Insert("folder_as_file.txt", in validTree, GitFileMode.Blob));
    }

    private void TestInsertingSubmodule()
    {
        var builder = new GitTree.Builder(this.Repo);
        builder.Insert("sm", Id("da39a3ee5e6b4b0d3255bfef95601890afd80709"), GitFileMode.Commit);
    }

    [Fact]
    public void ObjectValidity()
    {
        // By default, invalid objects can't be added
        this.TestInvalidObjects(false);
        this.TestInsertingSubmodule();

        // Ensure that we can turn off validation
        GitOptions.OverrideForThread(new NoStrictObjectCreation());

        try
        {
            this.TestInvalidObjects(true);
            this.TestInsertingSubmodule();
        }
        finally
        {
            GitOptions.OverrideForThread(null);
        }
    }

    private sealed class NoStrictObjectCreation : GitOptions.IOverride
    {
        public bool? StrictInputValidation => false;
    }

    [Fact]
    public void InvalidNullOid()
    {
        var builder = new GitTree.Builder(this.Repo);
        var nullId = new GitObjectID(GitObjectIDType.SHA1);

        var exception = Assert.Throws<GitObjectDatabaseException>(() => builder.Insert("null_oid_file", in nullId, GitFileMode.Blob));
        Assert.Contains("null OID", exception.Message, StringComparison.OrdinalIgnoreCase);
    }
}
