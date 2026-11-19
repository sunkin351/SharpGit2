using System.Text;

using Mono.Unix.Native;

using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Tests.Internal;

/// <summary>
/// Tests of <see cref="GitFileBuffer"/>. Some tests check that the in-memory buffer is released; here the
/// equivalent is that the lock file is gone. Serialized with the other umask readers because <c>umask</c> reads
/// (and so briefly changes) the process umask.
/// </summary>
[Collection(UmaskCollection.Name)]
public sealed class FileBufferNativeTests : IDisposable
{
    private const UnixFileMode Mode0666 = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead
        | UnixFileMode.GroupWrite | UnixFileMode.OtherRead | UnixFileMode.OtherWrite;

    private readonly string directory = Path.Combine(SharpGit2RepositoryTestBase.TemporaryDirectory, $"{nameof(FileBufferNativeTests)}_{Guid.NewGuid():N}");

    public FileBufferNativeTests()
    {
        Directory.CreateDirectory(this.directory);
    }

    public void Dispose()
    {
        Directory.Delete(this.directory, true);
    }

    private string P(string relative) => Path.Combine(this.directory, relative);

    private static void Printf(GitFileBuffer file, string text) => file.Write(Encoding.UTF8.GetBytes(text));

    private static bool TryCreateSymlink(string path, string target)
    {
        try
        {
            File.CreateSymbolicLink(path, target);
            return true;
        }
        catch (IOException) when (OperatingSystem.IsWindows())
        {
            return false;
        }
        catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows())
        {
            return false;
        }
    }

    // Make sure opening doesn't delete an existing lock
    [Fact]
    public void ExistingLockIsKept()
    {
        string test = P("test"), testLock = P("test.lock");

        File.WriteAllBytes(testLock, []);

        Assert.ThrowsAny<GitException>(() => new GitFileBuffer(test, 0, Mode0666));
        Assert.True(File.Exists(testLock));
    }

    // Make sure Append works as expected
    [Fact]
    public void Append()
    {
        string test = P("test");
        File.WriteAllText(test, "libgit2 rocks\n");

        using (var file = new GitFileBuffer(test, GitFileBuffer.Flags.Append, Mode0666))
        {
            Printf(file, "libgit2 rocks\n");
            file.Commit();
        }

        Assert.Equal("libgit2 rocks\nlibgit2 rocks\n", File.ReadAllText(test));
    }

    // Make sure a large buffer is written correctly
    [Fact]
    public void WritesLargeBuffer()
    {
        string test = P("test");
        byte[] buf = new byte[4096 * 4]; // twice the write buffer size
        Array.Fill(buf, (byte)0xfe);

        using (var file = new GitFileBuffer(test, 0, Mode0666))
        {
            file.Write(buf);
            file.Commit();
        }

        Assert.Equal(buf, File.ReadAllBytes(test));
    }

    // Make sure cleanup releases the buffer
    [Fact]
    public void CleanupReleases()
    {
        string test = P("test");

        var file = new GitFileBuffer(test, 0, Mode0666);
        Assert.True(File.Exists(test + ".lock"));

        file.Dispose();
        Assert.False(File.Exists(test + ".lock"));
        Assert.False(File.Exists(test));
    }

    // Make sure commit releases the buffer
    [Fact]
    public void CommitReleases()
    {
        string test = P("test");

        using (var file = new GitFileBuffer(test, 0, Mode0666))
        {
            Printf(file, "libgit2 rocks\n");
            file.Commit();

            Assert.False(File.Exists(test + ".lock"));
        }

        Assert.Equal("libgit2 rocks\n", File.ReadAllText(test));
    }

    // Make sure commit takes umask into account
    [FactOnUnix]
    public void Umask()
    {
        string test = P("test");

        var mask = Syscall.umask(0);
        Syscall.umask(mask);

        using (var file = new GitFileBuffer(test, 0, Mode0666))
        {
            Printf(file, "libgit2 rocks\n");
            file.Commit();
        }

        Assert.Equal(0, Syscall.stat(test, out var st));
        Assert.Equal((uint)(0x1B6 & ~(uint)mask) & 0x1FF, (uint)st.st_mode & 0x1FF);
    }

    // An open target can't be replaced on Windows
    [FactOnWin32]
    public void RenameError()
    {
        string dir = P("subdir"), test = P("subdir/test"), testLock = P("subdir/test.lock");

        Directory.CreateDirectory(dir);
        File.WriteAllText(test, "dummy content");

        using (File.Open(test, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            using var file = new GitFileBuffer(test, 0, Mode0666);
            Printf(file, "libgit2 rocks\n");

            Assert.True(File.Exists(testLock));

            Assert.ThrowsAny<Exception>(() => file.Commit());
        }

        Assert.False(File.Exists(testLock));
    }

    [Fact]
    public void SymlinkFollow()
    {
        string dir = P("linkdir"), source = P("linkdir/link");

        Directory.CreateDirectory(dir);
        Assert.SkipUnless(TryCreateSymlink(source, "target"), "symlinks aren't supported");

        for (int i = 0; i < 2; i++)
        {
            // The second time around, the target file exists
            using var file = new GitFileBuffer(source, 0, Mode0666);
            Printf(file, "libgit2 rocks\n");

            Assert.True(File.Exists(P("linkdir/target.lock")));

            file.Commit();
            Assert.True(File.Exists(P("linkdir/target")));
        }
    }

    [Fact]
    public void SymlinkFollowAbsolutePaths()
    {
        string source = P("linkdir/link"), target = P("linkdir/target");

        Directory.CreateDirectory(P("linkdir"));
        Assert.SkipUnless(TryCreateSymlink(source, target), "symlinks aren't supported");

        using var file = new GitFileBuffer(source, 0, Mode0666);
        Printf(file, "libgit2 rocks\n");

        Assert.True(File.Exists(P("linkdir/target.lock")));

        file.Commit();
        Assert.True(File.Exists(P("linkdir/target")));
    }

    [Fact]
    public void SymlinkDepth()
    {
        string source = P("linkdir/link");

        Directory.CreateDirectory(P("linkdir"));

        // Endless loop
        Assert.SkipUnless(TryCreateSymlink(source, "link"), "symlinks aren't supported");

        Assert.ThrowsAny<GitException>(() => new GitFileBuffer(source, 0, Mode0666));
    }

    // A hidden file can be replaced on Windows
    [FactOnWin32]
    public void HiddenFile()
    {
        string dir = P("hidden"), test = P("hidden/test");

        Directory.CreateDirectory(dir);
        File.WriteAllText(test, "dummy content");

        File.SetAttributes(test, File.GetAttributes(test) | FileAttributes.Hidden);
        Assert.True(File.GetAttributes(test).HasFlag(FileAttributes.Hidden));

        using var file = new GitFileBuffer(test, 0, Mode0666);
        Printf(file, "libgit2 rocks\n");
        file.Commit();
    }

    [Fact]
    public void DetectsDirectory()
    {
        Directory.CreateDirectory(P("foo"));
        Assert.Throws<GitDirectoryException>(() => new GitFileBuffer(P("foo"), 0, Mode0666));
    }
}
