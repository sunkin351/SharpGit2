using System.Buffers;
using System.Globalization;
using System.IO.Compression;
using System.IO.MemoryMappedFiles;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

namespace SharpGit2.Managed.Tests;

/*
 * These tests are meant to test my understanding of how certain .NET API's work, as well as OS level operations.
 */
public class SanityTests
{
    private const string mmfName = "./memory-mapping-test-file";

    /// <summary>
    /// This test asserts that DeflateStream will end the stream if it encounters "garbage data"
    /// after the valid compressed data we're desiring to read.
    /// </summary>
    [Fact]
    public void CompressionSanityChecks()
    {
        // Setup
        var stream0 = new MemoryStream(2048);
        var stream1 = new MemoryStream(2048);

        using (var writer = new StreamWriter(stream0, leaveOpen: true))
        {
            writer.Write("""
                using System.IO.Compression;
                using System.IO.MemoryMappedFiles;
                using System.Runtime.InteropServices;
                """);
        }

        using (var compressor = new DeflateStream(stream1, CompressionMode.Compress, true))
        {
            stream0.Position = 0;
            stream0.CopyTo(compressor);
        }

        long endPosition = stream1.Position;
        stream1.Write([5, 4, 3, 2]); // Random garbage data on the end

        // Actual test
        stream1.Position = 0;
        using (var compressor = new DeflateStream(stream1, CompressionMode.Decompress, true))
        {
            byte[] array = new byte[(int)stream0.Length];

            compressor.ReadExactly(array);

            InlineArray4<byte> tmp = default;
            Assert.Equal(0, compressor.Read(tmp)); // Assert that the stream has ended (the ending garbage data ignored)

            byte[] array2 = new byte[array.Length];
            stream0.Position = 0;
            stream0.ReadExactly(array2);

            Assert.Equal(array2, array); // Assert that the data has not changed

            // Up to .NET 10 the base stream was left wherever reading ahead had taken it, past the end of the compressed data.
            // Since .NET 11 a seekable base stream is moved back to just after the compressed data once it has ended.
            Assert.Equal(endPosition, stream1.Position);
        }
    }

    private static byte[] ZLibDecode(ZLibDecoder decoder, ReadOnlySpan<byte> source, int destinationSize, out OperationStatus status, out int consumed)
    {
        byte[] destination = new byte[destinationSize];
        status = decoder.Decompress(source, destination, out consumed, out int written);
        return destination[..written];
    }

