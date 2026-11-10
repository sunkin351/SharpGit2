using SharpGit2.Managed.Index;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Tests.Index;

/// <summary>
/// Tests of adding entries to the index.
/// </summary>
public class IndexAddTests : SharpGit2RepositoryTestBase
{
    private const string ValidBlobId = "fa49b077972391ad58037050f2a75f74e3671e92";
    private const string ValidTreeId = "181037049a54a1eb5fab404658a3a250b44335d7";
    private const string ValidCommitId = "763d71aadf09a7951596c9746c024e7eece7c7af";
    private const string InvalidId = "1234567890123456789012345678901234567890";

    private readonly GitIndex index;

    public IndexAddTests()
    {
        this.InitSandbox(nameof(IndexAddTests), null, "testrepo");
        this.index = this.Repository.Index;
    }

    private void AddEntry(bool shouldSucceed, string id, GitFileMode mode)
    {
        var entry = new GitIndexEntry
        {
            Id = GitObjectID.Parse(id, GitObjectIDType.SHA1),
            Path = mode == GitFileMode.Tree ? "test_folder" : "test_file",
            Mode = (uint)mode
        };

        if (shouldSucceed)
        {
            this.index.Add(in entry);
        }
        else
        {
            Assert.ThrowsAny<GitException>(() => this.index.Add(in entry));
        }
    }

    [Fact]
    public void InvalidEntriesSucceedsByDefault()
    {
        // Ids are validated by default: good entries can be added
        this.AddEntry(true, ValidBlobId, GitFileMode.Blob);
        this.AddEntry(true, ValidBlobId, GitFileMode.BlobExecutable);
        this.AddEntry(true, ValidBlobId, GitFileMode.Link);

        // Missing blobs can't
        this.AddEntry(false, InvalidId, GitFileMode.Blob);
        this.AddEntry(false, InvalidId, GitFileMode.BlobExecutable);
        this.AddEntry(false, InvalidId, GitFileMode.Link);

        // The types of objects are checked
        this.AddEntry(false, ValidCommitId, GitFileMode.Blob);
        this.AddEntry(false, ValidTreeId, GitFileMode.BlobExecutable);
        this.AddEntry(false, ValidCommitId, GitFileMode.Link);

        // The validation can be turned off
        GitOptions.OverrideForThread(new OptionOverrides { StrictInputValidation = false });
        try
        {
            this.AddEntry(true, ValidBlobId, GitFileMode.Blob);
            this.AddEntry(true, ValidBlobId, GitFileMode.BlobExecutable);
            this.AddEntry(true, ValidBlobId, GitFileMode.Link);

            this.AddEntry(true, InvalidId, GitFileMode.Blob);
            this.AddEntry(true, InvalidId, GitFileMode.BlobExecutable);
            this.AddEntry(true, InvalidId, GitFileMode.Link);

            this.AddEntry(true, ValidCommitId, GitFileMode.Blob);
            this.AddEntry(true, ValidTreeId, GitFileMode.BlobExecutable);
            this.AddEntry(true, ValidCommitId, GitFileMode.Link);
        }
        finally
        {
            GitOptions.OverrideForThread(null);
        }
    }

    [Fact]
    public void TwoSlashPrefixed()
    {
        int originalCount = this.index.EntryCount;

        var one = new GitIndexEntry
        {
            Id = GitObjectID.Parse("fa49b077972391ad58037050f2a75f74e3671e92", GitObjectIDType.SHA1),
            Path = "/a",
            Mode = (uint)GitFileMode.Blob
        };

        var two = new GitIndexEntry
        {
            Id = GitObjectID.Parse("3697d64be941a53d4ae8f6a271e4e3fa56b022cc", GitObjectIDType.SHA1),
            Path = "/a",
            Mode = (uint)GitFileMode.Blob
        };

        this.index.Add(in one);
        this.index.Add(in two);

        Assert.Equal(originalCount + 1, this.index.EntryCount);

        Assert.True(this.index.TryGetByPath("/a", 0, out var result));
        Assert.Equal(two.Id, result.Id);
    }

