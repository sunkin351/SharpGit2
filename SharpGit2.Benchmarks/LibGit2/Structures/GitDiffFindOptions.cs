namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitDiffFindOptions
    {
        public uint Version;
        public GitDiffFindFlags Flags;
        public ushort RenameThreshold;
        public ushort RenameFromRewriteThreshold;
        public ushort CopyThreshold;
        public ushort BreakRewriteThreshold;
        public nuint RenameLimit;
        public GitDiffSimilarityMetric* Metric;

        public GitDiffFindOptions()
        {
            Version = 1;
        }
    }
}
