using Mono.Unix.Native;

using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Remote;

using static SharpGit2.Managed.Internal.GitPath;

namespace SharpGit2.Managed.Tests.Internal;

/// <summary>
/// Tests of the path helpers (<see cref="GitPath"/>, <see cref="PathUtilities"/>). Apply-relative and the first
/// resolve-relative test are in <see cref="GitPathRelativeTests"/>. The C helpers that .NET's <see cref="Path"/>
/// replaces aren't implemented, so their tests skip; so do the Windows-only cases on other platforms.
/// </summary>
public sealed class PathCoreTests : IDisposable
{
    private const string NotPorted = "Not ported: the managed code uses System.IO.Path for this";

    private readonly string directory = Path.Combine(SharpGit2RepositoryTestBase.TemporaryDirectory, $"{nameof(PathCoreTests)}_{Guid.NewGuid():N}");

    public PathCoreTests()
    {
        Directory.CreateDirectory(this.directory);
    }

    public void Dispose()
    {
        Directory.Delete(this.directory, true);
    }

    private static string Rep(string s, int count) => string.Concat(Enumerable.Repeat(s, count));

    [Fact]
    public void Dirname()
    {
        Assert.Equal(".", DirectoryName(""));
        Assert.Equal(".", DirectoryName("a"));
        Assert.Equal("/", DirectoryName("/"));
        Assert.Equal("/", DirectoryName("/usr"));
        Assert.Equal("/", DirectoryName("/usr/"));
        Assert.Equal("/usr", DirectoryName("/usr/lib"));
        Assert.Equal("/usr", DirectoryName("/usr/lib/"));
        Assert.Equal("/usr", DirectoryName("/usr/lib//"));
        Assert.Equal("usr", DirectoryName("usr/lib"));
        Assert.Equal("usr", DirectoryName("usr/lib/"));
        Assert.Equal("usr", DirectoryName("usr/lib//"));
        Assert.Equal(".", DirectoryName(".git/"));

        Assert.Equal(Rep("/abc", 15), DirectoryName(Rep("/abc", 16)));

        // (A null path and the Windows drive and network cases aren't handled: DirectoryName handles '/' paths)
    }

    [Fact(Skip = NotPorted + " (Path.GetFileName)")]
    public void Basename()
    {
    }

    [Fact(Skip = NotPorted + " (git_str_joinpath: Path.Join/GitPath.PosixJoin)")]
    public void Joins()
    {
    }

    [Fact(Skip = NotPorted + " (git_str_join_n: Path.Join)")]
    public void LongJoins()
    {
    }

    [Fact(Skip = NotPorted + " (git_fs_path_to_dir/string_to_dir)")]
    public void PathToDir()
    {
    }

    [Fact(Skip = "Tests git_str's buffer growth, which has no managed counterpart")]
    public void SelfJoin()
    {
    }

    [Fact]
    public void PercentDecode()
    {
        Assert.Equal("abcd", Utilities.PercentDecode("abcd"));
        Assert.Equal("a2%", Utilities.PercentDecode("a2%"));
        Assert.Equal("a2%3", Utilities.PercentDecode("a2%3"));
        Assert.Equal("a2%%3", Utilities.PercentDecode("a2%%3"));
        Assert.Equal("a2%3z", Utilities.PercentDecode("a2%3z"));
        Assert.Equal("a,", Utilities.PercentDecode("a%2c"));
        Assert.Equal("a21", Utilities.PercentDecode("a2%31"));
        Assert.Equal("a2%1", Utilities.PercentDecode("a2%%31"));
        Assert.Equal("a bc ", Utilities.PercentDecode("a%20bc%20"));
        // A byte-level decode gives 0xED; Utilities.PercentDecode decodes to a string and rejects non-ASCII escapes
        Assert.Throws<InvalidDataException>(() => Utilities.PercentDecode("Vicent%20Mart%ED"));
    }

    [Fact]
    public void FromUrl()
    {
        // The root that absolute paths start with: nothing on Windows, '/' elsewhere
        string abs = OperatingSystem.IsWindows() ? "" : "/";

        // Failing cases
        foreach (string url in (string[])["a", "http:///c:/Temp%20folder/note.txt", "file://c:/Temp%20folder/note.txt",
                     "file:////c:/Temp%20folder/note.txt", "file:///", "file:////", "file://servername/c:/Temp%20folder/note.txt"])
        {
            Assert.Throws<ArgumentException>(() => GitNetUrl.FileUrlToPath(url));
        }

        // Passing cases
        Assert.Equal(abs + "c:/Temp folder/note.txt", GitNetUrl.FileUrlToPath("file:///c:/Temp%20folder/note.txt"));
        Assert.Equal(abs + "c:/Temp folder/note.txt", GitNetUrl.FileUrlToPath("file://localhost/c:/Temp%20folder/note.txt"));
        Assert.Equal(abs + "c:/Temp+folder/note.txt", GitNetUrl.FileUrlToPath("file:///c:/Temp+folder/note.txt"));
        Assert.Equal(abs + "a", GitNetUrl.FileUrlToPath("file:///a"));
    }

