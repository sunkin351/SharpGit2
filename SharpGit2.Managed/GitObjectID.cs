using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Security.Cryptography;

using JetBrains.Annotations;

namespace SharpGit2.Managed;

/// <summary>
/// The hash algorithm used to produce a <see cref="GitObjectID"/>.
/// </summary>
/// <remarks>
/// <see cref="SHA1"/> is deliberately the zero value, so that <c>default(GitObjectID)</c> is a valid all-zero SHA-1 ID.
/// </remarks>
[PublicAPI]
public enum GitObjectIDType : byte
{
    /// <summary>SHA-1, producing 20-byte (40 hexadecimal digit) object IDs.</summary>
    SHA1 = 0,

    /// <summary>SHA-256, producing 32-byte (64 hexadecimal digit) object IDs.</summary>
    SHA256 = 1,

    /// <summary>The algorithm used when none is specified. Currently <see cref="SHA1"/>.</summary>
    Default = SHA1
}

/// <summary>
/// A Git object ID: the hash of an object's contents, together with the algorithm that produced it.
/// </summary>
/// <remarks>
/// <para>
/// The ID is stored in a fixed 32-byte buffer regardless of algorithm. For <see cref="GitObjectIDType.SHA1"/> only the
/// first 20 bytes are significant; equality, hashing, comparison, zero-checks and formatting all ignore the rest.
/// </para>
/// <para>
/// The struct is intentionally mutable. Code that changes <see cref="IdType"/> or writes to <see cref="Id"/> directly
/// is responsible for keeping the two consistent.
/// </para>
/// <para>
/// <c>default(GitObjectID)</c> is an all-zero <see cref="GitObjectIDType.Default"/> (SHA-1) ID.
/// </para>
/// </remarks>
[PublicAPI]
public record struct GitObjectID : IComparable<GitObjectID>, IUtf8SpanFormattable, ISpanFormattable
{
    internal const int SHA1HexSize = SHA1.HashSizeInBytes * 2;
    internal const int SHA256HexSize = SHA256.HashSizeInBytes * 2;

    internal const int MaxByteSizeConst = SHA256.HashSizeInBytes;

    /// <summary>The number of hexadecimal digits in the longest supported ID (SHA-256).</summary>
    public static int MaxHexSize => SHA256HexSize;

    /// <summary>The number of bytes in the longest supported ID (SHA-256), and the size of <see cref="Id"/>.</summary>
    public static int MaxByteSize => MaxByteSizeConst;

    /// <summary>The algorithm of this ID. Exposed publicly through <see cref="IdType"/>, which validates assignments.</summary>
    internal GitObjectIDType Type;

    /// <summary>
    /// The raw ID bytes. Always <see cref="MaxByteSize"/> bytes long; for SHA-1 IDs only the first 20 are significant.
    /// </summary>
    public IdByteArray Id;

    /// <summary>
    /// Initialize a GitObjectID to 0 of the specified SHA type.
    /// </summary>
    /// <param name="type">The hash algorithm of the new ID.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="type"/> is not a defined <see cref="GitObjectIDType"/> value.</exception>
    public GitObjectID(GitObjectIDType type)
    {
        if (type is not (GitObjectIDType.SHA1 or GitObjectIDType.SHA256))
        {
            throw new ArgumentOutOfRangeException(nameof(type));
        }

        this.Type = type;
        this.Id = default;
    }

    /// <summary>
    /// Initialize a GitObjectID from a complete, raw ID value.
    /// </summary>
    /// <param name="type">The hash algorithm that produced <paramref name="idBytes"/>.</param>
    /// <param name="idBytes">The raw (not hexadecimal) ID bytes. Must be exactly the hash size of <paramref name="type"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="type"/> is not a defined <see cref="GitObjectIDType"/> value.</exception>
    /// <exception cref="ArgumentException"><paramref name="idBytes"/> is not exactly the hash size of <paramref name="type"/>.</exception>
    public GitObjectID(GitObjectIDType type, ReadOnlySpan<byte> idBytes)
    {
        switch (type)
        {
            case GitObjectIDType.SHA1:
                if (idBytes.Length != SHA1.HashSizeInBytes)
                {
                    throw new ArgumentException(
                        $"A SHA1 object ID must be exactly {SHA1.HashSizeInBytes} bytes long, but {idBytes.Length} bytes were provided.",
                        nameof(idBytes));
                }

                break;
            case GitObjectIDType.SHA256:
                if (idBytes.Length != SHA256.HashSizeInBytes)
                {
                    throw new ArgumentException(
                        $"A SHA256 object ID must be exactly {SHA256.HashSizeInBytes} bytes long, but {idBytes.Length} bytes were provided.",
                        nameof(idBytes));
                }

                break;
            default:
                throw new ArgumentOutOfRangeException(
                    nameof(type),
                    type,
                    "The object ID type must be a defined GitObjectIDType value (SHA1 or SHA256).");
        }

        this = default;
        this.Type = type;
        idBytes.CopyTo(this.Id);
    }

