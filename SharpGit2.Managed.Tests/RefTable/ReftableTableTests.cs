using System.Buffers.Binary;
using System.IO.Hashing;

using SharpGit2.Managed.ReferenceDB.RefTable;

using static SharpGit2.Managed.Tests.RefTable.ReftableTestHelpers;

namespace SharpGit2.Managed.Tests.RefTable;

/// <summary>
/// Writing and reading whole tables: sections, indexes, the object index and the format checks.
/// </summary>
public class ReftableTableTests
{
    private static List<ReftableRefRecord> NumberedRefs(int count, ulong updateIndex = 5, GitObjectIDType idType = GitObjectIDType.SHA1) =>
        [.. Enumerable.Range(0, count).Select(i => Ref($"refs/heads/branch{i:D5}", updateIndex, Id(i, idType)))];

    private static ReftableTable WriteRefs(IReadOnlyList<ReftableRefRecord> refs, out ReftableStats stats, ReftableWriteOptions? options = null,
        GitObjectIDType idType = GitObjectIDType.SHA1)
    {
        return WriteTable(writer =>
        {
            writer.SetLimits(5, 5);
            writer.AddRefs(refs);
        }, out stats, idType, options);
    }

    #region Round trips

    [Theory]
    [InlineData(GitObjectIDType.SHA1, 1)]
    [InlineData(GitObjectIDType.SHA256, 2)]
    public void RefsAndLogsRoundTrip(GitObjectIDType idType, int version)
    {
        var refs = NumberedRefs(50, idType: idType);
        var logs = Enumerable.Range(0, 50).Select(i => Log($"refs/heads/branch{i:D5}", 5, Id(0, idType), Id(i, idType), $"log {i}\n")).ToList();

        var table = WriteTable(writer =>
        {
            writer.SetLimits(5, 5);
            writer.AddRefs(refs);
            writer.AddLogs(logs);
        }, idType);

        Assert.Equal(version, table.Version);
        Assert.Equal(idType, table.IdType);
        Assert.Equal(5UL, table.MinUpdateIndex);
        Assert.Equal(5UL, table.MaxUpdateIndex);

        var readRefs = table.CreateRefIterator();
        readRefs.SeekRef("");
        Assert.Equal(refs.Count, readRefs.EnumerateRefs().Zip(refs).Count(pair => pair.First.ValueEquals(pair.Second, idType)));

        var readLogs = table.CreateLogIterator();
        readLogs.SeekLog("");
        Assert.Equal(logs.Count, readLogs.EnumerateLogs().Zip(logs).Count(pair => pair.First.ValueEquals(pair.Second, idType)));
    }

    [Fact]
    public void UpdateIndicesAreStoredRelativeToTheMinimum()
    {
        var table = WriteTable(writer =>
        {
            writer.SetLimits(10, 20);
            writer.AddRef(Ref("refs/heads/a", 10, Id(1)));
            writer.AddRef(Ref("refs/heads/b", 20, Id(2)));
        });

        var iterator = table.CreateRefIterator();
        iterator.SeekRef("");

        Assert.Equal([10UL, 20UL], iterator.EnumerateRefs().Select(r => r.UpdateIndex));
    }

    [Fact]
    public void LogMessagesGetANewline()
    {
        var table = WriteTable(writer =>
        {
            writer.SetLimits(1, 1);
            writer.AddLog(Log("refs/heads/a", 1, Id(1), Id(2), "no newline"));
            writer.AddLog(Log("refs/heads/b", 1, Id(1), Id(2), "trailing newlines\n\n\n"));
        });

        var iterator = table.CreateLogIterator();
        iterator.SeekLog("");

        Assert.Equal(["no newline\n", "trailing newlines\n"], iterator.EnumerateLogs().Select(l => l.Message));
    }

