using System.Text;

using SharpGit2.Managed.ReferenceDB.RefTable;

using static SharpGit2.Managed.Tests.RefTable.ReftableTestHelpers;

namespace SharpGit2.Managed.Tests.RefTable;

/// <summary>
/// Writing and reading single blocks.
/// </summary>
public class ReftableBlockTests
{
    private const int BlockSize = 1024;
    private const int HeaderOffset = 0;

    private static (ReftableBlock Block, List<ReftableRecord> Written) WriteBlock(ReftableBlockType type, Func<int, ReftableRecord> create, int max)
    {
        byte[] buffer = new byte[BlockSize];
        var writer = new ReftableBlockWriter();
        var written = new List<ReftableRecord>();

        writer.Init(type, buffer, BlockSize, HeaderOffset, GitObjectIDType.SHA1);

        for (int i = 0; i < max; i++)
        {
            var record = create(i);

            if (!writer.TryAdd(record))
            {
                break;
            }

            written.Add(record);
        }

        var data = writer.Finish().ToArray();

        Assert.True(ReftableBlock.TryRead(ReftableBlockSource.FromMemory(data), 0, HeaderOffset, BlockSize, GitObjectIDType.SHA1, type, out var block));
        return (block, written);
    }

    private static ReftableRefRecord NumberedRef(int i) => Ref($"refs/heads/branch{i:D4}", 0, Id(i));

    [Fact]
    public void RefBlockRoundTrips()
    {
        var (block, written) = WriteBlock(ReftableBlockType.Ref, NumberedRef, 30);
        var iterator = new ReftableBlockIterator();

        Assert.Equal(30, written.Count);
        Assert.Equal(ReftableBlockType.Ref, block.BlockType);

        // Records are restart points every 16 entries
        Assert.Equal(2, block.RestartCount);

        iterator.Init(block);

        foreach (ReftableRefRecord expected in written)
        {
            Assert.True(iterator.Next(out var record));
            Assert.True(((ReftableRefRecord)record).ValueEquals(expected, GitObjectIDType.SHA1));
        }

        Assert.False(iterator.Next(out _));
    }

    [Fact]
    public void FullBlockRejectsTheNextRecord()
    {
        var (_, written) = WriteBlock(ReftableBlockType.Ref, NumberedRef, 1000);

        Assert.InRange(written.Count, 10, 999);
    }

    [Fact]
    public void SeekFindsEveryKeyAndTheGapsBetween()
    {
        var (block, written) = WriteBlock(ReftableBlockType.Ref, NumberedRef, 30);
        var iterator = new ReftableBlockIterator();
        var key = new ReftableBuffer();

        iterator.Init(block);

        for (int i = 0; i < written.Count; i++)
        {
            written[i].GetKey(key);
            iterator.SeekKey(key.Span);

            Assert.True(iterator.Next(out var record));
            Assert.Equal(0, record.CompareKeyTo(written[i]));

            if (i == 0)
            {
                continue;
            }

            // A key between the previous record and this one positions at this one
            written[i - 1].GetKey(key);
            key.Append(0);
            iterator.SeekKey(key.Span);

            Assert.True(iterator.Next(out record));
            Assert.Equal(0, record.CompareKeyTo(written[i]));
        }

        // Past the last key: exhausted
        iterator.SeekKey("refs/heads/zzz"u8);
        Assert.False(iterator.Next(out _));

        // Before the first key: the first record
        iterator.SeekKey("refs/a"u8);
        Assert.True(iterator.Next(out var first));
        Assert.Equal(0, first.CompareKeyTo(written[0]));
    }

    [Fact]
    public void LogBlockIsCompressedAndRoundTrips()
    {
        var (block, written) = WriteBlock(ReftableBlockType.Log, i => Log("refs/heads/main", (ulong)(1000 - i), Id(i), Id(i + 1)), 200);
        var iterator = new ReftableBlockIterator();

        // The uncompressed records exceed the block size; the compressed block is smaller
        Assert.True(block.FullBlockSize < BlockSize);
        Assert.True(written.Count > 3);

        iterator.Init(block);

        foreach (ReftableLogRecord expected in written)
        {
            Assert.True(iterator.Next(out var record));
            Assert.True(((ReftableLogRecord)record).ValueEquals(expected, GitObjectIDType.SHA1));
        }

        Assert.False(iterator.Next(out _));
    }

    [Fact]
    public void ObjAndIndexBlocksRoundTrip()
    {
        var (objects, objectsWritten) = WriteBlock(ReftableBlockType.Obj,
            i => new ReftableObjRecord { HashPrefix = [(byte)(i >> 8), (byte)i, 7], Offsets = [(ulong)i * 4096] }, 50);
        var (index, indexWritten) = WriteBlock(ReftableBlockType.Index,
            i => new ReftableIndexRecord { LastKey = Encoding.UTF8.GetBytes($"refs/heads/{i:D3}"), Offset = (ulong)i * 4096 }, 50);

        var iterator = new ReftableBlockIterator();

        iterator.Init(objects);
        Assert.Equal(objectsWritten.Count, Drain(iterator));

        iterator.Init(index);
        Assert.Equal(indexWritten.Count, Drain(iterator));

        static int Drain(ReftableBlockIterator iterator)
        {
            int count = 0;

            while (iterator.Next(out _))
            {
                count++;
            }

            return count;
        }
    }

    [Fact]
    public void WrongBlockTypeIsReported()
    {
        var (block, _) = WriteBlock(ReftableBlockType.Ref, NumberedRef, 3);

        Assert.False(ReftableBlock.TryRead(ReftableBlockSource.FromMemory(block.Data), 0, HeaderOffset, BlockSize, GitObjectIDType.SHA1, ReftableBlockType.Log, out _));
    }

    [Fact]
    public void InvalidBlockTypeIsAFormatError()
    {
        byte[] data = new byte[64];
        data[0] = (byte)'x';

        var e = Assert.Throws<ReftableException>(() =>
            ReftableBlock.TryRead(ReftableBlockSource.FromMemory(data), 0, 0, 64, GitObjectIDType.SHA1, ReftableBlockType.Any, out _));

        Assert.Equal(ReftableError.Format, e.Error);
    }

    [Fact]
    public void CorruptRestartCountIsAFormatError()
    {
        var (block, _) = WriteBlock(ReftableBlockType.Ref, NumberedRef, 3);
        byte[] data = block.Data.ToArray();

        // More restart points than fit into the block
        data[^2] = 0xff;
        data[^1] = 0xff;

        var e = Assert.Throws<ReftableException>(() =>
            ReftableBlock.TryRead(ReftableBlockSource.FromMemory(data), 0, HeaderOffset, BlockSize, GitObjectIDType.SHA1, ReftableBlockType.Ref, out _));

        Assert.Equal(ReftableError.Format, e.Error);
    }

    [Fact]
    public void CorruptCompressedLogBlockIsAZlibError()
    {
        var (block, _) = WriteBlock(ReftableBlockType.Log, i => Log("refs/heads/main", (ulong)(1000 - i), Id(i), Id(i + 1)), 5);
        byte[] data = new byte[BlockSize];

        // Keep the header (with the uncompressed size) but garble the zlib stream
        block.Data.Span[..4].CopyTo(data);
        data.AsSpan(4, 32).Fill(0x5a);

        var e = Assert.Throws<ReftableException>(() =>
            ReftableBlock.TryRead(ReftableBlockSource.FromMemory(data), 0, HeaderOffset, BlockSize, GitObjectIDType.SHA1, ReftableBlockType.Log, out _));

        Assert.Equal(ReftableError.Zlib, e.Error);
    }
}
