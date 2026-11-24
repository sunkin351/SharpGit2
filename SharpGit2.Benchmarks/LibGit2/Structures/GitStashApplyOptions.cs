namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitStashApplyOptions
    {
        public uint Version;
        public GitStashApplyFlags Flags;
        public GitCheckoutOptions CheckoutOptions;
        public delegate* unmanaged[Cdecl]<GitStashApplyProgressType, nint, int> ProgressCallback;
        public nint ProgressPayload;

        public GitStashApplyOptions()
        {
            Version = 1;
            CheckoutOptions = new();
        }
    }
}
