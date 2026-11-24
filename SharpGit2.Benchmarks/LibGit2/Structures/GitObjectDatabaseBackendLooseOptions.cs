namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitObjectDatabaseBackendLooseOptions
    {
        public uint Version;
        public GitObjectDatabaseBackendLooseFlags Flags;
        public int CompressionLevel;
        public uint DirectoryMode;
        public uint FileMode;
        public GitObjectIDType ObjectIdType;

        public GitObjectDatabaseBackendLooseOptions()
        {
            Version = 1;
            CompressionLevel = -1;
        }
    }
}
