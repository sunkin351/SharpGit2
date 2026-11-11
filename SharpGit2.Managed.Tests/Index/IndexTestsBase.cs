using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Tests.Index;

/// <summary>
/// Shared tests of the index for the SHA-1 and SHA-256 fixtures, which differ only in the fixture.
/// </summary>
public abstract class IndexTestsBase : SharpGit2RepositoryTestBase
{

    public record struct TestEntry(int Index, string Path, uint FileSize, int ModifiedSeconds);

    protected abstract GitObjectIDType ObjectIdType { get; }
    protected abstract string IndexFixture { get; }
    protected abstract int IndexEntryCount { get; }

    // echo "hey there" | git hash-object --stdin
    protected abstract string HeyThereId { get; }

    // The empty blob
    protected abstract string EmptyBlobId { get; }

    // Ids that aren't in any object database
    protected abstract string MissingId { get; }
    protected abstract string MissingId2 { get; }
    protected abstract TestEntry[] TestEntries { get; }

    // (prefix, expected first match)
    protected abstract (string Prefix, string Expected)[] PrefixCases { get; }

    // A path in the fixture and a different-case spelling of it, used when reloading while ignoring case
    protected abstract (string Path, string OtherCase) IgnoreCaseCase { get; }
    protected abstract (string Path, string OtherCase) IgnoreCaseCase2 { get; }

    private GitIndex OpenFixture() => GitIndex.Open(Fixture(this.IndexFixture), this.ObjectIdType);

    private static void AssertSorted(GitIndex index)
    {
        bool ignoreCase = (index.Capabilities & GitIndexCapabilities.IgnoreCase) != 0;
        var comparer = GitIndexEntryComparer.Get(ignoreCase);

        for (int i = 1; i < index.EntryCount; i++)
        {
            Assert.True(comparer.Compare(index[i - 1], index[i]) < 0, $"Entries {i - 1} and {i} are out of order.");
        }
    }

    private GitRepository InitMyRepo()
    {
        this.CreateSandbox(this.GetType().Name, null);

        var options = new GitRepositoryInitOptions
        {
            Flags = GitRepositoryInitFlags.MakePath,
            ObjectIDType = this.ObjectIdType
        };

        return this.CheckObjectIdType(GitRepository.InitRepository(Path.Combine(this.SandboxPath, "myrepo"), in options));
    }

    private GitRepository InitRepo(string name)
    {
        this.CreateSandbox(this.GetType().Name, null);

        var options = new GitRepositoryInitOptions
        {
            Flags = GitRepositoryInitFlags.MakePath,
            ObjectIDType = this.ObjectIdType
        };

        return this.CheckObjectIdType(GitRepository.InitRepository(Path.Combine(this.SandboxPath, name), in options));
    }

    // The SHA-256 variant, which is only built when SHA-256 is enabled
    private GitRepository CheckObjectIdType(GitRepository repo)
    {
        this.Repository = repo;

        Assert.SkipUnless(
            repo.ObjectIdType == this.ObjectIdType,
            "SHA-256 repositories are only created by the 'SHA256 GitObjectIDs' build configurations");

        return repo;
    }

    private GitObjectID Id(string id) => GitObjectID.Parse(id, this.ObjectIdType);

    [Fact]
    public void EmptyIndex()
    {
        this.CreateSandbox(this.GetType().Name, null);

        var index = GitIndex.Open(Path.Combine(this.SandboxPath, "in-memory-index"), this.ObjectIdType);

        Assert.False(index.IsOnDisk);
        Assert.Equal(0, index.EntryCount);
    }

    [Fact]
    public void DefaultTestIndex()
    {
        var index = this.OpenFixture();

        Assert.True(index.IsOnDisk);
        Assert.Equal(this.IndexEntryCount, index.EntryCount);
        AssertSorted(index);

        foreach (var expected in this.TestEntries)
        {
            ref readonly var entry = ref index[expected.Index];

            Assert.Equal(expected.Path, entry.Path);
            Assert.Equal(expected.ModifiedSeconds, entry.ModifiedTime.Seconds);
            Assert.Equal(expected.FileSize, entry.FileSize);
        }
    }

