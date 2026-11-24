namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitObjectDatabaseBackendPackOptions
    {
        public uint Version;
        public GitObjectIDType ObjectIdType;

        public GitObjectDatabaseBackendPackOptions()
        {
            Version = 1;
        }
    }
}