    [Fact]
    public void InvalidModeIsRefused()
    {
        var entry = new GitIndexEntry
        {
            Id = GitObjectID.Parse(ValidBlobId, GitObjectIDType.SHA1),
            Path = "test_file",
            Mode = (uint)GitFileMode.Tree
        };

        Assert.Throws<GitIndexException>(() => this.index.Add(in entry));
    }

    [Fact]
    public void NameLengthAndUpToDateAreSet()
    {
        var entry = new GitIndexEntry
        {
            Id = GitObjectID.Parse(ValidBlobId, GitObjectIDType.SHA1),
            Path = "dir/filé",
            Mode = (uint)GitFileMode.Blob
        };

        this.index.Add(in entry);

        Assert.True(this.index.TryGetByPath("dir/filé", 0, out var added));

        // The length is in bytes (UTF-8)
        Assert.Equal(9, (int)(added.Flags & GitIndexEntryFlags.NameMask));
        Assert.Equal(GitIndexEntryExtendedFlags.UpToDate, added.ExtendedFlags & GitIndexEntryExtendedFlags.UpToDate);
    }

    private sealed class OptionOverrides : GitOptions.IOverride
    {
        public bool? StrictInputValidation { get; set; }
    }
}

/// <summary>
/// Tests of renaming files in the index.
/// </summary>
public class IndexRenameTests : SharpGit2RepositoryTestBase
{
    [Fact]
    public void SingleFile()
    {
        this.CreateSandbox(nameof(IndexRenameTests), null);

        var repo = this.Repository = GitRepository.InitRepository(Path.Combine(this.SandboxPath, "rename"), false);
        var index = repo.Index;
        string workDir = repo.WorkingDirectory!;

        Assert.Equal(0, index.EntryCount);

        File.WriteAllText(Path.Combine(workDir, "lame.name.txt"), "new_file\n");

        // Adds the blob d4/fa8600b4f37d7516bef4816ae2c64dbf029e3a to the object database
        index.AddByPath("lame.name.txt");
        Assert.Equal(1, index.EntryCount);

        var expected = GitObjectID.Parse("d4fa8600b4f37d7516bef4816ae2c64dbf029e3a", GitObjectIDType.SHA1);

        Assert.True(index.TryFind("lame.name.txt", out int position));
        Assert.Equal(expected, index[position].Id);
        Assert.True(repo.ObjectDatabase.Exists(in expected));

        // Removes the entry, but not the object
        Assert.True(index.Remove("lame.name.txt", 0));
        Assert.Equal(0, index.EntryCount);

        File.Move(Path.Combine(workDir, "lame.name.txt"), Path.Combine(workDir, "fancy.name.txt"));

        index.AddByPath("fancy.name.txt");
        Assert.Equal(1, index.EntryCount);

        Assert.True(index.TryFind("fancy.name.txt", out position));
        Assert.Equal(expected, index[position].Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CaseChanging(bool ignoreCase)
    {
        this.CreateSandbox(nameof(IndexRenameTests), null);

        var repo = this.Repository = GitRepository.InitRepository(Path.Combine(this.SandboxPath, "rename"), false);
        var index = repo.Index;

        if (ignoreCase)
        {
            index.Capabilities |= GitIndexCapabilities.IgnoreCase;
        }

        File.WriteAllText(Path.Combine(repo.WorkingDirectory!, "lame.name.txt"), "new_file\n");

        index.AddByPath("lame.name.txt");
        Assert.Equal(1, index.EntryCount);
        Assert.True(index.TryGetByPath("lame.name.txt", 0, out var entry));

        entry.Path = "LAME.name.TXT";
        index.Add(in entry);

        Assert.True(index.TryGetByPath("LAME.name.TXT", 0, out entry));

        if (ignoreCase)
        {
            // Adding an entry trusts the path, so the entry takes the new case
            Assert.Equal(1, index.EntryCount);
            Assert.Equal("LAME.name.TXT", entry.Path);
        }
        else
        {
            Assert.Equal(2, index.EntryCount);
        }
    }
}

/// <summary>
/// Tests of paths that collide in the index, such as a file that becomes a directory.
/// </summary>
public class IndexCollisionTests : SharpGit2RepositoryTestBase
{
    private readonly GitIndex index;
    private readonly GitObjectID emptyId;

    public IndexCollisionTests()
    {
        this.InitSandbox(nameof(IndexCollisionTests), null, "empty_standard_repo");
        this.index = this.Repository.Index;
        this.emptyId = this.Repository.ObjectDatabase.Write([], GitObjectType.Blob);
    }

    private GitIndexEntry Entry(string path, int stage = 0)
    {
        var entry = new GitIndexEntry
        {
            ChangeTime = new GitIndexTime(12346789, 0),
            ModifiedTime = new GitIndexTime(12346789, 0),
            Mode = 0x81A4,
            FileSize = 0,
            Id = this.emptyId,
            Path = path
        };

        entry.Stage = stage;
        return entry;
    }

    private GitTree WriteTree()
    {
        var id = this.index.WriteTree();
        return this.Repository!.Objects.LookupTree(in id);
    }

    [Fact]
    public void AddBlobWithConflictingFile()
    {
        this.index.Add(this.Entry("a/b"));

        // a/b exists here
        this.WriteTree().GetEntryByPath("a/b");

        // Create a tree/blob collision
        this.index.Add(this.Entry("a/b/c"));

        // a/b is now a directory, and a/b/c a file
        this.WriteTree().GetEntryByPath("a/b/c");
        Assert.Equal(1, this.index.EntryCount);
    }

    [Fact]
    public void AddBlobWithConflictingDir()
    {
        this.index.Add(this.Entry("a/b/c"));

        // a/b/c exists here
        this.WriteTree().GetEntryByPath("a/b/c");

        // Create a blob/tree collision
        this.index.Add(this.Entry("a/b"));

        // a/b is now a blob, a/b/c is gone
        var tree = this.WriteTree();
        tree.GetEntryByPath("a/b");
        Assert.ThrowsAny<Exception>(() => tree.GetEntryByPath("a/b/c"));
    }

    [Fact]
    public void AddBlobWithConflictingDirNotAtStart()
    {
        // Entries that sort before the collision, so the insertion position isn't 0
        this.index.Add(this.Entry("another blob"));
        this.index.Add(this.Entry("blobtree/conflict"));
        this.index.Add(this.Entry("some blob"));

        this.WriteTree().GetEntryByPath("blobtree/conflict");

        // Create a blob/tree collision; "blobtree" goes between "another blob" and "blobtree/conflict"
        this.index.Add(this.Entry("blobtree"));

        var tree = this.WriteTree();
        tree.GetEntryByPath("blobtree");
        Assert.ThrowsAny<Exception>(() => tree.GetEntryByPath("blobtree/conflict"));
    }

    [Fact]
    public void AddWithHighStage1()
    {
        this.index.Add(this.Entry("a/b", 2));

        // A blob beneath the previous tree entry
        this.index.Add(this.Entry("a/b/c"));

        // Another tree entry above the blob
        this.index.Add(this.Entry("a/b", 1));

        Assert.Equal(3, this.index.EntryCount);
    }

    [Fact]
    public void AddWithHighStage2()
    {
        this.index.Add(this.Entry("a/b/c", 1));

        // A blob beneath the previous tree entry
        this.index.Add(this.Entry("a/b/c", 2));

        // Another tree entry above the blob
        this.index.Add(this.Entry("a/b", 3));

        Assert.Equal(3, this.index.EntryCount);
    }

    [Fact]
    public void ReplacedEntriesAreRemovedFromAllStructures()
    {
        // The removed entries must also be gone from the map and the order
        this.index.Add(this.Entry("x/1"));
        this.index.Add(this.Entry("x/2"));
        this.index.Add(this.Entry("y"));

        this.index.Add(this.Entry("x"));

        Assert.Equal(["x", "y"], this.index.Select(e => e.Path));
        Assert.False(this.index.TryGetByPath("x/1", 0, out _));
        Assert.False(this.index.TryGetByPath("x/2", 0, out _));
        Assert.True(this.index.TryGetByPath("x", 0, out _));
    }
}
