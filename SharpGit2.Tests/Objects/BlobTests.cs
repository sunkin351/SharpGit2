using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.Filter;

namespace SharpGit2.Managed.Tests.Objects;

/// <summary>
/// Writing blobs from files in the working directory and elsewhere.
/// </summary>
public class BlobWriteTests : SharpGit2RepositoryTestBase
{
    [Fact]
    public void CanCreateABlobFromAFileInTheWorkingDirectory()
    {
        this.InitSandbox(nameof(BlobWriteTests), null, "empty_standard_repo");

        File.WriteAllText(Path.Combine(this.SandboxPath, "test.txt"), "1..2...3... Can you hear me?\n");

        var id = this.Repository!.CreateBlobFromWorkdir("test.txt");

        Assert.Equal("da5e4f20c91c81b44a7e298f3d3fb3fe2f178e32", id.ToString());
    }

    [Fact]
    public void CanCreateABlobFromAnAbsolutePathOutsideTheWorkingDirectory()
    {
        this.InitSandbox(nameof(BlobWriteTests), null, "empty_standard_repo");

        this.AssertBlobCreationFromDisk();
    }

    [Fact]
    public void CanCreateABlobInABareRepoFromAnAbsolutePath()
    {
        this.InitSandbox(nameof(BlobWriteTests), null, "testrepo.git");

        this.AssertBlobCreationFromDisk();
    }

    private void AssertBlobCreationFromDisk()
    {
        // ELSEWHERE, next to the repository
        string elsewhere = Path.Combine(Path.GetDirectoryName(this.SandboxPath)!, "elsewhere");
        Directory.CreateDirectory(elsewhere);

        string file = Path.Combine(elsewhere, "test.txt");
        File.WriteAllText(file, "1..2...3... Can you hear me?\n");

        var id = this.Repository!.CreateBlobFromDisk(file);

        Assert.Equal("da5e4f20c91c81b44a7e298f3d3fb3fe2f178e32", id.ToString());
    }

    [Fact]
    public void CreateBlobFromDiskInTheWorkingDirectoryUsesTheFilters()
    {
        this.InitSandbox(nameof(BlobWriteTests), null, "empty_standard_repo");

        File.WriteAllText(Path.Combine(this.SandboxPath, ".gitattributes"), "*.txt text\n");

        string file = Path.Combine(this.SandboxPath, "crlf.txt");
        File.WriteAllText(file, "a\r\nb\r\n");

        // Same as the workdir variant, which converts CRLF to LF
        Assert.Equal(this.Repository!.CreateBlobFromWorkdir("crlf.txt"), this.Repository.CreateBlobFromDisk(file));
        Assert.Equal(this.Repository.CreateBlob("a\nb\n"u8), this.Repository.CreateBlobFromDisk(file));
    }
}

/// <summary>
/// Writing blobs through <see cref="GitRepository.CreateBlobFromStream(string?)"/>.
/// </summary>
public class BlobFromStreamTests : SharpGit2RepositoryTestBase
{
    private static readonly byte[] TextualContent = "libgit2\n\r\n"u8.ToArray();

    public BlobFromStreamTests()
    {
        this.InitSandbox(nameof(BlobFromStreamTests), null, "testrepo.git");
    }

    [Fact]
    public void MultipleWrite()
    {
        var expected = GitObjectID.Parse("321cbdf08803c744082332332838df6bd160f8f9", GitObjectIDType.SHA1);

        Assert.False(this.Repository!.Objects.TryLookup(in expected, out _));

        using var stream = this.Repository.CreateBlobFromStream();

        for (int i = 0; i < 6; i++)
        {
            stream.Write(TextualContent);
        }

        Assert.Equal(expected, stream.Commit());

        Assert.IsType<GitBlob>(this.Repository.Objects.Lookup(in expected));
    }

    private void AssertNamedChunkedBlob(string expectedSha, string fakeName)
    {
        using var stream = this.Repository!.CreateBlobFromStream(fakeName);

        for (int i = 0; i < 6; i++)
        {
            stream.Write(TextualContent);
        }

        Assert.Equal(expectedSha, stream.Commit().ToString());
    }

