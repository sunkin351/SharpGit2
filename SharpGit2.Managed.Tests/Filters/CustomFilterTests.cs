using System.Buffers;
using System.Text;

using SharpGit2.Managed.Attributes;
using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Filter;
using SharpGit2.Managed.Tests.Config;

namespace SharpGit2.Managed.Tests.Filters;

/// <summary>
/// The custom filters used by the tests.
/// </summary>
internal static class CustomFilterHelpers
{
    // Priority of the filter driver
    public const int DriverPriority = 200;

    // Flips the bits of each byte: a stand-in for encryption
    public static bool BitflipApply(GitFilterSource source, ReadOnlySpan<byte> from, IBufferWriter<byte> to)
    {
        // Check that the attribute path match works as expected
        Assert.StartsWith("hero", source.Path);

        var destination = to.GetSpan(from.Length);

        for (int i = 0; i < from.Length; i++)
        {
            destination[i] = (byte)(from[i] ^ 0xff);
        }

        to.Advance(from.Length);
        return true;
    }

    // Reverses the data's bytes
    public static bool ReverseApply(GitFilterSource source, ReadOnlySpan<byte> from, IBufferWriter<byte> to)
    {
        // Check that the attribute path match works as expected
        Assert.StartsWith("hero", source.Path);

        var destination = to.GetSpan(from.Length)[..from.Length];

        from.CopyTo(destination);
        destination.Reverse();

        to.Advance(from.Length);
        return true;
    }

    /// <summary>
    /// A filter whose stream is a <see cref="GitFilterBufferedStream"/> running <paramref name="apply"/>.
    /// </summary>
    public sealed class BufferedFilter(string? attributes, Func<GitFilterSource, ReadOnlySpan<byte>, IBufferWriter<byte>, bool> apply) : IGitFilter
    {
        public string? Attributes => attributes;

        public void Initialize()
        {
        }

        public void Dispose()
        {
        }

        public bool ShouldFilter(GitFilterSource source, IReadOnlyDictionary<string, GitAttributeValue> attributes, ref object? context) => true;

        public Stream WriteStream(GitFilterSource source, Stream next, ref object? context) =>
            new GitFilterBufferedStream(source, next, (input, output) => apply(source, input, output));
    }

    public static IGitFilter CreateBitflipFilter() => new BufferedFilter("+bitflip", BitflipApply);

    public static IGitFilter CreateReverseFilter(string attributes) => new BufferedFilter(attributes, ReverseApply);

    // A filter whose stream can't be made
    public sealed class ErroneousFilter(string attributes) : IGitFilter
    {
        public string? Attributes => attributes;

        public void Initialize()
        {
        }

        public void Dispose()
        {
        }

        public bool ShouldFilter(GitFilterSource source, IReadOnlyDictionary<string, GitAttributeValue> attributes, ref object? context) => true;

        public Stream WriteStream(GitFilterSource source, Stream next, ref object? context) =>
            throw new GitFilterException("erroneous filter");
    }
}

/// <summary>
/// Serialized: the filters are registered process-wide, so every test registers and unregisters them.
/// </summary>
[Collection(SearchPathCollection.Name)]
public sealed class CustomFilterTests : SharpGit2RepositoryTestBase
{
    // On checkout (to the workdir) filters run from low to high; on check-in (to the ODB) from high to low
    private const int BitflipFilterPriority = -1;
    private const int ReverseFilterPriority = -2;

    private static readonly string Newline = OperatingSystem.IsWindows() ? "\r\n" : "\n";

    private static readonly string WorkdirData =
        "some simple" + Newline +
        "data" + Newline +
        "that will be" + Newline +
        "trivially" + Newline +
        "scrambled." + Newline;

    // The data above, after the \r\n -> \n conversion, is scrambled (bits flipped) and then reversed byte by byte
    private static readonly byte[] BitflippedAndReversedData =
    [
        0xf5, 0xd1, 0x9b, 0x9a, 0x93, 0x9d, 0x92, 0x9e, 0x8d, 0x9c, 0x8c,
        0xf5, 0x86, 0x93, 0x93, 0x9e, 0x96, 0x89, 0x96, 0x8d, 0x8b, 0xf5,
        0x9a, 0x9d, 0xdf, 0x93, 0x93, 0x96, 0x88, 0xdf, 0x8b, 0x9e, 0x97,
        0x8b, 0xf5, 0x9e, 0x8b, 0x9e, 0x9b, 0xf5, 0x9a, 0x93, 0x8f, 0x92,
        0x96, 0x8c, 0xdf, 0x9a, 0x92, 0x90, 0x8c
    ];