    [Fact]
    public void ExactLogMessagesAreKept()
    {
        var table = WriteTable(writer =>
        {
            writer.SetLimits(1, 1);
            writer.AddLog(Log("refs/heads/a", 1, Id(1), Id(2), "two\nlines"));
        }, options: new ReftableWriteOptions { ExactLogMessage = true });

        Assert.True(table.CreateLogIterator() is var iterator && Seek(iterator) && iterator.NextLog(out var log) && log.Message == "two\nlines");

        static bool Seek(ReftableIterator iterator)
        {
            iterator.SeekLog("");
            return true;
        }
    }

    [Fact]
    public void LogsOnlyTableHasNoRefSection()
    {
        var table = WriteTable(writer =>
        {
            writer.SetLimits(1, 1);
            writer.AddLog(Log("refs/heads/a", 1, Id(1), Id(2)));
        });

        Assert.False(table.RefOffsets.IsPresent);
        Assert.True(table.LogOffsets.IsPresent);

        var refs = table.CreateRefIterator();
        refs.SeekRef("");
        Assert.False(refs.Next(out _));
    }

    [Fact]
    public void EmptyTableIsReportedButReadable()
    {
        using var stream = new MemoryStream();
        var writer = new ReftableWriter(stream, GitObjectIDType.SHA1);

        writer.SetLimits(1, 1);

        Assert.False(writer.Close());

        var table = new ReftableTable(stream.ToArray(), "empty.ref");

        Assert.Equal(24 + 68, stream.Length);

        var refs = table.CreateRefIterator();
        refs.SeekRef("");
        Assert.False(refs.Next(out _));
    }

    [Fact]
    public void UnpaddedTableIsSmallerAndReadable()
    {
        var refs = NumberedRefs(200);
        var padded = WriteRefs(refs, out _, new ReftableWriteOptions { BlockSize = 256 });
        var unpadded = WriteRefs(refs, out _, new ReftableWriteOptions { BlockSize = 256, Unpadded = true });

        Assert.True(unpadded.Size < padded.Size);

        var iterator = unpadded.CreateRefIterator();
        iterator.SeekRef("");
        Assert.Equal(refs.Count, iterator.EnumerateRefs().Count());

        foreach (var reference in refs)
        {
            iterator.SeekRef(reference.RefName);
            Assert.True(iterator.NextRef(out var found));
            Assert.Equal(reference.RefName, found.RefName);
        }
    }

    #endregion

    #region Seeking and indexes

    [Theory]
    [InlineData(10, 4096)]
    [InlineData(200, 256)]
    [InlineData(5000, 256)]
    public void SeekFindsEveryRef(int count, int blockSize)
    {
        var refs = NumberedRefs(count);
        var table = WriteRefs(refs, out var stats, new ReftableWriteOptions { BlockSize = blockSize });
        var iterator = table.CreateRefIterator();

        foreach (var reference in refs)
        {
            iterator.SeekRef(reference.RefName);

            Assert.True(iterator.NextRef(out var found));
            Assert.True(found.ValueEquals(reference, GitObjectIDType.SHA1));
        }

        // Missing names land on the next ref or the end
        iterator.SeekRef("refs/heads/branch00000a");
        Assert.True(iterator.NextRef(out var next));
        Assert.Equal("refs/heads/branch00001", next.RefName);

        iterator.SeekRef("refs/heads/zzz");
        Assert.False(iterator.Next(out _));

        if (count >= 5000)
        {
            // Many blocks get a multi-level index
            Assert.True(stats.RefStats.MaxIndexLevel >= 2);
            Assert.NotEqual(0, table.RefOffsets.IndexOffset);
        }
    }

    [Fact]
    public void SeekingLogsUsesTheUpdateIndex()
    {
        var logs = Enumerable.Range(1, 300).Select(i => Log("refs/heads/main", (ulong)i, Id(i - 1), Id(i))).ToList();
        var table = WriteTable(writer =>
        {
            writer.SetLimits(1, 300);
            writer.AddLogs(logs);
        }, options: new ReftableWriteOptions { BlockSize = 256 });

        var iterator = table.CreateLogIterator();

        iterator.SeekLog("refs/heads/main");
        Assert.True(iterator.NextLog(out var newest));
        Assert.Equal(300UL, newest.UpdateIndex);

        iterator.SeekLog("refs/heads/main", 123);
        Assert.Equal(Enumerable.Range(1, 123).Reverse().Select(i => (ulong)i), iterator.EnumerateLogs().Select(l => l.UpdateIndex));
    }

