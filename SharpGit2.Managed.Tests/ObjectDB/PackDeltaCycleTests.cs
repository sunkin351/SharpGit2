using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;

using SharpGit2.Managed.ObjectDB.Backends.Pack;

namespace SharpGit2.Managed.Tests.ObjectDB;

/// <summary>
/// Deltas based on an object ID are resolved through the index, which makes it possible for a pack to have a delta
/// which is based on itself. Following those must fail, not run forever.
/// </summary>
public sealed class PackDeltaCycleTests : SharpGit2BasicTests, IDisposable
{
    private const int OidSize = 20;

    private readonly string directory = Directory.CreateTempSubdirectory("SharpGit2-DeltaCycle-").FullName;
    private readonly GitPackFile pack;
    private readonly long firstOffset, secondOffset;

    public PackDeltaCycleTests()
    {
        var first = new byte[OidSize];
        var second = new byte[OidSize];
        first.AsSpan().Fill(0x11);
        second.AsSpan().Fill(0x22);

        // Two deltas which are each others base. The first has the ID 'first', the second 'second'.
        // Their data is an empty delta (a source and a result size of zero), which is all that is read from it.
        byte[] deltaData = Deflate([0, 0]);

        using var packStream = new MemoryStream();
        Span<byte> header = stackalloc byte[12];
        "PACK"u8.CopyTo(header);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], 2);
        BinaryPrimitives.WriteInt32BigEndian(header[8..], 2);
        packStream.Write(header);

        this.firstOffset = packStream.Position;
        WriteRefDelta(packStream, second, deltaData);
        this.secondOffset = packStream.Position;
        WriteRefDelta(packStream, first, deltaData);

        byte[] packChecksum = new byte[OidSize];
        packChecksum.AsSpan().Fill(0xAA);
        packStream.Write(packChecksum);

        using var indexStream = new MemoryStream();
        byte[] word = new byte[4];

        void WriteUInt32(uint value)
        {
            BinaryPrimitives.WriteUInt32BigEndian(word, value);
            indexStream.Write(word);
        }

        WriteUInt32(0xff744f63);
        WriteUInt32(2);

        for (int b = 0; b < 256; ++b)
        {
            WriteUInt32(b < 0x11 ? 0u : b < 0x22 ? 1u : 2u);
        }

        indexStream.Write(first);
        indexStream.Write(second);
        WriteUInt32(0);
        WriteUInt32(0);
        WriteUInt32((uint)this.firstOffset);
        WriteUInt32((uint)this.secondOffset);
        indexStream.Write(packChecksum);
        indexStream.Write(new byte[OidSize]);

        string name = Path.Combine(this.directory, "pack-cycle");
        File.WriteAllBytes(name + ".pack", packStream.ToArray());
        File.WriteAllBytes(name + ".idx", indexStream.ToArray());

        this.pack = new GitPackFile(name + ".idx", GitObjectIDType.SHA1);
    }

    public void Dispose()
    {
        this.pack.Free(false);

        try
        {
            Directory.Delete(this.directory, true);
        }
        catch (DirectoryNotFoundException)
        {
        }
    }

    private static byte[] Deflate(ReadOnlySpan<byte> data)
    {
        using var output = new MemoryStream();

        using (var zlib = new ZLibStream(output, CompressionMode.Compress, true))
        {
            zlib.Write(data);
        }

        return output.ToArray();
    }

    private static void WriteRefDelta(Stream stream, byte[] baseId, byte[] compressedDelta)
    {
        // Type 7 (reference delta) with the delta's size of 2 in the same byte
        stream.WriteByte(0x72);
        stream.Write(baseId);
        stream.Write(compressedDelta);
    }

    [Fact(DisplayName = "Unpacking a delta which is based on itself fails")]
    public void UnpackFailsForDeltaCycles()
    {
        var writer = new ArrayBufferWriter<byte>();

        var first = Assert.Throws<GitObjectDatabaseException>(() => this.pack.Unpack(this.firstOffset, writer));
        var second = Assert.Throws<GitObjectDatabaseException>(() => this.pack.Unpack(this.secondOffset, writer));

        Assert.Contains("Delta chain", first.Message);
        Assert.Contains("Delta chain", second.Message);
    }

    [Fact(DisplayName = "Resolving the header of a delta which is based on itself fails")]
    public void ResolveHeaderFailsForDeltaCycles()
    {
        var exception = Assert.Throws<GitObjectDatabaseException>(() => this.pack.ResolveHeader(this.firstOffset));

        Assert.Contains("Delta chain", exception.Message);
    }
}
