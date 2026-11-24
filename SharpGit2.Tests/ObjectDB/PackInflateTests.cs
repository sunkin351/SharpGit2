using System.Buffers;
using System.IO.Compression;
using System.Text;

using SharpGit2.Managed.ObjectDB.Backends.Pack;

namespace SharpGit2.Managed.Tests.ObjectDB;

/// <summary>
/// Reading an object must inflate exactly the size its header states, from a zlib stream which ends properly.
/// That goes for objects, the deltas which make up an object, and the bases of those deltas, whether the object is
/// unpacked whole or read as a stream. Each test builds a pack whose entries are written by hand.
/// </summary>
/// <remarks>Every test runs both ways: <c>streaming</c> reads the object through <see cref="GitPackFile.TryOpenObjectStream"/>.</remarks>
public sealed class PackInflateTests : SharpGit2BasicTests, IDisposable
{
    private const byte BaseLabel = 0x11, DeltaLabel = 0x22;

    private readonly string directory = Directory.CreateTempSubdirectory("SharpGit2-PackInflate-").FullName;
    private readonly List<GitPackFile> packs = [];

    private static byte[] SampleData { get; } = Encoding.UTF8.GetBytes(
        string.Concat(Enumerable.Range(0, 200).Select(i => $"line {i} of some compressible text\n")));

    // Incompressible, so that a delta's compressed data is longer than the checksum which tests at the end of a pack stand it in for
    private static byte[] InsertData { get; } = MakeInsertData();

    private static byte[] MakeInsertData()
    {
        byte[] data = new byte[100];
        new Random(3).NextBytes(data);
        return data;
    }

    // Only copies from the start of the base, so the rest of the base isn't needed to make the result
    private static byte[] HeadDelta { get; } = TestDelta.Build(
        SampleData.Length,
        100 + InsertData.Length,
        TestDelta.Copy(0, 100),
        TestDelta.Insert(InsertData));

    private static byte[] HeadDeltaResult { get; } = [.. SampleData.AsSpan(0, 100), .. InsertData];

    public void Dispose()
    {
        foreach (var pack in this.packs)
        {
            pack.Free(false);
        }

        try
        {
            Directory.Delete(this.directory, true);
        }
        catch (DirectoryNotFoundException)
        {
        }
    }

    private GitPackFile Save(TestPackBuilder builder, bool appendTrailer = true)
    {
        string index = builder.Save(this.directory, $"pack-{this.packs.Count}", appendTrailer);

        var pack = new GitPackFile(index, GitObjectIDType.SHA1);
        this.packs.Add(pack);

        return pack;
    }

    private static byte[] Read(GitPackFile pack, long offset, bool streaming)
    {
        if (!streaming)
        {
            var writer = new ArrayBufferWriter<byte>();

            Assert.Equal(GitObjectType.Blob, pack.Unpack(offset, writer));

            return writer.WrittenSpan.ToArray();
        }

        Assert.True(pack.TryOpenObjectStream(offset, out var type, out long size, out var stream));

        using (stream)
        {
            using var result = new MemoryStream();
            stream.CopyTo(result);

            Assert.Equal(GitObjectType.Blob, type);
            Assert.Equal(size, result.Length);

            return result.ToArray();
        }
    }

    private static void AssertRejected(GitPackFile pack, long offset, bool streaming, string messagePart)
    {
        var exception = Assert.Throws<GitObjectDatabaseException>(() => Read(pack, offset, streaming));
        Assert.Contains(messagePart, exception.Message);
    }

    private static byte[] Corrupt(byte[] compressed)
    {
        byte[] copy = (byte[])compressed.Clone();
        copy[^1] ^= 1; // The last byte of the checksum
        return copy;
    }

    // ---- objects ----

    [Theory(DisplayName = "A blob is read")]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadsBlob(bool streaming)
    {
        var builder = new TestPackBuilder();
        long offset = builder.AddBlob(BaseLabel, SampleData);

        Assert.Equal(SampleData, Read(this.Save(builder), offset, streaming));
    }

