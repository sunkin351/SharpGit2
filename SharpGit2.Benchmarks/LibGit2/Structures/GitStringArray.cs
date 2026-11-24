namespace SharpGit2.Benchmarks.LibGit2.Native;

public unsafe struct GitStringArray(byte** strings, nuint count)
{
    public byte** Strings = strings;
    public nuint Count = count;
}
