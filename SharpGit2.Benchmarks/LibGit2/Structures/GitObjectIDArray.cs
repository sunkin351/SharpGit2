namespace SharpGit2.Benchmarks.LibGit2.Native;

public unsafe struct GitObjectIDArray
{
    public GitObjectID* Ids;
    public nuint Count;
}
