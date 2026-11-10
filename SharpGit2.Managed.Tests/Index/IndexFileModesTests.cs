using System.Text;

using SharpGit2.Managed.Index;

namespace SharpGit2.Managed.Tests.Index;

/// <summary>
/// Tests of the file modes stored in the index, with and without core.filemode.
/// </summary>
public class IndexFileModesTests : SharpGit2RepositoryTestBase
{
    private const UnixFileMode Mode644 = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
    private const UnixFileMode Mode755 = Mode644 | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;

    public IndexFileModesTests()
    {
        this.InitSandbox(nameof(IndexFileModesTests), null, "filemodes");
    }

    [Fact]
    public void Read()
    {
        var index = this.Repository!.Index;
        bool[] expected = [false, true, false, true, false, true];

        Assert.Equal(6, index.EntryCount);

        for (int i = 0; i < 6; i++)
        {
            Assert.Equal(expected[i], (index[i].Mode & 0x40) != 0);
        }
    }

    private void ReplaceFileWithMode(string fileName, string backup, UnixFileMode mode)
    {
        string path = Path.Combine(this.SandboxPath, fileName);

        File.Move(path, Path.Combine(this.SandboxPath, backup));

        using var stream = new FileStream(path, new FileStreamOptions
        {
            Mode = FileMode.Create,
            Access = FileAccess.Write,
            UnixCreateMode = mode
        });

        stream.Write(Encoding.UTF8.GetBytes($"{fileName} as {mode} ({Random.Shared.Next()})"));
    }

    private void WriteFileWithMode(string fileName, UnixFileMode mode)
    {
        using var stream = new FileStream(Path.Combine(this.SandboxPath, fileName), new FileStreamOptions
        {
            Mode = FileMode.Create,
            Access = FileAccess.Write,
            UnixCreateMode = mode
        });

        stream.Write("blah"u8);
    }

    private static void AddAndCheckMode(GitIndex index, string fileName, GitFileMode expected)
    {
        index.AddByPath(fileName);

        Assert.True(index.TryFind(fileName, out int position));
        Assert.Equal((uint)expected, index[position].Mode);
    }

    [Fact]
    public void Untrusted()
    {
        this.Repository!.Config.Set("core.filemode", false);

        var index = this.Repository.Index;
        Assert.NotEqual(GitIndexCapabilities.None, index.Capabilities & GitIndexCapabilities.NoFileMode);

        // Case 1: adding 0644 over an existing 0644 gives 0644
        this.ReplaceFileWithMode("exec_off", "exec_off.0", Mode644);
        AddAndCheckMode(index, "exec_off", GitFileMode.Blob);

        // Case 2: adding 0644 over an existing 0755 gives 0755
        this.ReplaceFileWithMode("exec_on", "exec_on.0", Mode644);
        AddAndCheckMode(index, "exec_on", GitFileMode.BlobExecutable);

        // Case 3: adding 0755 over an existing 0644 gives 0644
        this.ReplaceFileWithMode("exec_off", "exec_off.1", Mode755);
        AddAndCheckMode(index, "exec_off", GitFileMode.Blob);

        // Case 4: adding 0755 over an existing 0755 gives 0755
        this.ReplaceFileWithMode("exec_on", "exec_on.1", Mode755);
        AddAndCheckMode(index, "exec_on", GitFileMode.BlobExecutable);

        // 5 - add new 0644 -> expect 0644
        this.WriteFileWithMode("new_off", Mode644);
        AddAndCheckMode(index, "new_off", GitFileMode.Blob);

        // Case 6: adding a new 0755 file gives 0644 if core.filemode is false
        this.WriteFileWithMode("new_on", Mode755);
        AddAndCheckMode(index, "new_on", GitFileMode.Blob);
    }