    public CustomFilterTests()
    {
        GitFilterRegistry.Register("bitflip", CustomFilterHelpers.CreateBitflipFilter(), BitflipFilterPriority);
        GitFilterRegistry.Register("reverse", CustomFilterHelpers.CreateReverseFilter("+reverse"), ReverseFilterPriority);

        // Register the reverse filter again, with the standard filter=xyz priority
        GitFilterRegistry.Register("pre-reverse", CustomFilterHelpers.CreateReverseFilter("+prereverse"), CustomFilterHelpers.DriverPriority);

        GitFilterRegistry.Register("erroneous", new CustomFilterHelpers.ErroneousFilter("+erroneous"), CustomFilterHelpers.DriverPriority);

        this.CreateSandbox(nameof(CustomFilterTests), null);
        this.InitSandbox("empty_standard_repo");

        this.WriteFile(
            ".gitattributes",
            "hero* bitflip reverse\n" +
            "herofile text\n" +
            "heroflip -reverse binary\n" +
            "villain erroneous\n" +
            "*.bin binary\n");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        foreach (string name in (string[])["bitflip", "reverse", "pre-reverse", "erroneous"])
        {
            GitFilterRegistry.Unregister(name);
        }
    }

    private GitRepository Repo => this.Repository!;

    private void WriteFile(string name, string contents) => File.WriteAllText(Path.Combine(this.SandboxPath, name), contents);

    private GitFilterList? Load(string path, GitFilterMode mode) => GitFilterList.Load(this.Repo, null, path, mode, GitFilterFlags.Default);

    [Fact]
    public void ToOdb()
    {
        var list = this.Load("herofile", GitFilterMode.ToODB);
        Assert.NotNull(list);

        var output = new ArrayBufferWriter<byte>();
        list.ApplyToBuffer(Encoding.UTF8.GetBytes(WorkdirData), output);

        Assert.Equal(BitflippedAndReversedData, output.WrittenSpan.ToArray());
    }

    [Fact]
    public void ToWorkdir()
    {
        var list = this.Load("herofile", GitFilterMode.ToWorktree);
        Assert.NotNull(list);

        var output = new ArrayBufferWriter<byte>();
        list.ApplyToBuffer(BitflippedAndReversedData, output);

        Assert.Equal(WorkdirData, Encoding.UTF8.GetString(output.WrittenSpan));
    }

    [Fact]
    public void CanRegisterACustomFilterInTheRepository()
    {
        // expect: bitflip, reverse, crlf
        Assert.Equal(3, this.Load("herofile", GitFilterMode.ToWorktree)?.Count ?? 0);

        // Expected: bitflip, reverse; possibly crlf, depending on the global config
        Assert.InRange(this.Load("herocorp", GitFilterMode.ToWorktree)?.Count ?? 0, 2, 3);

        // expect: bitflip, reverse
        Assert.Equal(2, this.Load("hero.bin", GitFilterMode.ToWorktree)?.Count ?? 0);

        // expect: bitflip (because of -reverse)
        Assert.Equal(1, this.Load("heroflip", GitFilterMode.ToWorktree)?.Count ?? 0);

        // expect: none
        Assert.Equal(0, this.Load("doesntapplytome.bin", GitFilterMode.ToWorktree)?.Count ?? 0);
    }

    [Fact]
    public void OrderDependency()
    {
        // When ident and reverse are used together, a reversed "$Id$" string doesn't trigger ident correctly.
        // On checkout the filters run in the order CRLF, ident, reverse, so ident expansion works. On check-in the
        // content is reversed, then goes through ident and CRLF.
        this.WriteFile(".gitattributes", "hero.*.rev-ident text ident prereverse eol=lf\n");
        this.WriteFile("hero.1.rev-ident", "This is a test\n$Id$\nHave fun!\n");
        this.WriteFile("hero.2.rev-ident", "Another test\n$dI$\nCrazy!\n");

        var index = this.Repo.Index;
        index.AddByPath("hero.1.rev-ident");
        index.AddByPath("hero.2.rev-ident");

        // Commits the current index with the given message
        var tree = index.WriteTree();
        var signature = new GitSignature("Test", "test@example.com", DateTimeOffset.FromUnixTimeSeconds(1700000000));
        this.Repo.CreateCommitInternal(Constants.GitHeadFile, signature, signature, "Filter chains\n", null, in tree, [], true);

        Assert.True(index.TryGetByPath("hero.1.rev-ident", 0, out var entry));
        var blob = this.Repo.Objects.LookupBlob(entry.Id);
        Assert.Equal("\n!nuf evaH\n$dI$\ntset a si sihT", CrlfData.Raw(blob));

        // No expansion: the id was reversed at check-in, and at ident time the reverse isn't applied yet
        Assert.Equal("This is a test\n$Id$\nHave fun!\n", CrlfData.BlobFilter(blob, "hero.1.rev-ident"));

        Assert.True(index.TryGetByPath("hero.2.rev-ident", 0, out entry));
        blob = this.Repo.Objects.LookupBlob(entry.Id);
        Assert.Equal("\n!yzarC\n$Id$\ntset rehtonA", CrlfData.Raw(blob));

        // Expansion: the reverse was applied at check-in, and at ident time the reverse isn't applied yet
        Assert.Equal(
            "Another test\n$ 59001fe193103b1016b27027c0c827d036fd0ac8 :dI$\nCrazy!\n",
            CrlfData.BlobFilter(blob, "hero.2.rev-ident"));
        Assert.Equal("8ca0df630d728c0c72072b6101b301391ef10095", blob.Oid.ToString());
    }

