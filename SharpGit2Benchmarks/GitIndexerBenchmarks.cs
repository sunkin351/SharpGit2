using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

using BenchmarkDotNet.Attributes;

using SharpGit2.Managed;
using SharpGit2.Managed.ObjectDB;

namespace SharpGit2Benchmarks;

/// <summary>
/// Indexes a pack of many small blobs and deltas, which is dominated by delta resolution.
/// </summary>
[SimpleJob(warmupCount: 2, iterationCount: 10)]
[MemoryDiagnoser]
public class GitIndexerBenchmarks
{
    private const int BaseCount = 2_000;
    private const int DeltaCount = 60_000;
    private const int ChunkSize = 64 * 1024;

    private byte[] pack;
    private string root;
    private int runs;

    public enum PackLayout
    {
        /// <summary>The bases come first, so every REF delta has its base already.</summary>
        BasesFirst,

        /// <summary>The REF deltas come before their bases, so they are all waited on.</summary>
        DeltasFirst,
    }

    [Params(PackLayout.BasesFirst, PackLayout.DeltasFirst)]
    public PackLayout Layout;

    [GlobalSetup]
    public void Setup()
    {
        this.root = Path.Combine(Path.GetTempPath(), $"indexer-bench.{Guid.NewGuid():N}");
        Directory.CreateDirectory(this.root);

        this.pack = BuildPack(this.Layout);

        // Make sure the pack is sound, as one that fails early would just look fast
        var stats = new GitIndexerProgress();
        using (var indexer = new GitIndexer(this.NextDirectory(), 0, null, null))
        {
            Feed(indexer, this.pack, stats);
        }

        if (stats.IndexedObjects != BaseCount + DeltaCount || stats.IndexedDeltas != DeltaCount)
        {
            throw new InvalidOperationException($"The benchmark pack was not indexed fully: {stats.IndexedObjects} objects, {stats.IndexedDeltas} deltas.");
        }
    }

    [IterationCleanup]
    public void IterationCleanup()
    {
        foreach (string directory in Directory.GetDirectories(this.root))
        {
            Directory.Delete(directory, true);
        }
    }

    [GlobalCleanup]
    public void Cleanup() => Directory.Delete(this.root, true);

    [Benchmark]
    public uint IndexPack()
    {
        var stats = new GitIndexerProgress();

        using var indexer = new GitIndexer(this.NextDirectory(), 0, null, null);

        Feed(indexer, this.pack, stats);

        return stats.IndexedObjects;
    }

    /// <summary>Only receives the pack, so the allocations of this are those of scanning it. The rest of <see cref="IndexPack"/> is resolving the deltas and writing.</summary>
    [Benchmark]
    public uint AppendOnly()
    {
        var stats = new GitIndexerProgress();

        using var indexer = new GitIndexer(this.NextDirectory(), 0, null, null);

        for (int i = 0; i < this.pack.Length; i += ChunkSize)
        {
            indexer.Append(this.pack.AsSpan(i, Math.Min(ChunkSize, this.pack.Length - i)), stats);
        }

        return stats.ReceivedObjects;
    }

