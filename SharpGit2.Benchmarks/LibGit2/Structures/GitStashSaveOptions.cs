namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitStashSaveOptions
    {
        public uint Version;
        public GitStashFlags Flags;
        public GitSignature* Stasher;
        public byte* Message;
        public GitStringArray Paths;

        public GitStashSaveOptions()
        {
            Version = 1;
        }
    }
}
