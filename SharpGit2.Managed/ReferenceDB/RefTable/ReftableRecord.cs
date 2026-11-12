using System.Buffers.Binary;
using System.Text;

namespace SharpGit2.Managed.ReferenceDB.RefTable;

/// <summary>
/// A record of one of the four block types.
/// </summary>
/// <remarks>
/// Records are plain objects: iterators hand out a freshly decoded record per call instead of reusing a
/// caller-owned record, so callers may keep them.
/// </remarks>
internal abstract class ReftableRecord
{
    public abstract ReftableBlockType Type { get; }

    /// <summary>Writes the record's key into <paramref name="destination"/>, replacing its contents.</summary>
    public abstract void GetKey(ReftableBuffer destination);

    /// <summary>The record subvariant [0..7], stored in the key's extra bits.</summary>
    public abstract byte ValueType { get; }

    /// <summary>Encodes the value. Returns the number of bytes written, or -1 when it doesn't fit.</summary>
    public abstract int Encode(Span<byte> destination, GitObjectIDType idType);

    /// <summary>Whether this is a tombstone hiding the key in older tables.</summary>
    public abstract bool IsDeletion { get; }

    /// <summary>Compares the keys of two records of the same type.</summary>
    public abstract int CompareKeyTo(ReftableRecord other);

    /// <summary>
    /// Decodes a record of <paramref name="type"/> from its key, extra bits and value bytes. Throws a format error
    /// on malformed data.
    /// </summary>
    public static ReftableRecord Decode(ReftableBlockType type, ReadOnlySpan<byte> key, byte extra, ReadOnlySpan<byte> input,
        GitObjectIDType idType, out int consumed) => type switch
    {
        ReftableBlockType.Ref => ReftableRefRecord.Decode(key, extra, input, idType, out consumed),
        ReftableBlockType.Log => ReftableLogRecord.Decode(key, extra, input, idType, out consumed),
        ReftableBlockType.Obj => ReftableObjRecord.Decode(key, extra, input, out consumed),
        ReftableBlockType.Index => ReftableIndexRecord.Decode(key, input, out consumed),
        _ => throw ReftableException.Api($"unknown record type '{(char)type}'"),
    };

    private protected static int EncodeString(Span<byte> destination, string? value)
    {
        value ??= "";

        int length = Encoding.UTF8.GetByteCount(value);
        int n = ReftableBasics.PutVarInt(destination, (ulong)length);

        if (n < 0 || destination.Length - n < length)
        {
            return -1;
        }

        Encoding.UTF8.GetBytes(value, destination[n..]);
        return n + length;
    }

    private protected static string DecodeString(ref ReadOnlySpan<byte> input)
    {
        int n = ReftableBasics.GetVarInt(input, out ulong length);

        if (n <= 0 || (ulong)(input.Length - n) < length)
        {
            throw ReftableException.Format("truncated string in record");
        }

        string value = Encoding.UTF8.GetString(input.Slice(n, (int)length));
        input = input[(n + (int)length)..];
        return value;
    }

    private protected static ulong DecodeVarInt(ref ReadOnlySpan<byte> input)
    {
        int n = ReftableBasics.GetVarInt(input, out ulong value);

        if (n < 0)
        {
            throw ReftableException.Format("invalid varint in record");
        }

        input = input[n..];
        return value;
    }

    private protected static GitObjectID DecodeId(ref ReadOnlySpan<byte> input, GitObjectIDType idType)
    {
        int size = idType.HashSize;

        if (input.Length < size)
        {
            throw ReftableException.Format("truncated object ID in record");
        }

        var id = new GitObjectID(idType, input[..size]);
        input = input[size..];
        return id;
    }

    private protected static bool TryEncodeId(ref Span<byte> destination, in GitObjectID id, GitObjectIDType idType)
    {
        int size = idType.HashSize;

        if (destination.Length < size)
        {
            return false;
        }

        ((ReadOnlySpan<byte>)id.Id)[..size].CopyTo(destination);
        destination = destination[size..];
        return true;
    }
}

/// <summary>The value kinds of a ref record.</summary>
internal enum ReftableRefValueType : byte
{
    /// <summary>A tombstone hiding the ref in earlier tables.</summary>
    Deletion = 0,

    /// <summary>A simple ref.</summary>
    Val1 = 1,

    /// <summary>A tag, plus its peeled object ID.</summary>
    Val2 = 2,

    /// <summary>A symbolic ref.</summary>
    SymRef = 3,
}

/// <summary>
/// The state of one ref.
/// </summary>
internal sealed class ReftableRefRecord : ReftableRecord
{
    public required string RefName { get; set; }

