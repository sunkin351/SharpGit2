namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitRemoteConnectOptions
    {
        public uint Version;
        public GitRemoteCallbacks Callbacks;
        public GitProxyOptions ProxyOptions;
        public GitRemoteRedirectType FollowRedirects;
        public GitStringArray CustomHeaders;

        public GitRemoteConnectOptions()
        {
            Version = 1;
            Callbacks = new();
            ProxyOptions = new();
        }
    }
}
