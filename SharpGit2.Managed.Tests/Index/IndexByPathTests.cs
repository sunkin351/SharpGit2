using SharpGit2.Managed.Index;
using SharpGit2.Managed.Submodule;
using SharpGit2.Managed.Tests.Submodule;

namespace SharpGit2.Managed.Tests.Index;

/// <summary>
/// Tests of looking up index entries by path.
/// </summary>
/// <remarks>
/// The tests that need core.ignorecase run with an index that ignores case on any file system. The files are created
/// with the case they're added with, which only matters for the lookup on a case-sensitive file system.
/// </remarks>
public class IndexByPathTests : SubmoduleTestBase
{
    private readonly GitIndex index;

    public IndexByPathTests()
    {
        this.SetupFixtureSubmod2();

        this.index = this.Repository.Index;
    }

    private void MakeWorkDirFile(string path, string content)
    {
        string fullPath = Path.Combine(this.SandboxPath, path);

        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);
    }

    private void IgnoreCase()
    {
        this.index.Capabilities |= GitIndexCapabilities.IgnoreCase;
    }

    [Fact]
    public void AddDirectory()
    {
        Assert.Throws<GitDirectoryException>(() => this.index.AddByPath("just_a_dir"));
    }

    [Fact]
    public void AddSubmodule()
    {
        const string name = "sm_changed_head";

        var status = this.Repository.Submodules.GetStatus(name, 0);
        Assert.Equal(GitSubmoduleStatus.WorkDirModified, status & GitSubmoduleStatus.WorkDirModified);

        this.index.AddByPath(name);

        status = this.Repository.Submodules.GetStatus(name, 0);
        Assert.Equal((GitSubmoduleStatus)0, status & GitSubmoduleStatus.WorkDirModified);
    }

    [Fact]
    public void AddSubmoduleUnregistered()
    {
        const string name = "not-submodule";
        const string head = "68e92c611b80ee1ed8f38314ff9577f0d15b2444";

        this.index.AddByPath(name);

        Assert.True(this.index.TryGetByPath(name, 0, out var entry));
        Assert.Equal(head, entry.Id.ToString());
        Assert.Equal(name, entry.Path);
        Assert.Equal((uint)GitFileMode.Commit, entry.Mode);
    }

    [Fact]
    public void AddKeepsExistingCase()
    {
        this.IgnoreCase();

        this.MakeWorkDirFile("just_a_dir/file1.txt", "This is a file");
        this.index.AddByPath("just_a_dir/file1.txt");

        Assert.True(this.index.TryGetByPath("just_a_dir/file1.txt", 0, out var entry));
        Assert.Equal("just_a_dir/file1.txt", entry.Path);

        this.MakeWorkDirFile("just_a_dir/FILE1.txt", "Updated!");
        this.index.AddByPath("just_a_dir/FILE1.txt");

        Assert.True(this.index.TryGetByPath("just_a_dir/FILE1.txt", 0, out entry));
        Assert.Equal("just_a_dir/file1.txt", entry.Path);
    }

    [Fact]
    public void AddHonorsExistingCase()
    {
        this.IgnoreCase();

        this.MakeWorkDirFile("just_a_dir/File1.txt", "This is a file");
        this.MakeWorkDirFile("JUST_A_DIR/file2.txt", "This is another file");
        this.MakeWorkDirFile("Just_A_Dir/FILE3.txt", "This is another file");

        this.index.AddByPath("just_a_dir/File1.txt");
        this.index.AddByPath("JUST_A_DIR/file2.txt");
        this.index.AddByPath("Just_A_Dir/FILE3.txt");

        Assert.True(this.index.TryGetByPath("just_a_dir/File1.txt", 0, out var entry));
        Assert.Equal("just_a_dir/File1.txt", entry.Path);

        Assert.True(this.index.TryGetByPath("JUST_A_DIR/file2.txt", 0, out entry));
        Assert.Equal("just_a_dir/file2.txt", entry.Path);

        Assert.True(this.index.TryGetByPath("Just_A_Dir/FILE3.txt", 0, out entry));
        Assert.Equal("just_a_dir/FILE3.txt", entry.Path);

        this.MakeWorkDirFile("Just_A_Dir/file3.txt", "Rewritten");
        this.index.AddByPath("Just_A_Dir/file3.txt");

        Assert.True(this.index.TryGetByPath("Just_A_Dir/file3.txt", 0, out entry));
        Assert.Equal("just_a_dir/FILE3.txt", entry.Path);
    }

    private void AddDummy(string path)
    {
        var dummy = new GitIndexEntry
        {
            Mode = (uint)GitFileMode.Blob,
            Id = GitObjectID.Parse("f990a25a74d1a8281ce2ab018ea8df66795cd60b", GitObjectIDType.SHA1),
            Path = path
        };

        this.index.Add(in dummy);
    }

    [Fact]
    public void AddHonorsExistingCase2()
    {
        this.IgnoreCase();

        // Add() doesn't canonicalize directories
        this.AddDummy("Just_a_dir/file0.txt");
        this.AddDummy("just_a_dir/fileA.txt");
        this.AddDummy("Just_A_Dir/fileB.txt");
        this.AddDummy("JUST_A_DIR/fileC.txt");
        this.AddDummy("just_A_dir/fileD.txt");
        this.AddDummy("JUST_a_DIR/fileE.txt");

        this.MakeWorkDirFile("just_a_dir/File1.txt", "This is a file");
        this.MakeWorkDirFile("JUST_A_DIR/file2.txt", "This is another file");
        this.MakeWorkDirFile("Just_A_Dir/FILE3.txt", "This is another file");
        this.MakeWorkDirFile("JusT_A_DIR/FILE4.txt", "And another file");

        this.index.AddByPath("just_a_dir/File1.txt");
        this.index.AddByPath("JUST_A_DIR/file2.txt");
        this.index.AddByPath("Just_A_Dir/FILE3.txt");
        this.index.AddByPath("JusT_A_DIR/FILE4.txt");

        Assert.True(this.index.TryGetByPath("just_a_dir/File1.txt", 0, out var entry));
        Assert.Equal("just_a_dir/File1.txt", entry.Path);

        Assert.True(this.index.TryGetByPath("JUST_A_DIR/file2.txt", 0, out entry));
        Assert.Equal("JUST_A_DIR/file2.txt", entry.Path);

        Assert.True(this.index.TryGetByPath("Just_A_Dir/FILE3.txt", 0, out entry));
        Assert.Equal("Just_A_Dir/FILE3.txt", entry.Path);

        this.MakeWorkDirFile("Just_A_Dir/file3.txt", "Rewritten");
        this.index.AddByPath("Just_A_Dir/file3.txt");

        Assert.True(this.index.TryGetByPath("Just_A_Dir/file3.txt", 0, out entry));
        Assert.Equal("Just_A_Dir/FILE3.txt", entry.Path);
    }

    [Fact]
    public void AddHonorsExistingCase3()
    {
        this.IgnoreCase();

        this.AddDummy("just_a_dir/filea.txt");
        this.AddDummy("Just_A_Dir/fileB.txt");
        this.AddDummy("just_A_DIR/FILEC.txt");
        this.AddDummy("Just_a_DIR/FileD.txt");

        this.MakeWorkDirFile("just_a_dir/fILEE.txt", "This is a file");

        this.index.AddByPath("just_a_dir/fILEE.txt");

        Assert.True(this.index.TryGetByPath("JUST_A_DIR/fILEE.txt", 0, out var entry));
        Assert.Equal("just_a_dir/fILEE.txt", entry.Path);
    }

    [Fact]
    public void AddHonorsExistingCase4()
    {
        this.IgnoreCase();

        this.AddDummy("just_a_dir/a/b/c/d/e/file1.txt");
        this.AddDummy("just_a_dir/a/B/C/D/E/file2.txt");

        this.MakeWorkDirFile("just_a_dir/A/b/Z/y/X/foo.txt", "This is a file");

        this.index.AddByPath("just_a_dir/A/b/Z/y/X/foo.txt");

        Assert.True(this.index.TryGetByPath("just_a_dir/A/b/Z/y/X/foo.txt", 0, out var entry));
        Assert.Equal("just_a_dir/a/b/Z/y/X/foo.txt", entry.Path);
    }

    [Fact]
    public void CaseIsKeptWhenNotIgnoringCase()
    {
        this.AddDummy("just_a_dir/a/b/file1.txt");

        this.MakeWorkDirFile("just_a_dir/A/B/file2.txt", "This is a file");
        this.index.AddByPath("just_a_dir/A/B/file2.txt");

        Assert.True(this.index.TryGetByPath("just_a_dir/A/B/file2.txt", 0, out var entry));
        Assert.Equal("just_a_dir/A/B/file2.txt", entry.Path);
    }

    private static void SetExecutable(string path)
    {
        File.SetUnixFileMode(path, File.GetUnixFileMode(path) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
    }

    [Fact]
    public void AddHonorsMode()
    {
        Assert.True(this.index.TryGetByPath("README.txt", 0, out var entry));

        entry.Mode = (uint)GitFileMode.BlobExecutable;

        SetExecutable(Path.Combine(this.SandboxPath, "README.txt"));

        this.index.Add(in entry);
        this.index.Write();

        this.MakeWorkDirFile("README.txt", "Modified but still executable");

        this.index.AddByPath("README.txt");
        this.index.Write();

        Assert.True(this.index.TryGetByPath("README.txt", 0, out entry));
        Assert.Equal((uint)GitFileMode.BlobExecutable, entry.Mode);
    }

    [Fact]
    public void AddHonorsConflictMode()
    {
        Assert.True(this.index.TryGetByPath("README.txt", 0, out var entry));

        entry.Mode = (uint)GitFileMode.BlobExecutable;

        SetExecutable(Path.Combine(this.SandboxPath, "README.txt"));

        this.index.RemoveByPath("README.txt");

        for (int stage = 1; stage <= 3; stage++)
        {
            entry.Flags = (GitIndexEntryFlags)(stage << 12);
            this.index.Add(in entry);
        }

        this.index.Write();

        this.MakeWorkDirFile("README.txt", "Modified but still executable");

        this.index.AddByPath("README.txt");
        this.index.Write();

        Assert.True(this.index.TryGetByPath("README.txt", 0, out entry));
        Assert.Equal((uint)GitFileMode.BlobExecutable, entry.Mode);
    }

    [Fact]
    public void AddHonorsSymlink()
    {
        // Only meaningful without symlink support: the file stands for the link.
        this.Repository!.Config.Set("core.symlinks", false);

        var index = this.Repository.Index;
        index.Capabilities = GitIndexCapabilities.FromOwner;

        Assert.True(index.TryGetByPath("README.txt", 0, out var entry));

        entry.Mode = (uint)GitFileMode.Link;

        index.Add(in entry);
        index.Write();

        this.MakeWorkDirFile("README.txt", "Modified but still a (fake) symlink");

        index.AddByPath("README.txt");
        index.Write();

        Assert.True(index.TryGetByPath("README.txt", 0, out entry));
        Assert.Equal((uint)GitFileMode.Link, entry.Mode);
    }
}