    /// <summary>The logical timestamp at which this value was written.</summary>
    public ulong UpdateIndex { get; set; }

    public ReftableRefValueType Kind { get; set; }

    /// <summary>The object ID of <see cref="ReftableRefValueType.Val1"/> and <see cref="ReftableRefValueType.Val2"/>.</summary>
    public GitObjectID Value { get; set; }

    /// <summary>The peeled object ID of <see cref="ReftableRefValueType.Val2"/>.</summary>
    public GitObjectID TargetValue { get; set; }

    /// <summary>The referent of <see cref="ReftableRefValueType.SymRef"/>.</summary>
    public string? SymbolicTarget { get; set; }

    public override ReftableBlockType Type => ReftableBlockType.Ref;

    public override byte ValueType => (byte)this.Kind;

    public override bool IsDeletion => this.Kind == ReftableRefValueType.Deletion;

    public ReftableRefRecord Clone() => (ReftableRefRecord)this.MemberwiseClone();

    public override void GetKey(ReftableBuffer destination)
    {
        destination.Reset();
        destination.AppendUtf8(this.RefName);
    }

    public override int CompareKeyTo(ReftableRecord other) => ReftableBasics.CompareUtf8(this.RefName, ((ReftableRefRecord)other).RefName);

    public override int Encode(Span<byte> destination, GitObjectIDType idType)
    {
        int start = destination.Length;
        int n = ReftableBasics.PutVarInt(destination, this.UpdateIndex);

        if (n < 0)
        {
            return -1;
        }

        destination = destination[n..];

        switch (this.Kind)
        {
            case ReftableRefValueType.SymRef:
                n = EncodeString(destination, this.SymbolicTarget);

                if (n < 0)
                {
                    return -1;
                }

                destination = destination[n..];
                break;
            case ReftableRefValueType.Val2:
                if (!TryEncodeId(ref destination, this.Value, idType) || !TryEncodeId(ref destination, this.TargetValue, idType))
                {
                    return -1;
                }

                break;
            case ReftableRefValueType.Val1:
                if (!TryEncodeId(ref destination, this.Value, idType))
                {
                    return -1;
                }

                break;
            case ReftableRefValueType.Deletion:
                break;
            default:
                throw ReftableException.Api($"invalid ref value type {this.Kind}");
        }

        return start - destination.Length;
    }

    internal static ReftableRefRecord Decode(ReadOnlySpan<byte> key, byte valueType, ReadOnlySpan<byte> input, GitObjectIDType idType,
        out int consumed)
    {
        int start = input.Length;
        var record = new ReftableRefRecord
        {
            RefName = Encoding.UTF8.GetString(key),
            UpdateIndex = DecodeVarInt(ref input),
            Kind = (ReftableRefValueType)valueType,
        };

        switch (record.Kind)
        {
            case ReftableRefValueType.Val1:
                record.Value = DecodeId(ref input, idType);
                break;
            case ReftableRefValueType.Val2:
                record.Value = DecodeId(ref input, idType);
                record.TargetValue = DecodeId(ref input, idType);
                break;
            case ReftableRefValueType.SymRef:
                record.SymbolicTarget = DecodeString(ref input);
                break;
            case ReftableRefValueType.Deletion:
                break;
            default:
                throw ReftableException.Format($"invalid ref value type {valueType}");
        }

        consumed = start - input.Length;
        return record;
    }

    /// <summary>Whether two records are the same. Useful for testing.</summary>
    public bool ValueEquals(ReftableRefRecord other, GitObjectIDType idType)
    {
        if (this.RefName != other.RefName || this.UpdateIndex != other.UpdateIndex || this.Kind != other.Kind)
        {
            return false;
        }

        int size = idType.HashSize;

        return this.Kind switch
        {
            ReftableRefValueType.SymRef => this.SymbolicTarget == other.SymbolicTarget,
            ReftableRefValueType.Val2 => SameId(this.Value, other.Value, size) && SameId(this.TargetValue, other.TargetValue, size),
            ReftableRefValueType.Val1 => SameId(this.Value, other.Value, size),
            _ => true,
        };
    }

    internal static bool SameId(in GitObjectID a, in GitObjectID b, int size) =>
        ((ReadOnlySpan<byte>)a.Id)[..size].SequenceEqual(((ReadOnlySpan<byte>)b.Id)[..size]);

    public override string ToString() => $"{this.RefName}@{this.UpdateIndex} {this.Kind}";
}

/// <summary>The value kinds of a log record.</summary>
internal enum ReftableLogValueType : byte
{
    /// <summary>A tombstone hiding the entry in earlier tables.</summary>
    Deletion = 0,

