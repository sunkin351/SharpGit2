using System.Collections.Immutable;

using JetBrains.Annotations;

using SharpGit2.Managed.RefSpec;

namespace SharpGit2.Managed.Remote;

[PublicAPI]
public sealed class GitRemote : IDisposable
{
    public GitRepository? Repository { get; }

    public string Name { get; }

    public Uri Url { get; set; }

    public Uri PushUrl { get; set; }

    public ImmutableArray<string> FetchRefSpecs { get; }

    public ImmutableArray<string> PushRefSpecs { get; }

    public int RefSpecCount { get; }

    public bool Connected { get; }

    public void Dispose()
    {
        throw new NotImplementedException();
    }

    public GitRefSpec GetRefSpec(int index)
    {
        throw new NotImplementedException();
    }

    public static GitRemote Create(GitRepository repo, string name, string url, string? fetchSpec = null, GitRemoteCreateFlags flags = default)
    {
        throw new NotImplementedException();
    }

    public static GitRemote CreateAnonymous(GitRepository repo, string url)
    {
        throw new NotImplementedException();
    }

    public static GitRemote CreateDetached(string url) => CreateDetached(new Uri(url));

    public static GitRemote CreateDetached(Uri url)
    {
        throw new NotImplementedException();
    }

    internal GitRefSpec? MatchingRefspec(string referenceName)
    {
        throw new NotImplementedException();
    }

    internal GitRefSpec? MatchingDestinationRefSpec(string referenceName)
    {
        throw new NotImplementedException();
    }

    public void Stop()
    {
        throw new NotImplementedException();
    }

    public void Disconnect()
    {

    }
}