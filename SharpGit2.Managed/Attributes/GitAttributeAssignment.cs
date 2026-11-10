using System.Text;

namespace SharpGit2.Managed.Attributes;

/// <summary>
/// One attribute set by a rule: <c>name</c>, <c>-name</c>, <c>!name</c> or <c>name=value</c>.
/// </summary>
/// <remarks>
/// Assignments are immutable, so a macro's assignments can be shared by every rule that expands it.
/// </remarks>
internal sealed class GitAttributeAssignment
{
    public GitAttributeAssignment(string name, string value)
    {
        this.Name = name;
        this.NameHash = HashName(name);
        this.Value = value;
    }

    public string Name { get; }

    public uint NameHash { get; }

    /// <summary>
    /// The value: a string, or one of the sentinels <see cref="Constants.attribute_internal_true"/>,
    /// <see cref="Constants.attribute_internal_false"/> or <see cref="Constants.attribute_internal_unset"/> (compared
    /// by reference, so a file can't produce them).
    /// </summary>
    public string Value { get; }

    public GitAttributeValue ToValue() => ToValue(this.Value);

    /// <summary>
    /// The value of an assignment: unspecified when it's unset or missing, true or false for the sentinels,
    /// otherwise the string.
    /// </summary>
    public static GitAttributeValue ToValue(string? value)
    {
        if (value is null || ReferenceEquals(value, Constants.attribute_internal_unset))
        {
            return GitAttributeValue.Unspecified;
        }

        if (ReferenceEquals(value, Constants.attribute_internal_true))
        {
            return GitAttributeValue.True;
        }

        if (ReferenceEquals(value, Constants.attribute_internal_false))
        {
            return GitAttributeValue.False;
        }

        return new GitAttributeValue(GitAttributeValue.ValueType.String, value);
    }

    /// <summary>
    /// The hash of an attribute name (djb2 over the UTF-8 bytes of the name).
    /// </summary>
    public static uint HashName(ReadOnlySpan<char> name)
    {
        uint hash = 5381;

        Span<byte> buffer = stackalloc byte[4];

        foreach (var rune in name.EnumerateRunes())
        {
            int length = rune.EncodeToUtf8(buffer);

            for (int i = 0; i < length; i++)
            {
                hash = (hash << 5) + hash + buffer[i];
            }
        }

        return hash;
    }

    /// <summary>
    /// Orders by hash, then by name in reverse byte order.
    /// </summary>
    public static int Compare(uint hash, string name, GitAttributeAssignment other)
    {
        if (other.NameHash < hash)
        {
            return 1;
        }

        if (other.NameHash > hash)
        {
            return -1;
        }

        return CompareUtf8(other.Name, name);
    }

    private static int CompareUtf8(string a, string b)
    {
        // Ordinal UTF-16 order differs from the byte order only for surrogates; compare bytes then.
        if (!a.AsSpan().ContainsAnyInRange('\uD800', '\uDFFF') && !b.AsSpan().ContainsAnyInRange('\uD800', '\uDFFF'))
        {
            return Math.Sign(string.CompareOrdinal(a, b));
        }

        return Math.Sign(Encoding.UTF8.GetBytes(a).AsSpan().SequenceCompareTo(Encoding.UTF8.GetBytes(b)));
    }
}
