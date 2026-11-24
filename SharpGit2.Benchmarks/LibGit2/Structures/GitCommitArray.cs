namespace SharpGit2.Benchmarks.LibGit2.Native;

/// <summary>
/// An array of commits returned from the library
/// </summary>
public unsafe struct GitCommitArray
{
    public Git2.Commit** Commits;
    public nuint Count;
}
