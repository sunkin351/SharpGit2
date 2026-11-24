namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitDiffFormatEmailOptions
    {
        public uint Version;
        public GitDiffFormatEmailFlags Flags;
        public nuint PatchNumber;
        public nuint TotalPatches;
        public GitObjectID* Id;
        public byte* Summary;
        public byte* Body;
        public GitSignature* Author;

        public GitDiffFormatEmailOptions()
        {
            Version = 1;
            PatchNumber = 1;
            TotalPatches = 1;
        }
    }
}
