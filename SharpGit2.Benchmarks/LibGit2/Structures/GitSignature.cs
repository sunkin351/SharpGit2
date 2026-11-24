namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe readonly struct GitSignature
    {
        public readonly byte* Name;
        public readonly byte* Email;
        public readonly GitTime When;
    }
}