    [Fact]
    public void ObjectIndexIsWrittenForIndexedRefSections()
    {
        var refs = NumberedRefs(2000);
        var table = WriteRefs(refs, out var stats, new ReftableWriteOptions { BlockSize = 256 });

        Assert.True(stats.RefStats.IndexBlocks > 0);
        Assert.True(table.ObjOffsets.IsPresent);
        Assert.InRange(table.ObjectIdLength, 2, 20);

        foreach (int i in new[] { 0, 1, 999, 1999 })
        {
            var found = table.RefsFor(Id(i)).EnumerateRefs().ToList();

            Assert.Equal(refs[i].RefName, Assert.Single(found).RefName);
        }

        Assert.Empty(table.RefsFor(Id(5000)).EnumerateRefs());
    }

    [Fact]
    public void RefsForScansTablesWithoutObjectIndex()
    {
        var refs = NumberedRefs(10);
        refs.Add(new ReftableRefRecord
        {
            RefName = "refs/tags/v1", UpdateIndex = 5, Kind = ReftableRefValueType.Val2, Value = Id(100), TargetValue = Id(3),
        });

        var table = WriteRefs(refs, out _);

        Assert.False(table.ObjOffsets.IsPresent);

        // Directly and peeled
        Assert.Equal(["refs/heads/branch00003", "refs/tags/v1"], table.RefsFor(Id(3)).EnumerateRefs().Select(r => r.RefName));
        Assert.Equal(["refs/tags/v1"], table.RefsFor(Id(100)).EnumerateRefs().Select(r => r.RefName));
    }

    [Fact]
    public void SkippingTheObjectIndexLeavesItOut()
    {
        var table = WriteRefs(NumberedRefs(2000), out _, new ReftableWriteOptions { BlockSize = 256, SkipIndexObjects = true });

        Assert.False(table.ObjOffsets.IsPresent);
        Assert.Equal("refs/heads/branch01234", Assert.Single(table.RefsFor(Id(1234)).EnumerateRefs()).RefName);
    }

    #endregion

    #region Writer API checks

    [Fact]
    public void RecordsOutOfOrderAreRejected()
    {
        var writer = new ReftableWriter(new MemoryStream(), GitObjectIDType.SHA1);
        writer.SetLimits(1, 1);
        writer.AddRef(Ref("refs/heads/b", 1, Id(1)));

        Assert.Equal(ReftableError.Api, Assert.Throws<ReftableException>(() => writer.AddRef(Ref("refs/heads/a", 1, Id(1)))).Error);
        Assert.Equal(ReftableError.Api, Assert.Throws<ReftableException>(() => writer.AddRef(Ref("refs/heads/b", 1, Id(1)))).Error);
    }

    [Fact]
    public void UpdateIndexOutsideTheLimitsIsRejected()
    {
        var writer = new ReftableWriter(new MemoryStream(), GitObjectIDType.SHA1);
        writer.SetLimits(5, 6);

        Assert.Equal(ReftableError.Api, Assert.Throws<ReftableException>(() => writer.AddRef(Ref("refs/heads/a", 4, Id(1)))).Error);
        Assert.Equal(ReftableError.Api, Assert.Throws<ReftableException>(() => writer.AddRef(Ref("refs/heads/a", 7, Id(1)))).Error);
        Assert.Equal(ReftableError.Api, Assert.Throws<ReftableException>(() => writer.AddLog(Log("refs/heads/a", 7, Id(1), Id(2)))).Error);

        // Logs may go below the minimum, replacing older entries
        writer.AddLog(Log("refs/heads/a", 1, Id(1), Id(2)));
    }

    [Fact]
    public void LimitsMustComeFirst()
    {
        var writer = new ReftableWriter(new MemoryStream(), GitObjectIDType.SHA1);
        writer.SetLimits(1, 1);
        writer.AddRef(Ref("refs/heads/a", 1, Id(1)));

        Assert.Equal(ReftableError.Api, Assert.Throws<ReftableException>(() => writer.SetLimits(1, 2)).Error);
    }