    private static List<string> Walk(string path, string? ceiling, int cancelAfter = -1)
    {
        var seen = new List<string>();

        foreach (var current in WalkUp(path, ceiling))
        {
            if (cancelAfter-- == 0)
            {
                seen.Add("[CANCEL]");
                break;
            }

            seen.Add(current.ToString());

            Assert.True(seen.Count < 50, $"walking up '{path}' doesn't end: {string.Join(", ", seen.Take(10))}...");
        }

        return seen;
    }

    [Theory]
    [InlineData(null, "/a/b/c/d/e/", "/a/b/c/d/", "/a/b/c/", "/a/b/", "/a/", "/")]
    [InlineData(null, "/a/b/c/d/e", "/a/b/c/d/", "/a/b/c/", "/a/b/", "/a/", "/")]
    [InlineData("/", "/a/b/c/d/e", "/a/b/c/d/", "/a/b/c/", "/a/b/", "/a/", "/")]
    [InlineData("", "/a/b/c/d/e", "/a/b/c/d/", "/a/b/c/", "/a/b/", "/a/", "/")]
    [InlineData("/a/b", "/a/b/c/d/e", "/a/b/c/d/", "/a/b/c/", "/a/b/")]
    [InlineData("/a/b/", "/a/b/c/d/e", "/a/b/c/d/", "/a/b/c/", "/a/b/")]
    [InlineData(null, "this_is_a_path", "")]
    [InlineData(null, "this_is_a_path/", "")]
    [InlineData(null, "///a///b///c///d///e///", "///a///b///c///d///", "///a///b///c///", "///a///b///", "///a///", "///")]
    [InlineData(null, "a/b/c/", "a/b/", "a/", "")]
    [InlineData(null, "a/b/c", "a/b/", "a/", "")]
    [InlineData("a/", "a/b/c/", "a/b/", "a/")]
    [InlineData(null, "")]
    [InlineData(null, "/")]
    public void Walkup(string? root, params string[] expected)
    {
        Assert.Equal(expected, Walk(expected[0], root));
    }

    [Theory]
    [InlineData(null, 3, "/a/b/c/d/e/", "/a/b/c/d/", "/a/b/c/", "[CANCEL]")]
    [InlineData(null, 2, "/a/b/c/d/e", "/a/b/c/d/", "[CANCEL]")]
    [InlineData("/", 1, "/a/b/c/d/e", "[CANCEL]")]
    [InlineData("", 0, "[CANCEL]")]
    public void WalkupCancel(string? root, int cancelAfter, params string[] expected)
    {
        string path = cancelAfter == 0 ? "/a/b/c/d/e" : expected[0];

        Assert.Equal(expected, Walk(path, root, cancelAfter));
    }

    [Fact]
    public void OffsetToPathRoot()
    {
        Assert.Equal(-1, RootOffset("non/rooted/path"));
        Assert.Equal(0, RootOffset("/rooted/path"));

        if (OperatingSystem.IsWindows())
        {
            // Windows specific tests
            Assert.Equal(-1, RootOffset("C:non/rooted/path"));
            Assert.Equal(2, RootOffset("C:/rooted/path"));
            Assert.Equal(14, RootOffset("//computername/sharefolder/resource"));
            Assert.Equal(14, RootOffset("//computername/sharefolder"));
            Assert.Equal(-1, RootOffset("//computername"));
        }
    }

    [Fact(Skip = "GitRepository.PrettifyPath uses Path.GetFullPath, which doesn't require the path to exist (native's realpath does)")]
    public void CannotPrettifyANonExistingFile()
    {
    }

