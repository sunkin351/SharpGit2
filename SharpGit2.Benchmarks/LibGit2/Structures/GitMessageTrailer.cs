namespace SharpGit2.Benchmarks.LibGit2.Native;

public unsafe struct GitMessageTrailer
{
    public byte* Key;
    public byte* Value;
}

public unsafe struct GitMessageTrailerArray
{
    public GitMessageTrailer* Trailers;
    public nuint Count;

#pragma warning disable IDE0044, IDE0051, CS0169 // Add readonly modifier
    // Relevent to the native library, DO NOT REMOVE.
    private byte* _trailer_block;
}
