using System.Collections.Immutable;

using JetBrains.Annotations;

using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.RefSpec;
using SharpGit2.Managed.Remote.Push;
using SharpGit2.Managed.Remote.Transport;

namespace SharpGit2.Managed.Remote;

public enum GitRemoteAutoTagOption
{
    Unspecified,
    Auto,
    None,
    All
}

[PublicAPI]
public sealed class GitRemote : IDisposable
{
    public GitRepository? Repository { get; }

    public string? Name { get; }

    public Uri? Url { get; internal set; }

    public Uri? PushUrl { get; internal set; }

    internal List<GitRemoteHead> references = new(32);
    internal GitValueList<GitRefSpec> referenceSpecs = new(2);
    internal GitValueList<GitRefSpec> activeRefSpecs = new(2);
    internal GitValueList<GitRefSpec> passiveRefSpecs = new(2);
    internal GitValueList<string> localHeads;
    internal GitTransport? transport;
    internal GitPush? push;
    internal GitIndexerProgress stats;
    internal bool needPack;
    internal GitRemoteAutoTagOption downloadTags;
    internal bool pruneRefs;
    internal int passedRefSpecs;
    internal GitFetchNegotiation negotiation;

    public ImmutableArray<GitRefSpec> FetchRefSpecs { get; }

    public ImmutableArray<string> PushRefSpecs { get; }

    public int RefSpecCount { get; }

    public bool Connected { get; }

    internal GitObjectIDType ObjectIDType => throw new NotImplementedException();

    internal GitRemoteCapabilities Capabilities => throw new NotImplementedException();

    internal GitRemote(GitRepository? repo, string? name, Uri? url, Uri? pushUrl, GitRemoteAutoTagOption downloadTags)
    {
        this.Repository = repo;
        this.Name = name;
        this.Url = url;
        this.PushUrl = pushUrl;
    }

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

    internal static bool RemoteNameIsValid(ReadOnlySpan<char> remoteName)
    {
        if (remoteName.IsEmpty)
        {
            return false;
        }

        return GitRefSpec.TryParse($"refs/heads/test:refs/remotes/{remoteName}/test", true, out _);
    }

    internal static void ThrowIfInvalidRemoteName(ReadOnlySpan<char> remoteName)
    {
        if (!RemoteNameIsValid(remoteName))
        {
            throw new ArgumentException($"Remote name '{remoteName}' is not valid!");
        }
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

    internal Uri UrlForDirection(GitDirection direction, IGitRemoteCallbacks? callbacks)
    {
        if (direction is not GitDirection.Fetch and not GitDirection.Push)
        {
            throw new ArgumentOutOfRangeException(nameof(direction));
        }

        callbacks?.RemoteReady(this, direction);

        var url = direction switch
        {
            GitDirection.Fetch => this.Url,
            GitDirection.Push => this.PushUrl ?? this.Url
        };

        if (url == null)
        {
            throw new InvalidOperationException(
                $"Malformed remote '{this.Name ?? "(anonymous)"}' - missing {(direction == GitDirection.Fetch ? "fetch" : "push")} URL!");
        }

        return url;
    }

    internal string HTTPProxy(Uri url)
    {
        throw new NotImplementedException();
    }

    internal GitRefSpec MatchingRefSpec(string referenceName)
    {
        throw new NotImplementedException();
    }

    internal GitRefSpec MatchDestinationRefSpec(string referenceName)
    {
        throw new NotImplementedException();
    }

    internal string GetDefaultBranch()
    {
        throw new NotImplementedException();
    }
}