    [Fact]
    public void FindInExisting()
    {
        var index = this.OpenFixture();

        foreach (var expected in this.TestEntries)
        {
            Assert.True(index.TryFind(expected.Path, out int position));
            Assert.Equal(expected.Index, position);
        }
    }

    [Fact]
    public void FindInEmpty()
    {
        this.CreateSandbox(this.GetType().Name, null);

        var index = GitIndex.Open(Path.Combine(this.SandboxPath, "fake-index"), this.ObjectIdType);

        foreach (var expected in this.TestEntries)
        {
            Assert.False(index.TryFind(expected.Path, out _));
        }
    }

    [Fact]
    public void FindPrefix()
    {
        var index = this.OpenFixture();

        foreach (var (prefix, expected) in this.PrefixCases)
        {
            Assert.True(index.TryFindPrefix(prefix, out int position));
            Assert.Equal(expected, index[position].Path);
        }

        Assert.False(index.TryFindPrefix("blah", out _));
    }

    [Fact]
    public void Write()
    {
        this.CreateSandbox(this.GetType().Name, null);

        string rewrite = Path.Combine(this.SandboxPath, "index_rewrite");
        File.Copy(Fixture(this.IndexFixture), rewrite);

        var index = GitIndex.Open(rewrite, this.ObjectIdType);
        Assert.True(index.IsOnDisk);

        index.Write();

        Assert.Equal(File.ReadAllBytes(Fixture(this.IndexFixture)), File.ReadAllBytes(rewrite));
    }

    [Fact]
    public void Sort1()
    {
        this.CreateSandbox(this.GetType().Name, null);

        // sort the entries in an empty index
        var index = GitIndex.Open(Path.Combine(this.SandboxPath, "fake-index"), this.ObjectIdType);

        AssertSorted(index);
    }

    [Fact]
    public void Add()
    {
        var repo = this.InitMyRepo();
        var index = repo.Index;
        Assert.Equal(0, index.EntryCount);

        File.WriteAllText(Path.Combine(this.SandboxPath, "myrepo/test.txt"), "hey there\n");

        index.AddByPath("test.txt");

        Assert.Equal(1, index.EntryCount);
        Assert.Equal(this.Id(this.HeyThereId), index[0].Id);

        Assert.True(index.TryGetByPath("test.txt", 0, out var entry));
        Assert.Equal(this.Id(this.HeyThereId), entry.Id);
    }

    [Fact]
    public void AddFromBuffer()
    {
        var repo = this.InitMyRepo();
        var index = repo.Index;
        Assert.Equal(0, index.EntryCount);

        var entry = new GitIndexEntry { Mode = (uint)GitFileMode.Blob, Path = "test.txt" };
        index.AddFromBuffer(in entry, "hey there\n"u8);

        Assert.Equal(1, index.EntryCount);
        Assert.Equal(this.Id(this.HeyThereId), index[0].Id);
        Assert.Equal((uint)GitFileMode.Blob, index[0].Mode);

        Assert.True(index.TryGetByPath("test.txt", 0, out var returned));
        Assert.Equal(this.Id(this.HeyThereId), returned.Id);

        // The blob is in the repository
        var blob = Assert.IsType<GitBlob>(repo.ObjectLookup(this.Id(this.HeyThereId), GitObjectType.Blob));
        Assert.True(blob.TryGetSpan(out var content));
        Assert.Equal("hey there\n"u8, content);
    }

