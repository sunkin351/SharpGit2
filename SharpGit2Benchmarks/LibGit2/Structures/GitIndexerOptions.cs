namespace SharpGit2Benchmarks.LibGit2.Native
{
    public unsafe struct GitIndexerOptions
    {
        public uint Version;

#if GIT_EXPERIMENTAL_SHA256
        public uint Mode;
        public Git2.ObjectDatabase* ObjectDatabase;
#endif

        public delegate* unmanaged[Cdecl]<GitIndexerProgress*, nint, int> Progress;
        public nint ProgressPayload;
        public byte Verify;

        public GitIndexerOptions()
        {
            Version = 1;
        }
    }
}
