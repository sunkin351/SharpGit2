using System.Buffers.Binary;
using System.IO.Compression;

using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Tests.Internal;

public sealed class GitFileBufferTests : IDisposable
{
    private const UnixFileMode ReadOnlyMode = UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead;

    private readonly string directory = Path.Combine(Path.GetTempPath(), $"{nameof(GitFileBufferTests)}_{Guid.NewGuid():N}");

    public GitFileBufferTests()
    {
        Directory.CreateDirectory(this.directory);
    }

    public void Dispose()
    {
        foreach (string file in Directory.EnumerateFiles(this.directory))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(this.directory, true);
    }

    private string[] Files() => Directory.GetFiles(this.directory).Select(Path.GetFileName).Order().ToArray()!;

    [Fact(DisplayName = "Temporary: Commit moves the file to the target")]
    public void TemporaryCommit()
    {
        string target = Path.Combine(this.directory, "target");

        using (var buffer = new GitFileBuffer(Path.Combine(this.directory, "tmp"), GitFileBuffer.Flags.Temporary, ReadOnlyMode))
        {
            buffer.Write("hello"u8);

            Assert.False(File.Exists(target));

            buffer.Commit(target);

            Assert.True(buffer.DidRename);
        }

        Assert.Equal(["target"], this.Files());
        Assert.Equal("hello", File.ReadAllText(target));
    }

    [Fact(DisplayName = "Temporary: Commit with compression writes a complete zlib stream")]
    public void TemporaryCommitCompressed()
    {
        string target = Path.Combine(this.directory, "target");
        byte[] data = Enumerable.Range(0, 100_000).Select(i => (byte)(i % 251)).ToArray();

        using (var buffer = new GitFileBuffer(
                   Path.Combine(this.directory, "tmp"),
                   GitFileBuffer.Flags.Temporary | GitFileBuffer.Flags.FSync,
                   ReadOnlyMode,
                   new ZLibCompressionOptions()))
        {
            buffer.Write(data);
            buffer.Commit(target);
        }

        byte[] compressed = File.ReadAllBytes(target);

        using var zlib = new ZLibStream(new MemoryStream(compressed), CompressionMode.Decompress);
        using var result = new MemoryStream();

        zlib.CopyTo(result);

        Assert.Equal(data, result.ToArray());

        // ZLibStream silently accepts truncated input, so also check for the Adler-32 trailer that finishes the stream.
        uint a = 1, b = 0;
        foreach (byte value in data)
        {
            a = (a + value) % 65521;
            b = (b + a) % 65521;
        }

        Assert.Equal((b << 16) | a, BinaryPrimitives.ReadUInt32BigEndian(compressed.AsSpan(compressed.Length - 4)));
    }

    [Fact(DisplayName = "Temporary: Dispose without Commit deletes the temporary file")]
    public void TemporaryDisposeDeletes()
    {
        using (var buffer = new GitFileBuffer(Path.Combine(this.directory, "tmp"), GitFileBuffer.Flags.Temporary, ReadOnlyMode))
        {
            buffer.Write("hello"u8);

            Assert.True(File.Exists(buffer.PathLock));
        }

        Assert.Empty(this.Files());
    }

    [Fact(DisplayName = "Temporary: Dispose without Commit deletes compressed temporary file")]
    public void TemporaryDisposeDeletesCompressed()
    {
        using (var buffer = new GitFileBuffer(
                   Path.Combine(this.directory, "tmp"),
                   GitFileBuffer.Flags.Temporary,
                   ReadOnlyMode,
                   new ZLibCompressionOptions()))
        {
            buffer.Write("hello"u8);
        }

        Assert.Empty(this.Files());
    }

    [Fact(DisplayName = "Failed Commit leaves no temporary file and no target")]
    public void FailedCommitCleansUp()
    {
        string target = Path.Combine(this.directory, "missing_directory", "target");

        using (var buffer = new GitFileBuffer(Path.Combine(this.directory, "tmp"), GitFileBuffer.Flags.Temporary, ReadOnlyMode))
        {
            buffer.Write("hello"u8);

            Assert.ThrowsAny<IOException>(() => buffer.Commit(target));
            Assert.False(buffer.DidRename);
        }

        Assert.Empty(this.Files());
    }

