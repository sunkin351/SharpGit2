using SharpGit2.Managed.Remote;

namespace SharpGit2.Managed.Tests.Network;

/// <summary>
/// Joining paths and redirects of remote URLs, plus checks for the remote URL string helpers.
/// </summary>
public class UrlTests
{
    // Path and query are kept apart here, while Uri.Query includes the leading '?'
    private static void AssertPathAndQuery(Uri uri, string path, string? query)
    {
        Assert.Equal(path, uri.AbsolutePath);
        Assert.Equal(query == null ? "" : "?" + query, uri.Query);
    }

    private static Uri Join(string source, string two) => GitNetUrl.JoinPath(new Uri(source), two);

    [Fact]
    public void JoinPath_TargetPathsAndQueries()
    {
        AssertPathAndQuery(Join("http://example.com/a/b", "/c/d"), "/a/b/c/d", null);
        AssertPathAndQuery(Join("http://example.com/a/b", "/c/d?foo"), "/a/b/c/d", "foo");
    }

    [Fact]
    public void JoinPath_SourceQueryRemoved()
    {
        AssertPathAndQuery(Join("http://example.com/a/b?query&one&two", "/c/d"), "/a/b/c/d", null);
        AssertPathAndQuery(Join("http://example.com/a/b?query&one&two", "/c/d?foo"), "/a/b/c/d", "foo");
    }

    [Theory]
    [InlineData("http://example.com")]
    [InlineData("http://example.com/")]
    [InlineData("http://example.com?query")]
    public void JoinPath_SourceWithoutPath(string source)
    {
        // Joining onto a source that has no path, a slash path, or a query
        AssertPathAndQuery(Join(source, "/"), "/", null);
        AssertPathAndQuery(Join(source, ""), "/", null);
        AssertPathAndQuery(Join(source, "asdf"), "/asdf", null);
        AssertPathAndQuery(Join(source, "/asdf"), "/asdf", null);
        AssertPathAndQuery(Join(source, "/foo/bar"), "/foo/bar", null);
        AssertPathAndQuery(Join(source, "asdf?hello"), "/asdf", "hello");
        AssertPathAndQuery(Join(source, "/asdf?hello"), "/asdf", "hello");
        AssertPathAndQuery(Join(source, "/foo/bar?hello"), "/foo/bar", "hello");
    }

    [Fact]
    public void JoinPath_EmptyQueryIgnored()
    {
        AssertPathAndQuery(Join("http://example.com/foo", "/bar/baz?"), "/foo/bar/baz", null);
    }

    [Fact]
    public void JoinPath_DropsUserInfo()
    {
        var joined = Join("https://user:secret@example.com/repo.git", "/info/refs?service=git-upload-pack");

        Assert.Equal("https://example.com/repo.git/info/refs?service=git-upload-pack", joined.AbsoluteUri);
        Assert.Equal("", joined.UserInfo);
    }

    private static Uri Redirect(string source, string location, bool allowOffsite, string? serviceSuffix)
        => GitNetUrl.ApplyRedirect(new Uri(source), location, allowOffsite, serviceSuffix);

    [Fact]
    public void Redirect_Http()
    {
        var url = Redirect("http://example.com/foo/bar/baz", "http://example.com/foo/bar/baz", false, "bar/baz");

        Assert.Equal("http", url.Scheme);
        Assert.Equal("example.com", url.Host);
        Assert.Equal(80, url.Port);
        Assert.Equal("/foo/", url.AbsolutePath);
        Assert.Equal("", url.UserInfo);
    }

    [Fact]
    public void Redirect_Ssl()
    {
        var url = Redirect("https://example.com/foo/bar/baz", "https://example.com/foo/bar/baz", false, "bar/baz");

        Assert.Equal("https", url.Scheme);
        Assert.Equal("example.com", url.Host);
        Assert.Equal(443, url.Port);
        Assert.Equal("/foo/", url.AbsolutePath);
        Assert.Equal("", url.UserInfo);
    }

    [Fact]
    public void Redirect_LeavesRootPath()
    {
        var url = Redirect("https://example.com/foo/bar/baz", "https://example.com/foo/bar/baz", false, "/foo/bar/baz");

        Assert.Equal("https", url.Scheme);
        Assert.Equal("example.com", url.Host);
        Assert.Equal(443, url.Port);
        Assert.Equal("/", url.AbsolutePath);
    }

