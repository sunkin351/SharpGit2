using System.Buffers.Binary;
using System.IO.Compression;

namespace SharpGit2.Managed.Tests.ObjectDB;

/// <summary>Encodes the pieces of a git delta.</summary>
internal static class TestDelta
{
    public static byte[] Build(long baseSize, long resultSize, params byte[][] instructions)
    {
        var delta = new List<byte>();

        WriteSize(delta, (ulong)baseSize);
        WriteSize(delta, (ulong)resultSize);

        foreach (var instruction in instructions)
        {
            delta.AddRange(instruction);
        }

        return [.. delta];
    }

    private static void WriteSize(List<byte> delta, ulong size)
    {
        do
        {
            byte value = (byte)(size & 0x7f);
            size >>= 7;
            delta.Add(size != 0 ? (byte)(value | 0x80) : value);
        }
        while (size != 0);
    }

    /// <summary>Copy <paramref name="length"/> bytes (1 to 0xFFFFFF) of the base, starting at <paramref name="offset"/>.</summary>
    public static byte[] Copy(long offset, int length)
    {
        var bytes = new List<byte>();
        byte command = 0x80;

        for (int i = 0; i < 4; ++i)
        {
            byte part = (byte)(offset >> (8 * i));
            if (part != 0)
            {
                command |= (byte)(1 << i);
                bytes.Add(part);
            }
        }

        for (int i = 0; i < 3; ++i)
        {
            byte part = (byte)(length >> (8 * i));
            if (part != 0)
            {
                command |= (byte)(0x10 << i);
                bytes.Add(part);
            }
        }

        bytes.Insert(0, command);
        return [.. bytes];
    }

    /// <summary>Insert up to 127 bytes.</summary>
    public static byte[] Insert(ReadOnlySpan<byte> data) => [(byte)data.Length, .. data];
}

/// <summary>Writes a pack and its index from objects given as raw data, with ids which are only labels.</summary>
internal sealed class TestPackBuilder
{
    private const int OidSize = 20;
    private const int BlobType = 3, OfsDeltaType = 6;

    private readonly MemoryStream pack = new();
    private readonly List<(byte[] id, long offset)> entries = [];

    public TestPackBuilder()
    {
        this.pack.Write("PACK"u8);
        Span<byte> rest = stackalloc byte[8];
        BinaryPrimitives.WriteInt32BigEndian(rest, 2);
        this.pack.Write(rest);
    }

    public static byte[] IdOf(byte label)
    {
        var id = new byte[OidSize];
        id.AsSpan().Fill(label);
        return id;
    }

    /// <summary>Compresses data the way the entries of a pack are.</summary>
    public static byte[] Deflate(ReadOnlySpan<byte> data)
    {
        using var output = new MemoryStream();

        using (var zlib = new ZLibStream(output, CompressionLevel.Fastest, leaveOpen: true))
        {
            zlib.Write(data);
        }

        return output.ToArray();
    }

    /// <summary>Adds a blob. <paramref name="declaredSize"/> lets a test lie about the size.</summary>
    public long AddBlob(byte label, ReadOnlySpan<byte> data, long? declaredSize = null)
    {
        return this.AddCompressedBlob(label, declaredSize ?? data.Length, Deflate(data));
    }

    /// <summary>Adds a blob whose compressed data is given as is, to make it cut off or corrupt.</summary>
    public long AddCompressedBlob(byte label, long declaredSize, ReadOnlySpan<byte> compressed)
    {
        long offset = this.pack.Position;
        this.WriteHeader(BlobType, declaredSize);
        this.pack.Write(compressed);
        this.entries.Add((IdOf(label), offset));
        return offset;
    }

    public long AddOffsetDelta(byte label, long baseOffset, ReadOnlySpan<byte> delta)
    {
        return this.AddCompressedOffsetDelta(label, baseOffset, delta.Length, Deflate(delta));
    }

    /// <summary>Adds an offset delta whose compressed data is given as is, to make it cut off or corrupt.</summary>
    public long AddCompressedOffsetDelta(byte label, long baseOffset, long declaredSize, ReadOnlySpan<byte> compressed)
    {
        long offset = this.pack.Position;
        this.WriteHeader(OfsDeltaType, declaredSize);

        long distance = offset - baseOffset;
        Span<byte> encoded = stackalloc byte[10];
        int position = encoded.Length - 1;
        encoded[position] = (byte)(distance & 0x7f);
        while ((distance >>= 7) != 0)
        {
            --distance;
            encoded[--position] = (byte)(0x80 | (distance & 0x7f));
        }

        this.pack.Write(encoded[position..]);
        this.pack.Write(compressed);
        this.entries.Add((IdOf(label), offset));
        return offset;
    }

    private void WriteHeader(int type, long size)
    {
        byte first = (byte)((type << 4) | (int)(size & 0x0f));
        size >>= 4;

        if (size != 0)
        {
            first |= 0x80;
        }

        this.pack.WriteByte(first);

        while (size != 0)
        {
            byte next = (byte)(size & 0x7f);
            size >>= 7;
            this.pack.WriteByte(size != 0 ? (byte)(next | 0x80) : next);
        }
    }

    /// <summary>Writes <paramref name="name"/>.pack and <paramref name="name"/>.idx and returns the path of the index.</summary>
    /// <param name="appendTrailer">
    /// If false, no checksum is appended to the pack, and its last bytes stand in for it instead.
    /// The checksum of a pack isn't verified when it is read, so this puts the end of the last entry at the very end of the pack.
    /// </param>
    public string Save(string directory, string name, bool appendTrailer = true)
    {
        var packBytes = this.pack.ToArray();
        BinaryPrimitives.WriteInt32BigEndian(packBytes.AsSpan(8), this.entries.Count);

        using var packFile = new MemoryStream();
        packFile.Write(packBytes);

        byte[] packChecksum;
        if (appendTrailer)
        {
            packChecksum = IdOf(0xAA);
            packFile.Write(packChecksum);
        }
        else
        {
            if (packBytes.Length < 12 + OidSize)
            {
                throw new InvalidOperationException("The pack is too short to stand in for its own checksum");
            }

            packChecksum = packBytes[^OidSize..];
        }

        var sorted = this.entries.OrderBy(x => x.id, Comparer<byte[]>.Create((a, b) => a.AsSpan().SequenceCompareTo(b))).ToList();

        using var index = new MemoryStream();
        byte[] word = new byte[4];

        void WriteUInt32(uint value)
        {
            BinaryPrimitives.WriteUInt32BigEndian(word, value);
            index.Write(word);
        }

        WriteUInt32(0xff744f63);
        WriteUInt32(2);

        for (int b = 0; b < 256; ++b)
        {
            WriteUInt32((uint)sorted.Count(x => x.id[0] <= b));
        }

        foreach (var entry in sorted)
        {
            index.Write(entry.id);
        }

        for (int i = 0; i < sorted.Count; ++i)
        {
            WriteUInt32(0); // CRC32, which isn't checked when reading
        }

        foreach (var entry in sorted)
        {
            WriteUInt32((uint)entry.offset);
        }

        index.Write(packChecksum);
        index.Write(new byte[OidSize]);

        string path = Path.Combine(directory, name);
        File.WriteAllBytes(path + ".pack", packFile.ToArray());
        File.WriteAllBytes(path + ".idx", index.ToArray());

        return path + ".idx";
    }
}