    [Theory]
    [InlineData(0, "", "")]
    [InlineData(0, "", "bar.txt")]
    [InlineData(0, "foo.txt", "bar.txt")]
    [InlineData(0, "foo.txt", "")]
    [InlineData(0, "foo/bar.txt", "bar/foo.txt")]
    [InlineData(0, "foo/bar.txt", "../foo.txt")]
    [InlineData(1, "/one.txt", "/two.txt")]
    [InlineData(4, "foo/one.txt", "foo/two.txt")]
    [InlineData(5, "/foo/one.txt", "/foo/two.txt")]
    [InlineData(6, "a/b/c/foo.txt", "a/b/c/d/e/bar.txt")]
    [InlineData(7, "/a/b/c/foo.txt", "/a/b/c/d/e/bar.txt")]
    public void CommonDirlen(int expected, string p, string q)
    {
        Assert.Equal(expected, GitIndexIterator.CommonDirectoryLength(p, q));
    }

    [Fact(Skip = "Not ported: git_fs_path_find_executable (process spawning isn't ported)")]
    public void FindExeInPath()
    {
    }

    [Fact]
    public void ValidateCurrentUserOwnership()
    {
        string dir = Path.Combine(this.directory, "testdir");
        Directory.CreateDirectory(dir);
        Assert.True(OwnerIs(dir, PathOwnerType.CurrentUser));

        string file = Path.Combine(this.directory, "testfile");
        File.WriteAllText(file, "This is a test file.");
        Assert.True(OwnerIs(file, PathOwnerType.CurrentUser));

        if (OperatingSystem.IsWindows())
        {
            Assert.False(OwnerIs("C:\\", PathOwnerType.CurrentUser));
            Assert.ThrowsAny<Exception>(() => OwnerIs("c:\\path\\does\\not\\exist", PathOwnerType.CurrentUser));
        }
        else
        {
            Assert.Equal(Syscall.geteuid() == 0, OwnerIs("/", PathOwnerType.CurrentUser));
            Assert.ThrowsAny<Exception>(() => OwnerIs("/path/does/not/exist", PathOwnerType.CurrentUser));
        }
    }

    [Fact(Skip = NotPorted + " (git_fs_path_dirlen)")]
    public void Dirlen()
    {
    }

    [Fact(Skip = NotPorted + " (git_fs_path_diriter: directory enumeration)")]
    public void DiriterWithoutPrecompose()
    {
    }

    [Fact(Skip = NotPorted + " (git_fs_path_diriter: directory enumeration)")]
    public void DiriterUninitialized()
    {
    }

    [Fact(Skip = NotPorted + " (git_fs_path_make_relative: Path.GetRelativePath)")]
    public void MakeRelative()
    {
    }

    private static bool IsValid(ReadOnlySpan<char> path, ValidationFlags flags) => PathStringIsValid(null, path, default, flags);

    [Fact]
    public void IsValidStandard()
    {
        Assert.True(IsValid("foo/bar", 0));
        Assert.True(IsValid("foo/bar/file.txt", 0));
        Assert.True(IsValid("foo/bar/.file", 0));
    }

    // Only the given length is read
    [Fact]
    public void IsValidStandardStr()
    {
        const string Str = "foo/bar//zap";
        const ValidationFlags Flags = ValidationFlags.RejectEmptyComponent;

        Assert.False(IsValid(Str.AsSpan(0, 0), Flags));
        Assert.True(IsValid(Str.AsSpan(0, 3), Flags));
        Assert.False(IsValid(Str.AsSpan(0, 4), Flags));
        Assert.True(IsValid(Str.AsSpan(0, 5), Flags));
        Assert.True(IsValid(Str.AsSpan(0, 7), Flags));
        Assert.False(IsValid(Str.AsSpan(0, 8), Flags));
        Assert.False(IsValid(Str, Flags));
    }

    [Fact]
    public void IsValidEmptyDirComponent()
    {
        const ValidationFlags Flags = ValidationFlags.RejectEmptyComponent;

        // empty component
        Assert.True(IsValid("foo//bar", 0));

        // leading slash
        Assert.True(IsValid("/", 0));
        Assert.True(IsValid("/foo", 0));
        Assert.True(IsValid("/foo/bar", 0));

        // trailing slash
        Assert.True(IsValid("foo/", 0));
        Assert.True(IsValid("foo/bar/", 0));

        // empty component
        Assert.False(IsValid("foo//bar", Flags));

        // leading slash: a rooted path's root is dropped first (so that full paths validate, as GitRepository's init asserts),
        // so the leading slash isn't an empty component
        Assert.True(IsValid("/", Flags));
        Assert.True(IsValid("/foo", Flags));
        Assert.True(IsValid("/foo/bar", Flags));

        // trailing slash
        Assert.False(IsValid("foo/", Flags));
        Assert.False(IsValid("foo/bar/", Flags));
    }