    [Fact]
    public void DirtyAndClean()
    {
        var repo = this.InitMyRepo();
        var index = repo.Index;

        // Not dirty after opening
        Assert.Equal(0, index.EntryCount);
        Assert.False(index.IsDirty);

        // Dirty after adding an entry
        var entry = new GitIndexEntry { Mode = (uint)GitFileMode.Blob, Path = "test.txt" };
        index.AddFromBuffer(in entry, "Hi.\n"u8);
        Assert.Equal(1, index.EntryCount);
        Assert.True(index.IsDirty);

        // Not dirty after writing
        index.Write();
        Assert.False(index.IsDirty);

        // Dirty after removing an entry
        index.RemoveByPath("test.txt");
        Assert.Equal(0, index.EntryCount);
        Assert.True(index.IsDirty);

        index.Write();
        Assert.False(index.IsDirty);

        // Stays clean after reading
        index.Read(false);
        Assert.False(index.IsDirty);

        // Stays dirty after an unforced read
        index.AddFromBuffer(in entry, "Hi.\n"u8);
        Assert.Equal(1, index.EntryCount);
        Assert.True(index.IsDirty);

        index.Read(false);
        Assert.True(index.IsDirty);

        // Clean after a forced read
        index.Read(true);
        Assert.False(index.IsDirty);
    }

    [Fact]
    public void DirtyFailsOptionally()
    {
        // Index is not dirty after opening
        this.InitSandbox(this.GetType().Name, null, "testrepo");
        var index = this.Repository.Index;

        // Index is dirty after adding an entry
        var entry = new GitIndexEntry { Mode = (uint)GitFileMode.Blob, Path = "test.txt" };
        index.AddFromBuffer(in entry, "Hi.\n"u8);
        Assert.True(index.IsDirty);

        this.Repository.CheckoutHead();

        // The index is dirty again after adding an entry
        index.AddFromBuffer(in entry, "Hi.\n"u8);
        Assert.True(index.IsDirty);

        GitOptions.OverrideForThread(new UnsavedIndexSafetyOverride());
        try
        {
            Assert.Throws<GitIndexDirtyException>(() => this.Repository.CheckoutHead());
        }
        finally
        {
            GitOptions.OverrideForThread(null);
        }
    }

    private sealed class UnsavedIndexSafetyOverride : GitOptions.IOverride
    {
        public bool? UnsavedIndexSafety => true;
    }

    [Fact]
    public void AddFromBufferResetEntry()
    {
        var repo = this.InitMyRepo();
        var index = repo.Index;

        File.WriteAllText(Path.Combine(this.SandboxPath, "myrepo/test.txt"), "here\n");
        index.AddByPath("test.txt");

        var entry = new GitIndexEntry { Mode = (uint)GitFileMode.Blob, Path = "test.txt" };
        index.AddFromBuffer(in entry, "hey there\n"u8);

        Assert.Equal(1, index.EntryCount);
        Assert.Equal(this.Id(this.HeyThereId), index[0].Id);
        Assert.Equal((uint)GitFileMode.Blob, index[0].Mode);

        // The stat data of the old entry is gone
        Assert.True(index.TryGetByPath("test.txt", 0, out var returned));
        Assert.Equal(this.Id(this.HeyThereId), returned.Id);
        Assert.Equal(0u, returned.Device);
        Assert.Equal(0u, returned.INode);
        Assert.Equal(0u, returned.UserId);
        Assert.Equal(0u, returned.GroupId);
        Assert.Equal(10u, returned.FileSize);
    }

    [Fact]
    public void AddBypathToABareRepositoryThrows()
    {
        using var bare = GitRepository.Open(Fixture("testrepo.git"));

        Assert.Throws<GitBareRepositoryException>(() => bare.Index.AddByPath("test.txt"));
    }

