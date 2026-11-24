using JetBrains.Annotations;

namespace SharpGit2.Managed.ObjectDB;

/// <summary>
/// An abbreviated object ID to look up with <see cref="GitObjectDatabase.ExpandIDs"/>.
/// </summary>
/// <param name="Prefix">An ID holding the prefix. Only the first <paramref name="PrefixLength"/> hexadecimal digits are significant.</param>
/// <param name="PrefixLength">The number of significant hexadecimal digits in <paramref name="Prefix"/>. Odd lengths are allowed.</param>
/// <param name="RequiredType">
/// The type the object must have to be considered a match, or <see cref="GitObjectType.Any"/> to accept any type.
/// </param>
[PublicAPI]
public readonly record struct GitObjectIDExpandQuery(
    GitObjectID Prefix,
    ushort PrefixLength,
    GitObjectType RequiredType = GitObjectType.Any)
{
    /// <summary>
    /// Creates a query from an abbreviated hexadecimal object ID.
    /// </summary>
    /// <remarks>
    /// This does not throw if <paramref name="hex"/> is not a valid prefix (empty, too long or not hexadecimal).
    /// The resulting query is reported as <see cref="GitObjectIDExpandStatus.InvalidPrefix"/> by
    /// <see cref="GitObjectDatabase.ExpandIDs"/>, so that one bad entry doesn't spoil a whole batch.
    /// </remarks>
    /// <param name="hex">The hexadecimal digits of the prefix, in either case.</param>
    /// <param name="type">The hash algorithm the prefix belongs to. Must match that of the object database.</param>
    /// <param name="requiredType">The type the object must have, or <see cref="GitObjectType.Any"/> to accept any type.</param>
    public static GitObjectIDExpandQuery FromHex(
        ReadOnlySpan<char> hex,
        GitObjectIDType type,
        GitObjectType requiredType = GitObjectType.Any)
    {
        return GitObjectID.TryParsePrefix(hex, out var prefix, out ushort length, type)
            ? new GitObjectIDExpandQuery(prefix, length, requiredType)
            : new GitObjectIDExpandQuery(default, 0, requiredType);
    }

    /// <inheritdoc cref="FromHex(ReadOnlySpan{char}, GitObjectIDType, GitObjectType)"/>
    public static GitObjectIDExpandQuery FromHex(
        ReadOnlySpan<byte> utf8Hex,
        GitObjectIDType type,
        GitObjectType requiredType = GitObjectType.Any)
    {
        return GitObjectID.TryParsePrefix(utf8Hex, out var prefix, out ushort length, type)
            ? new GitObjectIDExpandQuery(prefix, length, requiredType)
            : new GitObjectIDExpandQuery(default, 0, requiredType);
    }
}

/// <summary>
/// The outcome of expanding one <see cref="GitObjectIDExpandQuery"/>.
/// </summary>
[PublicAPI]
public enum GitObjectIDExpandStatus : byte
{
    /// <summary>The prefix matched exactly one object, of the required type.</summary>
    Found,

    /// <summary>No object matched the prefix, or the object that did was not of the required type.</summary>
    NotFound,

    /// <summary>More than one object matched the prefix.</summary>
    Ambiguous,

    /// <summary>
    /// The query was not a usable prefix: it was shorter than the minimum prefix length, longer than a full ID,
    /// or belonged to a different hash algorithm than the object database.
    /// </summary>
    InvalidPrefix
}

/// <summary>
/// The result of expanding one <see cref="GitObjectIDExpandQuery"/>.
/// </summary>
[PublicAPI]
public struct GitObjectIDExpandResult
{
    /// <summary>Whether the object was found, and if not, why.</summary>
    public GitObjectIDExpandStatus Status;

    /// <summary>The full ID of the object. Only meaningful if <see cref="Status"/> is <see cref="GitObjectIDExpandStatus.Found"/>.</summary>
    public GitObjectID Id;

    /// <summary>The actual type of the object, or <see cref="GitObjectType.Invalid"/> if it was not found.</summary>
    public GitObjectType Type;
}
