namespace SharpGit2.Benchmarks.LibGit2.Native;

/// <summary>
/// The contents of one of the files in a binary diff
/// </summary>
public unsafe struct GitDiffBinaryFile
{
    /// <summary>
    /// The type of binary data for this file
    /// </summary>
    public GitDiffBinaryType Type;
    /// <summary>
    /// The binary data, deflated
    /// </summary>
    public byte* Data;
    /// <summary>
    /// The length of the binary data
    /// </summary>
    public nuint DataLength;
    /// <summary>
    /// The length of the binary data after inflation
    /// </summary>
    public nuint InflatedLength;
}