    [Fact]
    public void CannotAddInvalidFilename()
    {
        var repo = this.InitRepo("invalid");
        string workDir = repo.WorkingDirectory!;

        Directory.CreateDirectory(Path.Combine(workDir, "subdir"));
        Directory.CreateDirectory(Path.Combine(workDir, ".GIT"));
        Directory.CreateDirectory(Path.Combine(workDir, ".GiT"));

        foreach (string name in new[] { ".git/hello", ".GIT/hello", ".GiT/hello", "./.git/hello", "./foo", "./bar", "subdir/../bar" })
        {
            var index = repo.Index;
            Assert.Equal(0, index.EntryCount);

            string path = Path.Combine(workDir, name);
            File.WriteAllText(path, "");

            Assert.ThrowsAny<GitException>(() => index.AddByPath(name));

            File.Delete(path);
            Assert.Equal(0, index.EntryCount);
        }
    }

    [Fact]
    public void CannotAddProtectedInvalidFilename()
    {
        var repo = this.InitRepo("invalid");
        string workDir = repo.WorkingDirectory!;

        // Add a file to the repository so it can be referenced later
        var index = repo.Index;
        File.WriteAllText(Path.Combine(workDir, "dummy.txt"), "");
        index.AddByPath("dummy.txt");
        File.Delete(Path.Combine(workDir, "dummy.txt"));
        index.RemoveByPath("dummy.txt");

        repo.Config.Set("core.protectHFS", true);
        repo.Config.Set("core.protectNTFS", true);

        foreach (string name in new[] { ".git./hello", ".git\u202D/hello", "git~1/hello", ".git\u206F/hello", ".git::$INDEX_ALLOCATION/dummy-file" })
        {
            var entry = new GitIndexEntry { Path = name, Mode = (uint)GitFileMode.Blob, Id = this.Id(this.EmptyBlobId) };

            Assert.ThrowsAny<GitException>(() => index.Add(in entry));
            Assert.Equal(0, index.EntryCount);
        }
    }

    [Fact]
    public void WriteTreeInvalidUnownedIndex()
    {
        var index = new GitIndex(this.ObjectIdType);

        var entry = new GitIndexEntry { Path = "foo", Mode = (uint)GitFileMode.Blob, Id = this.Id(this.MissingId) };
        index.Add(in entry);

        var repo = this.InitRepo("invalid-id");

        Assert.ThrowsAny<GitException>(() => index.WriteTree(repo));
    }

    // Writing fails: a valid path goes into the index and is changed in place to an invalid one, which only
    // write-tree notices.
    private void AssertWriteFails(GitRepository repo, string invalidName)
    {
        var index = repo.Index;
        Assert.Equal(0, index.EntryCount);

        string validName = invalidName.Replace('/', '_').Replace(':', '!');
        string path = Path.Combine(repo.WorkingDirectory!, validName);

        File.WriteAllText(path, "");
        index.AddByPath(validName);

        Assert.True(index.TryFind(validName, out int position));

        // Kids, don't try this at home
        index.GetEntryForUpdate(position).Path = invalidName;

        Assert.ThrowsAny<GitException>(() => index.WriteTree());

        File.Delete(path);
        index.Clear();
    }

    [Fact]
    public void WriteInvalidFilename()
    {
        var repo = this.InitRepo("invalid");

        foreach (string name in new[] { ".git/hello", ".GIT/hello", ".GiT/hello", "./.git/hello", "./foo", "./bar", "foo/../bar" })
        {
            this.AssertWriteFails(repo, name);
        }
    }

    [Fact]
    public void HonorsProtectFilesystems()
    {
        var repo = this.InitRepo("invalid");

        repo.Config.Set("core.protectHFS", true);
        repo.Config.Set("core.protectNTFS", true);

        foreach (string name in new[] { ".git./hello", ".git\u202D/hello", "git~1/hello", ".git\u206F/hello", ".git::$INDEX_ALLOCATION/dummy-file" })
        {
            this.AssertWriteFails(repo, name);
        }
    }

    [Fact]
    public void ProtectNtfsOnByDefault()
    {
        var repo = this.InitRepo("invalid");

        this.AssertWriteFails(repo, ".git./hello");
        this.AssertWriteFails(repo, "git~1/hello");
    }

