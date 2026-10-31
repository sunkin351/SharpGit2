namespace SharpGit2Benchmarks.LibGit2.Native;

public struct GitDiffPerformanceData
{
    public uint Version;
    public nuint StatCalls;
    public nuint ObjectIDCalculations;

    public GitDiffPerformanceData()
    {
        Version = 1;
    }
}
