namespace SharpGit2Benchmarks.LibGit2.Native;

public unsafe struct GitErrorDetails
{
    public byte* Message;
    public GitErrorClass Class;
}