    [Fact(DisplayName = "Commit replaces an existing target")]
    public void CommitReplacesExisting()
    {
        string target = Path.Combine(this.directory, "target");
        File.WriteAllText(target, "old contents that are longer");

        using (var buffer = new GitFileBuffer(Path.Combine(this.directory, "tmp"), GitFileBuffer.Flags.Temporary, ReadOnlyMode))
        {
            buffer.Write("new"u8);
            buffer.Commit(target);
        }

        Assert.Equal("new", File.ReadAllText(target));
        Assert.Equal(["target"], this.Files());
    }

    [Fact(DisplayName = "Dispose without Commit leaves an existing target untouched")]
    public void DisposeKeepsExisting()
    {
        string target = Path.Combine(this.directory, "target");
        File.WriteAllText(target, "old");

        using (var buffer = new GitFileBuffer(target, default, UnixFileMode.UserRead | UnixFileMode.UserWrite))
        {
            buffer.Write("new"u8);
        }

        Assert.Equal("old", File.ReadAllText(target));
        Assert.Equal(["target"], this.Files());
    }

    [Fact(DisplayName = "Lock file: Commit replaces the target and removes the lock")]
    public void LockFileCommit()
    {
        string target = Path.Combine(this.directory, "target");
        File.WriteAllText(target, "old");

        using (var buffer = new GitFileBuffer(target, default, UnixFileMode.UserRead | UnixFileMode.UserWrite))
        {
            buffer.Write("new"u8);

            Assert.True(File.Exists(target + ".lock"));
            Assert.Equal("old", File.ReadAllText(target));

            buffer.Commit();
        }

        Assert.Equal("new", File.ReadAllText(target));
        Assert.Equal(["target"], this.Files());
    }

    [Fact(DisplayName = "Lock file: contention fails without removing the other holder's lock")]
    public void LockContentionKeepsOtherLock()
    {
        string target = Path.Combine(this.directory, "target");

        using var first = new GitFileBuffer(target, default, UnixFileMode.UserRead | UnixFileMode.UserWrite);

        Assert.Throws<GitOSException>(() => new GitFileBuffer(target, default, UnixFileMode.UserRead | UnixFileMode.UserWrite));

        Assert.True(File.Exists(target + ".lock"));

        first.Write("data"u8);
        first.Commit();

        Assert.Equal("data", File.ReadAllText(target));
    }

    [FactOnUnix(DisplayName = "Lock file: failed construction removes the lock")]
    public void FailedConstructionCleansUp()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Test relies on Unix file permissions.");

        string target = Path.Combine(this.directory, "target");
        File.WriteAllText(target, "old");
        File.SetUnixFileMode(target, UnixFileMode.None);

        try
        {
            using (File.OpenRead(target))
            {
                return; // Running as a user that ignores file permissions (root), so the failure can't be provoked.
            }
        }
        catch (UnauthorizedAccessException)
        {
        }

        // Append reads the existing file after the lock file has been created.
        Assert.Throws<UnauthorizedAccessException>(() => new GitFileBuffer(
            target,
            GitFileBuffer.Flags.Append,
            UnixFileMode.UserRead | UnixFileMode.UserWrite));

        Assert.Equal(["target"], this.Files());
    }

    [FactOnUnix(DisplayName = "Temporary: Committed file keeps the requested mode")]
    public void CommittedFileKeepsMode()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Test relies on Unix file permissions.");

        string target = Path.Combine(this.directory, "target");

        using (var buffer = new GitFileBuffer(Path.Combine(this.directory, "tmp"), GitFileBuffer.Flags.Temporary, ReadOnlyMode))
        {
            buffer.Write("hello"u8);
            buffer.Commit(target);
        }

        Assert.Equal(UnixFileMode.None, File.GetUnixFileMode(target) & (UnixFileMode.UserWrite | UnixFileMode.GroupWrite | UnixFileMode.OtherWrite));
    }
}
