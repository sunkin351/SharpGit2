using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Tests.Internal;

/// <summary>
/// Tests of applying and resolving relative paths.
/// </summary>
public class GitPathRelativeTests
{
    [Fact]
    public void ApplyRelative()
    {
        string p = "/this/is/a/base";

        p = GitPath.ApplyRelative(p, "../test");
        Assert.Equal("/this/is/a/test", p);

        p = GitPath.ApplyRelative(p, "../../the/./end");
        Assert.Equal("/this/is/the/end", p);

        p = GitPath.ApplyRelative(p, "./of/this/../the/string");
        Assert.Equal("/this/is/the/end/of/the/string", p);

        p = GitPath.ApplyRelative(p, "../../../../../..");
        Assert.Equal("/this/", p);

        p = GitPath.ApplyRelative(p, "../");
        Assert.Equal("/", p);

        Assert.Throws<ArgumentException>(() => GitPath.ApplyRelative(p, "../../.."));

        p = "d:/another/test";

        p = GitPath.ApplyRelative(p, "../..");
        Assert.Equal("d:/", p);

        p = GitPath.ApplyRelative(p, "from/here/to/../and/./back/.");
        Assert.Equal("d:/from/here/and/back/", p);

        p = "https://my.url.com/test.git";

        p = GitPath.ApplyRelative(p, "../another.git");
        Assert.Equal("https://my.url.com/another.git", p);

        p = GitPath.ApplyRelative(p, "../full/path/url.patch");
        Assert.Equal("https://my.url.com/full/path/url.patch", p);

        p = GitPath.ApplyRelative(p, "..");
        Assert.Equal("https://my.url.com/full/path/", p);

        p = GitPath.ApplyRelative(p, "../../../");
        Assert.Equal("https://", p);

        p = "../../this/is/relative";

        p = GitPath.ApplyRelative(p, "../../preserves/the/prefix");
        Assert.Equal("../../this/preserves/the/prefix", p);

        p = GitPath.ApplyRelative(p, "../../../../that");
        Assert.Equal("../../that", p);

        p = GitPath.ApplyRelative(p, "../there");
        Assert.Equal("../../there", p);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("", ".")]
    [InlineData("", "./")]
    [InlineData("..", "..")]
    [InlineData("../", "../")]
    [InlineData("..", "./..")]
    [InlineData("../", "./../")]
    [InlineData("../", "../.")]
    [InlineData("../", ".././")]
    [InlineData("../..", "../..")]
    [InlineData("../../", "../../")]
    [InlineData("/", "/")]
    [InlineData("/", "/.")]
    [InlineData("", "a/..")]
    [InlineData("", "a/../")]
    [InlineData("", "a/../.")]
    [InlineData("/a", "/a")]
    [InlineData("/a/", "/a/.")]
    [InlineData("/", "/a/../")]
    [InlineData("/", "/a/../.")]
    [InlineData("/", "/a/.././")]
    [InlineData("a", "a")]
    [InlineData("a/", "a/")]
    [InlineData("a/", "a/.")]
    [InlineData("a/", "a/./")]
    [InlineData("a/b", "a//b")]
    [InlineData("a/b/c", "a/b/c")]
    [InlineData("b/c", "./b/c")]
    [InlineData("a/c", "a/./c")]
    [InlineData("a/b/", "a/b/.")]
    [InlineData("/a/b/c", "///a/b/c")]
    [InlineData("/", "////")]
    [InlineData("/a", "///a")]
    [InlineData("/", "///.")]
    [InlineData("/", "///a/..")]
    [InlineData("../../path", "../../test//../././path")]
    [InlineData("../d", "a/b/../../../c/../d")]
    public void ResolveRelative(string expected, string path)
    {
        Assert.Equal(expected, GitPath.ResolveRelativeRooted(path));
    }

    [Theory]
    [InlineData("/..")]
    [InlineData("/./..")]
    [InlineData("/.//..")]
    [InlineData("/../.")]
    [InlineData("/../.././../a")]
    [InlineData("////..")]
    public void ResolveRelativeFailsAboveTheRoot(string path)
    {
        Assert.Throws<ArgumentException>(() => GitPath.ResolveRelativeRooted(path));
    }

    [Fact]
    public void ResolveRelativeNetworkPaths()
    {
        // things that start with Windows network paths
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal("//a/b/c", GitPath.ResolveRelativeRooted("//a/b/c"));
            Assert.Equal("//a/", GitPath.ResolveRelativeRooted("//a/b/.."));
            Assert.Equal("//a/b/c", GitPath.ResolveRelativeRooted("//a/Q/../b/x/y/../../c"));
            Assert.Throws<ArgumentException>(() => GitPath.ResolveRelativeRooted("//a/b/../.."));
        }
        else
        {
            Assert.Equal("/a/b/c", GitPath.ResolveRelativeRooted("//a/b/c"));
            Assert.Equal("/a/", GitPath.ResolveRelativeRooted("//a/b/.."));
            Assert.Equal("/a/b/c", GitPath.ResolveRelativeRooted("//a/Q/../b/x/y/../../c"));
            Assert.Equal("/", GitPath.ResolveRelativeRooted("//a/b/../.."));
        }
    }
}
