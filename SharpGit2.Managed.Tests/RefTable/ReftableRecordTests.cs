using System.Text;

using SharpGit2.Managed.ReferenceDB.RefTable;

using static SharpGit2.Managed.Tests.RefTable.ReftableTestHelpers;

namespace SharpGit2.Managed.Tests.RefTable;

/// <summary>
/// The varint and key coding and the four record types.
/// </summary>
public class ReftableRecordTests
{
    #region Varints and keys

    [Theory]
    [InlineData(0UL)]
    [InlineData(1UL)]
    [InlineData(27UL)]
    [InlineData(127UL)]
    [InlineData(128UL)]
    [InlineData(257UL)]
    [InlineData(4096UL)]
    [InlineData(1UL << 63)]
    [InlineData(ulong.MaxValue)]
    public void VarIntRoundTrips(ulong value)
    {
        Span<byte> buffer = stackalloc byte[10];

        int written = ReftableBasics.PutVarInt(buffer, value);
        int read = ReftableBasics.GetVarInt(buffer[..written], out ulong decoded);

        Assert.True(written > 0);
        Assert.Equal(written, read);
        Assert.Equal(value, decoded);
    }

    [Fact]
    public void VarIntUsesTheOffsetEncoding()
    {
        Span<byte> buffer = stackalloc byte[10];

        // 128 = 0x80 0x00 with the "minus one" continuation, not 0x81 0x00
        Assert.Equal(2, ReftableBasics.PutVarInt(buffer, 128));
        Assert.Equal([0x80, 0x00], buffer[..2].ToArray());
    }

    [Fact]
    public void VarIntOverflowIsRejected()
    {
        byte[] overflow = [0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x00];

        Assert.Equal(-1, ReftableBasics.GetVarInt(overflow, out _));
    }

    [Fact]
    public void TruncatedVarIntIsRejected()
    {
        Assert.Equal(-1, ReftableBasics.GetVarInt([0x80], out _));
        Assert.Equal(-1, ReftableBasics.GetVarInt([], out _));
    }

    [Fact]
    public void PutVarIntChecksTheSpace()
    {
        Span<byte> buffer = stackalloc byte[1];

        Assert.Equal(-1, ReftableBasics.PutVarInt(buffer, 128));
    }

    [Fact]
    public void KeysRoundTripWithPrefixCompression()
    {
        Span<byte> buffer = stackalloc byte[64];
        var last = new ReftableBuffer();

        last.Set("refs/heads/master"u8);

        int written = ReftableBasics.EncodeKey(buffer, "refs/heads/master"u8, "refs/heads/maint"u8, 3, out bool isRestart);

        Assert.False(isRestart);

        int read = ReftableBasics.DecodeKey(last, out byte extra, buffer[..written]);

        Assert.Equal(written, read);
        Assert.Equal(3, extra);
        Assert.Equal("refs/heads/maint"u8, last.Span);
    }

    [Fact]
    public void KeyWithoutCommonPrefixIsARestart()
    {
        Span<byte> buffer = stackalloc byte[64];

        ReftableBasics.EncodeKey(buffer, "a"u8, "b"u8, 0, out bool isRestart);

        Assert.True(isRestart);
    }

    [Fact]
    public void KeyPrefixLongerThanTheLastKeyIsRejected()
    {
        Span<byte> buffer = stackalloc byte[64];
        var last = new ReftableBuffer();

        int written = ReftableBasics.EncodeKey(buffer, "refs/heads/master"u8, "refs/heads/maint"u8, 0, out _);

        last.Set("refs"u8);

        Assert.Equal(-1, ReftableBasics.DecodeKey(last, out _, buffer[..written]));
    }

    [Theory]
    [InlineData("a", "b")]
    [InlineData("a", "ab")]
    [InlineData("refs/heads/a", "refs/heads/a/b")]
    [InlineData("�", "\U0001F600")]
    [InlineData("", "\U00010000")]
    [InlineData("z", "é")]
    public void StringsCompareInUtf8Order(string smaller, string bigger)
    {
        byte[] a = Encoding.UTF8.GetBytes(smaller);
        byte[] b = Encoding.UTF8.GetBytes(bigger);

        Assert.True(a.AsSpan().SequenceCompareTo(b) < 0);
        Assert.True(ReftableBasics.CompareUtf8(smaller, bigger) < 0);
        Assert.True(ReftableBasics.CompareUtf8(bigger, smaller) > 0);
        Assert.Equal(0, ReftableBasics.CompareUtf8(smaller, smaller));
    }

    [Fact]
    public void NamesListsNeedTheirNewlines()
    {
        Assert.Equal(["a", "b"], ReftableBasics.ParseNames("a\n\nb\n"u8));
        Assert.Empty(ReftableBasics.ParseNames(""u8));

        var e = Assert.Throws<ReftableException>(() => ReftableBasics.ParseNames("a\nb"u8));
        Assert.Equal(ReftableError.Format, e.Error);
    }

    #endregion

    #region Records

    private static T RoundTrip<T>(T record, GitObjectIDType idType = GitObjectIDType.SHA1) where T : ReftableRecord
    {
        var key = new ReftableBuffer();
        Span<byte> buffer = stackalloc byte[1024];

        record.GetKey(key);

        int written = record.Encode(buffer, idType);

        Assert.True(written >= 0);

        var decoded = ReftableRecord.Decode(record.Type, key.Span, record.ValueType, buffer[..written], idType, out int consumed);

        Assert.Equal(written, consumed);
        Assert.Equal(record.ValueType, decoded.ValueType);
        Assert.Equal(0, decoded.CompareKeyTo(record));

        return Assert.IsType<T>(decoded);
    }

