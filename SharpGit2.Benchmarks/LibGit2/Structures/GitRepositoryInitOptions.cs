namespace SharpGit2.Benchmarks.LibGit2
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


            public GitRepositoryInitOptions()
            {
                Version = 1;
            }
        }
    }
}
