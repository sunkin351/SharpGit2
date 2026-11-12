using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;

namespace SharpGit2.Managed.ReferenceDB.RefTable;

/// <summary>
/// The block types of a reftable. A block starts with its type byte.
/// </summary>
internal enum ReftableBlockType : byte
{
    /// <summary>Accept any block type when reading.</summary>
    Any = 0,
    Log = (byte)'g',
    Index = (byte)'i',
    Ref = (byte)'r',
    Obj = (byte)'o',
}

/// <summary>
/// Shared helpers of the reftable library: varint and key coding, and the table list format.
/// </summary>
internal static class ReftableBasics
{
    internal const int MaxRestarts = (1 << 16) - 1;
    internal const int DefaultBlockSize = 4096;
    internal const byte DefaultGeometricFactor = 2;

    internal const uint FormatIdSha1 = 0x73686131; // "sha1"
    internal const uint FormatIdSha256 = 0x73323536; // "s256"

    internal static ReadOnlySpan<byte> Magic => "REFT"u8;

    /// <summary>Size of the file header for a format version.</summary>
    internal static int HeaderSize(int version) => version switch
    {
        1 => 24,
        2 => 28,
        _ => throw new UnreachableException($"reftable version {version}"),
    };

    /// <summary>Size of the file footer for a format version.</summary>
    internal static int FooterSize(int version) => version switch
    {
        1 => 68,
        2 => 72,
        _ => throw new UnreachableException($"reftable version {version}"),
    };

    /// <summary>Version 1 only supports SHA-1; version 2 records the hash in the header.</summary>
    internal static int FormatVersion(GitObjectIDType idType) => idType == GitObjectIDType.SHA1 ? 1 : 2;

    internal static bool IsBlockType(byte type) => (ReftableBlockType)type is ReftableBlockType.Ref
        or ReftableBlockType.Log or ReftableBlockType.Obj or ReftableBlockType.Index;

    /// <summary>
    /// Decodes a varint. Returns the number of bytes read, or -1 when the input is truncated or
    /// the value overflows.
    /// </summary>
    /// <remarks>
    /// Whenever the 0x80 bit is set the remainder cannot be 0, so encoding subtracts 1 and decoding adds it back,
    /// which saves a byte in some edge cases.
    /// </remarks>
    internal static int GetVarInt(ReadOnlySpan<byte> input, out ulong value)
    {
        value = 0;

        if (input.IsEmpty)
        {
            return -1;
        }

        int position = 0;
        byte c = input[position++];
        ulong result = (ulong)(c & 0x7f);

        while ((c & 0x80) != 0)
        {
            result += 1;

            if (result == 0 || (result & (~0UL << (64 - 7))) != 0)
            {
                return -1; // overflow
            }

            if (position >= input.Length)
            {
                return -1;
            }

            c = input[position++];
            result = (result << 7) + (ulong)(c & 0x7f);
        }

        value = result;
        return position;
    }

    /// <summary>
    /// Encodes a varint. Returns the number of bytes written, or -1 when <paramref name="destination"/>
    /// is too small.
    /// </summary>
    internal static int PutVarInt(Span<byte> destination, ulong value)
    {
        Span<byte> varint = stackalloc byte[10];
        int position = varint.Length - 1;

        varint[position] = (byte)(value & 0x7f);

        while ((value >>= 7) != 0)
        {
            varint[--position] = (byte)(0x80 | (--value & 0x7f));
        }

        int length = varint.Length - position;

        if (destination.Length < length)
        {
            return -1;
        }

        varint[position..].CopyTo(destination);
        return length;
    }

    /// <summary>
    /// Encodes <paramref name="key"/> prefix-compressed against <paramref name="previousKey"/>.
    /// Returns the number of bytes written or -1 when it doesn't fit.
    /// </summary>
    internal static int EncodeKey(Span<byte> destination, ReadOnlySpan<byte> previousKey, ReadOnlySpan<byte> key, byte extra,
        out bool isRestart)
    {
        int prefixLength = previousKey.CommonPrefixLength(key);
        int suffixLength = key.Length - prefixLength;
        int start = destination.Length;

        isRestart = prefixLength == 0;

        int n = PutVarInt(destination, (ulong)prefixLength);

        if (n < 0)
        {
            return -1;
        }

        destination = destination[n..];
        n = PutVarInt(destination, ((ulong)suffixLength << 3) | extra);

        if (n < 0)
        {
            return -1;
        }

        destination = destination[n..];

        if (destination.Length < suffixLength)
        {
            return -1;
        }

        key[prefixLength..].CopyTo(destination);
        destination = destination[suffixLength..];

        return start - destination.Length;
    }