    [Fact]
    public void Redirect_EncodedUsernamePassword()
    {
        const string Source = "https://user%2fname:pass%40word%zyx%v@example.com/foo/bar/baz";

        var url = Redirect(Source, Source, false, "bar/baz");

        Assert.Equal("https", url.Scheme);
        Assert.Equal("example.com", url.Host);
        Assert.Equal(443, url.Port);
        Assert.Equal("/foo/", url.AbsolutePath);

        string[] userInfo = url.UserInfo.Split(':', 2);
        Assert.Equal("user/name", Uri.UnescapeDataString(userInfo[0]));
        Assert.Equal("pass@word%zyx%v", Uri.UnescapeDataString(userInfo[1]));
    }

    [Fact]
    public void Redirect_CrossHostAllowed()
    {
        var url = Redirect("https://bar.com/bar/baz", "https://foo.com/bar/baz", true, null);

        Assert.Equal("https", url.Scheme);
        Assert.Equal("foo.com", url.Host);
        Assert.Equal(443, url.Port);
        Assert.Equal("/bar/baz", url.AbsolutePath);
    }

    [Fact]
    public void Redirect_CrossHostDenied()
    {
        Assert.Throws<GitNetException>(() => Redirect("https://bar.com/bar/baz", "https://foo.com/bar/baz", false, null));
    }

    [Fact]
    public void Redirect_HttpDowngradeDenied()
    {
        Assert.Throws<GitNetException>(() => Redirect("https://foo.com/bar/baz", "http://foo.com/bar/baz", true, null));
    }

    [Theory]
    [InlineData("http://foo.com/bar/baz/biff", "http", 80)]
    [InlineData("https://foo.com/bar/baz/biff", "https", 443)]
    public void Redirect_Relative(string source, string scheme, int port)
    {
        var url = Redirect(source, "/zap/baz/biff?bam", true, null);

        Assert.Equal(scheme, url.Scheme);
        Assert.Equal("foo.com", url.Host);
        Assert.Equal(port, url.Port);
        Assert.Equal("/zap/baz/biff?bam", url.PathAndQuery);
        Assert.Equal("", url.UserInfo);
    }

    [Fact]
    public void Redirect_RelativeKeepsUserInfo()
    {
        var url = Redirect("https://user:pass@foo.com/bar", "/zap", true, null);

        Assert.Equal("user:pass", url.UserInfo);
        Assert.Equal("/zap", url.AbsolutePath);
    }

    [Theory]
    [InlineData("/baz/info/refs")]
    [InlineData("/baz/info/refs?service=git-upload-pack")]
    public void Redirect_ServiceQuery(string location)
    {
        // A redirect's service query, with and without query parameters in the location
        var url = Redirect("https://foo.com/bar/info/refs?service=git-upload-pack", location, true, "/info/refs?service=git-upload-pack");

        Assert.Equal("/baz", url.AbsolutePath);
        Assert.Equal("", url.Query);
    }

    [Theory]
    [InlineData("https://example.com/repo.git", true)]
    [InlineData("file:///tmp/repo.git", true)]
    [InlineData("git+ssh://host/repo.git", true)]
    [InlineData("git@example.com:org/repo.git", false)]
    [InlineData("/tmp/repo.git", false)]
    [InlineData("C:/repo.git", false)]
    [InlineData("://nothing", false)]
    public void IsUrl(string url, bool expected)
    {
        Assert.Equal(expected, GitNetUrl.IsUrl(url));
    }

    [FactOnUnix]
    public void FileUrlToPath_Unix()
    {
        Assert.Equal("/tmp/repo.git", GitNetUrl.FileUrlToPath("file:///tmp/repo.git"));
        Assert.Equal("/tmp/repo.git", GitNetUrl.FileUrlToPath("file://localhost/tmp/repo.git"));
        Assert.Equal("/tmp/spaced repo.git", GitNetUrl.FileUrlToPath("file:///tmp/spaced%20repo.git"));

        Assert.Equal("/tmp/repo.git", GitNetUrl.PathFromUrlOrPath("file:///tmp/repo.git"));
        Assert.Equal("/tmp/spaced%20repo.git", GitNetUrl.PathFromUrlOrPath("/tmp/spaced%20repo.git"));
    }

    [Theory]
    [InlineData("file://")]
    [InlineData("file:///")]
    [InlineData("file:////tmp")]
    [InlineData("file://otherhost/tmp")]
    public void FileUrlToPath_Invalid(string url)
    {
        Assert.Throws<ArgumentException>(() => GitNetUrl.FileUrlToPath(url));
    }
}