    [Fact]
    public void IsValidDotAndDotDot()
    {
        foreach (string path in (string[])[".", "./foo", "foo/.", "..", "../foo", "foo/.."])
        {
            Assert.True(IsValid(path, 0), path);
            Assert.False(IsValid(path, ValidationFlags.RejectTraversal), path);
        }
    }

    [Fact]
    public void IsValidBackslash()
    {
        foreach (string path in (string[])["foo\\file.txt", "foo/bar\\file.txt", "foo/bar\\"])
        {
            Assert.True(IsValid(path, 0), path);
            Assert.False(IsValid(path, ValidationFlags.RejectBackSlash), path);
        }
    }

    [Fact]
    public void IsValidTrailingDot()
    {
        foreach (string path in (string[])["foo.", "foo...", "foo/bar.", "foo./bar"])
        {
            Assert.True(IsValid(path, 0), path);
            Assert.False(IsValid(path, ValidationFlags.RejectTrailingDot), path);
        }
    }

    [Fact]
    public void IsValidTrailingSpace()
    {
        foreach (string path in (string[])["foo ", "foo   ", "foo/bar ", " ", "foo /bar"])
        {
            Assert.True(IsValid(path, 0), path);
            Assert.False(IsValid(path, ValidationFlags.RejectTrailingSpace), path);
        }
    }

    [Fact]
    public void IsValidTrailingColon()
    {
        foreach (string path in (string[])["foo:", "foo/bar:", ":", "foo:/bar"])
        {
            Assert.True(IsValid(path, 0), path);
            Assert.False(IsValid(path, ValidationFlags.RejectTrailingColon), path);
        }
    }

    [Fact]
    public void IsValidDosPaths()
    {
        foreach (string path in (string[])["aux", "aux.", "aux:", "aux.asdf", "aux.asdf\\zippy", "aux:asdf\\foobar", "con", "prn", "nul"])
        {
            Assert.True(IsValid(path, 0), path);
            Assert.False(IsValid(path, ValidationFlags.RejectDOSPaths), path);
        }

        Assert.True(IsValid("aux1", 0));
        Assert.True(IsValid("aux1", ValidationFlags.RejectDOSPaths));
        Assert.True(IsValid("auxn", ValidationFlags.RejectDOSPaths));
        Assert.True(IsValid("aux\\foo", ValidationFlags.RejectDOSPaths));
    }

    [Fact]
    public void IsValidDosPathsWithNum()
    {
        foreach (string path in (string[])["com1", "com1.", "com1:", "com1.asdf", "com1.asdf\\zippy", "com1:asdf\\foobar", "lpt1"])
        {
            Assert.True(IsValid(path, 0), path);
            Assert.False(IsValid(path, ValidationFlags.RejectDOSPaths), path);
        }

        Assert.True(IsValid("com1\\foo", 0));
        Assert.False(IsValid("com1/foo", ValidationFlags.RejectDOSPaths));

        Assert.True(IsValid("com0", 0));
        Assert.True(IsValid("com0", ValidationFlags.RejectDOSPaths));
        Assert.True(IsValid("com10", 0));
        Assert.True(IsValid("com10", ValidationFlags.RejectDOSPaths));
        Assert.True(IsValid("comn", ValidationFlags.RejectDOSPaths));
        Assert.True(IsValid("com1\\foo", ValidationFlags.RejectDOSPaths));
        Assert.True(IsValid("lpt0", ValidationFlags.RejectDOSPaths));
        Assert.True(IsValid("lpt10", ValidationFlags.RejectDOSPaths));
        Assert.True(IsValid("lptn", ValidationFlags.RejectDOSPaths));
    }

    [Fact]
    public void IsValidNtChars()
    {
        foreach (string path in (string[])["asdf\u0001foo", "asdf\u001fbar", "asdf<bar", "asdf>foo", "asdf:foo", "asdf\"bar", "asdf|foo", "asdf?bar", "asdf*bar"])
        {
            Assert.True(IsValid(path, 0), path);
            Assert.False(IsValid(path, ValidationFlags.RejectNTChars), path);
        }
    }

    private static void AssertJoinUnrooted(string expected, int expectedRootLength, string path, string? @base)
    {
        Assert.Equal(expected, PathUtilities.JoinUnrooted(path, @base, out int rootAt));
        Assert.Equal(expectedRootLength, rootAt);
    }