    /// <summary>Decodes a record's key lengths. Returns the number of bytes read or -1.</summary>
    internal static int DecodeKeyLength(ReadOnlySpan<byte> input, out ulong prefixLength, out ulong suffixLength, out byte extra)
    {
        int start = input.Length;

        suffixLength = 0;
        extra = 0;

        int n = GetVarInt(input, out prefixLength);

        if (n < 0)
        {
            return -1;
        }

        input = input[n..];
        n = GetVarInt(input, out suffixLength);

        if (n <= 0)
        {
            return -1;
        }

        input = input[n..];
        extra = (byte)(suffixLength & 0x7);
        suffixLength >>= 3;

        return start - input.Length;
    }

    /// <summary>
    /// Decodes a key into <paramref name="lastKey"/>, which must hold the preceding record's key.
    /// Returns the number of bytes read or -1.
    /// </summary>
    internal static int DecodeKey(ReftableBuffer lastKey, out byte extra, ReadOnlySpan<byte> input)
    {
        int start = input.Length;
        int n = DecodeKeyLength(input, out ulong prefixLength, out ulong suffixLength, out extra);

        if (n < 0)
        {
            return -1;
        }

        input = input[n..];

        if ((ulong)input.Length < suffixLength || prefixLength > (ulong)lastKey.Length)
        {
            return -1;
        }

        lastKey.SetLength((int)prefixLength);
        lastKey.Append(input[..(int)suffixLength]);
        input = input[(int)suffixLength..];

        return start - input.Length;
    }

    /// <summary>
    /// Compares two strings in the order of their UTF-8 encodings, which is the reftable key order.
    /// UTF-16 ordinal order only differs for surrogates against U+E000..U+FFFF.
    /// </summary>
    internal static int CompareUtf8(string a, string b)
    {
        int length = Math.Min(a.Length, b.Length);
        int common = a.AsSpan(0, length).CommonPrefixLength(b.AsSpan(0, length));

        if (common == length)
        {
            return a.Length.CompareTo(b.Length);
        }

        return CodePointOrder(a[common]).CompareTo(CodePointOrder(b[common]));

        static int CodePointOrder(char c) => c >= 0xE000 ? c - 0x800 : c >= 0xD800 ? c + 0x2000 : c;
    }

    internal static void WriteUInt24BigEndian(Span<byte> destination, uint value)
    {
        destination[0] = (byte)(value >> 16);
        destination[1] = (byte)(value >> 8);
        destination[2] = (byte)value;
    }

    internal static uint ReadUInt24BigEndian(ReadOnlySpan<byte> source) => (uint)source[0] << 16 | (uint)source[1] << 8 | source[2];

    internal static ushort ReadUInt16BigEndian(ReadOnlySpan<byte> source) => BinaryPrimitives.ReadUInt16BigEndian(source);

    /// <summary>
    /// Parses <c>tables.list</c>: newline terminated names, empty ones discarded. A last name
    /// without its newline is a format error.
    /// </summary>
    internal static List<string> ParseNames(ReadOnlySpan<byte> buffer)
    {
        var names = new List<string>();

        while (!buffer.IsEmpty)
        {
            int newline = buffer.IndexOf((byte)'\n');

            if (newline < 0)
            {
                throw ReftableException.Format("tables.list does not end with a newline");
            }

            if (newline > 0)
            {
                names.Add(Encoding.UTF8.GetString(buffer[..newline]));
            }

            buffer = buffer[(newline + 1)..];
        }

        return names;
    }
}

/// <summary>A growable byte buffer for keys and scratch data.</summary>
[DebuggerDisplay("{System.Text.Encoding.UTF8.GetString(Span)}")]
internal sealed class ReftableBuffer
{
    private byte[] buffer;

    public ReftableBuffer(int capacity = 0)
    {
        this.buffer = capacity == 0 ? [] : new byte[capacity];
    }

    public int Length { get; private set; }

    public ReadOnlySpan<byte> Span => this.buffer.AsSpan(0, this.Length);

    public void Reset() => this.Length = 0;

    /// <summary>Shortens the buffer.</summary>
    public void SetLength(int length)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, this.Length);
        this.Length = length;
    }

    public void Append(ReadOnlySpan<byte> data)
    {
        int required = this.Length + data.Length;

        if (required > this.buffer.Length)
        {
            Array.Resize(ref this.buffer, Math.Max(required, Math.Max(16, this.buffer.Length * 2)));
        }

        data.CopyTo(this.buffer.AsSpan(this.Length));
        this.Length = required;
    }

    public void Append(byte value) => this.Append([value]);

    public void Set(ReadOnlySpan<byte> data)
    {
        this.Length = 0;
        this.Append(data);
    }

    public void AppendUtf8(string value)
    {
        int count = Encoding.UTF8.GetByteCount(value);
        int required = this.Length + count;

        if (required > this.buffer.Length)
        {
            Array.Resize(ref this.buffer, Math.Max(required, Math.Max(16, this.buffer.Length * 2)));
        }

        Encoding.UTF8.GetBytes(value, this.buffer.AsSpan(this.Length));
        this.Length = required;
    }

    public byte[] ToArray() => this.Span.ToArray();
}
