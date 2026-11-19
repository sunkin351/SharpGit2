using System.Buffers;
using System.Text;

using SharpGit2.Managed.Tests.Config;

namespace SharpGit2.Managed.Tests.Filters;

/// <summary>
/// The content of the files in the crlf fixture.
/// </summary>
internal static class CrlfData
{
    public const string AllCrlfTextRaw = "crlf\r\ncrlf\r\ncrlf\r\ncrlf\r\n";
    public const string AllLfTextRaw = "lf\nlf\nlf\nlf\nlf\n";

    public const string AllCrlfTextAsCrlf = AllCrlfTextRaw;
    public const string AllLfTextAsCrlf = "lf\r\nlf\r\nlf\r\nlf\r\nlf\r\n";

    public const string AllLfTextAsLf = AllLfTextRaw;

    /// <summary>
    /// Filters a blob with the default options (<see cref="GitBlobFilterFlags.CheckForBinary"/>)
    /// plus <paramref name="flags"/>, as text.
    /// </summary>
    public static string BlobFilter(GitBlob blob, string path, GitBlobFilterFlags flags = default, GitObjectID attributeCommitId = default)
    {
        var options = new GitBlobFilterOptions { AttributeCommitId = attributeCommitId };
        options.Flags |= flags;

        return Encoding.UTF8.GetString(blob.Filter(path, options));
    }

    public static string Raw(GitBlob blob)
    {
        Assert.True(blob.TryGetSpan(out var content));
        return Encoding.UTF8.GetString(content);
    }
}

/// <summary>
/// Filters the blobs of a bare repository with the attributes of HEAD or of a commit.
/// <see cref="GitBlob.Filter(string, GitBlobFilterOptions?)"/> does the filtering.
/// </summary>
public sealed class FilterBareTests : SharpGit2RepositoryTestBase
{
    private const GitBlobFilterFlags BareFlags = GitBlobFilterFlags.NoSystemAttributes | GitBlobFilterFlags.AttributesFromHead;

    public FilterBareTests()
    {
        this.CreateSandbox(nameof(FilterBareTests), null);
        this.FixtureSandbox("crlf.git");
        this.Repository = GitRepository.Open(this.SandboxPath);
    }

    private GitRepository Repo => this.Repository!;

    private GitBlob Blob(string spec) => Assert.IsType<GitBlob>(this.Repo.RevParseSingle(spec));

    private string Filter(GitBlob blob, string path) => CrlfData.BlobFilter(blob, path, BareFlags);

    [Fact]
    public void AllCrlf()
    {
        var blob = this.Blob("a9a2e89"); // all-crlf

        Assert.Equal(CrlfData.AllCrlfTextRaw, CrlfData.Raw(blob));

        Assert.Equal(CrlfData.AllCrlfTextRaw, this.Filter(blob, "file.bin"));

        // The raw content already has CRLF line endings
        Assert.Equal(CrlfData.AllCrlfTextAsCrlf, this.Filter(blob, "file.crlf"));

        // On a platform with LF line endings, CRLF is never converted to LF
        Assert.Equal(CrlfData.AllCrlfTextAsCrlf, this.Filter(blob, "file.lf"));

        // The raw content already has CRLF line endings
        Assert.Equal(CrlfData.AllCrlfTextAsCrlf, this.Filter(blob, "file.txt"));
    }

    [Fact]
    public void FromLf()
    {
        var blob = this.Blob("799770d"); // all-lf

        Assert.Equal(CrlfData.AllLfTextRaw, CrlfData.Raw(blob));

        Assert.Equal(CrlfData.AllLfTextRaw, this.Filter(blob, "file.bin"));
        Assert.Equal(CrlfData.AllLfTextAsCrlf, this.Filter(blob, "file.crlf"));
        Assert.Equal(CrlfData.AllLfTextAsLf, this.Filter(blob, "file.lf"));
    }

    [Fact]
    public void NestedAttributes()
    {
        var blob = this.Blob("799770d"); // all-lf

        Assert.Equal(CrlfData.AllLfTextRaw, CrlfData.Raw(blob));

        Assert.Equal(CrlfData.AllLfTextRaw, this.Filter(blob, "raw/file.bin"));
        Assert.Equal(CrlfData.AllLfTextRaw, this.Filter(blob, "raw/file.crlf"));
        Assert.Equal(CrlfData.AllLfTextRaw, this.Filter(blob, "raw/file.lf"));
    }

    [Fact]
    public void Sanitizes()
    {
        var blob = this.Blob("e69de29"); // zero-byte

        Assert.Equal(0, blob.RawSize);
        Assert.Equal("", CrlfData.Raw(blob));

        Assert.Equal("", this.Filter(blob, "file.bin"));
        Assert.Equal("", this.Filter(blob, "file.crlf"));
        Assert.Equal("", this.Filter(blob, "file.lf"));
    }

