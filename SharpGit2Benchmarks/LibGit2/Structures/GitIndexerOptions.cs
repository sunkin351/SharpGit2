namespace SharpGit2Benchmarks.LibGit2.Native
{
    public unsafe struct GitIndexerOptions
    {
        public uint Version;


        public delegate* unmanaged[Cdecl]<GitIndexerProgress*, nint, int> Progress;
        public nint ProgressPayload;
        public byte Verify;

        public GitIndexerOptions()
        {
            Version = 1;
        }
    }
}