    /// <summary>A reflog entry.</summary>
    Update = 1,
}

/// <summary>
/// One reflog entry. Keyed by the ref name and the decreasing update index.
/// </summary>
internal sealed class ReftableLogRecord : ReftableRecord
{
    public required string RefName { get; set; }

    /// <summary>The logical timestamp of the transactional update.</summary>
    public ulong UpdateIndex { get; set; }

    public ReftableLogValueType Kind { get; set; }

    public GitObjectID OldId { get; set; }

    public GitObjectID NewId { get; set; }

    public string? Name { get; set; }

    public string? Email { get; set; }

    /// <summary>Seconds since the epoch.</summary>
    public ulong Time { get; set; }

    /// <summary>The time zone as written by git, e.g. +0100 is 100.</summary>
    public short TimeZoneOffset { get; set; }

    public string? Message { get; set; }

    public override ReftableBlockType Type => ReftableBlockType.Log;

    public override byte ValueType => this.IsDeletion ? (byte)0 : (byte)1;

    public override bool IsDeletion => this.Kind == ReftableLogValueType.Deletion;

    public ReftableLogRecord Clone() => (ReftableLogRecord)this.MemberwiseClone();

    public override void GetKey(ReftableBuffer destination)
    {
        destination.Reset();
        destination.AppendUtf8(this.RefName);
        destination.Append(0);

        Span<byte> timestamp = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(timestamp, ~0UL - this.UpdateIndex);
        destination.Append(timestamp);
    }

    public override int CompareKeyTo(ReftableRecord other)
    {
        var log = (ReftableLogRecord)other;
        int cmp = ReftableBasics.CompareUtf8(this.RefName, log.RefName);

        // The update index is stored reversed in the key, so newer entries sort first
        return cmp != 0 ? cmp : log.UpdateIndex.CompareTo(this.UpdateIndex);
    }

    public override int Encode(Span<byte> destination, GitObjectIDType idType)
    {
        if (this.IsDeletion)
        {
            return 0;
        }

        int start = destination.Length;

        if (!TryEncodeId(ref destination, this.OldId, idType) || !TryEncodeId(ref destination, this.NewId, idType))
        {
            return -1;
        }

        int n = EncodeString(destination, this.Name);

        if (n < 0)
        {
            return -1;
        }

        destination = destination[n..];
        n = EncodeString(destination, this.Email);

        if (n < 0)
        {
            return -1;
        }

        destination = destination[n..];
        n = ReftableBasics.PutVarInt(destination, this.Time);

        if (n < 0)
        {
            return -1;
        }

        destination = destination[n..];

        if (destination.Length < 2)
        {
            return -1;
        }

        BinaryPrimitives.WriteInt16BigEndian(destination, this.TimeZoneOffset);
        destination = destination[2..];
        n = EncodeString(destination, this.Message);

        if (n < 0)
        {
            return -1;
        }

        destination = destination[n..];
        return start - destination.Length;
    }

    internal static ReftableLogRecord Decode(ReadOnlySpan<byte> key, byte valueType, ReadOnlySpan<byte> input, GitObjectIDType idType,
        out int consumed)
    {
        if (key.Length <= 9 || key[^9] != 0)
        {
            throw ReftableException.Format("invalid log record key");
        }

        int start = input.Length;
        var record = new ReftableLogRecord
        {
            RefName = Encoding.UTF8.GetString(key[..^9]),
            UpdateIndex = ~0UL - BinaryPrimitives.ReadUInt64BigEndian(key[^8..]),
            Kind = (ReftableLogValueType)valueType,
        };

        if (record.Kind == ReftableLogValueType.Deletion)
        {
            consumed = 0;
            return record;
        }

        if (record.Kind != ReftableLogValueType.Update)
        {
            throw ReftableException.Format($"invalid log value type {valueType}");
        }

        record.OldId = DecodeId(ref input, idType);
        record.NewId = DecodeId(ref input, idType);
        record.Name = DecodeString(ref input);
        record.Email = DecodeString(ref input);
        record.Time = DecodeVarInt(ref input);

        if (input.Length < 2)
        {
            throw ReftableException.Format("truncated log record");
        }

        record.TimeZoneOffset = BinaryPrimitives.ReadInt16BigEndian(input);
        input = input[2..];
        record.Message = DecodeString(ref input);

        consumed = start - input.Length;
        return record;
    }

