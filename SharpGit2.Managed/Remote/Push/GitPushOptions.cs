using System.Collections.Immutable;

using JetBrains.Annotations;

namespace SharpGit2.Managed.Remote.Push;

[PublicAPI]
public struct GitPushOptions
{
    public IGitRemoteCallbacks? Callbacks;
    public GitProxyOptions? ProxyOptions;
    public uint PackBuilderParallelism;
    public GitRemoteRedirectType FollowRedirects;
    public ImmutableArray<string> CustomHeaders;
    public ImmutableArray<string> RemotePushOptions;

    public GitPushOptions()
    {
        this.PackBuilderParallelism = 1;
    }
}