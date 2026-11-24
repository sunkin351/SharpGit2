namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitRemoteCreateOptions
    {
        public uint Version;
        public Git2.Repository* Repository;
        public byte* Name;
        public byte* FetchSpec;
        public GitRemoteCreateFlags Flags;

        public GitRemoteCreateOptions()
        {
            Version = 1;
        }
    }
}