    /// <summary>Whether two records are the same; null strings equal empty ones.</summary>
    public bool ValueEquals(ReftableLogRecord other, GitObjectIDType idType)
    {
        if (this.RefName != other.RefName || this.UpdateIndex != other.UpdateIndex || this.Kind != other.Kind)
        {
            return false;
        }

        if (this.IsDeletion)
        {
            return true;
        }

        int size = idType.HashSize;

        return (this.Name ?? "") == (other.Name ?? "")
            && this.Time == other.Time
            && this.TimeZoneOffset == other.TimeZoneOffset
            && (this.Email ?? "") == (other.Email ?? "")
            && (this.Message ?? "") == (other.Message ?? "")
            && ReftableRefRecord.SameId(this.OldId, other.OldId, size)
            && ReftableRefRecord.SameId(this.NewId, other.NewId, size);
    }

    public override string ToString() => $"{this.RefName}@{this.UpdateIndex} {this.Kind}";
}

/// <summary>
/// An object ID prefix to the offsets of the ref blocks referring to it.
/// </summary>
internal sealed class ReftableObjRecord : ReftableRecord
{
    /// <summary>The leading bytes of the object ID; the length is constant across a table.</summary>
    public required byte[] HashPrefix { get; set; }

    /// <summary>The file offsets of the ref blocks. Empty when they didn't fit, in which case readers must scan.</summary>
    public ulong[] Offsets { get; set; } = [];

    public override ReftableBlockType Type => ReftableBlockType.Obj;

    public override byte ValueType => this.Offsets.Length is > 0 and < 8 ? (byte)this.Offsets.Length : (byte)0;

    public override bool IsDeletion => false;

    public override void GetKey(ReftableBuffer destination) => destination.Set(this.HashPrefix);

    public override int CompareKeyTo(ReftableRecord other)
    {
        // Equal prefixes: the longer record is the bigger one
        return this.HashPrefix.AsSpan().SequenceCompareTo(((ReftableObjRecord)other).HashPrefix);
    }

    public override int Encode(Span<byte> destination, GitObjectIDType idType)
    {
        int start = destination.Length;
        int n;

        if (this.Offsets.Length is 0 or >= 8)
        {
            n = ReftableBasics.PutVarInt(destination, (ulong)this.Offsets.Length);

            if (n < 0)
            {
                return -1;
            }

            destination = destination[n..];
        }

        if (this.Offsets.Length == 0)
        {
            return start - destination.Length;
        }

        ulong last = 0;

        for (int i = 0; i < this.Offsets.Length; i++)
        {
            n = ReftableBasics.PutVarInt(destination, i == 0 ? this.Offsets[0] : this.Offsets[i] - last);

            if (n < 0)
            {
                return -1;
            }

            destination = destination[n..];
            last = this.Offsets[i];
        }

        return start - destination.Length;
    }

    internal static ReftableObjRecord Decode(ReadOnlySpan<byte> key, byte valueType, ReadOnlySpan<byte> input, out int consumed)
    {
        int start = input.Length;
        ulong count = valueType;

        if (valueType == 0)
        {
            count = DecodeVarInt(ref input);
        }

        // Every offset takes at least a byte, which bounds a corrupt count
        if (count > (ulong)input.Length)
        {
            throw ReftableException.Format("invalid object record offset count");
        }

        var offsets = new ulong[count];
        ulong last = 0;

        for (ulong j = 0; j < count; j++)
        {
            ulong delta = DecodeVarInt(ref input);
            last = offsets[j] = j == 0 ? delta : delta + last;
        }

        consumed = start - input.Length;
        return new ReftableObjRecord { HashPrefix = key.ToArray(), Offsets = offsets };
    }
}

/// <summary>
/// The last key of a block and the block's offset; used internally to speed up lookups.
/// </summary>
internal sealed class ReftableIndexRecord : ReftableRecord
{
    public required byte[] LastKey { get; set; }

    public ulong Offset { get; set; }

    public override ReftableBlockType Type => ReftableBlockType.Index;

    public override byte ValueType => 0;

    public override bool IsDeletion => false;

    public override void GetKey(ReftableBuffer destination) => destination.Set(this.LastKey);

    public override int CompareKeyTo(ReftableRecord other) => this.LastKey.AsSpan().SequenceCompareTo(((ReftableIndexRecord)other).LastKey);

    public override int Encode(Span<byte> destination, GitObjectIDType idType) => ReftableBasics.PutVarInt(destination, this.Offset);

    internal static ReftableIndexRecord Decode(ReadOnlySpan<byte> key, ReadOnlySpan<byte> input, out int consumed)
    {
        int start = input.Length;
        ulong offset = DecodeVarInt(ref input);

        consumed = start - input.Length;
        return new ReftableIndexRecord { LastKey = key.ToArray(), Offset = offset };
    }
}
