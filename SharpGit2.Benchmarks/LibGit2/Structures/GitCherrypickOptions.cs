namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitCherrypickOptions
    {
        public uint Version;
        public uint Mainline;
        public GitMergeOptions MergeOptions;
        public GitCheckoutOptions CheckoutOptions;

        public GitCherrypickOptions()
        {
            Version = 1;
            Mainline = 0;
            MergeOptions = new();
            CheckoutOptions = new();
        }
    }
}
