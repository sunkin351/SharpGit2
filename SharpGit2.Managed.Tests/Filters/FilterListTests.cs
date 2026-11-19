using System.Buffers;
using System.Text;

using SharpGit2.Managed.Attributes;
using SharpGit2.Managed.Filter;
using SharpGit2.Managed.Tests.Config;

namespace SharpGit2.Managed.Tests.Filters;

/// <summary>
/// A filter list made by hand (the internal constructor and <c>Add</c>) applied to a file of the work tree.
/// </summary>
public sealed class FilterFileTests : SharpGit2RepositoryTestBase
{
    public FilterFileTests()
    {
        this.CreateSandbox(nameof(FilterFileTests), null);
        this.InitSandbox("crlf");

        File.WriteAllText(
            Path.Combine(this.SandboxPath, ".gitattributes"),
            "*.txt text\n*.bin binary\n*.crlf text eol=crlf\n*.lf text eol=lf\n");

        this.Repository.Config.Set("core.autocrlf", true);

        var head = this.Repository.RevParseSingle("HEAD^{commit}");
        this.Repository.Reset(head, GitResetType.Hard);
    }

    private GitFilterList CrlfToOdb()
    {
        var list = new GitFilterList(this.Repository!, GitFilterMode.ToODB, GitFilterFlags.Default);

        Assert.True(GitFilterRegistry.TryLookup("crlf", out var crlf));
        list.Add("crlf", crlf, null);

        return list;
    }

    [Fact]
    public void Apply()
    {
        var output = new ArrayBufferWriter<byte>();

        this.CrlfToOdb().ApplyToFile(this.Repository, "all-crlf", output);

        Assert.Equal("crlf\ncrlf\ncrlf\ncrlf\n", Encoding.UTF8.GetString(output.WrittenSpan));
    }

    [Fact]
    public void ApplyStream()
    {
        using var target = new MemoryStream();

        this.CrlfToOdb().StreamFromFile(this.Repository, "all-crlf", target);

        Assert.Equal("crlf\ncrlf\ncrlf\ncrlf\n", Encoding.UTF8.GetString(target.ToArray()));
    }
}

/// <summary>
/// The ident filter on its own, in both directions.
/// </summary>
public sealed class FilterIdentTests : SharpGit2RepositoryTestBase
{
    public FilterIdentTests()
    {
        this.CreateSandbox(nameof(FilterIdentTests), null);
        this.InitSandbox("crlf");
    }

    private GitFilterList IdentList(GitFilterMode mode)
    {
        var list = new GitFilterList(this.Repository!, mode, GitFilterFlags.Default);

        Assert.True(GitFilterRegistry.TryLookup("ident", out var ident));
        list.Add("ident", ident, null);

        return list;
    }

    private void AddBlobAndFilter(string data, GitFilterList list, string expected)
    {
        File.WriteAllText(Path.Combine(this.SandboxPath, "identtest"), data);

        var id = this.Repository!.CreateBlobFromWorkdir("identtest");
        var blob = this.Repository.Objects.LookupBlob(in id);

        var output = new ArrayBufferWriter<byte>();
        list.ApplyToBlob(blob, output);

        Assert.Equal(expected, Encoding.UTF8.GetString(output.WrittenSpan));
    }

