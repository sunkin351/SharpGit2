namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitPushUpdate
    {
        public byte* SourceRefname;
        public byte* DestinationRefname;
        public GitObjectID Source;
        public GitObjectID Destination;
    }
}
