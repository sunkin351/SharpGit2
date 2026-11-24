namespace SharpGit2.Benchmarks.LibGit2.Native;

using System.Diagnostics.CodeAnalysis;

public unsafe struct GitBuffer
{
    /// <summary>
    /// The buffer contents.  `ptr` points to the start of the buffer
    /// being returned.The buffer's length (in bytes) is specified
    /// by the `size` member of the structure, and contains a NUL
    /// terminator at position `(size + 1)`.
    /// </summary>
    public byte* Pointer;
    /// <summary>
    /// This field is reserved and unused.
    /// </summary> 
    [SuppressMessage("CodeQuality", "IDE0051:Remove unused private members", Justification = "This is a native padding field, reserved for future use")]
    [SuppressMessage("Style", "IDE0044:Add readonly modifier")]
    private nuint Reserved;
    /// <summary>
    /// The length (in bytes) of the buffer pointed to by `ptr`,
    /// not including a NUL terminator.
    /// </summary>
    public nuint Size;

    public readonly ReadOnlySpan<byte> Span => new(Pointer, checked((int)Size));
}
