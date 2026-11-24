namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitMergeFileOptions
    {
        public uint Version;
        public byte* AncestorLabel;
        public byte* OurLabel;
        public byte* TheirLabel;
        public GitMergeFileFavor Favor;
        public GitMergeFileFlags Flags;
        public ushort MarkerSize;

        public GitMergeFileOptions()
        {
            Version = 1;
            MarkerSize = 7;
        }
    }
}