    [Fact]
    public void FilterRegistryFailureCases()
    {
        Assert.Throws<GitFilterExistsException>(() => GitFilterRegistry.Register("bitflip", new CustomFilterHelpers.ErroneousFilter(""), 0));

        Assert.ThrowsAny<Exception>(() => GitFilterRegistry.Unregister("crlf"));
        Assert.ThrowsAny<Exception>(() => GitFilterRegistry.Unregister("ident"));
        Assert.Throws<GitFilterNotFoundException>(() => GitFilterRegistry.Unregister("not-a-filter"));
    }

    [Fact]
    public void ErroneousFilterFails()
    {
        var list = this.Load("villain", GitFilterMode.ToWorktree);
        Assert.NotNull(list);

        Assert.ThrowsAny<Exception>(() => list.ApplyToBuffer(Encoding.UTF8.GetBytes(WorkdirData), new ArrayBufferWriter<byte>()));
    }
}

/// <summary>
/// A filter registered for <c>filter=*</c> sees the driver name.
/// Serialized: the filter is registered process-wide.
/// </summary>
[Collection(SearchPathCollection.Name)]
public sealed class WildcardFilterTests : SharpGit2RepositoryTestBase
{
    private static readonly byte[] Input = [.. Enumerable.Range(0, 32).Select(i => (byte)i)];
    private static readonly byte[] Reversed = [.. Input.Reverse()];
    private static readonly byte[] Flipped = [.. Input.Select(b => (byte)(b ^ 0xff))];

    private sealed class WildcardFilter : IGitFilter
    {
        public string? Attributes => "filter=*";

        public void Initialize()
        {
        }

        public void Dispose()
        {
        }

        public bool ShouldFilter(GitFilterSource source, IReadOnlyDictionary<string, GitAttributeValue> attributes, ref object? context)
        {
            if (attributes["filter"].String is "wcflip" or "wcreverse")
            {
                context = attributes["filter"].String;
                return true;
            }

            return false;
        }

        public Stream WriteStream(GitFilterSource source, Stream next, ref object? context)
        {
            string? filterName = (string?)context;

            return new GitFilterBufferedStream(source, next, (input, output) => filterName switch
            {
                "wcflip" => CustomFilterHelpers.BitflipApply(source, input, output),
                "wcreverse" => CustomFilterHelpers.ReverseApply(source, input, output),
                _ => throw new InvalidOperationException("Unexpected attribute")
            });
        }
    }

    public WildcardFilterTests()
    {
        GitFilterRegistry.Register("wildcard", new WildcardFilter(), CustomFilterHelpers.DriverPriority);

        this.CreateSandbox(nameof(WildcardFilterTests), null);
        this.InitSandbox("empty_standard_repo");

        File.WriteAllText(
            Path.Combine(this.SandboxPath, ".gitattributes"),
            "* binary\n" +
            "hero-flip-* filter=wcflip\n" +
            "hero-reverse-* filter=wcreverse\n" +
            "none-* filter=unregistered\n");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        GitFilterRegistry.Unregister("wildcard");
    }

    private byte[] ApplyToOdb(string path)
    {
        var output = new ArrayBufferWriter<byte>();
        var list = GitFilterList.Load(this.Repository!, null, path, GitFilterMode.ToODB, GitFilterFlags.Default);

        if (list != null)
        {
            list.ApplyToBuffer(Input, output);
        }
        else
        {
            output.Write(Input);
        }

        return output.WrittenSpan.ToArray();
    }