    [Fact]
    public void CreatingABlobFromChunksHonorsTheAttributes()
    {
        string attributes = Path.Combine(this.Repository!.RepositoryPath!, "info", "attributes");
        Directory.CreateDirectory(Path.GetDirectoryName(attributes)!);
        File.WriteAllText(attributes, "* text=auto\n*.txt text\n*.data binary\n");

        this.AssertNamedChunkedBlob("321cbdf08803c744082332332838df6bd160f8f9", "dummy.data");
        this.AssertNamedChunkedBlob("e9671e138a780833cb689753570fd10a55be84fb", "dummy.txt");
        this.AssertNamedChunkedBlob("e9671e138a780833cb689753570fd10a55be84fb", "dummy.dunno");
    }

    [Fact]
    public void DisposingWithoutCommitDiscardsTheTemporaryFile()
    {
        string objects = this.Repository!.GetItemPath(GitRepositoryItemType.Objects);

        using (var stream = this.Repository.CreateBlobFromStream())
        {
            stream.Write(TextualContent);

            Assert.Single(Directory.EnumerateFiles(objects, "streamed*"));
        }

        Assert.Empty(Directory.EnumerateFiles(objects, "streamed*"));
    }

    [Fact]
    public void CreateBlobFromAStream()
    {
        using var content = new MemoryStream();

        for (int i = 0; i < 6; i++)
        {
            content.Write(TextualContent);
        }

        content.Position = 0;

        Assert.Equal("321cbdf08803c744082332332838df6bd160f8f9", this.Repository!.CreateBlobFromStream(content).ToString());
        Assert.Empty(Directory.EnumerateFiles(this.Repository.GetItemPath(GitRepositoryItemType.Objects), "streamed*"));
    }
}

/// <summary>
/// Blob filters: initializing, unfiltered blobs, text statistics, and writing filtered blobs to the object database.
/// </summary>
public class BlobFilterTests : SharpGit2RepositoryTestBase
{
    private static readonly byte[][] CrlfRaw =
    [
        ""u8.ToArray(),
        "foo\nbar\n"u8.ToArray(),
        "foo\rbar\r"u8.ToArray(),
        "foo\r\nbar\r\n"u8.ToArray(),
        "foo\nbar\rboth\r\nreversed\n\ragain\nproblems\r"u8.ToArray(),
        [.. "123\n\0\u0001\u0002\u0003\u0004abc"u8, 0xAD, 0xAC, 0xAB, (byte)'\r', (byte)'\n'],
        [0xEF, 0xBB, 0xBF, .. "This is UTF-8\n"u8],
        [0xEF, 0xBB, 0xBF, 0xE3, 0x81, 0xBB, 0xE3, 0x81, 0x92, 0xE3, 0x81, 0xBB, 0xE3, 0x81, 0x92, (byte)'\r', (byte)'\n',
            0xE3, 0x81, 0xBB, 0xE3, 0x81, 0x92, 0xE3, 0x81, 0xBB, 0xE3, 0x81, 0x92, (byte)'\r', (byte)'\n'],
        [0xFE, 0xFF, 0x00, (byte)'T', 0x00, (byte)'h', 0x00, (byte)'i', 0x00, (byte)'s', 0x00, (byte)'!'],
    ];

    private static readonly byte[][] CrlfFiltered =
    [
        ""u8.ToArray(),
        "foo\nbar\n"u8.ToArray(),
        "foo\rbar\r"u8.ToArray(),
        "foo\nbar\n"u8.ToArray(),
        "foo\nbar\rboth\nreversed\n\ragain\nproblems\r"u8.ToArray(),
        [.. "123\n\0\u0001\u0002\u0003\u0004abc"u8, 0xAD, 0xAC, 0xAB, (byte)'\n'],
        [0xEF, 0xBB, 0xBF, .. "This is UTF-8\n"u8],
        [0xEF, 0xBB, 0xBF, 0xE3, 0x81, 0xBB, 0xE3, 0x81, 0x92, 0xE3, 0x81, 0xBB, 0xE3, 0x81, 0x92, (byte)'\n',
            0xE3, 0x81, 0xBB, 0xE3, 0x81, 0x92, 0xE3, 0x81, 0xBB, 0xE3, 0x81, 0x92, (byte)'\n'],
        [0xFE, 0xFF, 0x00, (byte)'T', 0x00, (byte)'h', 0x00, (byte)'i', 0x00, (byte)'s', 0x00, (byte)'!'],
    ];

