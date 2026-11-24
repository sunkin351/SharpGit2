namespace SharpGit2.Benchmarks.LibGit2.Native;

public unsafe struct GitFilter
{
    public uint Version;
    public byte* Attributes;
    public delegate* unmanaged[Cdecl]<GitFilter*, int> Initialize;
    public delegate* unmanaged[Cdecl]<GitFilter*, void> Shutdown;
    public delegate* unmanaged[Cdecl]<GitFilter*, nint*, Git2.FilterSource*, byte**, int> Check;
    public delegate* unmanaged[Cdecl]<GitFilter*, nint*, GitBuffer*, GitBuffer*, Git2.FilterSource*, int> Apply;
    public delegate* unmanaged[Cdecl]<GitWriteStream**, GitFilter*, nint*, Git2.FilterSource*, GitWriteStream*, int> Stream;
    public delegate* unmanaged[Cdecl]<GitFilter*, nint, void> Cleanup;

    public GitFilter()
    {
        Version = 1;
    }
}
