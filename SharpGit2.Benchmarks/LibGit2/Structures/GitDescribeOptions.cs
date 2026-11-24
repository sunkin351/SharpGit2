namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitDescribeOptions
    {
        public uint Version;
        public uint MaxCandidatesTags;
        public GitDescribeStrategy DescribeStrategy;
        public byte* Pattern;
        public int OnlyFollowFirstParent;
        public int ShowCommitOIDAsFallback;

        public GitDescribeOptions()
        {
            Version = 1;
            MaxCandidatesTags = 10;
        }
    }
}