    [Fact]
    public void CanDisableProtectNtfs()
    {
        var repo = this.InitRepo("valid");

        File.WriteAllText(Path.Combine(repo.WorkingDirectory!, "git~1"), "steal the shortname");

        var index = repo.Index;
        repo.Config.Set("core.protectNTFS", false);

        index.AddByPath("git~1");
    }

    [Fact]
    public void RemoveEntry()
    {
        var repo = this.InitRepo("index_test");
        var index = repo.Index;
        Assert.Equal(0, index.EntryCount);

        File.WriteAllText(Path.Combine(repo.WorkingDirectory!, "hello"), "");
        index.AddByPath("hello");
        index.Write();

        index.Read(true);
        Assert.Equal(1, index.EntryCount);
        Assert.True(index.TryGetByPath("hello", 0, out _));

        Assert.True(index.Remove("hello", 0));
        index.Write();

        index.Read(true);
        Assert.Equal(0, index.EntryCount);
        Assert.False(index.TryGetByPath("hello", 0, out _));
    }

    [Fact]
    public void RemoveDirectory()
    {
        var repo = this.InitRepo("index_test");
        string workDir = repo.WorkingDirectory!;
        var index = repo.Index;
        Assert.Equal(0, index.EntryCount);

        Directory.CreateDirectory(Path.Combine(workDir, "a"));
        foreach (string name in new[] { "a/1.txt", "a/2.txt", "a/3.txt", "b.txt" })
        {
            File.WriteAllText(Path.Combine(workDir, name), "");
            index.AddByPath(name);
        }

        index.Write();

        index.Read(true);
        Assert.Equal(4, index.EntryCount);
        Assert.True(index.TryGetByPath("a/1.txt", 0, out _));
        Assert.True(index.TryGetByPath("a/2.txt", 0, out _));
        Assert.True(index.TryGetByPath("b.txt", 0, out _));

        Assert.True(index.Remove("a/1.txt", 0));
        index.Write();

        index.Read(true);
        Assert.Equal(3, index.EntryCount);
        Assert.False(index.TryGetByPath("a/1.txt", 0, out _));
        Assert.True(index.TryGetByPath("a/2.txt", 0, out _));
        Assert.True(index.TryGetByPath("b.txt", 0, out _));

        index.RemoveDirectory("a", 0);
        index.Write();

        index.Read(true);
        Assert.Equal(1, index.EntryCount);
        Assert.False(index.TryGetByPath("a/1.txt", 0, out _));
        Assert.False(index.TryGetByPath("a/2.txt", 0, out _));
        Assert.True(index.TryGetByPath("b.txt", 0, out _));
    }

    [Fact]
    public void PreservesCase()
    {
        var repo = this.InitMyRepo();
        string workDir = repo.WorkingDirectory!;
        var index = repo.Index;

        bool ignoreCase = (index.Capabilities & GitIndexCapabilities.IgnoreCase) != 0;

        File.WriteAllText(Path.Combine(workDir, "test.txt"), "hey there\n");
        index.AddByPath("test.txt");

        File.Move(Path.Combine(workDir, "test.txt"), Path.Combine(workDir, "TEST.txt"));
        File.WriteAllText(Path.Combine(workDir, "TEST.txt"), "hello again\n");
        index.AddByPath("TEST.txt");

        Assert.Equal(ignoreCase ? 1 : 2, index.EntryCount);

        // The path doesn't change without an explicit remove
        Assert.True(index.TryGetByPath("test.txt", 0, out var entry));
        Assert.Equal("test.txt", entry.Path);

        Assert.True(index.TryGetByPath("TEST.txt", 0, out entry));
        Assert.Equal(ignoreCase ? "test.txt" : "TEST.txt", entry.Path);
    }

