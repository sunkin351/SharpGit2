namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitRebaseOperation
    {
        public GitRebaseOperationType Type;
        public GitObjectID Id;
        public byte* Exec;
    }
}
