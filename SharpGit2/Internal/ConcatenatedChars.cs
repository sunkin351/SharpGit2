using System.Buffers;

namespace SharpGit2.Managed.Internal;

/// <summary>
/// Up to three spans joined in a caller's stack buffer when they fit, or in a pooled array otherwise, so a name can be
/// built from parts (like "refs/tags/" and a tag name) and validated without allocating a string.
/// </summary>
/// <remarks>
/// Pass <c>stackalloc char[ConcatenatedChars.StackLimit]</c> as the stack buffer, from a method marked
/// <see cref="System.Runtime.CompilerServices.SkipLocalsInitAttribute"/> (every char read is written first), and
/// dispose it to return a pooled array.
/// </remarks>
internal ref struct ConcatenatedChars
{
    public const int StackLimit = 256;

    private char[]? rented;

    public ConcatenatedChars(
        Span<char> stackBuffer,
        ReadOnlySpan<char> first,
        ReadOnlySpan<char> second,
        ReadOnlySpan<char> third = default)
    {
        int length = first.Length + second.Length + third.Length;

        Span<char> buffer = length <= stackBuffer.Length
            ? stackBuffer
            : (this.rented = ArrayPool<char>.Shared.Rent(length));

        first.CopyTo(buffer);
        second.CopyTo(buffer.Slice(first.Length));
        third.CopyTo(buffer.Slice(first.Length + second.Length));

        this.Span = buffer.Slice(0, length);
    }

    public ReadOnlySpan<char> Span { get; }

    public void Dispose()
    {
        if (this.rented != null)
        {
            ArrayPool<char>.Shared.Return(this.rented);
            this.rented = null;
        }
    }
}
