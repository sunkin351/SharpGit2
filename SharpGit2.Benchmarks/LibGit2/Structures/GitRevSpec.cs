namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitRevSpec
    {
        public Git2.Object* From;
        public Git2.Object* To;
        public GitRevSpecType Flags;
    }
}