    [Fact]
    public void PreservesCaseWhenIgnoringCase()
    {
        // Preserves the case of a path, on an index that ignores case whatever the file system
        var repo = this.InitMyRepo();
        string workDir = repo.WorkingDirectory!;
        var index = repo.Index;
        index.Capabilities |= GitIndexCapabilities.IgnoreCase;

        File.WriteAllText(Path.Combine(workDir, "test.txt"), "hey there\n");
        index.AddByPath("test.txt");

        File.Move(Path.Combine(workDir, "test.txt"), Path.Combine(workDir, "TEST.txt"));
        File.WriteAllText(Path.Combine(workDir, "TEST.txt"), "hello again\n");
        index.AddByPath("TEST.txt");

        Assert.Equal(1, index.EntryCount);

        Assert.True(index.TryGetByPath("TEST.txt", 0, out var entry));
        Assert.Equal("test.txt", entry.Path);
    }

    [Fact]
    public void ELocked()
    {
        var repo = this.InitMyRepo();
        var index = repo.Index;

        // Lock the index file, so that taking the lock fails
        using (new GitFileBuffer(index.Path!, 0, UnixFileMode.UserRead | UnixFileMode.UserWrite))
        {
            Assert.Throws<GitIndexLockedException>(index.Write);
        }
    }

    [Fact]
    public void ReloadFromDisk()
    {
        this.CreateSandbox(this.GetType().Name, null);

        string workDir = Path.Combine(this.SandboxPath, "myrepo");
        Directory.CreateDirectory(workDir);
        File.WriteAllText(Path.Combine(workDir, "a.txt"), "a\n");
        File.WriteAllText(Path.Combine(workDir, "b.txt"), "b\n");

        var options = new GitRepositoryInitOptions { ObjectIDType = this.ObjectIdType };
        var repo = this.CheckObjectIdType(GitRepository.InitRepository(workDir, in options));

        var writeIndex = repo.Index;
        Assert.False(writeIndex.IsOnDisk);

        var readIndex = GitIndex.Open(writeIndex.Path!, this.ObjectIdType);
        Assert.False(readIndex.IsOnDisk);

        // Stage two new files in the write index
        writeIndex.AddByPath("a.txt");
        writeIndex.AddByPath("b.txt");
        Assert.Equal(2, writeIndex.EntryCount);

        // Persist the changes to disk
        writeIndex.Write();
        Assert.True(writeIndex.IsOnDisk);

        // Sync the changes back into the index that was read
        Assert.Equal(0, readIndex.EntryCount);

        readIndex.Read(true);
        Assert.True(readIndex.IsOnDisk);
        Assert.Equal(2, readIndex.EntryCount);

        // Remove the index file, and sync again
        File.Delete(writeIndex.Path!);

        readIndex.Read(true);
        Assert.False(readIndex.IsOnDisk);
        Assert.Equal(0, readIndex.EntryCount);
    }

    [Fact]
    public void ReloadWhileIgnoringCase()
    {
        var (path, otherCase) = this.IgnoreCaseCase;
        var index = this.OpenFixture();
        AssertSorted(index);

        var caps = index.Capabilities;
        index.Capabilities = caps & ~GitIndexCapabilities.IgnoreCase;
        index.Read(true);
        AssertSorted(index);
        Assert.True(index.TryGetByPath(path, 0, out _));
        Assert.False(index.TryGetByPath(otherCase, 0, out _));

        index.Capabilities = caps | GitIndexCapabilities.IgnoreCase;
        index.Read(true);
        AssertSorted(index);
        Assert.True(index.TryGetByPath(path, 0, out _));
        Assert.True(index.TryGetByPath(otherCase, 0, out _));
    }

