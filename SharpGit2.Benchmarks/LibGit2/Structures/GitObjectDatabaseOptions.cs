namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitObjectDatabaseOptions
    {
        public uint Version;
        public GitObjectIDType ObjectIdType;

        public GitObjectDatabaseOptions()
        {
            Version = 1;
        }
    }
}
