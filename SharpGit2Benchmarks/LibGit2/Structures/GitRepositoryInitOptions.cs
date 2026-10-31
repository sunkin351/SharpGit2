namespace SharpGit2Benchmarks.LibGit2
{
    namespace Native
    {
        public unsafe struct GitRepositoryInitOptions
        {
            public uint Version;
            public GitRepositoryInitFlags Flags;
            public GitRepositoryInitMode Mode;
            public byte* WorkingDirectory;
            public byte* Description;
            public byte* TemplatePath;
            public byte* InitialHead;
            public byte* OriginUrl;

#if GIT_EXPERIMENTAL_SHA256
            public GitObjectIDType ObjectIDType;
#endif

            public GitRepositoryInitOptions()
            {
                Version = 1;
            }
        }
    }
}