    [Fact]
    public void ChangeIgnoreCaseOnInstance()
    {
        var (path, otherCase) = this.IgnoreCaseCase;
        var (path2, otherCase2) = this.IgnoreCaseCase2;
        var index = this.OpenFixture();
        AssertSorted(index);

        var caps = index.Capabilities;
        index.Capabilities = caps & ~GitIndexCapabilities.IgnoreCase;
        Assert.Equal(GitIndexCapabilities.None, index.Capabilities & GitIndexCapabilities.IgnoreCase);
        AssertSorted(index);
        Assert.True(index.TryGetByPath(path, 0, out _));
        Assert.False(index.TryGetByPath(otherCase, 0, out _));
        Assert.True(index.TryGetByPath(path2, 0, out _));
        Assert.False(index.TryGetByPath(otherCase2, 0, out _));

        index.Capabilities = caps | GitIndexCapabilities.IgnoreCase;
        Assert.Equal(GitIndexCapabilities.IgnoreCase, index.Capabilities & GitIndexCapabilities.IgnoreCase);
        AssertSorted(index);
        Assert.True(index.TryGetByPath(path2, 0, out var entry));
        Assert.Equal(path2, entry.Path);
        Assert.True(index.TryGetByPath(otherCase2, 0, out entry));
        Assert.Equal(path2, entry.Path);
    }

    [Fact]
    public void CanLockIndex()
    {
        this.InitSandbox(this.GetType().Name, null, "testrepo.git");

        var index = this.Repository.Index;

        using (var one = new GitIndexWriter(index))
        {
            Assert.Throws<GitIndexLockedException>(() => new GitIndexWriter(index));
            Assert.Throws<GitIndexLockedException>(index.Write);

            one.Commit();
        }

        index.Write();
    }

    [Fact]
    public void CanIterate()
    {
        var index = this.OpenFixture();
        var entries = this.TestEntries;

        int position = 0, found = 0;

        foreach (ref readonly var entry in index)
        {
            if (found < entries.Length && position == entries[found].Index)
            {
                Assert.Equal(entries[found].Path, entry.Path);
                Assert.Equal(entries[found].ModifiedSeconds, entry.ModifiedTime.Seconds);
                Assert.Equal(entries[found].FileSize, entry.FileSize);
                found++;
            }

            position++;
        }

        Assert.Equal(entries.Length, found);
        Assert.Equal(index.EntryCount, position);
    }

    [Fact]
    public void CanModifyWhileIterating()
    {
        var index = this.OpenFixture();

        using var enumerator = index.GetEnumerator();
        int expected = index.EntryCount;

        // Add a new entry and change another; the enumerator works on a snapshot from when it was created.
        var entry = new GitIndexEntry { Path = "newfile", Mode = (uint)GitFileMode.Blob, Id = this.Id(this.MissingId) };
        index.Add(in entry);

        entry.Path = "Makefile";
        entry.Id = this.Id(this.MissingId2);
        index.Add(in entry);

        int seen = 0;

        while (enumerator.MoveNext())
        {
            seen++;
        }

        Assert.Equal(expected, seen);
        Assert.Equal(expected + 1, index.EntryCount);
    }
}

public class IndexTests : IndexTestsBase
{
    protected override GitObjectIDType ObjectIdType => GitObjectIDType.SHA1;
    protected override string IndexFixture => "testrepo.git/index";
    protected override int IndexEntryCount => 109;
    protected override string HeyThereId => "a8233120f6ad708f843d861ce2b7228ec4e3dec6";
    protected override string EmptyBlobId => "e69de29bb2d1d6434b8b29ae775ad8c2e48c5391";
    protected override string MissingId => "8312e0a89a9cbab77c732b6bc39b51a783e3a318";
    protected override string MissingId2 => "4141414141414141414141414141414141414141";

    protected override TestEntry[] TestEntries =>
    [
        new(4, "Makefile", 5064, 0x4C3F7F33),
        new(6, "git.git-authors", 2709, 0x4C3F7F33),
        new(36, "src/index.c", 10014, 0x4C43368D),
        new(48, "src/revobject.h", 1448, 0x4C3F7FE2),
        new(62, "tests/Makefile", 2631, 0x4C3F7F33)
    ];