    [Fact]
    public void FromSpecificCommitOne()
    {
        const GitBlobFilterFlags flags = GitBlobFilterFlags.NoSystemAttributes | GitBlobFilterFlags.AttributesFromCommit;
        var commit = GitObjectID.Parse("b8986fec0f7bde90f78ac72706e782d82f24f2f0", GitObjectIDType.SHA1);

        var blob = this.Blob("055c872"); // ident

        Assert.Equal("$Id$\n", CrlfData.Raw(blob));

        Assert.Equal("$Id$\n", CrlfData.BlobFilter(blob, "ident.bin", flags, commit));
        Assert.Equal("$Id: 055c8729cdcc372500a08db659c045e16c4409fb $\n", CrlfData.BlobFilter(blob, "ident.identlf", flags, commit));
    }

    [Fact]
    public void FromSpecificCommitWithNoAttributesFile()
    {
        const GitBlobFilterFlags flags = GitBlobFilterFlags.NoSystemAttributes | GitBlobFilterFlags.AttributesFromCommit;
        var commit = GitObjectID.Parse("5afb6a14a864e30787857dd92af837e8cdd2cb1b", GitObjectIDType.SHA1);

        var blob = this.Blob("799770d"); // all-lf

        Assert.Equal(CrlfData.AllLfTextRaw, CrlfData.Raw(blob));

        Assert.Equal(CrlfData.AllLfTextRaw, CrlfData.BlobFilter(blob, "file.bin", flags, commit));

        // On a platform with LF line endings, CRLF is never converted to LF
        Assert.Equal(CrlfData.AllLfTextRaw, CrlfData.BlobFilter(blob, "file.lf", flags, commit));
        Assert.Equal(CrlfData.AllLfTextRaw, CrlfData.BlobFilter(blob, "file.crlf", flags, commit));
    }
}

/// <summary>
/// Tests of <see cref="GitBlob.Filter(string, GitBlobFilterOptions?)"/>.
/// </summary>
public sealed class FilterBlobTests : SharpGit2RepositoryTestBase
{
    public FilterBlobTests()
    {
        this.CreateSandbox(nameof(FilterBlobTests), null);
        this.InitSandbox("crlf");

        File.WriteAllText(
            Path.Combine(this.SandboxPath, ".gitattributes"),
            "*.txt text\n*.bin binary\n" +
            "*.crlf text eol=crlf\n" +
            "*.lf text eol=lf\n" +
            "*.ident text ident\n" +
            "*.identcrlf ident text eol=crlf\n" +
            "*.identlf ident text eol=lf\n");
    }

    private GitRepository Repo => this.Repository!;

    private GitBlob Blob(string spec) => Assert.IsType<GitBlob>(this.Repo.RevParseSingle(spec));

    private string Filter(GitBlob blob, string path) => CrlfData.BlobFilter(blob, path);

    [Fact]
    public void AllCrlf()
    {
        var blob = this.Blob("a9a2e891"); // all-crlf

        Assert.Equal(CrlfData.AllCrlfTextRaw, CrlfData.Raw(blob));

        Assert.Equal(CrlfData.AllCrlfTextRaw, this.Filter(blob, "file.bin"));

        // The raw content already has CRLF line endings
        Assert.Equal(CrlfData.AllCrlfTextAsCrlf, this.Filter(blob, "file.crlf"));

        // On a platform with LF line endings, CRLF is never converted to LF
        Assert.Equal(CrlfData.AllCrlfTextAsCrlf, this.Filter(blob, "file.lf"));
    }

    [Fact]
    public void FromLf()
    {
        var blob = this.Blob("799770d"); // all-lf

        Assert.Equal(CrlfData.AllLfTextRaw, CrlfData.Raw(blob));

        Assert.Equal(CrlfData.AllLfTextRaw, this.Filter(blob, "file.bin"));
        Assert.Equal(CrlfData.AllLfTextAsCrlf, this.Filter(blob, "file.crlf"));
        Assert.Equal(CrlfData.AllLfTextAsLf, this.Filter(blob, "file.lf"));
    }

    [Fact]
    public void Sanitizes()
    {
        var blob = this.Blob("e69de29"); // zero-byte

        Assert.Equal(0, blob.RawSize);
        Assert.Equal("", CrlfData.Raw(blob));

        Assert.Equal("", this.Filter(blob, "file.bin"));
        Assert.Equal("", this.Filter(blob, "file.crlf"));
        Assert.Equal("", this.Filter(blob, "file.lf"));
    }

    [Fact]
    public void Ident()
    {
        string file = Path.Combine(this.SandboxPath, "test.ident");

        File.WriteAllText(file, "Some text\n$Id$\nGoes there\n");
        var id = this.Repo.CreateBlobFromWorkdir("test.ident");
        Assert.Equal("Some text\n$Id$\nGoes there\n", CrlfData.Raw(this.Repo.Objects.LookupBlob(in id)));

        File.WriteAllText(file, "Some text\n$Id: Any old just you want$\nGoes there\n");
        id = this.Repo.CreateBlobFromWorkdir("test.ident");
        var blob = this.Repo.Objects.LookupBlob(in id);
        Assert.Equal("Some text\n$Id$\nGoes there\n", CrlfData.Raw(blob));

        Assert.Equal("Some text\n$Id$\nGoes there\n", this.Filter(blob, "filter.bin"));
        Assert.Equal(
            "Some text\r\n$Id: 3164f585d548ac68027d22b104f2d8100b2b6845 $\r\nGoes there\r\n",
            this.Filter(blob, "filter.identcrlf"));
        Assert.Equal(
            "Some text\n$Id: 3164f585d548ac68027d22b104f2d8100b2b6845 $\nGoes there\n",
            this.Filter(blob, "filter.identlf"));
    }
}

