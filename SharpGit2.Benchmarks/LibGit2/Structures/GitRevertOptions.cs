namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitRevertOptions
    {
        public uint Version;
        public uint Mainline;
        public GitMergeOptions MergeOptions;
        public GitCheckoutOptions CheckoutOptions;

        public GitRevertOptions()
        {
            Version = 1;
            MergeOptions = new();
            CheckoutOptions = new();
        }
    }
}
