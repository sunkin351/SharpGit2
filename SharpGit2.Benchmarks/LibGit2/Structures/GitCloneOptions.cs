namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitCloneOptions
    {
        public uint Version;
        public GitCheckoutOptions CheckoutOptions;
        public GitFetchOptions FetchOptions;
        public int Bare;
        public GitCloneLocalType Local;
        public byte* CheckoutBranch;
        public delegate* unmanaged[Cdecl]<Git2.Repository**, byte*, int, nint, int> RepositoryCallback;
        public nint RepositoryCallbackPayload;
        public delegate* unmanaged[Cdecl]<Git2.Remote**, Git2.Repository*, byte*, byte*, nint, int> RemoteCallback;
        public nint RemoteCallbackPayload;

        public GitCloneOptions()
        {
            Version = 1;
            CheckoutOptions = new();
            FetchOptions = new();
        }
    }
}
