using Mono.Unix.Native;

using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Tests.Internal;

/// <summary>
/// Tests of <see cref="FileSystemHelpers.CreateDirectory(string, UnixFileMode, DirectoryCreateOptions)"/> (with
/// <see cref="DirectoryCreateOptions.Path"/> for the recursive form),
/// <see cref="FileSystemHelpers.CreateDirectoryRelative"/>
/// and <see cref="FileSystemHelpers.RemoveDirectoryRecursive"/>. The paths are absolute here. Serialized because the
/// chmod tests set the umask.
/// </summary>
[Collection(UmaskCollection.Name)]
public sealed class MkdirRmdirTests : IDisposable
{
    private const UnixFileMode Mode0755 = (UnixFileMode)0x1ED;
    private const UnixFileMode Mode0777 = (UnixFileMode)0x1FF;

    private readonly string directory = Path.Combine(SharpGit2RepositoryTestBase.TemporaryDirectory, $"{nameof(MkdirRmdirTests)}_{Guid.NewGuid():N}").Replace('\\', '/');

    public MkdirRmdirTests()
    {
        Directory.CreateDirectory(this.directory);
    }

    public void Dispose()
    {
        foreach (string dir in Directory.EnumerateDirectories(this.directory, "*", SearchOption.AllDirectories))
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(dir, Mode0777);
            }
        }

        Directory.Delete(this.directory, true);
    }

    private string P(string relative) => this.directory + "/" + relative;

    private bool IsDir(string relative) => Directory.Exists(P(relative));

    private static void Mkdir(string path, UnixFileMode mode, DirectoryCreateOptions flags) =>
        FileSystemHelpers.CreateDirectory(path, mode, flags);

    private void MkdirRelative(string relative, string @base, UnixFileMode mode, DirectoryCreateOptions flags) =>
        FileSystemHelpers.CreateDirectoryRelative(relative, P(@base), mode, flags);

    [Fact]
    public void MkdirAbsolute()
    {
        // make a directory
        string path = P("d0");
        Assert.False(Directory.Exists(path));
        Mkdir(path, Mode0755, 0);
        Assert.True(Directory.Exists(path));

        path += "/subdir";
        Assert.False(Directory.Exists(path));
        Mkdir(path, Mode0755, 0);
        Assert.True(Directory.Exists(path));

        // Creating a single subdirectory works
        path += "/another";
        Assert.False(Directory.Exists(path));
        Mkdir(path, Mode0755, DirectoryCreateOptions.Path);
        Assert.True(Directory.Exists(path));

        // Recursive directory creation works
        path = P("d1/foo/bar/asdf");
        Assert.False(Directory.Exists(path));
        Mkdir(path, Mode0755, DirectoryCreateOptions.Path);
        Assert.True(Directory.Exists(path));

        // ensure we don't imply recursive
        path = P("d2/foo/bar/asdf");
        Assert.False(Directory.Exists(path));
        Assert.ThrowsAny<GitException>(() => Mkdir(path, Mode0755, 0));
        Assert.False(Directory.Exists(path));
    }

    [Fact]
    public void MkdirBasic()
    {
        // make a directory
        Mkdir(P("d0"), Mode0755, 0);
        Assert.True(IsDir("d0"));

        // make a path
        Mkdir(P("d1/d1.1/d1.2"), Mode0755, DirectoryCreateOptions.Path);
        Assert.True(IsDir("d1"));
        Assert.True(IsDir("d1/d1.1"));
        Assert.True(IsDir("d1/d1.1/d1.2"));

        // make a dir exclusively
        Mkdir(P("d2"), Mode0755, DirectoryCreateOptions.Exclusive);
        Assert.True(IsDir("d2"));

        // make exclusive failure
        Assert.ThrowsAny<GitException>(() => Mkdir(P("d2"), Mode0755, DirectoryCreateOptions.Exclusive));

        // make a path exclusively
        Mkdir(P("d3/d3.1/d3.2"), Mode0755, DirectoryCreateOptions.Path | DirectoryCreateOptions.Exclusive);
        Assert.True(IsDir("d3"));
        Assert.True(IsDir("d3/d3.1/d3.2"));

        // make exclusive path failure
        Assert.ThrowsAny<GitException>(() => Mkdir(P("d3/d3.1/d3.2"), Mode0755, DirectoryCreateOptions.Path | DirectoryCreateOptions.Exclusive));

        // path with trailing slash?
        Mkdir(P("d4/d4.1/"), Mode0755, DirectoryCreateOptions.Path);
        Assert.True(IsDir("d4/d4.1"));
    }

    [Fact]
    public void MkdirWithBase()
    {
        const string BaseDir = "base/dir/here";
        const DirectoryCreateOptions PathExcl = DirectoryCreateOptions.Path | DirectoryCreateOptions.Exclusive;

        Mkdir(P(BaseDir), Mode0755, DirectoryCreateOptions.Path);

        this.MkdirRelative("a", BaseDir, Mode0755, 0);
        Assert.True(IsDir(BaseDir + "/a"));

        this.MkdirRelative("b/b1/b2", BaseDir, Mode0755, DirectoryCreateOptions.Path);
        Assert.True(IsDir(BaseDir + "/b/b1/b2"));

        // exclusive with existing base
        this.MkdirRelative("c/c1/c2", BaseDir, Mode0755, PathExcl);

        // fail: exclusive with duplicated suffix
        Assert.ThrowsAny<GitException>(() => this.MkdirRelative("c/c1/c3", BaseDir, Mode0755, PathExcl));

        // fail: exclusive with any duplicated component
        Assert.ThrowsAny<GitException>(() => this.MkdirRelative("c/cz/cz", BaseDir, Mode0755, PathExcl));

        // success: exclusive without path
        this.MkdirRelative("c/c1/c3", BaseDir, Mode0755, DirectoryCreateOptions.Exclusive);

        // path with shorter base and existing dirs
        this.MkdirRelative("dir/here/d/", "base", Mode0755, DirectoryCreateOptions.Path);
        Assert.True(IsDir("base/dir/here/d"));

        // Fails: a path with a shorter base, through existing directories
        Assert.ThrowsAny<GitException>(() => this.MkdirRelative("dir/here/e/", "base", Mode0755, PathExcl));

        // fail: base with missing components
        Assert.ThrowsAny<GitException>(() => this.MkdirRelative("f/", "base/missing", Mode0755, DirectoryCreateOptions.Path));

        // success: shift missing component to path
        this.MkdirRelative("missing/f/", "base/", Mode0755, DirectoryCreateOptions.Path);
    }

    private void CheckMode(UnixFileMode expected, string relative)
    {
        Assert.Equal(0, Syscall.lstat(P(relative), out var st));
        Assert.Equal((uint)expected, (uint)st.st_mode & 0x1FF);
    }

    private static T WithUmask022<T>(Func<T> action)
    {
        var old = Syscall.umask((FilePermissions)0x12);

        try
        {
            return action();
        }
        finally
        {
            Syscall.umask(old);
        }
    }

    [FactOnUnix]
    public void MkdirChmods()
    {
        WithUmask022(() =>
        {
            Mkdir(P("r"), Mode0777, 0);

            this.MkdirRelative("mode/is/important", "r", Mode0777, DirectoryCreateOptions.Path);
            this.CheckMode(Mode0755, "r/mode");
            this.CheckMode(Mode0755, "r/mode/is");
            this.CheckMode(Mode0755, "r/mode/is/important");

            this.MkdirRelative("mode2/is2/important2", "r", Mode0777, DirectoryCreateOptions.Path | DirectoryCreateOptions.ChangeMode);
            this.CheckMode(Mode0755, "r/mode2");
            this.CheckMode(Mode0755, "r/mode2/is2");
            this.CheckMode(Mode0777, "r/mode2/is2/important2");

            this.MkdirRelative("mode3/is3/important3", "r", Mode0777, DirectoryCreateOptions.Path | DirectoryCreateOptions.ChangeModePath);
            this.CheckMode(Mode0777, "r/mode3");
            this.CheckMode(Mode0777, "r/mode3/is3");
            this.CheckMode(Mode0777, "r/mode3/is3/important3");

            // test that we chmod existing dir
            this.MkdirRelative("mode/is/important", "r", Mode0777, DirectoryCreateOptions.Path | DirectoryCreateOptions.ChangeMode);
            this.CheckMode(Mode0755, "r/mode");
            this.CheckMode(Mode0755, "r/mode/is");
            this.CheckMode(Mode0777, "r/mode/is/important");

            // Existing directories are chmod'ed too, when DirectoryCreateOptions.ChangeModePath is set
            this.MkdirRelative("mode2/is2/important2.1", "r", Mode0777, DirectoryCreateOptions.Path | DirectoryCreateOptions.ChangeModePath);
            this.CheckMode(Mode0777, "r/mode2");
            this.CheckMode(Mode0777, "r/mode2/is2");
            this.CheckMode(Mode0777, "r/mode2/is2/important2.1");

            return 0;
        });
    }

    [FactOnUnix]
    public void MkdirKeepsParentSymlinks()
    {
        const DirectoryCreateOptions Flags = DirectoryCreateOptions.Path | DirectoryCreateOptions.RemoveSymlinks;

        // make a directory
        Mkdir(P("d0"), Mode0755, 0);
        Assert.True(IsDir("d0"));

        File.CreateSymbolicLink(P("d1"), "d0");
        Mkdir(P("d1/foo/bar"), Mode0755, Flags);
        Assert.NotNull(new DirectoryInfo(P("d1")).LinkTarget);
        Assert.True(IsDir("d1/foo/bar"));
        Assert.True(IsDir("d0/foo/bar"));

        File.CreateSymbolicLink(P("d2"), "d0");
        Mkdir(P("d2/other/dir"), Mode0755, Flags);
        Assert.NotNull(new DirectoryInfo(P("d2")).LinkTarget);
        Assert.True(IsDir("d2/other/dir"));
        Assert.True(IsDir("d0/other/dir"));
    }

    [FactOnUnix]
    public void MkdirPathInsideUnwriteableParent()
    {
        WithUmask022(() =>
        {
            Mkdir(P("r"), Mode0777, 0);
            this.MkdirRelative("mode/is/important", "r", Mode0777, DirectoryCreateOptions.Path);
            this.CheckMode(Mode0755, "r/mode");

            Assert.Equal(0, Syscall.chmod(P("r/mode"), (FilePermissions)0x49)); // 0111
            this.CheckMode((UnixFileMode)0x49, "r/mode");

            this.MkdirRelative("mode/is/okay/inside", "r", Mode0777, DirectoryCreateOptions.Path);
            this.CheckMode(Mode0755, "r/mode/is/okay/inside");

            Assert.Equal(0, Syscall.chmod(P("r/mode"), (FilePermissions)0x1FF));
            return 0;
        });
    }

    private const string EmptyTmpDir = "test_gitfo_rmdir_recurs_test";

    private void RmdirSetup()
    {
        foreach (string dir in (string[])["", "/one", "/one/two_one", "/one/two_two", "/one/two_two/three", "/two"])
        {
            Directory.CreateDirectory(P(EmptyTmpDir + dir));
        }
    }

    // Make sure an empty dir can be deleted recursively
    [Fact]
    public void RmdirDeleteRecursive()
    {
        this.RmdirSetup();
        Assert.True(IsDir(EmptyTmpDir + "/one"));

        FileSystemHelpers.RemoveDirectoryRecursive(P(EmptyTmpDir), null, DirectoryRemoveOptions.EmptyHierarchy);

        Assert.False(Path.Exists(P(EmptyTmpDir + "/one")));
    }

    // Make sure a non-empty dir cannot be deleted recursively
    [Fact]
    public void RmdirFailToDeleteNonEmptyDir()
    {
        this.RmdirSetup();
        string file = P(EmptyTmpDir + "/two/file.txt");
        File.WriteAllText(file, "dummy");

        Assert.ThrowsAny<GitException>(() => FileSystemHelpers.RemoveDirectoryRecursive(P(EmptyTmpDir), null, DirectoryRemoveOptions.EmptyHierarchy));

        File.Delete(file);
        FileSystemHelpers.RemoveDirectoryRecursive(P(EmptyTmpDir), null, DirectoryRemoveOptions.EmptyHierarchy);

        Assert.False(Path.Exists(P(EmptyTmpDir)));
    }

    [Fact]
    public void RmdirKeepBase()
    {
        this.RmdirSetup();

        FileSystemHelpers.RemoveDirectoryRecursive(P(EmptyTmpDir), null, DirectoryRemoveOptions.SkipRoot);
        Assert.True(Path.Exists(P(EmptyTmpDir)));
    }

    [Fact]
    public void RmdirCanSkipNonEmptyDir()
    {
        this.RmdirSetup();
        string file = P(EmptyTmpDir + "/two/file.txt");
        File.WriteAllText(file, "dummy");

        FileSystemHelpers.RemoveDirectoryRecursive(P(EmptyTmpDir), null, DirectoryRemoveOptions.SkipNonEmpty);
        Assert.True(File.Exists(file));

        FileSystemHelpers.RemoveDirectoryRecursive(P(EmptyTmpDir), null, DirectoryRemoveOptions.RemoveFiles);
        Assert.False(Path.Exists(P(EmptyTmpDir)));
    }

    [Fact]
    public void RmdirCanRemoveEmptyParents()
    {
        this.RmdirSetup();
        string file = P(EmptyTmpDir + "/one/two_two/three/file.txt");
        File.WriteAllText(file, "dummy");
        Assert.True(File.Exists(file));

        FileSystemHelpers.RemoveDirectoryRecursive("one/two_two/three/file.txt", P(EmptyTmpDir),
            DirectoryRemoveOptions.RemoveFiles | DirectoryRemoveOptions.EmptyParents);

        Assert.False(Path.Exists(file));

        // three (only contained file.txt)
        Assert.False(Path.Exists(P(EmptyTmpDir + "/one/two_two/three")));

        // two_two (only contained three)
        Assert.False(Path.Exists(P(EmptyTmpDir + "/one/two_two")));

        // one (contained two_one also)
        Assert.True(Path.Exists(P(EmptyTmpDir + "/one")));

        Assert.True(Path.Exists(P(EmptyTmpDir)));

        FileSystemHelpers.RemoveDirectoryRecursive(P(EmptyTmpDir), null, DirectoryRemoveOptions.EmptyHierarchy);
    }
}
