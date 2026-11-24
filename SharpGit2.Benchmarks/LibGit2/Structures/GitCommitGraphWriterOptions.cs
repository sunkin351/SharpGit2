namespace SharpGit2.Benchmarks.LibGit2.Native;

public struct GitCommitGraphWriterOptions
{
    public uint Version;
    public GitCommitGraphSplitStrategy SplitStrategy;
    public float SizeMultiple;
    public nuint MaxCommits;

    public GitCommitGraphWriterOptions()
    {
        Version = 1;
    }
}