    /// <summary>
    /// ZLibDecoder only reports a stream as done once its checksum has been read and checked, and it doesn't consume
    /// anything which follows the stream. Unlike <see cref="ZLibStream"/>, it tells apart a stream which has ended from one which was cut off.
    /// </summary>
    [Fact]
    public void ZLibDecoderFindsTheEndOfTheStream()
    {
        byte[] compressed = ZLibCompress(ZLibSampleData);
        using var decoder = new ZLibDecoder();

        byte[] result = ZLibDecode(decoder, [.. compressed, 5, 4, 3, 2], ZLibSampleData.Length + 1, out var status, out int consumed);

        Assert.Equal(OperationStatus.Done, status);
        Assert.Equal(compressed.Length, consumed); // The bytes after the stream are left alone
        Assert.Equal(ZLibSampleData, result);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)] // The entire checksum
    public void ZLibDecoderNeedsTheChecksum(int bytesMissing)
    {
        byte[] compressed = ZLibCompress(ZLibSampleData);
        using var decoder = new ZLibDecoder();

        byte[] result = ZLibDecode(decoder, compressed[..^bytesMissing], ZLibSampleData.Length + 1, out var status, out int consumed);

        Assert.Equal(OperationStatus.NeedMoreData, status);
        Assert.Equal(compressed.Length - bytesMissing, consumed); // Wanting more, it takes everything it is given
        Assert.Equal(ZLibSampleData, result);

        // The rest of the stream can be given in a later call
        ZLibDecode(decoder, compressed.AsSpan(^bytesMissing), 1, out status, out consumed);

        Assert.Equal(OperationStatus.Done, status);
        Assert.Equal(bytesMissing, consumed);
    }

    [Fact]
    public void ZLibDecoderChecksTheChecksum()
    {
        byte[] compressed = ZLibCompress(ZLibSampleData);
        compressed[^1] ^= 1;
        using var decoder = new ZLibDecoder();

        ZLibDecode(decoder, compressed, ZLibSampleData.Length + 1, out var status, out _);

        Assert.Equal(OperationStatus.InvalidData, status);
    }

    /// <summary>
    /// With no room for output, ZLibDecoder reads nothing at all, even when all that is left of the stream is its checksum,
    /// or when the stream holds no data at all. Callers always have to offer at least one byte of output.
    /// </summary>
    [Fact]
    public void ZLibDecoderNeedsRoomForOutput()
    {
        byte[] empty = ZLibCompress([]);
        using var decoder = new ZLibDecoder();

        ZLibDecode(decoder, empty, 0, out var status, out int consumed);
        Assert.Equal(OperationStatus.DestinationTooSmall, status);
        Assert.Equal(0, consumed);

        ZLibDecode(decoder, empty, 1, out status, out consumed);
        Assert.Equal(OperationStatus.Done, status);
        Assert.Equal(empty.Length, consumed);

        // All of the data fits exactly, but the checksum arrives later, as happens with data that comes in pieces
        byte[] compressed = ZLibCompress(ZLibSampleData);
        decoder.Reset();

        ZLibDecode(decoder, compressed[..^4], ZLibSampleData.Length, out status, out consumed);
        Assert.Equal(OperationStatus.DestinationTooSmall, status); // Not NeedMoreData, as the output is full
        Assert.Equal(compressed.Length - 4, consumed);

        ZLibDecode(decoder, compressed.AsSpan(consumed), 0, out status, out int noneConsumed);
        Assert.Equal(OperationStatus.DestinationTooSmall, status);
        Assert.Equal(0, noneConsumed);

        ZLibDecode(decoder, compressed.AsSpan(consumed), 1, out status, out _);
        Assert.Equal(OperationStatus.Done, status);
    }

    // A zlib stream is a 2 byte header, the deflate data, then a 4 byte Adler-32 checksum of the uncompressed data.
    private const int ZLibChecksumSize = 4;

    private static byte[] ZLibSampleData { get; } = Encoding.UTF8.GetBytes(
        string.Concat(Enumerable.Range(0, 200).Select(i => $"line {i} of some compressible text\n")));

    private static byte[] ZLibCompress(byte[] data)
    {
        using var output = new MemoryStream();

        using (var compressor = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            compressor.Write(data);
        }

        return output.ToArray();
    }

    /// <summary>Reads a zlib stream until it ends, returning everything read before that.</summary>
    private static byte[] ZLibReadToEnd(byte[] compressed)
    {
        using var decompressor = new ZLibStream(new MemoryStream(compressed), CompressionMode.Decompress);
        using var result = new MemoryStream();

        decompressor.CopyTo(result);

        return result.ToArray();
    }

    [Fact]
    public void ZLibStreamReadsValidStream()
    {
        byte[] compressed = ZLibCompress(ZLibSampleData);

        Assert.Equal(ZLibSampleData, ZLibReadToEnd(compressed));
    }

    /// <summary>
    /// A zlib stream that is missing (some of) its checksum is read without any complaint. All of the data is returned,
    /// and then the stream just ends, exactly as it does for a complete stream.
    /// There's no way to tell from ZLibStream that the stream was never properly finished.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)] // The entire checksum
    [InlineData(5)] // The checksum, and the last byte of the deflate data, which here holds nothing but the end-of-block marker
    public void ZLibStreamAcceptsMissingChecksum(int bytesMissing)
    {
        byte[] compressed = ZLibCompress(ZLibSampleData);

        Assert.Equal(ZLibSampleData, ZLibReadToEnd(compressed[..^bytesMissing]));
    }

    /// <summary>
    /// A stream that is cut off within its deflate data isn't an error either. What was decompressed so far is returned,
    /// then the stream ends. Callers have to know how much data to expect, as nothing else will tell them.
    /// </summary>
    [Theory]
    [InlineData(6)]
    [InlineData(100)]
    [InlineData(250)]
    public void ZLibStreamAcceptsTruncatedData(int bytesMissing)
    {
        byte[] compressed = ZLibCompress(ZLibSampleData);

        byte[] result = ZLibReadToEnd(compressed[..^bytesMissing]);

        Assert.True(result.Length < ZLibSampleData.Length);
        Assert.Equal(ZLibSampleData.AsSpan(0, result.Length).ToArray(), result);
    }

    /// <summary>
    /// A checksum which is present is checked, unlike a missing one. The error comes from the read that
    /// reaches the end of the data, and so is not seen by someone who stops reading early.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ZLibStreamRejectsIncorrectChecksum(int checksumByteIndex)
    {
        byte[] compressed = ZLibCompress(ZLibSampleData);
        compressed[compressed.Length - ZLibChecksumSize + checksumByteIndex] ^= 0x01;

        Assert.Throws<InvalidDataException>(() => ZLibReadToEnd(compressed));

        using var decompressor = new ZLibStream(new MemoryStream(compressed), CompressionMode.Decompress);

        // All of the data is decompressed correctly, but the read which would complete it is what fails
        byte[] buffer = new byte[ZLibSampleData.Length];
        Assert.Throws<InvalidDataException>(() => decompressor.ReadExactly(buffer));

        // Stopping short of the end doesn't verify anything
        using var partial = new ZLibStream(new MemoryStream(compressed), CompressionMode.Decompress);
        byte[] start = new byte[100];
        partial.ReadExactly(start);
        Assert.Equal(ZLibSampleData.AsSpan(0, 100).ToArray(), start);
    }

    [Fact]
    public void ZLibStreamRejectsZeroedChecksum()
    {
        byte[] compressed = ZLibCompress(ZLibSampleData);
        compressed.AsSpan(^ZLibChecksumSize..).Clear();

        Assert.Throws<InvalidDataException>(() => ZLibReadToEnd(compressed));
    }

    [Fact]
    public void ZLibStreamRejectsCorruptStreams()
    {
        byte[] compressed = ZLibCompress(ZLibSampleData);

        byte[] corruptData = compressed.ToArray();
        corruptData[corruptData.Length / 2] ^= 0xff;
        Assert.Throws<InvalidDataException>(() => ZLibReadToEnd(corruptData));

        byte[] corruptHeader = compressed.ToArray();
        corruptHeader[0] = 0;
        Assert.Throws<InvalidDataException>(() => ZLibReadToEnd(corruptHeader));
    }

    /// <summary>
    /// Data after the end of a complete stream is ignored, just as it is for <see cref="DeflateStream"/> in
    /// <see cref="CompressionSanityChecks"/>. A checksum can't be told apart from other data that way,
    /// so a missing checksum can't be found by looking at what follows the stream either.
    /// </summary>
    [Fact]
    public void ZLibStreamIgnoresDataAfterTheStream()
    {
        byte[] compressed = [.. ZLibCompress(ZLibSampleData), 1, 2, 3, 4, 5, 6, 7, 8];

        Assert.Equal(ZLibSampleData, ZLibReadToEnd(compressed));
    }

    [Fact]
    public unsafe void MemoryMappedFileSanityChecks()
    {
        int pageSize = Environment.SystemPageSize;
        using var mmfile = MemoryMappedFile.CreateNew(null, pageSize * 4);

        using (var view1 = mmfile.CreateViewAccessor()) // everything
        using (var view2 = mmfile.CreateViewAccessor(pageSize, 0)) // everything except the first page
        {
            Assert.Equal(view2.SafeMemoryMappedViewHandle.ByteLength, (uint)pageSize * 3);

            byte* p1 = null, p2 = null;
            view1.SafeMemoryMappedViewHandle.AcquirePointer(ref p1);
            try
            {
                view2.SafeMemoryMappedViewHandle.AcquirePointer(ref p2);
                try
                {
                    new Span<byte>(p1, pageSize * 4).Clear();

                    Assert.True(new ReadOnlySpan<byte>(p2, pageSize * 3).IndexOfAnyExcept((byte)0) < 0);
                    p1[pageSize] = 1;

                    Assert.Equal(1, p2[0]);
                }
                finally
                {
                    view2.SafeMemoryMappedViewHandle.ReleasePointer();
                }
            }
            finally
            {
                view1.SafeMemoryMappedViewHandle.ReleasePointer();
            }
        }

        using (var view = mmfile.CreateViewAccessor(28, 0))
        {
            Assert.Equal(28, view.PointerOffset);

            view.Write(0, (byte)0xff);

            byte* pointer = null;
            view.SafeMemoryMappedViewHandle.AcquirePointer(ref pointer);
            try
            {
                Assert.NotEqual(0xff, pointer[0]);
                Assert.Equal(0xff, pointer[28]);
            }
            finally
            {
                view.SafeMemoryMappedViewHandle.ReleasePointer();
            }

            Assert.Equal(pageSize * 4 - 28, view.Capacity);
        }

        using (var stream = mmfile.CreateViewStream(5, 0, MemoryMappedFileAccess.Read))
        {
            Assert.Equal(0, stream.Position);
        }
    }

    [Fact]
    public void MemoryMappedDisposalDetails()
    {
        MemoryMappedViewAccessor? view = null;
        var handle = MemoryMappedFile.CreateFromFile(
            mmfName,
            FileMode.CreateNew,
            null,
            Environment.SystemPageSize,
            MemoryMappedFileAccess.ReadWrite);
        try
        {
            view = handle.CreateViewAccessor(0, 0, MemoryMappedFileAccess.ReadWrite);

            handle.Dispose();
            handle = null;

            view.Write(0, 0xffffffffu);

            Assert.Equal(0xffffffff, view.ReadUInt32(0));
        }
        finally
        {
            view?.Dispose();
            handle?.Dispose();

            File.Delete(mmfName);
        }
    }

    [Fact]
    public void SingleOrDefault()
    {
        Assert.Throws<InvalidOperationException>(() => ((IEnumerable<int>)[1, 2]).SingleOrDefault());
    }

    [Fact]
    public void UriPaths()
    {
        var x = new Uri("git://www.github.com");

        Assert.Equal("git", x.Scheme);

        x = new Uri("ssh://www.github.com");

        Assert.Equal("ssh", x.Scheme);

        x = new Uri("file://localhost/home/username");
        Assert.True(x.IsFile);
        Assert.Equal("/home/username", x.AbsolutePath);
    }

    [Fact]
    public void UnmatchableRegex()
    {
        var x = new Regex("$^");

        Assert.DoesNotMatch(x, "x");
    }

    [Fact]
    public void DateTests()
    {
        const string dateString = "Wed, 06 May 2026 12:30:00 +0200";

        Assert.True(Utilities.TryParseDateTimeOffset(dateString, out var date));

        Assert.Equal(6, date.Day);
        Assert.Equal(5, date.Month);
        Assert.Equal(2026, date.Year);

        Assert.Equal(12, date.Hour);
        Assert.Equal(30, date.Minute);
        Assert.Equal(2 * 60, date.TotalOffsetMinutes);
    }

    [Fact]
    public void CustomHttpRequestResponseMediaTypes()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, (Uri?)null);

        var content = new ByteArrayContent(new byte[5]);

        content.Headers.ContentType = new MediaTypeHeaderValue("application/x-git-upload-pack-request");

        request.Content = content;

        Assert.Empty(request.Headers.Accept);

        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/x-git-upload-pack-result"));

        Assert.Single(request.Headers.Accept);
    }

    [Fact]
    public void ReadOnlySequenceIterating()
    {
        var builder = new StringBuilder();

        builder.Append('a', 32);

        builder.Append('b', 64);

        using var cancel = new CancellationTokenSource(1000);

        var seq = builder.ToReadOnlySequence();

        Assert.Equal(builder.Length, seq.Length);

        var position = seq.Start;

        while (seq.TryGet(ref position, out var block))
        {
            cancel.Token.ThrowIfCancellationRequested();
        }
    }

    [Fact]
    public void IntParseAcceptsHex()
    {
        int value = int.Parse("ABCD", NumberStyles.HexNumber, null);

        Assert.Equal(0xABCD, value);
    }
}