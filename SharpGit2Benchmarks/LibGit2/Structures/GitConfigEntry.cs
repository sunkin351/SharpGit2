namespace SharpGit2Benchmarks.LibGit2.Native;

public unsafe struct GitConfigEntry
{
    public byte* Name;
    public byte* Value;
    public uint IncludeDepth;
    public GitConfigLevel Level;
    public delegate* unmanaged[Cdecl]<GitConfigEntry*, void> Free;
    public nint Payload;
}
