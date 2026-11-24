namespace SharpGit2.Benchmarks.LibGit2.Native;

public unsafe struct GitStreamRegistration
{
    public int Version;
    public delegate* unmanaged[Cdecl]<void**, byte*, byte*, int> Init;
    public delegate* unmanaged[Cdecl]<void**, void*, byte*, int> Wrap;

    public GitStreamRegistration()
    {
        Version = 1;
    }
}