    [Fact]
    public void ToWorktree()
    {
        var fl = this.IdentList(GitFilterMode.ToWorktree);

        this.AddBlobAndFilter(
            "Hello\n$Id$\nFun stuff\n", fl,
            "Hello\n$Id: b69e2387aafcaf73c4de5b9ab59abe27fdadee30 $\nFun stuff\n");
        this.AddBlobAndFilter(
            "Hello\n$Id: Junky$\nFun stuff\n", fl,
            "Hello\n$Id: 45cd107a7102911cb2a7df08404674327fa050b9 $\nFun stuff\n");
        this.AddBlobAndFilter(
            "$Id$\nAt the start\n", fl,
            "$Id: b13415c767abc196fb95bd17070e8c1113e32160 $\nAt the start\n");
        this.AddBlobAndFilter(
            "At the end\n$Id$", fl,
            "At the end\n$Id: 1344925c6bc65b34c5a7b50f86bf688e48e9a272 $");
        this.AddBlobAndFilter(
            "$Id$", fl,
            "$Id: b3f5ebfb5843bc43ceecff6d4f26bb37c615beb1 $");
        this.AddBlobAndFilter(
            "$Id: Some sort of junk goes here$", fl,
            "$Id: ab2dd3853c7c9a4bff55aca2bea077a73c32ac06 $");

        this.AddBlobAndFilter("$Id: ", fl, "$Id: ");
        this.AddBlobAndFilter("$Id", fl, "$Id");
        this.AddBlobAndFilter("$I", fl, "$I");
        this.AddBlobAndFilter("Id$", fl, "Id$");
    }

    [Fact]
    public void ToOdb()
    {
        var fl = this.IdentList(GitFilterMode.ToODB);

        this.AddBlobAndFilter("Hello\n$Id$\nFun stuff\n", fl, "Hello\n$Id$\nFun stuff\n");
        this.AddBlobAndFilter("Hello\n$Id: b69e2387aafcaf73c4de5b9ab59abe27fdadee30$\nFun stuff\n", fl, "Hello\n$Id$\nFun stuff\n");
        this.AddBlobAndFilter("Hello\n$Id: Any junk you may have left here$\nFun stuff\n", fl, "Hello\n$Id$\nFun stuff\n");
        this.AddBlobAndFilter("Hello\n$Id:$\nFun stuff\n", fl, "Hello\n$Id$\nFun stuff\n");
        this.AddBlobAndFilter("Hello\n$Id:x$\nFun stuff\n", fl, "Hello\n$Id$\nFun stuff\n");

        this.AddBlobAndFilter("$Id$\nAt the start\n", fl, "$Id$\nAt the start\n");
        this.AddBlobAndFilter("$Id: lots of random text that should be removed from here$\nAt the start\n", fl, "$Id$\nAt the start\n");
        this.AddBlobAndFilter(
            "$Id: lots of random text that should not be removed without a terminator\nAt the start\n", fl,
            "$Id: lots of random text that should not be removed without a terminator\nAt the start\n");

        this.AddBlobAndFilter("At the end\n$Id$", fl, "At the end\n$Id$");
        this.AddBlobAndFilter("At the end\n$Id:$", fl, "At the end\n$Id$");
        this.AddBlobAndFilter("At the end\n$Id:asdfasdf$", fl, "At the end\n$Id$");
        this.AddBlobAndFilter("At the end\n$Id", fl, "At the end\n$Id");
        this.AddBlobAndFilter("At the end\n$IddI", fl, "At the end\n$IddI");

        this.AddBlobAndFilter("$Id$", fl, "$Id$");
        this.AddBlobAndFilter("$Id: any$", fl, "$Id$");
        this.AddBlobAndFilter("$Id: any long stuff goes here you see$", fl, "$Id$");
        this.AddBlobAndFilter("$Id: ", fl, "$Id: ");
        this.AddBlobAndFilter("$Id", fl, "$Id");
        this.AddBlobAndFilter("$I", fl, "$I");
        this.AddBlobAndFilter("Id$", fl, "Id$");
    }
}

/// <summary>
/// The sandbox the filter query tests run in.
/// </summary>
public abstract class FilterQueryTestBase : SharpGit2RepositoryTestBase
{
    protected FilterQueryTestBase()
    {
        this.CreateSandbox(this.GetType().Name, null);
        this.InitSandbox("crlf");

        File.WriteAllText(
            Path.Combine(this.SandboxPath, ".gitattributes"),
            "*.txt text\n" +
            "*.bin binary\n" +
            "*.crlf text eol=crlf\n" +
            "*.lf text eol=lf\n" +
            "*.binident binary ident\n" +
            "*.ident text ident\n" +
            "*.identcrlf ident text eol=crlf\n" +
            "*.identlf ident text eol=lf\n" +
            "*.custom custom ident text\n");
    }

