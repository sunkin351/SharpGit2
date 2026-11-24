namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitMergeOptions
    {
        public uint Version;
        public GitMergeFlags Flags;
        public uint RenameThreshold;
        public uint TargetLimit;
        public GitDiffSimilarityMetric* Metric;
        public uint RecursionLimit;
        public byte* DefaultDriver;
        public GitMergeFileFavor FileFavor;
        public GitMergeFileFlags FileFlags;

        public GitMergeOptions()
        {
            Version = 1;
            Flags = GitMergeFlags.FindRenames;
        }
    }
}