    [Fact]
    public void Trusted()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "chmod isn't supported");

        this.Repository!.Config.Set("core.filemode", true);

        var index = this.Repository.Index;
        Assert.Equal(GitIndexCapabilities.None, index.Capabilities & GitIndexCapabilities.NoFileMode);

        // Case 1: adding 0644 over an existing 0644 gives 0644
        this.ReplaceFileWithMode("exec_off", "exec_off.0", Mode644);
        AddAndCheckMode(index, "exec_off", GitFileMode.Blob);

        // Case 2: adding 0644 over an existing 0755 gives 0644
        this.ReplaceFileWithMode("exec_on", "exec_on.0", Mode644);
        AddAndCheckMode(index, "exec_on", GitFileMode.Blob);

        // Case 3: adding 0755 over an existing 0644 gives 0755
        this.ReplaceFileWithMode("exec_off", "exec_off.1", Mode755);
        AddAndCheckMode(index, "exec_off", GitFileMode.BlobExecutable);

        // Case 4: adding 0755 over an existing 0755 gives 0755
        this.ReplaceFileWithMode("exec_on", "exec_on.1", Mode755);
        AddAndCheckMode(index, "exec_on", GitFileMode.BlobExecutable);

        // 5 - add new 0644 -> expect 0644
        this.WriteFileWithMode("new_off", Mode644);
        AddAndCheckMode(index, "new_off", GitFileMode.Blob);

        // 6 - add new 0755 -> expect 0755
        this.WriteFileWithMode("new_on", Mode755);
        AddAndCheckMode(index, "new_on", GitFileMode.BlobExecutable);
    }

    private static void AddEntryAndCheckMode(GitIndex index, bool fromFile, GitFileMode mode)
    {
        GitIndexEntry entry;

        // Copy an existing entry to test Add(), or start from scratch to test AddFromBuffer()
        if (fromFile)
        {
            Assert.True(index.TryFind("exec_off", out int position));
            entry = index[position];
        }
        else
        {
            entry = default;
        }

        entry.Path = "filemodes/explicit_test";
        entry.Mode = (uint)mode;

        if (fromFile)
        {
            index.Add(in entry);
        }
        else
        {
            index.AddFromBuffer(in entry, "hey there\n"u8);
        }

        Assert.True(index.TryFind("filemodes/explicit_test", out int newPosition));
        Assert.Equal((uint)mode, index[newPosition].Mode);
    }

    [Fact]
    public void Explicit()
    {
        // The mode is given explicitly, so these work everywhere
        this.Repository!.Config.Set("core.filemode", false);

        var index = this.Repository.Index;

        // Each of these overwrites the same entry
        AddEntryAndCheckMode(index, true, GitFileMode.Blob);
        AddEntryAndCheckMode(index, true, GitFileMode.BlobExecutable);
        AddEntryAndCheckMode(index, true, GitFileMode.Blob);
        AddEntryAndCheckMode(index, false, GitFileMode.BlobExecutable);
        AddEntryAndCheckMode(index, false, GitFileMode.Blob);
    }

    [Fact]
    public void Invalid()
    {
        var index = this.Repository!.Index;

        // A dummy file, for a valid id
        File.WriteAllText(Path.Combine(this.SandboxPath, "dummy-file.txt"), "new-file\n");
        index.AddByPath("dummy-file.txt");
        Assert.True(index.TryGetByPath("dummy-file.txt", 0, out var dummy));

        var entry = new GitIndexEntry { Path = "foo", Mode = (uint)GitObjectType.Blob, Id = dummy.Id };
        Assert.Throws<GitIndexException>(() => index.Add(in entry));

        entry.Mode = (uint)GitFileMode.Blob;
        index.Add(in entry);
    }

    [Fact]
    public void FromBufferRequiresFiles()
    {
        var index = this.Repository!.Index;
        byte[] content = "hey there\n"u8.ToArray();

        // Regular blob
        var entry = new GitIndexEntry { Path = "dummy-file.txt", Mode = (uint)GitFileMode.Blob };
        index.AddFromBuffer(in entry, content);

        Assert.True(index.TryGetByPath("dummy-file.txt", 0, out var returned));
        Assert.Equal("dummy-file.txt", returned.Path);
        Assert.Equal((uint)GitFileMode.Blob, returned.Mode);

        // Executable blob
        entry.Mode = (uint)GitFileMode.BlobExecutable;
        index.AddFromBuffer(in entry, content);

        Assert.True(index.TryGetByPath("dummy-file.txt", 0, out returned));
        Assert.Equal((uint)GitFileMode.BlobExecutable, returned.Mode);

        // Links are also acceptable
        entry.Path = "dummy-link.txt";
        entry.Mode = (uint)GitFileMode.Link;
        index.AddFromBuffer(in entry, content);

        Assert.True(index.TryGetByPath("dummy-link.txt", 0, out returned));
        Assert.Equal((uint)GitFileMode.Link, returned.Mode);

        // Trees are rejected
        entry.Path = "invalid_mode.txt";
        entry.Mode = (uint)GitFileMode.Tree;
        Assert.Throws<GitIndexException>(() => index.AddFromBuffer(in entry, content));
        Assert.False(index.TryGetByPath("invalid_mode.txt", 0, out _));

        // Submodules are rejected
        entry.Mode = (uint)GitFileMode.Commit;
        Assert.Throws<GitIndexException>(() => index.AddFromBuffer(in entry, content));
        Assert.False(index.TryGetByPath("invalid_mode.txt", 0, out _));
    }
}
