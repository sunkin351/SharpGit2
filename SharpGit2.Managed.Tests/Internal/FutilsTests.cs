using Mono.Unix.Native;

using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Tests.Internal;

/// <summary>
/// Tests of the file helpers that the managed code implements: the futils helpers and copying.
/// The rest of the C runtime and OS layer is not ported, since .NET replaces it: allocation, arrays, assertions, bit
/// vectors, errors, hash maps, memory search, pools, sorting, regular expressions, sorted caches, strings, integers and
/// hex helpers; directory iteration, links, POSIX emulation, stat and truncation; the hash functions
/// (System.Security.Cryptography); compression (System.IO.Compression); host names (.NET's certificate checks); and
/// process spawning (SSH is on hold). Serialized because mktmp_umask sets the umask.
/// </summary>
[Collection(UmaskCollection.Name)]
public sealed class FutilsTests : IDisposable
{
    private readonly string directory = Path.Combine(SharpGit2RepositoryTestBase.TemporaryDirectory, $"{nameof(FutilsTests)}_{Guid.NewGuid():N}");

    public FutilsTests()
    {
        Directory.CreateDirectory(this.directory);
    }

    public void Dispose()
    {
        Directory.Delete(this.directory, true);
    }

    private string P(string relative) => Path.Combine(this.directory, relative);

    [Fact(Skip = "Not ported: git_futils_writebuffer (System.IO.File)")]
    public void WriteBuffer()
    {
    }

    [Fact(Skip = "Not ported: git_futils_mmap_ro (MemoryMappedFile)")]
    public void MmapRoUsesMapPrivate()
    {
    }

    [Fact(Skip = "Not ported: git_futils_writebuffer and the win32 hidden attribute helpers (System.IO.File)")]
    public void WriteHiddenFile()
    {
    }

    [Fact]
    public void RecursiveRmdirKeepsSymlinkTargets()
    {
        Assert.SkipUnless(GitPath.SupportsSymlinks(this.directory), "symlinks aren't supported");

        Directory.CreateDirectory(P("a/b"));
        Directory.CreateDirectory(P("dir-target"));
        File.WriteAllText(P("dir-target/file"), "Contents");
        File.WriteAllText(P("file-target"), "Contents");
        Directory.CreateSymbolicLink(P("a/symlink"), "../dir-target");
        File.CreateSymbolicLink(P("a/b/symlink"), "../../file-target");

        FileSystemHelpers.RemoveDirectoryRecursive(P("a"), null, DirectoryRemoveOptions.RemoveFiles);

        Assert.False(Path.Exists(P("a")));
        Assert.True(File.Exists(P("dir-target/file")));
        Assert.True(File.Exists(P("file-target")));
    }

    [FactOnUnix]
    public void MktmpUmask()
    {
        var old = Syscall.umask(0);

        try
        {
            foreach ((FilePermissions umask, uint expected) in (ReadOnlySpan<(FilePermissions, uint)>)[(0, 0x1FF), ((FilePermissions)0x3F, 0x1C0)])
            {
                Syscall.umask(umask);

                string path = P("foo");
                FileSystemHelpers.MakeTemporary(ref path, (UnixFileMode)0x1FF);

                Assert.Equal(0, Syscall.stat(path, out var st));
                Assert.Equal(expected, (uint)st.st_mode & 0x1FF);
                File.Delete(path);
            }
        }
        finally
        {
            Syscall.umask(old);
        }
    }

    [Fact(Skip = "Not ported: git_futils_cp (File.Copy)")]
    public void CopyFile()
    {
    }

    [Fact(Skip = "Not ported: git_futils_cp and git_futils_mkpath2file (File.Copy, Directory.CreateDirectory)")]
    public void CopyFileInDir()
    {
    }

    [Fact(Skip = "git_futils_cp_r's flags aren't ported: FileSystemHelpers.CopyDirectoryRecursive only copies a template tree (dotfiles and empty directories included), optionally hard linking")]
    public void CopyTree()
    {
    }

    [Fact(Skip = "SHA-1 collision detection (sha1dc) isn't ported: SHA-1 comes from System.Security.Cryptography")]
    public void DetectCollisionAttack()
    {
    }
}