    [Fact]
    public void RefsCannotFollowLogs()
    {
        var writer = new ReftableWriter(new MemoryStream(), GitObjectIDType.SHA1);
        writer.SetLimits(1, 1);
        writer.AddLog(Log("refs/heads/a", 1, Id(1), Id(2)));

        Assert.Equal(ReftableError.Api, Assert.Throws<ReftableException>(() => writer.AddRef(Ref("refs/heads/z", 1, Id(1)))).Error);
    }

    [Fact]
    public void MultiLineLogMessagesAreRejected()
    {
        var writer = new ReftableWriter(new MemoryStream(), GitObjectIDType.SHA1);
        writer.SetLimits(1, 1);

        Assert.Equal(ReftableError.Api,
            Assert.Throws<ReftableException>(() => writer.AddLog(Log("refs/heads/a", 1, Id(1), Id(2), "two\nlines"))).Error);
    }

    [Fact]
    public void RecordLargerThanABlockIsTooBig()
    {
        var writer = new ReftableWriter(new MemoryStream(), GitObjectIDType.SHA1, new ReftableWriteOptions { BlockSize = 256 });
        writer.SetLimits(1, 1);

        Assert.Equal(ReftableError.EntryTooBig,
            Assert.Throws<ReftableException>(() => writer.AddRef(Ref("refs/heads/" + new string('x', 300), 1, Id(1)))).Error);
    }

    [Fact]
    public void BlockSizeMustFitTheHeader()
    {
        Assert.Equal(ReftableError.Api,
            Assert.Throws<ReftableException>(() => new ReftableWriter(new MemoryStream(), GitObjectIDType.SHA1, new ReftableWriteOptions { BlockSize = 1 << 24 })).Error);
    }

    #endregion

    #region Format checks

    private static byte[] SmallTableBytes()
    {
        using var stream = new MemoryStream();
        var writer = new ReftableWriter(stream, GitObjectIDType.SHA1);

        writer.SetLimits(1, 1);
        writer.AddRef(Ref("refs/heads/main", 1, Id(1)));
        writer.Close();

        return stream.ToArray();
    }

    [Fact]
    public void FooterChecksumIsVerified()
    {
        byte[] data = SmallTableBytes();
        data[^1] ^= 0xff;

        Assert.Equal(ReftableError.Format, Assert.Throws<ReftableException>(() => new ReftableTable(data, "x")).Error);
    }

    [Fact]
    public void FooterMustRepeatTheHeader()
    {
        byte[] data = SmallTableBytes();

        // The footer's copy of the max update index, with a fixed-up checksum
        int footer = data.Length - 68;
        data[footer + 23] ^= 1;
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(data.Length - 4), Crc32.HashToUInt32(data.AsSpan(footer, 64)));

        Assert.Equal(ReftableError.Format, Assert.Throws<ReftableException>(() => new ReftableTable(data, "x")).Error);
    }

    [Fact]
    public void BadMagicAndVersionAreRejected()
    {
        byte[] data = SmallTableBytes();

        data[0] = (byte)'X';
        Assert.Equal(ReftableError.Format, Assert.Throws<ReftableException>(() => new ReftableTable(data, "x")).Error);

        data = SmallTableBytes();
        data[4] = 3;
        Assert.Equal(ReftableError.Format, Assert.Throws<ReftableException>(() => new ReftableTable(data, "x")).Error);

        Assert.Equal(ReftableError.Format, Assert.Throws<ReftableException>(() => new ReftableTable(new byte[20], "x")).Error);
    }

    [Fact]
    public void Sha256TableRecordsItsHash()
    {
        var table = WriteRefs(NumberedRefs(3, idType: GitObjectIDType.SHA256), out _, idType: GitObjectIDType.SHA256);

        Assert.Equal(2, table.Version);
        Assert.Equal(GitObjectIDType.SHA256, table.IdType);
    }

    #endregion
}