    [Fact]
    public void Reverse() => Assert.Equal(Reversed, this.ApplyToOdb("hero-reverse-foo"));

    [Fact]
    public void Flip() => Assert.Equal(Flipped, this.ApplyToOdb("hero-flip-foo"));

    [Fact]
    public void None() => Assert.Equal(Input, this.ApplyToOdb("none-foo"));
}

/// <summary>
/// A streaming filter that "compresses" every 10 KiB chunk to one byte on the way into the object database,
/// and back out on checkout. Serialized: the filter is registered process-wide.
/// </summary>
[Collection(SearchPathCollection.Name)]
public sealed class StreamFilterTests : SharpGit2RepositoryTestBase
{
    private const int ChunkSize = 10240;

    // State of the compression stream
    private sealed class CompressStream(Stream next, GitFilterMode mode) : GitWriteStream
    {
        private byte current;
        private int currentChunk;

        public override void Flush()
        {
        }

        public override void Write(byte[] buffer, int offset, int count) => this.Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (mode == GitFilterMode.ToODB)
            {
                this.WriteDeflated(buffer);
            }
            else
            {
                this.WriteInflated(buffer);
            }
        }

        private void WriteDeflated(ReadOnlySpan<byte> buffer)
        {
            while (!buffer.IsEmpty)
            {
                if (this.currentChunk == 0)
                {
                    this.current = buffer[0];
                }

                int chunkSize = Math.Min(ChunkSize - this.currentChunk, buffer.Length);

                this.currentChunk += chunkSize;
                buffer = buffer[chunkSize..];

                if (this.currentChunk == ChunkSize)
                {
                    next.Write([this.current]);
                    this.currentChunk = 0;
                }
            }
        }

        private void WriteInflated(ReadOnlySpan<byte> buffer)
        {
            var inflated = new byte[ChunkSize];

            foreach (byte b in buffer)
            {
                inflated.AsSpan().Fill(b);
                next.Write(inflated);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !this._disposed)
            {
                this._disposed = true;

                Assert.Equal(0, this.currentChunk);
                next.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    private sealed class CompressFilter : IGitFilter
    {
        public string? Attributes => "+compress";

        public void Initialize()
        {
        }

        public void Dispose()
        {
        }

        public bool ShouldFilter(GitFilterSource source, IReadOnlyDictionary<string, GitAttributeValue> attributes, ref object? context) => true;

        public Stream WriteStream(GitFilterSource source, Stream next, ref object? context) => new CompressStream(next, source.Mode);
    }

    public StreamFilterTests()
    {
        GitFilterRegistry.Register("compress", new CompressFilter(), 50);

        this.CreateSandbox(nameof(StreamFilterTests), null);
        this.InitSandbox("empty_standard_repo");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        GitFilterRegistry.Unregister("compress");
    }

    // writefile
    private void WriteFile(string filename, int chunkCount)
    {
        using var file = new FileStream(Path.Combine(this.SandboxPath, filename), FileMode.Create, FileAccess.Write);
        var buffer = new byte[ChunkSize];

        for (int i = 0; i < chunkCount; i++)
        {
            buffer.AsSpan().Fill((byte)(i % 256));
            file.Write(buffer);
        }
    }

    private void TestStream(int chunkCount)
    {
        File.WriteAllText(Path.Combine(this.SandboxPath, ".gitattributes"), "* compress\n");

        // write a file to disk
        this.WriteFile("streamed_file", chunkCount);

        // place it in the index
        var index = this.Repository!.Index;
        index.AddByPath("streamed_file");
        index.Write();

        // ensure it was appropriately compressed
        Assert.True(index.TryGetByPath("streamed_file", 0, out var entry));
        Assert.Equal(chunkCount, this.Repository.Objects.LookupBlob(entry.Id).RawSize);

        // check the file back out
        string path = Path.Combine(this.SandboxPath, "streamed_file");
        File.Delete(path);
        this.Repository.CheckoutIndex(index, new GitCheckoutOptions { Strategy = GitCheckoutStrategy.Force });

        // ensure it was decompressed
        Assert.Equal((long)chunkCount * ChunkSize, new FileInfo(path).Length);
    }

    // Writes a 50 KB file through the "compression" stream
    [Fact]
    public void SmallFile() => this.TestStream(5);

    // Optionally writes a 500 MB file through the compression stream
    [Fact]
    public void BigFile()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GITTEST_INVASIVE_FS_SIZE")))
        {
            Assert.Skip("GITTEST_INVASIVE_FS_SIZE is not set");
        }

        this.TestStream(51200);
    }
}