    [Fact]
    public void JoinUnrooted()
    {
        AssertJoinUnrooted("foo", 0, "foo", null);
        AssertJoinUnrooted("foo/bar", 0, "foo/bar", null);

        // Relative paths have base prepended
        AssertJoinUnrooted("/foo/bar", 4, "bar", "/foo");
        AssertJoinUnrooted("/foo/bar/foobar", 4, "bar/foobar", "/foo");
        AssertJoinUnrooted("c:/foo/bar/foobar", 6, "bar/foobar", "c:/foo");
        AssertJoinUnrooted("c:/foo/bar/foobar", 10, "foobar", "c:/foo/bar");

        // Absolute paths are not prepended with base
        AssertJoinUnrooted("/foo", 0, "/foo", "/asdf");
        AssertJoinUnrooted("/foo/bar", 0, "/foo/bar", "/asdf");

        // On Windows, a drive letter is given as the root length
        AssertJoinUnrooted("c:/foo", 2, "c:/foo", "c:/asdf");
        AssertJoinUnrooted("c:/foo/bar", 2, "c:/foo/bar", "c:/asdf");

        if (OperatingSystem.IsWindows())
        {
            // Paths starting with '\\' are absolute
            AssertJoinUnrooted("\\bar", 0, "\\bar", "c:/foo/");
            AssertJoinUnrooted("\\\\network\\bar", 9, "\\\\network\\bar", "c:/foo/");
        }
        else
        {
            // Paths starting with a backslash aren't absolute on non-Windows systems
            AssertJoinUnrooted("/foo/\\bar", 4, "\\bar", "/foo");
            AssertJoinUnrooted("c:/foo/\\bar", 7, "\\bar", "c:/foo/");
        }

        // The base is returned when it is given and is the prefix
        AssertJoinUnrooted("c:/foo/bar/foobar", 6, "c:/foo/bar/foobar", "c:/foo");
        AssertJoinUnrooted("c:/foo/bar/foobar", 10, "c:/foo/bar/foobar", "c:/foo/bar");

        // Trailing slash in the base is ignored
        AssertJoinUnrooted("c:/foo/bar/foobar", 6, "c:/foo/bar/foobar", "c:/foo/");
    }

    // Unrooted joins with unusual Windows roots: lengths here are UTF-16 chars, where the emoji takes 2
    // (UTF-8 bytes would make it 4)
    [Fact]
    public void JoinUnrootedRespectsFunnyWindowsRoots()
    {
        AssertJoinUnrooted("💩:/foo/bar/foobar", 7, "bar/foobar", "💩:/foo");
        AssertJoinUnrooted("💩:/foo/bar/foobar", 11, "foobar", "💩:/foo/bar");
        AssertJoinUnrooted("💩:/foo", 3, "💩:/foo", "💩:/asdf");
        AssertJoinUnrooted("💩:/foo/bar", 3, "💩:/foo/bar", "💩:/asdf");
        AssertJoinUnrooted("💩:/foo/bar/foobar", 7, "💩:/foo/bar/foobar", "💩:/foo");
        AssertJoinUnrooted("💩:/foo/bar/foobar", 11, "💩:/foo/bar/foobar", "💩:/foo/bar");
        AssertJoinUnrooted("💩:/foo/bar/foobar", 7, "💩:/foo/bar/foobar", "💩:/foo/");
    }

    [Fact]
    public void IsRoot()
    {
        Assert.True(PathUtilities.IsRootPath("/"));
        Assert.False(PathUtilities.IsRootPath("//"));
        Assert.False(PathUtilities.IsRootPath("foo/"));
        Assert.False(PathUtilities.IsRootPath("/foo/"));
        Assert.False(PathUtilities.IsRootPath("/foo"));
        Assert.False(PathUtilities.IsRootPath("\\"));

        if (OperatingSystem.IsWindows())
        {
            Assert.True(PathUtilities.IsRootPath("A:\\"));
            Assert.False(PathUtilities.IsRootPath("B:\\foo"));
            Assert.False(PathUtilities.IsRootPath("B:\\foo\\"));
            Assert.True(PathUtilities.IsRootPath("C:\\"));
            Assert.True(PathUtilities.IsRootPath("c:\\"));
            Assert.True(PathUtilities.IsRootPath("z:\\"));
            Assert.False(PathUtilities.IsRootPath("z:\\\\"));
            Assert.False(PathUtilities.IsRootPath("\\\\localhost"));
            Assert.False(PathUtilities.IsRootPath("\\\\localhost\\"));
            Assert.False(PathUtilities.IsRootPath("\\\\localhost\\c$\\"));
            Assert.False(PathUtilities.IsRootPath("\\\\localhost\\c$\\Foo"));
            Assert.False(PathUtilities.IsRootPath("\\\\localhost\\c$\\Foo\\"));
            Assert.False(PathUtilities.IsRootPath("\\\\Volume\\12345\\Foo\\Bar.txt"));
        }
    }
}