    protected override (string Prefix, string Expected)[] PrefixCases =>
    [
        ("src", "src/block-sha1/sha1.c"),
        ("src/co", "src/commit.c")
    ];

    protected override (string Path, string OtherCase) IgnoreCaseCase => (".HEADER", ".header");
    protected override (string Path, string OtherCase) IgnoreCaseCase2 => ("COPYING", "copying");

    [Fact]
    public void GitGitIndex()
    {
        var index = GitIndex.Open(Fixture("gitgit.index"));

        Assert.True(index.IsOnDisk);
        Assert.Equal(1437, index.EntryCount);
        Assert.NotNull(index.Tree);
    }

    [Fact]
    public void AddIssue1397()
    {
        this.InitSandbox(nameof(IndexTests), null, "issue_1397");

        this.Repository.Config.Set("core.autocrlf", true);

        var index = this.Repository.Index;

        // git hash-object crlf_file.txt
        var expected = GitObjectID.Parse("8312e0889a9cbab77c732b6bc39b51a683e3a318", GitObjectIDType.SHA1);

        Assert.True(index.TryGetByPath("crlf_file.txt", 0, out var entry));
        Assert.Equal(expected, entry.Id);

        index.AddByPath("crlf_file.txt");

        Assert.True(index.TryGetByPath("crlf_file.txt", 0, out entry));
        Assert.Equal(expected, entry.Id);
    }

    [Fact]
    public void CorruptedExtension()
    {
        Assert.Throws<GitIndexException>(() => GitIndex.Open(Fixture("bad.index")));
    }

    [Fact]
    public void ChangeIgnoreCaseOnInstanceFindsOtherCaseInDirectories()
    {
        // The rest of the case change, which uses a path in a directory.
        var index = GitIndex.Open(Fixture(this.IndexFixture));

        index.Capabilities = GitIndexCapabilities.None;
        Assert.True(index.TryGetByPath("src/common.h", 0, out _));
        Assert.False(index.TryGetByPath("SRC/Common.h", 0, out _));

        index.Capabilities = GitIndexCapabilities.IgnoreCase;
        Assert.True(index.TryGetByPath("SRC/Common.h", 0, out var entry));
        Assert.Equal("src/common.h", entry.Path);
    }
}

public class IndexSha256Tests : IndexTestsBase
{
    protected override GitObjectIDType ObjectIdType => GitObjectIDType.SHA256;
    protected override string IndexFixture => "git-sha256.index";
    protected override int IndexEntryCount => 4344;
    protected override string HeyThereId => "aea29dc305d40e362df25c3fdeed5502fd56b182af01b7740d297a24459333c5";
    protected override string EmptyBlobId => "473a0f4c3be8a93681a267e3b1e9a7dcda1185436fe141f7749120a303721813";
    protected override string MissingId => "8312e0a89a9cbab77c732b6bc39b51a783e3a318a847f46cba7614cac9814291";
    protected override string MissingId2 => "4141414141414141414141414141414141414141414141414141414141414141";

    protected override TestEntry[] TestEntries =>
    [
        new(892, "Makefile", 120084, 0x642c3a6e),
        new(1542, "git.c", 27432, 0x642c3a6e),
        new(1737, "perl/Git.pm", 48084, 0x642c3a6e),
        new(1961, "t/Makefile", 4711, 0x642c3a6e),
        new(4343, "zlib.c", 6271, 0x642c3a6f)
    ];

    protected override (string Prefix, string Expected)[] PrefixCases =>
    [
        ("Documentation", "Documentation/.gitattributes"),
        ("contrib/RE", "contrib/README")
    ];

    protected override (string Path, string OtherCase) IgnoreCaseCase => ("contrib/README", "CONTRIB/readme");
    protected override (string Path, string OtherCase) IgnoreCaseCase2 => ("config.h", "CONFIG.H");
}