/// <summary>
/// <see cref="GitBlob.Filter(string, GitBlobFilterOptions?)"/>'s own behavior, which the filter tests don't cover.
/// </summary>
public sealed class GitBlobFilterTests : SharpGit2RepositoryTestBase
{
    public GitBlobFilterTests()
    {
        this.CreateSandbox(nameof(GitBlobFilterTests), null);
        this.InitSandbox("crlf");

        File.WriteAllText(Path.Combine(this.SandboxPath, ".gitattributes"), "*.bin binary\n*.crlf text eol=crlf\n");
    }

    // CheckForBinary (the default): a binary blob leaves the output empty
    [Fact]
    public void CheckForBinarySkipsBinaryBlobs()
    {
        byte[] binary = "lf\0\nlf\n"u8.ToArray();
        var id = this.Repository!.CreateBlob(binary);
        var blob = this.Repository.Objects.LookupBlob(in id);

        Assert.True(blob.IsBinary);
        Assert.Empty(blob.Filter("file.crlf"));
        Assert.Empty(blob.Filter("file.bin", new GitBlobFilterOptions()));

        // without the check, the contents come out (unfiltered: binary)
        Assert.Equal(binary, blob.Filter("file.bin", new GitBlobFilterOptions { Flags = GitBlobFilterFlags.None }));
    }

    // text blobs are filtered with the default options, into a buffer or as an array
    [Fact]
    public void FiltersTextBlobs()
    {
        var blob = Assert.IsType<GitBlob>(this.Repository!.RevParseSingle("799770d")); // all-lf

        Assert.Equal(CrlfData.AllLfTextAsCrlf, Encoding.UTF8.GetString(blob.Filter("file.crlf")));

        var output = new ArrayBufferWriter<byte>();
        blob.Filter("file.bin", output);
        Assert.Equal(CrlfData.AllLfTextRaw, Encoding.UTF8.GetString(output.WrittenSpan));
    }
}

/// <summary>
/// The system gitattributes file counts unless <see cref="GitBlobFilterFlags.NoSystemAttributes"/> is given.
/// Serialized: the search paths are process-wide.
/// </summary>
[Collection(SearchPathCollection.Name)]
public sealed class FilterSystemAttributesTests : SharpGit2RepositoryTestBase
{
    private readonly FakeSearchPaths searchPaths;

    public FilterSystemAttributesTests()
    {
        this.CreateSandbox(nameof(FilterSystemAttributesTests), null);

        string home = Path.Combine(this.SandboxPath, "_home");
        string system = Path.Combine(this.SandboxPath, "_system_path");
        Directory.CreateDirectory(home);
        Directory.CreateDirectory(system);

        File.WriteAllText(
            Path.Combine(system, "gitattributes"),
            "*.txt text\n" +
            "*.bin binary\n" +
            "*.crlf text eol=crlf\n" +
            "*.lf text eol=lf\n");

        this.searchPaths = new FakeSearchPaths(home, system: system);

        this.InitSandbox("crlf");
        File.Delete(Path.Combine(this.SandboxPath, ".gitattributes"));
    }

    protected override void Dispose(bool disposing)
    {
        this.searchPaths.Dispose();
        base.Dispose(disposing);
    }

    private GitRepository Repo => this.Repository!;

    [Fact]
    public void ReadsSystemAttributes()
    {
        var blob = Assert.IsType<GitBlob>(this.Repo.RevParseSingle("799770d")); // all-lf

        Assert.Equal(CrlfData.AllLfTextRaw, CrlfData.Raw(blob));

        Assert.Equal(CrlfData.AllLfTextRaw, CrlfData.BlobFilter(blob, "file.bin"));
        Assert.Equal(CrlfData.AllLfTextAsCrlf, CrlfData.BlobFilter(blob, "file.crlf"));
        Assert.Equal(CrlfData.AllLfTextAsLf, CrlfData.BlobFilter(blob, "file.lf"));
    }

    [Fact]
    public void DisablesSystemAttributes()
    {
        var blob = Assert.IsType<GitBlob>(this.Repo.RevParseSingle("799770d")); // all-lf

        Assert.Equal(CrlfData.AllLfTextRaw, CrlfData.Raw(blob));

        Assert.Equal(CrlfData.AllLfTextRaw, CrlfData.BlobFilter(blob, "file.bin", GitBlobFilterFlags.NoSystemAttributes));

        // Without attributes, these are all treated as literal
        Assert.Equal(CrlfData.AllLfTextRaw, CrlfData.BlobFilter(blob, "file.crlf", GitBlobFilterFlags.NoSystemAttributes));
        Assert.Equal(CrlfData.AllLfTextRaw, CrlfData.BlobFilter(blob, "file.lf", GitBlobFilterFlags.NoSystemAttributes));
    }
}
