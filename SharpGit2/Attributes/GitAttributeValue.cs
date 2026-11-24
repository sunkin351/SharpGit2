using System.Diagnostics;

namespace SharpGit2.Managed.Attributes;

/// <summary>
/// The value of an attribute for a path: unspecified, set (<c>attr</c>), unset (<c>-attr</c>) or a string
/// (<c>attr=value</c>).
/// </summary>
/// <remarks>
/// <c>default(GitAttributeValue)</c> is <see cref="Unspecified"/>.
/// </remarks>
[DebuggerDisplay("{this.DebuggerDisplay()}")]
public readonly record struct GitAttributeValue
{
    /// <summary>The kind of value.</summary>
    public readonly ValueType Type;
    /// <summary>The value, for <see cref="ValueType.String"/>; <see langword="null"/> otherwise.</summary>
    public readonly string? String;

    internal GitAttributeValue(ValueType type, string? value = null)
    {
        this.Type = type;
        this.String = value;
    }

    /// <summary>Whether no pattern sets or unsets the attribute.</summary>
    public bool IsUnspecified => this.Type == ValueType.Unspecified;

    /// <summary>Whether the attribute is set (<c>attr</c>).</summary>
    public bool IsTrue => this.Type == ValueType.True;

    /// <summary>Whether the attribute is unset (<c>-attr</c>).</summary>
    public bool IsFalse => this.Type == ValueType.False;

    /// <summary>Whether the attribute has a string value (<c>attr=value</c>).</summary>
    public bool IsString => this.Type == ValueType.String;

    /// <summary>The value of an attribute no pattern mentions.</summary>
    public static GitAttributeValue Unspecified => new(ValueType.Unspecified, null);
    /// <summary>The value of a set attribute.</summary>
    public static GitAttributeValue True => new(ValueType.True, null);
    /// <summary>The value of an unset attribute.</summary>
    public static GitAttributeValue False => new(ValueType.False, null);

    /// <summary>Converts a string to a string value.</summary>
    /// <param name="value">The string; <see langword="null"/> gives <see cref="Unspecified"/>.</param>
    public static implicit operator GitAttributeValue(string? value)
    {
        return new GitAttributeValue(value == null ? ValueType.Unspecified : ValueType.String, value);
    }

    /// <summary>Converts a boolean to <see cref="True"/> or <see cref="False"/>.</summary>
    /// <param name="value">The boolean.</param>
    public static implicit operator GitAttributeValue(bool value)
    {
        return new GitAttributeValue(value ? ValueType.True : ValueType.False, null);
    }

    /// <summary>The kind of an attribute value.</summary>
    public enum ValueType
    {
        /// <summary>No pattern sets or unsets the attribute.</summary>
        Unspecified,
        /// <summary>The attribute is set (<c>attr</c>).</summary>
        True,
        /// <summary>The attribute is unset (<c>-attr</c>).</summary>
        False,
        /// <summary>The attribute has a string value (<c>attr=value</c>).</summary>
        String
    }

    private string DebuggerDisplay()
    {
        return this.Type == ValueType.String ? $"\"{this.String!}\"" : this.Type.ToString();
    }
}