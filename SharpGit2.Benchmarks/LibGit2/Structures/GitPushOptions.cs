namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitPushOptions
    {
        public uint Version;
        public uint PackBuilderParallelism;
        public GitRemoteCallbacks Callbacks;
        public GitProxyOptions ProxyOptions;
        public GitRemoteRedirectType FollowRedirects;
        public GitStringArray CustomHeaders;
        public GitStringArray RemotePushOptions;
    }
}