    /// <summary>
    /// The hash algorithm of this ID.
    /// </summary>
    /// <remarks>
    /// Setting this changes how <see cref="Id"/> is interpreted but does not modify the bytes themselves.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value assigned is not a defined <see cref="GitObjectIDType"/> value.</exception>
    public GitObjectIDType IdType
    {
        get => this.Type;
        set
        {
            if (value is not (GitObjectIDType.SHA1 or GitObjectIDType.SHA256))
            {
                Throw();
            }

            this.Type = value;

            static void Throw()
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }
        }
    }

    /// <summary>
    /// Determines whether this ID is equal to another.
    /// </summary>
    /// <param name="other">The ID to compare with.</param>
    /// <returns><see langword="true"/> if both IDs use the same algorithm and have identical significant bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly bool Equals(GitObjectID other)
    {
        return Equals(in this, in other);
    }

    /// <summary>
    /// Determines whether two IDs are equal, without copying either.
    /// </summary>
    /// <param name="first">The first ID.</param>
    /// <param name="second">The second ID.</param>
    /// <returns>
    /// <see langword="true"/> if both IDs use the same algorithm and have identical significant bytes.
    /// IDs with an invalid algorithm value are never equal.
    /// </returns>
    // I don't want dynamic PGO to flag any path in this method as cold, so disable dynamic PGO
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    public static bool Equals(in GitObjectID first, in GitObjectID second)
    {
        if (first.Type != second.Type)
        {
            return false;
        }

        ref byte firstRef = ref Unsafe.As<IdByteArray, byte>(ref Unsafe.AsRef(in first.Id));
        ref byte secondRef = ref Unsafe.As<IdByteArray, byte>(ref Unsafe.AsRef(in second.Id));

        switch (first.Type)
        {
            case GitObjectIDType.SHA1:
                if (Vector128.IsHardwareAccelerated)
                {
                    var cmp = Vector128.LoadUnsafe(ref firstRef, 0) ^ Vector128.LoadUnsafe(ref secondRef, 0);
                    cmp |= Vector128.LoadUnsafe(ref firstRef, 4u) ^ Vector128.LoadUnsafe(ref secondRef, 4u);
                    return Vector128.EqualsAll(cmp, Vector128<byte>.Zero);
                }
                
                return Unsafe.ReadUnaligned<ulong>(ref firstRef) == Unsafe.ReadUnaligned<ulong>(ref secondRef)
                   && Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref firstRef, 8)) == Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref secondRef, 8))
                   && Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref firstRef, 16)) == Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref secondRef, 16));
            case GitObjectIDType.SHA256:
                if (Vector256.IsHardwareAccelerated)
                {
                    return Vector256.LoadUnsafe(ref firstRef) == Vector256.LoadUnsafe(ref secondRef);
                }
                
                if (Vector128.IsHardwareAccelerated)
                {
                    var cmp = Vector128.LoadUnsafe(ref firstRef, 0) ^ Vector128.LoadUnsafe(ref secondRef, 0);
                    cmp |= Vector128.LoadUnsafe(ref firstRef, 16u) ^ Vector128.LoadUnsafe(ref secondRef, 16u);
                    return Vector128.EqualsAll(cmp, Vector128<byte>.Zero);
                }
                
                return Unsafe.ReadUnaligned<ulong>(ref firstRef) == Unsafe.ReadUnaligned<ulong>(ref secondRef)
                   && Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref firstRef, 8)) == Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref secondRef, 8))
                   && Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref firstRef, 16)) == Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref secondRef, 16))
                   && Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref firstRef, 24)) == Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref secondRef, 24));
        }

        return false;
    }

    /// <summary>
    /// Returns a hash code over the significant bytes of the ID, consistent with <see cref="Equals(GitObjectID)"/>.
    /// </summary>
    /// <remarks>
    /// Hash codes are randomized per process and must not be persisted.
    /// </remarks>
    /// <returns>The hash code.</returns>
    public readonly override int GetHashCode()
    {
        HashCode hash = new();

        if (this.Type is GitObjectIDType.SHA1 or GitObjectIDType.SHA256)
        {
            ReadOnlySpan<byte> idSpan = this.Id;

            if (this.Type == GitObjectIDType.SHA1)
                idSpan = idSpan[..SHA1.HashSizeInBytes];

            hash.AddBytes(idSpan);
        }
        else
        {
            hash.Add(this.Type);
        }

        return hash.ToHashCode();
    }

    /// <summary>The text produced when formatting an ID whose algorithm value is not a defined <see cref="GitObjectIDType"/>.</summary>
    private const string InvalidTypeString = "<Invalid ID Type>";

    /// <summary>
    /// Formats the ID as a lowercase hexadecimal string.
    /// </summary>
    /// <returns>
    /// 40 hexadecimal digits for SHA-1, or 64 for SHA-256. <c>"&lt;Invalid ID Type&gt;"</c> if the algorithm value is not valid.
    /// </returns>
    public readonly override string ToString()
    {
        if (this.Type is not GitObjectIDType.SHA1 and not GitObjectIDType.SHA256)
        {
            return InvalidTypeString;
        }

        ReadOnlySpan<byte> span = this.Id;

        if (this.Type != GitObjectIDType.SHA256)
            span = span[..SHA1.HashSizeInBytes];

        return Convert.ToHexStringLower(span);
    }

    /// <summary>
    /// Formats the ID as a lowercase hexadecimal string. Implements <see cref="IFormattable"/>.
    /// </summary>
    /// <remarks>
    /// Format specifiers and format providers are not currently supported, so this always returns the same string as <see cref="ToString()"/>.
    /// </remarks>
    /// <param name="format">Presently ignored.</param>
    /// <param name="formatProvider">Presently ignored.</param>
    /// <returns>
    /// 40 hexadecimal digits for SHA-1, or 64 for SHA-256. <c>"&lt;Invalid ID Type&gt;"</c> if the algorithm value is not valid.
    /// </returns>
    public readonly string ToString(string? format, IFormatProvider? formatProvider)
    {
        return this.ToString();
    }

    /// <summary>
    /// Formats the ID as lowercase hexadecimal into a character span.
    /// </summary>
    /// <param name="destination">The span to write to.</param>
    /// <param name="charsWritten">The number of characters written, or 0 if <paramref name="destination"/> was too small.</param>
    /// <param name="format">Presently ignored.</param>
    /// <param name="provider">Presently ignored.</param>
    /// <returns>
    /// <see langword="true"/> if the output fit in <paramref name="destination"/>; otherwise <see langword="false"/>.
    /// Output matches <see cref="ToString()"/>, including the text produced for an invalid algorithm value.
    /// </returns>
    public readonly bool TryFormat(
        Span<char> destination,
        out int charsWritten,
        ReadOnlySpan<char> format = default,
        IFormatProvider? provider = null)
    {
        if (this.Type is not GitObjectIDType.SHA1 and not GitObjectIDType.SHA256)
        {
            if (InvalidTypeString.TryCopyTo(destination))
            {
                charsWritten = InvalidTypeString.Length;
                return true;
            }

            charsWritten = 0;
            return false;
        }

        ReadOnlySpan<byte> idSpan = this.Id;

        if (this.Type == GitObjectIDType.SHA1)
            idSpan = idSpan[..SHA1.HashSizeInBytes];

        return Convert.TryToHexStringLower(idSpan, destination, out charsWritten);
    }

    /// <summary>
    /// Formats the ID as lowercase hexadecimal into a UTF-8 byte span.
    /// </summary>
    /// <param name="utf8Destination">The span to write to.</param>
    /// <param name="bytesWritten">The number of bytes written, or 0 if <paramref name="utf8Destination"/> was too small.</param>
    /// <param name="format">Presently ignored.</param>
    /// <param name="provider">Presently ignored.</param>
    /// <returns>
    /// <see langword="true"/> if the output fit in <paramref name="utf8Destination"/>; otherwise <see langword="false"/>.
    /// Output matches <see cref="ToString()"/>, including the text produced for an invalid algorithm value.
    /// </returns>
    public readonly bool TryFormat(
        Span<byte> utf8Destination,
        out int bytesWritten,
        ReadOnlySpan<char> format = default,
        IFormatProvider? provider = null)
    {
        if (this.Type is not (GitObjectIDType.SHA1 or GitObjectIDType.SHA256))
        {
            var invalidTypeString = "<Invalid ID Type>"u8;
            if (invalidTypeString.TryCopyTo(utf8Destination))
            {
                bytesWritten = invalidTypeString.Length;
                return true;
            }

            bytesWritten = 0;
            return false;
        }

        ReadOnlySpan<byte> idSpan = this.Id;

        if (this.Type == GitObjectIDType.SHA1)
            idSpan = idSpan[..SHA1.HashSizeInBytes];

        return Convert.TryToHexStringLower(idSpan, utf8Destination, out bytesWritten);
    }

    /// <summary>
    /// Compares this ID to another.
    /// </summary>
    /// <param name="other">The ID to compare with.</param>
    /// <returns>
    /// A negative value if this ID sorts before <paramref name="other"/>, zero if they sort equally, or a positive value if it sorts after.
    /// Only the sign of the result is meaningful. See <see cref="CompareTo(in GitObjectID, in GitObjectID)"/> for the ordering.
    /// </returns>
    public readonly int CompareTo(GitObjectID other)
    {
        return CompareTo(in this, in other);
    }

    /// <summary>
    /// Compares two IDs, without copying either.
    /// </summary>
    /// <remarks>
    /// IDs are ordered first by algorithm (SHA-1 before SHA-256), then lexicographically by their significant bytes,
    /// treated as unsigned. Within one algorithm this matches the order of the IDs' hexadecimal representations.
    /// Two IDs sharing an invalid algorithm value compare as equal.
    /// </remarks>
    /// <param name="left">The first ID.</param>
    /// <param name="right">The second ID.</param>
    /// <returns>
    /// A negative value if <paramref name="left"/> sorts before <paramref name="right"/>, zero if they sort equally,
    /// or a positive value if it sorts after. Only the sign of the result is meaningful.
    /// </returns>
    // I don't want dynamic PGO to flag any path in this method as cold, so disable dynamic PGO
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    public static int CompareTo(in GitObjectID left, in GitObjectID right)
    {
        var type = left.Type;

        if (type < right.Type)
            return -1;

        if (type > right.Type)
            return 1;

        if (type is GitObjectIDType.SHA1 or GitObjectIDType.SHA256)
        {
            if (Vector256.IsHardwareAccelerated)
            {
                Debug.Assert(Vector256<byte>.Count == Unsafe.SizeOf<IdByteArray>());

                var lVec = Vector256.Create<byte>(left.Id);
                var rVec = Vector256.Create<byte>(right.Id);

                if (type == GitObjectIDType.SHA1)
                {
                    // Let's assume any bytes beyond the end of an SHA1 hash are garbage, and ignore them
                    var sha1Mask = Vector256.Create(uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue, 0, 0, 0).AsByte();
                    lVec &= sha1Mask;
                    rVec &= sha1Mask;
                }

                if (!Vector256.EqualsAll(lVec, rVec))
                {
                    int idx = Vector256.IndexOfWhereAllBitsSet(~Vector256.Equals(lVec, rVec));

                    return left.Id[idx] - right.Id[idx];
                }
            }
            else if (Vector128.IsHardwareAccelerated)
            {
                Debug.Assert(Vector128<byte>.Count * 2 == Unsafe.SizeOf<IdByteArray>());

                ref byte leftRef = ref Unsafe.As<IdByteArray, byte>(ref Unsafe.AsRef(in left.Id));
                ref byte rightRef = ref Unsafe.As<IdByteArray, byte>(ref Unsafe.AsRef(in right.Id));

                var lVec = Vector128.LoadUnsafe(in leftRef, 0);
                var rVec = Vector128.LoadUnsafe(in rightRef, 0);

                if (!Vector128.EqualsAll(lVec, rVec))
                {
                    int idx = Vector128.IndexOfWhereAllBitsSet(~Vector128.Equals(lVec, rVec));

                    return Unsafe.Add(ref leftRef, idx) - Unsafe.Add(ref rightRef, idx);
                }

                lVec = Vector128.LoadUnsafe(in leftRef, 16);
                rVec = Vector128.LoadUnsafe(in rightRef, 16);

                if (type == GitObjectIDType.SHA1)
                {
                    var mask = Vector128.Create(uint.MaxValue, 0, 0, 0).AsByte();
                    lVec &= mask;
                    rVec &= mask;
                }

                if (!Vector128.EqualsAll(lVec, rVec))
                {
                    int idx = Vector128.IndexOfWhereAllBitsSet(~Vector128.Equals(lVec, rVec)) + 16;

                    return Unsafe.Add(ref leftRef, idx) - Unsafe.Add(ref rightRef, idx);
                }
            }
            else
            {
                // Let's assume any bytes beyond the end of an SHA1 hash are garbage, and ignore them
                int size = type.HashSize;
                Debug.Assert((uint)size <= (uint)Unsafe.SizeOf<IdByteArray>());

                ref byte leftRef = ref Unsafe.As<IdByteArray, byte>(ref Unsafe.AsRef(in left.Id));
                ref byte rightRef = ref Unsafe.As<IdByteArray, byte>(ref Unsafe.AsRef(in right.Id));

                while (size >= nuint.Size)
                {
                    if (Unsafe.ReadUnaligned<nuint>(ref leftRef) != Unsafe.ReadUnaligned<nuint>(ref rightRef))
                    {
                        break;
                    }

                    leftRef = ref Unsafe.Add(ref leftRef, nuint.Size);
                    rightRef = ref Unsafe.Add(ref rightRef, nuint.Size);
                    size -= nuint.Size;
                }

                while (size > 0)
                {
                    int leftVar = leftRef;
                    int rightVar = rightRef;

                    if (leftVar != rightVar)
                    {
                        return leftVar - rightVar;
                    }

                    leftRef = ref Unsafe.Add(ref leftRef, 1);
                    rightRef = ref Unsafe.Add(ref rightRef, 1);
                    size -= 1;
                }
            }
        }

        return 0;
    }

    /// <summary>
    /// Whether every significant byte of the ID is zero.
    /// </summary>
    /// <exception cref="InvalidOperationException">The algorithm value of this ID is not a defined <see cref="GitObjectIDType"/> value.</exception>
    public readonly bool IsZero
    {
        get
        {
            ref byte reference = ref Unsafe.As<IdByteArray, byte>(ref Unsafe.AsRef(in this.Id));
            
            switch (this.Type)
            {
                case GitObjectIDType.SHA1:
                {
                    if (Vector128.IsHardwareAccelerated)
                    {
                        Vector128<byte> value = Vector128.LoadUnsafe(ref reference, 0);
                        value |= Vector128.LoadUnsafe(ref reference, 4u);

                        return Vector128.EqualsAll(value, Vector128<byte>.Zero);
                    }
                    
                    // Always supply a fallback for vectorized code paths.
                    return Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref reference, 0)) == 0
                        && Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref reference, 8)) == 0
                        && Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref reference, 16)) == 0;
                }
                case GitObjectIDType.SHA256:
                {
                    if (Vector256.IsHardwareAccelerated)
                    {
                        Vector256<byte> value = Vector256.LoadUnsafe(ref reference, 0);
                        return Vector256.EqualsAll(value, Vector256<byte>.Zero);
                    }

                    if (Vector128.IsHardwareAccelerated)
                    {
                        Vector128<byte> value = Vector128.LoadUnsafe(ref reference, 0);
                        value |= Vector128.LoadUnsafe(ref reference, 16u);
                        return Vector128.EqualsAll(value, Vector128<byte>.Zero);
                    }

                    // Always supply a fallback for vectorized code paths.
                    return Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref reference, 0)) == 0
                           && Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref reference, 8)) == 0
                           && Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref reference, 16)) == 0
                           && Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref reference, 24)) == 0;
                }
                default:
                    throw new InvalidOperationException("Invalid type value for GitObjectID");
            }
        }
    }

    /// <summary>
    /// Parses a full-length hexadecimal string into an ID.
    /// </summary>
    /// <param name="hexString">The hexadecimal digits, in either case. Must be exactly the hex length of <paramref name="type"/> (40 for SHA-1, 64 for SHA-256).</param>
    /// <param name="type">The hash algorithm the string represents.</param>
    /// <returns>The parsed ID.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="type"/> is not a defined <see cref="GitObjectIDType"/> value.</exception>
    /// <exception cref="ArgumentException"><paramref name="hexString"/> is the wrong length, or contains characters that are not hexadecimal digits.</exception>
    public static GitObjectID Parse(ReadOnlySpan<char> hexString, GitObjectIDType type = GitObjectIDType.Default)
    {
        int hexSize = type.HexSize;
        if (hexString.Length != hexSize)
        {
            throw new ArgumentException("Invalid Hex String Length!", nameof(hexString));
        }

        GitObjectID result = default;
        result.Type = type;
        var status = Convert.FromHexString(hexString, result.Id, out int consumed, out int written);

        if (status == OperationStatus.InvalidData)
        {
            throw new ArgumentException("Invalid Hex String Content!", nameof(hexString));
        }
        
        Debug.Assert(status == OperationStatus.Done
                     && consumed == hexString.Length
                     && written == type.HashSize);

        return result;
    }

    /// <summary>
    /// Parses a full-length UTF-8 hexadecimal string into an ID.
    /// </summary>
    /// <param name="utf8HexString">The UTF-8 hexadecimal digits, in either case. Must be exactly the hex length of <paramref name="type"/> (40 for SHA-1, 64 for SHA-256).</param>
    /// <param name="type">The hash algorithm the string represents.</param>
    /// <returns>The parsed ID.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="type"/> is not a defined <see cref="GitObjectIDType"/> value.</exception>
    /// <exception cref="ArgumentException"><paramref name="utf8HexString"/> is the wrong length, or contains bytes that are not hexadecimal digits.</exception>
    public static GitObjectID Parse(ReadOnlySpan<byte> utf8HexString, GitObjectIDType type = GitObjectIDType.Default)
    {
        int hexSize = type.HexSize;
        if (utf8HexString.Length != hexSize)
        {
            throw new ArgumentException("Invalid Hex String Length!");
        }

        GitObjectID result = default;
        result.Type = type;

        var status = Convert.FromHexString(
            utf8HexString,
            result.Id,
            out int consumed,
            out int written);

        if (status == OperationStatus.InvalidData)
        {
            throw new ArgumentException("Invalid Hex String Content!");
        }

        Debug.Assert(status == OperationStatus.Done
                     && consumed == utf8HexString.Length
                     && written == type.HashSize);

        return result;
    }

    /// <summary>
    /// Attempts to parse a full-length hexadecimal string into an ID.
    /// </summary>
    /// <param name="hexString">The hexadecimal digits, in either case. Must be exactly the hex length of <paramref name="type"/> (40 for SHA-1, 64 for SHA-256).</param>
    /// <param name="id">The parsed ID, or <c>default</c> if parsing failed.</param>
    /// <param name="type">The hash algorithm the string represents.</param>
    /// <returns><see langword="true"/> if <paramref name="hexString"/> was parsed; <see langword="false"/> if it was the wrong length or not hexadecimal.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="type"/> is not a defined <see cref="GitObjectIDType"/> value.</exception>
    public static bool TryParse(
        ReadOnlySpan<char> hexString,
        out GitObjectID id,
        GitObjectIDType type = GitObjectIDType.Default)
    {
        id = default;
        
        int hexSize = type.HexSize;
        if (hexString.Length != hexSize)
        {
            return false;
        }

        id.Type = type;
        var status = Convert.FromHexString(hexString, id.Id, out int consumed, out int written);

        if (status == OperationStatus.InvalidData)
        {
            id = default;
            return false;
        }
        
        Debug.Assert(status == OperationStatus.Done
                     && consumed == hexString.Length
                     && written == type.HashSize);

        return true;
    }
    
    /// <summary>
    /// Attempts to parse a full-length UTF-8 hexadecimal string into an ID.
    /// </summary>
    /// <param name="utf8HexString">The UTF-8 hexadecimal digits, in either case. Must be exactly the hex length of <paramref name="type"/> (40 for SHA-1, 64 for SHA-256).</param>
    /// <param name="id">The parsed ID, or <c>default</c> if parsing failed.</param>
    /// <param name="type">The hash algorithm the string represents.</param>
    /// <returns><see langword="true"/> if <paramref name="utf8HexString"/> was parsed; <see langword="false"/> if it was the wrong length or not hexadecimal.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="type"/> is not a defined <see cref="GitObjectIDType"/> value.</exception>
    public static bool TryParse(
        ReadOnlySpan<byte> utf8HexString,
        out GitObjectID id,
        GitObjectIDType type = GitObjectIDType.Default)
    {
        id = default;

        int hexSize = type.HexSize;
        if (utf8HexString.Length != hexSize)
        {
            return false;
        }

        id.Type = type;
        var status = Convert.FromHexString(utf8HexString, id.Id, out var consumed, out var written);

        if (status == OperationStatus.InvalidData)
        {
            id = default;
            return false;
        }

        Debug.Assert(status == OperationStatus.Done
                     && consumed == utf8HexString.Length
                     && written == type.HashSize);

        return true;
    }
    
    /// <summary>
    /// Attempts to parse an abbreviated hexadecimal string into an ID holding just that prefix.
    /// </summary>
    /// <remarks>
    /// The prefix occupies the start of <paramref name="id"/>; all remaining bits are zero, including the low half of the
    /// last byte when the prefix has an odd number of digits. <paramref name="nibblePrefixLength"/> records how many
    /// digits are meaningful.
    /// </remarks>
    /// <param name="hexString">The hexadecimal digits, in either case. Must be non-empty and no longer than the hex length of <paramref name="type"/>.</param>
    /// <param name="id">The prefix ID, with its algorithm set to <paramref name="type"/>, or <c>default</c> if parsing failed.</param>
    /// <param name="nibblePrefixLength">The number of hexadecimal digits parsed, or 0 if parsing failed.</param>
    /// <param name="type">The hash algorithm the prefix belongs to.</param>
    /// <returns><see langword="true"/> if <paramref name="hexString"/> was parsed; <see langword="false"/> if it was empty, too long, or not hexadecimal.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="type"/> is not a defined <see cref="GitObjectIDType"/> value.</exception>
    public static bool TryParsePrefix(ReadOnlySpan<char> hexString, out GitObjectID id, out ushort nibblePrefixLength, GitObjectIDType type)
    {
        id = default;
        nibblePrefixLength = 0;

        if (hexString.IsEmpty || hexString.Length > type.HexSize)
        {
            return false;
        }

        Span<byte> output = id.Id;

        id.Type = type;
        var status = Convert.FromHexString(hexString, output, out int consumed, out int written);

        switch (status)
        {
            case OperationStatus.Done:
                nibblePrefixLength = (ushort)hexString.Length;
                return true;
            case OperationStatus.NeedMoreData:

                Debug.Assert(consumed == hexString.Length - 1);

                status = Convert.FromHexString([hexString[^1], '0'], output.Slice(written), out _, out _);

                if (status == OperationStatus.Done)
                {
                    goto case OperationStatus.Done;
                }

                goto default;

            default:
                id = default;
                return false;
        }
    }

    /// <summary>
    /// Attempts to parse an abbreviated UTF-8 hexadecimal string into an ID holding just that prefix.
    /// </summary>
    /// <remarks>
    /// The prefix occupies the start of <paramref name="id"/>; all remaining bits are zero, including the low half of the
    /// last byte when the prefix has an odd number of digits. <paramref name="nibblePrefixLength"/> records how many
    /// digits are meaningful.
    /// </remarks>
    /// <param name="utf8HexString">The UTF-8 hexadecimal digits, in either case. Must be non-empty and no longer than the hex length of <paramref name="type"/>.</param>
    /// <param name="id">The prefix ID, with its algorithm set to <paramref name="type"/>, or <c>default</c> if parsing failed.</param>
    /// <param name="nibblePrefixLength">The number of hexadecimal digits parsed, or 0 if parsing failed.</param>
    /// <param name="type">The hash algorithm the prefix belongs to.</param>
    /// <returns><see langword="true"/> if <paramref name="utf8HexString"/> was parsed; <see langword="false"/> if it was empty, too long, or not hexadecimal.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="type"/> is not a defined <see cref="GitObjectIDType"/> value.</exception>
    public static bool TryParsePrefix(ReadOnlySpan<byte> utf8HexString, out GitObjectID id, out ushort nibblePrefixLength, GitObjectIDType type)
    {
        id = default;
        nibblePrefixLength = 0;

        if (utf8HexString.IsEmpty || utf8HexString.Length > type.HexSize)
        {
            return false;
        }

        Span<byte> output = id.Id;

        id.Type = type;
        var status = Convert.FromHexString(utf8HexString, output, out int consumed, out int written);

        switch (status)
        {
            case OperationStatus.Done:
                nibblePrefixLength = (ushort)utf8HexString.Length;
                return true;
            case OperationStatus.NeedMoreData:

                Debug.Assert(consumed == utf8HexString.Length - 1);

                status = Convert.FromHexString([utf8HexString[^1], (byte)'0'], output.Slice(written), out _, out _);

                if (status == OperationStatus.Done)
                {
                    goto case OperationStatus.Done;
                }

                goto default;

            default:
                id = default;
                return false;
        }
    }

    /// <summary>
    /// Copies a set prefix length into a new instance, zeroing the rest.
    /// </summary>
    /// <remarks>
    /// Internal use only. Callers are expected to verify that the prefix length is sane for the ID type.
    /// </remarks>
    /// <param name="id">The instance whose prefix to take from</param>
    /// <param name="prefixLength">The length of prefix to copy</param>
    /// <returns>A new instance containing the prefix, with the remaining data zeroed</returns>
    /// <exception cref="ArgumentOutOfRangeException">The prefix length was greater than the ID struct length</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static GitObjectID CopyPrefix(in GitObjectID id, ushort prefixLength)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(prefixLength, 64); // Memory safety guarantee for the mask data
        Debug.Assert(prefixLength >= Constants.MinimumObjectIDPrefixLength);

        Unsafe.SkipInit(out GitObjectID result);

        if (Vector256.IsHardwareAccelerated)
        {
            result.Type = id.Type;

            ref readonly byte maskSource = ref MemoryMarshal.GetReference(CopyPrefixMaskData);

            var data = Vector256.Create<byte>(id.Id);

            data &= Vector256.LoadUnsafe(in maskSource, (nuint)prefixLength * 32);

            data.CopyTo(result.Id);
        }
        else if (Vector128.IsHardwareAccelerated)
        {
            result.Type = id.Type;

            ref readonly byte maskSource = ref MemoryMarshal.GetReference(CopyPrefixMaskData);

            ReadOnlySpan<byte> sourceSpan = id.Id;

            var data1 = Vector128.Create(sourceSpan);
            var data2 = Vector128.Create(sourceSpan[16..]);

            data1 &= Vector128.LoadUnsafe(in maskSource, (nuint)prefixLength * 32);
            data2 &= Vector128.LoadUnsafe(in maskSource, (nuint)prefixLength * 32 + 16);

            Span<byte> destSpan = result.Id;
            data1.CopyTo(destSpan);
            data2.CopyTo(destSpan[16..]);
        }
        else
        {
            result = default;
            result.Type = id.Type;

            int bytes = prefixLength / 2;
            ((ReadOnlySpan<byte>)id.Id).Slice(0, bytes).CopyTo(result.Id);

            if (bytes < MaxByteSize && int.IsOddInteger(prefixLength))
            {
                result.Id[bytes] = (byte)(id.Id[bytes] & 0xF0);
            }
        }

        return result;
    }

    /// <summary>
    /// Compares the raw bytes of an ID with that found in a storage medium.
    /// </summary>
    /// <remarks>
    /// Internal use only. Callers are expected to verify that arguments are sane.
    /// </remarks>
    /// <param name="id">The ID to compare against.</param>
    /// <param name="rawId">The raw (not hexadecimal) ID bytes as stored. Must contain at least <c>ceil(prefixLength / 2)</c> bytes.</param>
    /// <param name="prefixLength">The number of leading hexadecimal digits (nibbles) to compare. An odd value compares only the high half of the last byte.</param>
    /// <returns><see langword="true"/> if the first <paramref name="prefixLength"/> digits of both IDs are identical.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="prefixLength"/> is zero, negative or greater than <see cref="MaxHexSize"/>, or <paramref name="rawId"/> is too short.
    /// </exception>
    internal static bool RawEqualsCompare(in GitObjectID id, ReadOnlySpan<byte> rawId, int prefixLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(prefixLength);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(prefixLength, MaxHexSize);

        int byteLength = prefixLength / 2;
        ReadOnlySpan<byte> idSpan = id.Id;

        if (!idSpan.Slice(0, byteLength).SequenceEqual(rawId.Slice(0, byteLength)))
        {
            return false;
        }

        if (int.IsOddInteger(prefixLength))
        {
            return (rawId[byteLength] & 0xf0) == (idSpan[byteLength] & 0xf0);
        }

        return true;
    }

    /// <summary>
    /// A fixed-size inline buffer of <see cref="MaxByteSize"/> bytes holding the raw bytes of an ID.
    /// </summary>
    [InlineArray(SHA256.HashSizeInBytes)]
    public struct IdByteArray
    {
        /// <summary>Marks the element type of the inline array. Not intended to be used directly; index or slice the buffer instead.</summary>
        public byte Element;
    }

    /// <summary>
    /// This is the masking data needed to implement vectorized <see cref="CopyPrefix(in GitObjectID, ushort)"/>.
    /// Prefix lengths less than 4 are not supported, so those lines are completely zeroed.
    /// </summary>
    private static ReadOnlySpan<byte> CopyPrefixMaskData => [
        0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xf0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xf0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xf0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xf0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xf0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xf0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xf0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xf0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xf0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xf0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xf0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xf0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xf0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xf0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xf0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xf0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xf0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xf0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xf0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xf0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xf0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xf0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xf0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xf0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xf0, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x00, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xf0, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x00, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xf0, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x00, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xf0, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x00, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xf0, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x00,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xf0,
        0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff
    ];
}