    private string NextDirectory()
    {
        string directory = Path.Combine(this.root, (this.runs++).ToString());
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static void Feed(GitIndexer indexer, byte[] pack, GitIndexerProgress stats)
    {
        for (int i = 0; i < pack.Length; i += ChunkSize)
        {
            indexer.Append(pack.AsSpan(i, Math.Min(ChunkSize, pack.Length - i)), stats);
        }

        indexer.Commit(stats);
    }

    // ---- building the pack ----

    private static byte[] BuildPack(PackLayout layout)
    {
        var random = new Random(1234);
        var baseData = new byte[BaseCount][];
        var baseIds = new byte[BaseCount][];

        for (int i = 0; i < BaseCount; ++i)
        {
            baseData[i] = Encoding.ASCII.GetBytes($"base {i:D6} " + new string('x', random.Next(10, 60)));
            var id = GitObjectDatabase.Hash(baseData[i], GitObjectType.Blob);
            baseIds[i] = ((ReadOnlySpan<byte>)id.Id)[..20].ToArray();
        }

        var pack = new MemoryStream();
        pack.Write("PACK"u8);
        WriteUInt32(pack, 2);
        WriteUInt32(pack, BaseCount + DeltaCount);

        if (layout == PackLayout.BasesFirst)
        {
            for (int i = 0; i < BaseCount; ++i)
            {
                WriteEntry(pack, 3, baseData[i]);
            }
        }

        long previousOffset = -1;
        int previousSize = 0;

        for (int i = 0; i < DeltaCount; ++i)
        {
            byte[] payload = Encoding.ASCII.GetBytes($"delta {i:D8}");
            long offset = pack.Position;

            // Every fourth delta continues from the entry before it, which makes chains
            if (i % 4 == 3 && previousOffset >= 0)
            {
                WriteDelta(pack, 6, null, offset - previousOffset, previousSize, payload);
            }
            else
            {
                int baseIndex = random.Next(BaseCount);
                WriteDelta(pack, 7, baseIds[baseIndex], 0, baseData[baseIndex].Length, payload);
            }

            previousOffset = offset;
            previousSize = payload.Length;
        }

        if (layout == PackLayout.DeltasFirst)
        {
            for (int i = 0; i < BaseCount; ++i)
            {
                WriteEntry(pack, 3, baseData[i]);
            }
        }

        pack.Position = 0;
        byte[] checksum = SHA1.HashData(pack);
        pack.Write(checksum);

        return pack.ToArray();
    }

    private static void WriteUInt32(Stream stream, uint value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(buffer, value);
        stream.Write(buffer);
    }

    private static void WriteEntryHeader(Stream stream, int type, long size)
    {
        byte c = (byte)((type << 4) | (int)(size & 15));
        size >>= 4;

        while (size != 0)
        {
            stream.WriteByte((byte)(c | 0x80));
            c = (byte)(size & 0x7f);
            size >>= 7;
        }

        stream.WriteByte(c);
    }

    private static void WriteCompressed(Stream stream, ReadOnlySpan<byte> data)
    {
        using var zstream = new ZLibStream(stream, CompressionLevel.Fastest, leaveOpen: true);
        zstream.Write(data);
    }

    private static void WriteEntry(Stream stream, int type, byte[] data)
    {
        WriteEntryHeader(stream, type, data.Length);
        WriteCompressed(stream, data);
    }

    private static void WriteVarint(Stream stream, int value)
    {
        while (value >= 0x80)
        {
            stream.WriteByte((byte)(value | 0x80));
            value >>= 7;
        }

        stream.WriteByte((byte)value);
    }

    /// <summary>A delta which ignores its base, and just inserts the payload.</summary>
    private static void WriteDelta(Stream stream, int type, byte[] baseId, long distance, int baseSize, byte[] payload)
    {
        var delta = new MemoryStream();
        WriteVarint(delta, baseSize);
        WriteVarint(delta, payload.Length);
        delta.WriteByte((byte)payload.Length);
        delta.Write(payload);

        WriteEntryHeader(stream, type, delta.Length);

        if (type == 7)
        {
            stream.Write(baseId);
        }
        else
        {
            Span<byte> buffer = stackalloc byte[10];
            int position = buffer.Length - 1;
            buffer[position] = (byte)(distance & 0x7f);

            while ((distance >>= 7) != 0)
            {
                buffer[--position] = (byte)(0x80 | (--distance & 0x7f));
            }

            stream.Write(buffer[position..]);
        }

        WriteCompressed(stream, delta.GetBuffer().AsSpan(0, (int)delta.Length));
    }
}

/// <summary>What a single ZLibStream costs to inflate a small entry, as the indexer makes one for each entry it reads.</summary>
[SimpleJob]
[MemoryDiagnoser]
public class ZLibStreamCreationBenchmarks
{
    private byte[] compressed;
    private readonly byte[] output = new byte[64];

    [GlobalSetup]
    public void Setup()
    {
        var stream = new MemoryStream();
        using (var z = new ZLibStream(stream, CompressionLevel.Fastest, leaveOpen: true))
        {
            z.Write(Encoding.ASCII.GetBytes("delta 00000001 padding padding"));
        }

        this.compressed = stream.ToArray();
    }

    [Benchmark]
    public int InflateSmallEntry()
    {
        using var source = new MemoryStream(this.compressed);
        using var z = new ZLibStream(source, CompressionMode.Decompress);

        return z.Read(this.output);
    }
}