    [Theory]
    [InlineData(GitObjectIDType.SHA1)]
    [InlineData(GitObjectIDType.SHA256)]
    public void RefRecordsRoundTrip(GitObjectIDType idType)
    {
        ReftableRefRecord[] records =
        [
            Deletion("refs/heads/gone", 7),
            Ref("refs/heads/main", 1, Id(1, idType)),
            new() { RefName = "refs/tags/v1", UpdateIndex = 2, Kind = ReftableRefValueType.Val2, Value = Id(2, idType), TargetValue = Id(3, idType) },
            new() { RefName = "HEAD", UpdateIndex = 3, Kind = ReftableRefValueType.SymRef, SymbolicTarget = "refs/heads/main" },
        ];

        foreach (var record in records)
        {
            Assert.True(RoundTrip(record, idType).ValueEquals(record, idType), record.ToString());
        }
    }

    [Fact]
    public void RefRecordWithAnUnknownValueTypeIsAFormatError()
    {
        var e = Assert.Throws<ReftableException>(() => ReftableRecord.Decode(ReftableBlockType.Ref, "refs/x"u8, 5, [0], GitObjectIDType.SHA1, out _));

        Assert.Equal(ReftableError.Format, e.Error);
    }

    [Fact]
    public void TruncatedRefRecordIsAFormatError()
    {
        var e = Assert.Throws<ReftableException>(() =>
            ReftableRecord.Decode(ReftableBlockType.Ref, "refs/x"u8, (byte)ReftableRefValueType.Val1, [0, 1, 2], GitObjectIDType.SHA1, out _));

        Assert.Equal(ReftableError.Format, e.Error);
    }

    [Theory]
    [InlineData(GitObjectIDType.SHA1)]
    [InlineData(GitObjectIDType.SHA256)]
    public void LogRecordsRoundTrip(GitObjectIDType idType)
    {
        ReftableLogRecord[] records =
        [
            Log("refs/heads/main", 42, Id(1, idType), Id(2, idType), "commit: something\n"),
            new() { RefName = "refs/heads/main", UpdateIndex = 41, Kind = ReftableLogValueType.Deletion },
            new()
            {
                RefName = "HEAD", UpdateIndex = ulong.MaxValue - 1, Kind = ReftableLogValueType.Update,
                Name = "Ünïcödé", Email = "", Time = 0, TimeZoneOffset = -730, Message = "",
            },
        ];

        foreach (var record in records)
        {
            Assert.True(RoundTrip(record, idType).ValueEquals(record, idType), record.ToString());
        }
    }

    [Fact]
    public void LogRecordsSortNewestFirst()
    {
        var older = Log("refs/heads/main", 1, Id(1), Id(2));
        var newer = Log("refs/heads/main", 2, Id(2), Id(3));
        var other = Log("refs/heads/next", 9, Id(2), Id(3));
        var olderKey = new ReftableBuffer();
        var newerKey = new ReftableBuffer();

        older.GetKey(olderKey);
        newer.GetKey(newerKey);

        Assert.True(newer.CompareKeyTo(older) < 0);
        Assert.True(newerKey.Span.SequenceCompareTo(olderKey.Span) < 0);
        Assert.True(older.CompareKeyTo(other) < 0);
    }

    [Fact]
    public void LogRecordKeyNeedsItsSeparator()
    {
        var e = Assert.Throws<ReftableException>(() =>
            ReftableRecord.Decode(ReftableBlockType.Log, "refs/heads/main12345678"u8, 1, [], GitObjectIDType.SHA1, out _));

        Assert.Equal(ReftableError.Format, e.Error);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(100)]
    public void ObjRecordsRoundTrip(int offsetCount)
    {
        var record = new ReftableObjRecord
        {
            HashPrefix = [1, 2, 3, 4],
            Offsets = [.. Enumerable.Range(0, offsetCount).Select(i => (ulong)(i * 4096 + 17))],
        };

        var decoded = RoundTrip(record);

        Assert.Equal(record.HashPrefix, decoded.HashPrefix);
        Assert.Equal(record.Offsets, decoded.Offsets);
        Assert.Equal(offsetCount is > 0 and < 8 ? offsetCount : 0, record.ValueType);
    }

    [Fact]
    public void IndexRecordsRoundTrip()
    {
        var record = new ReftableIndexRecord { LastKey = "refs/heads/master"u8.ToArray(), Offset = 42 };
        var decoded = RoundTrip(record);

        Assert.Equal(record.LastKey, decoded.LastKey);
        Assert.Equal(42UL, decoded.Offset);
    }

    [Fact]
    public void EncodingIntoTooSmallSpaceFails()
    {
        var record = Log("refs/heads/main", 42, Id(1), Id(2), new string('x', 100));
        Span<byte> buffer = stackalloc byte[60];

        Assert.Equal(-1, record.Encode(buffer, GitObjectIDType.SHA1));
        Assert.Equal(-1, Ref("refs/heads/main", 1, Id(1)).Encode(buffer[..10], GitObjectIDType.SHA1));
    }

    #endregion
}
