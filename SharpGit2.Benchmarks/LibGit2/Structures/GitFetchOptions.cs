namespace SharpGit2.Benchmarks.LibGit2.Native
{
    public unsafe struct GitFetchOptions
    {
        public int Version;
        public GitRemoteCallbacks Callbacks;
        public GitFetchPrune Prune;
        public GitRemoteUpdateFlags UpdateFetchhead;
        public GitRemoteAutoTagOption DownloadTags;
        public GitProxyOptions ProxyOptions;
        public int Depth;
        public GitRemoteRedirectType FollowRedirects;
        public GitStringArray CustomHeaders;

        public GitFetchOptions()
        {
            Version = 1;
            Callbacks = new();
            UpdateFetchhead = GitRemoteUpdateFlags.FetchHead;
            ProxyOptions = new();
        }
    }
}