    // Field order of the text statistics: bom, nul, cr, lf, crlf, printable, nonprintable
    private static readonly (Utilities.ByteOrderMark Bom, int Nul, int CR, int LF, int CRLF, int Printable, int Nonprintable)[] CrlfFilteredStats =
    [
        (Utilities.ByteOrderMark.None, 0, 0, 0, 0, 0, 0),
        (Utilities.ByteOrderMark.None, 0, 0, 2, 0, 6, 0),
        (Utilities.ByteOrderMark.None, 0, 2, 0, 0, 6, 0),
        (Utilities.ByteOrderMark.None, 0, 2, 2, 2, 6, 0),
        (Utilities.ByteOrderMark.None, 0, 4, 4, 1, 31, 0),
        (Utilities.ByteOrderMark.None, 1, 1, 2, 1, 9, 5),
        (Utilities.ByteOrderMark.Utf8, 0, 0, 1, 0, 16, 0),
        (Utilities.ByteOrderMark.Utf8, 0, 2, 2, 2, 27, 0),
        (Utilities.ByteOrderMark.Utf16BigEndian, 5, 0, 0, 0, 7, 5),
    ];

    private readonly GitObjectID[] crlfIds = new GitObjectID[CrlfRaw.Length];

    public BlobFilterTests()
    {
        this.InitSandbox(nameof(BlobFilterTests), null, "empty_standard_repo");

        for (int i = 0; i < CrlfRaw.Length; i++)
        {
            this.crlfIds[i] = this.Repository!.CreateBlob(CrlfRaw[i]);
        }
    }

    private static byte[] Content(GitBlob blob)
    {
        Assert.True(blob.TryGetSpan(out var span));
        return span.ToArray();
    }

    [Fact]
    public void Unfiltered()
    {
        for (int i = 0; i < CrlfRaw.Length; i++)
        {
            var blob = this.Repository!.Objects.LookupBlob(in this.crlfIds[i]);

            Assert.Equal(CrlfRaw[i].Length, blob.RawSize);
            Assert.Equal(CrlfRaw[i], Content(blob));
        }
    }

    [Fact]
    public void Stats()
    {
        for (int i = 0; i < CrlfRaw.Length; i++)
        {
            var blob = this.Repository!.Objects.LookupBlob(in this.crlfIds[i]);

            Utilities.GatherTextStats(Content(blob), false, out var stats);

            var expected = CrlfFilteredStats[i];
            Assert.Equal(
                new Utilities.TextStats(expected.Bom, expected.Printable, expected.Nul, expected.Nonprintable, expected.LF, expected.CR, expected.CRLF),
                stats);
        }
    }

    [Fact]
    public void ToOdb()
    {
        var repo = this.Repository!;

        File.AppendAllText(Path.Combine(this.SandboxPath, ".gitattributes"), "*.txt text\n");

        var filters = GitFilterList.Load(repo, null, "filename.txt", GitFilterMode.ToODB, GitFilterFlags.Default);
        Assert.NotNull(filters);

        for (int i = 0; i < CrlfRaw.Length; i++)
        {
            var blob = repo.Objects.LookupBlob(in this.crlfIds[i]);

            // Twice, into a buffer that was used already and into a new one
            using var output = new ArrayPoolBufferWriter<byte>();
            filters.ApplyToBlob(blob, output);
            Assert.Equal(CrlfFiltered[i], output.WrittenSpan.ToArray());

            output.Clear();
            filters.ApplyToBlob(blob, output);
            Assert.Equal(CrlfFiltered[i], output.WrittenSpan.ToArray());

            using var zeroed = new ArrayPoolBufferWriter<byte>();
            filters.ApplyToBlob(blob, zeroed);
            Assert.Equal(CrlfFiltered[i], zeroed.WrittenSpan.ToArray());
        }
    }
}
