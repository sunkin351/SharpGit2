namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitSubmoduleUpdateOptions
    {
        public uint Version;
        public GitCheckoutOptions CheckoutOptions;
        public GitFetchOptions FetchOptions;
        public int AllowFetch;

        public GitSubmoduleUpdateOptions()
        {
            Version = 1;
            CheckoutOptions = new();
            FetchOptions = new();
            AllowFetch = 1;
        }
    }
}