    protected bool FilterFor(string filename, string filter) =>
        GitFilterList.Load(this.Repository!, null, filename, GitFilterMode.ToWorktree, GitFilterFlags.Default)?.Contains(filter) == true;
}

/// <summary>
/// Which filters a path's list contains. The test registering a custom filter is in
/// <see cref="FilterQueryCustomTests"/>, serialized.
/// </summary>
public sealed class FilterQueryTests : FilterQueryTestBase
{
    [Fact]
    public void Filters()
    {
        Assert.True(this.FilterFor("text.txt", "crlf"));
        Assert.False(this.FilterFor("binary.bin", "crlf"));

        Assert.True(this.FilterFor("foo.lf", "crlf"));
        Assert.False(this.FilterFor("foo.lf", "ident"));

        Assert.True(this.FilterFor("id.ident", "crlf"));
        Assert.True(this.FilterFor("id.ident", "ident"));

        Assert.False(this.FilterFor("id.binident", "crlf"));
        Assert.True(this.FilterFor("id.binident", "ident"));
    }

    [Fact]
    public void FiltersIgnoreCase()
    {
        if (this.Repository!.Config.GetBoolean("core.ignorecase") != true)
        {
            Assert.Skip("The file system is case sensitive");
        }

        Assert.True(this.FilterFor("TEXT.TXT", "crlf"));
        Assert.False(this.FilterFor("Binary.bin", "crlf"));

        Assert.True(this.FilterFor("id.Ident", "crlf"));
        Assert.True(this.FilterFor("ID.IdEnT", "ident"));
    }

    [Fact]
    public void AutocrlfTrueImpliesCrlf()
    {
        this.Repository!.Config.Set("core.autocrlf", true);
        Assert.True(this.FilterFor("not_in_gitattributes", "crlf"));
        Assert.True(this.FilterFor("foo.txt", "crlf"));
        Assert.False(this.FilterFor("foo.bin", "crlf"));
        Assert.True(this.FilterFor("foo.lf", "crlf"));

        this.Repository.Config.Set("core.autocrlf", false);
        Assert.False(this.FilterFor("not_in_gitattributes", "crlf"));
        Assert.True(this.FilterFor("foo.txt", "crlf"));
        Assert.False(this.FilterFor("foo.bin", "crlf"));
        Assert.True(this.FilterFor("foo.lf", "crlf"));
    }

    [Fact]
    public void Unknown()
    {
        Assert.True(this.FilterFor("foo.custom", "crlf"));
        Assert.True(this.FilterFor("foo.custom", "ident"));
        Assert.False(this.FilterFor("foo.custom", "custom"));
    }
}

/// <summary>
/// The test that registers a filter without attributes, which would apply to every path of every test
/// running at the same time, so it is serialized.
/// </summary>
[Collection(SearchPathCollection.Name)]
public sealed class FilterQueryCustomTests : FilterQueryTestBase
{
    // A filter with no attributes, no check and no stream
    private sealed class EmptyFilter : IGitFilter
    {
        public string? Attributes => null;

        public void Initialize()
        {
        }

        public void Dispose()
        {
        }

        public bool ShouldFilter(GitFilterSource source, IReadOnlyDictionary<string, GitAttributeValue> attributes, ref object? context) => true;

        public Stream WriteStream(GitFilterSource source, Stream next, ref object? context) => next;
    }

    [Fact]
    public void Custom()
    {
        GitFilterRegistry.Register("custom", new EmptyFilter(), 42);

        try
        {
            Assert.True(this.FilterFor("foo.custom", "crlf"));
            Assert.True(this.FilterFor("foo.custom", "ident"));
            Assert.True(this.FilterFor("foo.custom", "custom"));
        }
        finally
        {
            GitFilterRegistry.Unregister("custom");
        }
    }
}