    [Theory(DisplayName = "An empty blob is read")]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadsEmptyBlob(bool streaming)
    {
        var builder = new TestPackBuilder();
        long offset = builder.AddBlob(BaseLabel, []);

        Assert.Empty(Read(this.Save(builder), offset, streaming));
    }

    [Theory(DisplayName = "A blob larger than a single step of output is read")]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadsLargeBlob(bool streaming)
    {
        var random = new Random(1234);
        byte[] data = new byte[300_000];
        random.NextBytes(data.AsSpan(0, data.Length / 2)); // Half of it incompressible, so the compressed data is large too

        var builder = new TestPackBuilder();
        long offset = builder.AddBlob(BaseLabel, data);

        Assert.Equal(data, Read(this.Save(builder), offset, streaming));
    }

    [Theory(DisplayName = "A blob whose zlib stream ends at the very end of the pack is read")]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadsBlobAtEndOfPack(bool streaming)
    {
        var builder = new TestPackBuilder();
        long offset = builder.AddBlob(BaseLabel, SampleData);

        Assert.Equal(SampleData, Read(this.Save(builder, appendTrailer: false), offset, streaming));
    }

    [Theory(DisplayName = "A zlib stream which is missing (part of) its checksum is rejected")]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(4, false)] // The entire checksum. ZLibStream accepted this, as all of the data is there.
    [InlineData(4, true)]
    public void RejectsMissingChecksum(int bytesMissing, bool streaming)
    {
        var builder = new TestPackBuilder();
        long offset = builder.AddCompressedBlob(BaseLabel, SampleData.Length, TestPackBuilder.Deflate(SampleData)[..^bytesMissing]);

        AssertRejected(this.Save(builder, appendTrailer: false), offset, streaming, "ends prematurely");
    }

    [Theory(DisplayName = "A zlib stream whose checksum is wrong is rejected")]
    [InlineData(false)]
    [InlineData(true)]
    public void RejectsWrongChecksum(bool streaming)
    {
        var builder = new TestPackBuilder();
        long offset = builder.AddCompressedBlob(BaseLabel, SampleData.Length, Corrupt(TestPackBuilder.Deflate(SampleData)));

        AssertRejected(this.Save(builder), offset, streaming, "corrupt");
    }

    [Theory(DisplayName = "Data which isn't a zlib stream is rejected")]
    [InlineData(false)]
    [InlineData(true)]
    public void RejectsRawDeflate(bool streaming)
    {
        using var output = new MemoryStream();
        using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, true))
        {
            deflate.Write(SampleData);
        }

        var builder = new TestPackBuilder();
        long offset = builder.AddCompressedBlob(BaseLabel, SampleData.Length, output.ToArray());

        AssertRejected(this.Save(builder), offset, streaming, "corrupt");
    }

    [Theory(DisplayName = "Data which doesn't inflate to the size the header states is rejected")]
    [InlineData(-1, false)]
    [InlineData(-1, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    public void RejectsSizeMismatch(int sizeDifference, bool streaming)
    {
        var builder = new TestPackBuilder();
        long offset = builder.AddBlob(BaseLabel, SampleData, SampleData.Length + sizeDifference);

        AssertRejected(this.Save(builder), offset, streaming, "size does not match");
    }

    [Theory(DisplayName = "An empty blob whose data isn't empty is rejected")]
    [InlineData(false)]
    [InlineData(true)]
    public void RejectsDataForEmptyBlob(bool streaming)
    {
        var builder = new TestPackBuilder();
        long offset = builder.AddBlob(BaseLabel, "x"u8, 0);

        AssertRejected(this.Save(builder), offset, streaming, "size does not match");
    }

    // ---- deltas ----

    [Theory(DisplayName = "A delta is read")]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadsDelta(bool streaming)
    {
        var builder = new TestPackBuilder();
        long baseOffset = builder.AddBlob(BaseLabel, SampleData);
        long offset = builder.AddOffsetDelta(DeltaLabel, baseOffset, HeadDelta);

        Assert.Equal(HeadDeltaResult, Read(this.Save(builder), offset, streaming));
    }

    [Theory(DisplayName = "A delta whose zlib stream ends at the very end of the pack is read")]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadsDeltaAtEndOfPack(bool streaming)
    {
        var builder = new TestPackBuilder();
        long baseOffset = builder.AddBlob(BaseLabel, SampleData);
        long offset = builder.AddOffsetDelta(DeltaLabel, baseOffset, HeadDelta);

        Assert.Equal(HeadDeltaResult, Read(this.Save(builder, appendTrailer: false), offset, streaming));
    }

    [Theory(DisplayName = "A delta which is missing (part of) its checksum is rejected")]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public void RejectsDeltaMissingChecksum(int bytesMissing, bool streaming)
    {
        var builder = new TestPackBuilder();
        long baseOffset = builder.AddBlob(BaseLabel, SampleData);
        long offset = builder.AddCompressedOffsetDelta(DeltaLabel, baseOffset, HeadDelta.Length, TestPackBuilder.Deflate(HeadDelta)[..^bytesMissing]);

        AssertRejected(this.Save(builder, appendTrailer: false), offset, streaming, "ends prematurely");
    }

    [Theory(DisplayName = "A delta whose checksum is wrong is rejected")]
    [InlineData(false)]
    [InlineData(true)]
    public void RejectsDeltaWrongChecksum(bool streaming)
    {
        var builder = new TestPackBuilder();
        long baseOffset = builder.AddBlob(BaseLabel, SampleData);
        long offset = builder.AddCompressedOffsetDelta(DeltaLabel, baseOffset, HeadDelta.Length, Corrupt(TestPackBuilder.Deflate(HeadDelta)));

        AssertRejected(this.Save(builder), offset, streaming, "corrupt");
    }

    [Theory(DisplayName = "A delta which doesn't inflate to the size its header states is rejected")]
    [InlineData(-1, false)]
    [InlineData(-1, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    public void RejectsDeltaSizeMismatch(int sizeDifference, bool streaming)
    {
        var builder = new TestPackBuilder();
        long baseOffset = builder.AddBlob(BaseLabel, SampleData);
        long offset = builder.AddCompressedOffsetDelta(DeltaLabel, baseOffset, HeadDelta.Length + sizeDifference, TestPackBuilder.Deflate(HeadDelta));

        AssertRejected(this.Save(builder), offset, streaming, "size does not match");
    }

    [Theory(DisplayName = "A base whose checksum is wrong is rejected, even if the delta only copies the start of it")]
    [InlineData(false)]
    [InlineData(true)]
    public void RejectsBaseWrongChecksum(bool streaming)
    {
        var builder = new TestPackBuilder();
        long baseOffset = builder.AddCompressedBlob(BaseLabel, SampleData.Length, Corrupt(TestPackBuilder.Deflate(SampleData)));
        long offset = builder.AddOffsetDelta(DeltaLabel, baseOffset, HeadDelta);

        AssertRejected(this.Save(builder), offset, streaming, "corrupt");
    }

    [Theory(DisplayName = "A base which doesn't inflate to the size its header states is rejected, even if the delta only copies the start of it")]
    [InlineData(false)]
    [InlineData(true)]
    public void RejectsBaseSizeMismatch(bool streaming)
    {
        // The delta checks that the base's header states the size it expects, so the data is what is too long
        byte[] longer = [.. SampleData, (byte)'!'];

        var builder = new TestPackBuilder();
        long baseOffset = builder.AddCompressedBlob(BaseLabel, SampleData.Length, TestPackBuilder.Deflate(longer));
        long offset = builder.AddOffsetDelta(DeltaLabel, baseOffset, HeadDelta);

        AssertRejected(this.Save(builder), offset, streaming, "size does not match");
    }
}
