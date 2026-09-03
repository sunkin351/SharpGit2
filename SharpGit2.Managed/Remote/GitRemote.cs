using System.Collections.Immutable;

using JetBrains.Annotations;

using SharpGit2.Managed.Config;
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
public sealed class GitRemote : IDisposable, ICloneable
{
    public GitRepository? Repository { get; }

    public string? Name { get; }

    /// <summary>
    /// The url used for connecting to the remote repository.
    /// </summary>
    /// <remarks>
    /// Setting this property will only set it for this object instance.
    /// To set it permanently for all future queries, use <see cref="GitRepository.RemoteCollection.SetUrl(string, Uri)"/>
    /// </remarks>
    public Uri? Url { get; set; }

    public Uri? PushUrl { get; set; }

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

    public static GitRemote CreateAnonymous(GitRepository repo, string url)
    {
        ArgumentNullException.ThrowIfNull(repo);

        return Create(repo, null, new Uri(url), null, default);
    }

    public static GitRemote CreateAnonymous(GitRepository repo, Uri url)
    {
        ArgumentNullException.ThrowIfNull(repo);

        return Create(repo, null, url, null, default);
    }

    public static GitRemote CreateDetached(string url) => CreateDetached(new Uri(url));

    public static GitRemote CreateDetached(Uri url)
    {
        return Create(null, null, url, null, default);
    }

    internal static GitRemote Create(GitRepository? repository, string? remoteName, Uri url, string? fetchSpec, GitRemoteCreateFlags flags)
    {
        ArgumentNullException.ThrowIfNull(url);

        if (remoteName != null)
        {
            ThrowIfInvalidRemoteName(remoteName);

            if (repository != null && repository.RemoteExists(remoteName))
            {
                throw new GitExistsException($"Remote of name '{remoteName}' already exists!");
            }
        }

        GitConfig? configReadOnly = null, configReadWrite = null;

        try
        {
            if (repository != null)
            {
                configReadWrite = repository.Config;
                configReadOnly = configReadWrite.CreateSnapshot();
            }

            var remote = new GitRemote(repository, remoteName, null, null,
                remoteName == null ? GitRemoteAutoTagOption.None : GitRemoteAutoTagOption.Auto);

            if (configReadOnly != null && (flags & GitRemoteCreateFlags.SkipInsteadOf) == 0)
            {
                remote.Url = ApplyInsteadOf(configReadOnly, url, GitDirection.Fetch, true);
                remote.PushUrl = ApplyInsteadOf(configReadOnly, url, GitDirection.Push, false);
            }
            else
            {
                remote.Url = url;
            }

            if (repository != null)
            {
                if (remoteName != null)
                {
                    configReadWrite!.Set($"remote.{remoteName}.url", url.ToString());
                }

                if (fetchSpec != null || (remoteName != null && (flags & GitRemoteCreateFlags.SkipDefaultFetchSpec) == 0))
                {
                    fetchSpec ??= DefaultFetchSpecForName(remoteName);

                    remote.referenceSpecs.Add(GitRefSpec.Parse(fetchSpec, true));

                    configReadWrite!.SetMultiVar($"remote.{remote}.fetch", "$^", fetchSpec);

                    bool? prune = configReadOnly!.GetBoolean($"remote.{remoteName}.prune") ?? configReadOnly.GetBoolean("fetch.prune");

                    if (prune.HasValue)
                    {
                        remote.pruneRefs = prune.GetValueOrDefault();
                    }

                    foreach (var spec in remote.referenceSpecs)
                    {
                        spec.DoWhatIMeanOnce(remote.references, ref remote.activeRefSpecs);
                    }
                }
            }

            return remote;
        }
        finally
        {
            configReadOnly?.Dispose();
        }
    }

    private static string DefaultFetchSpecForName(ReadOnlySpan<char> name)
    {
        return $"+refs/heads/*:refs/remotes/{name}/*";
    }

    internal static Uri? ApplyInsteadOf(GitConfig config, Uri url, GitDirection direction, bool useDefaultIfEmpty)
    {
        string current = url.ToString();

        string? result = ApplyInsteadOf(config, current, direction, useDefaultIfEmpty);

        if (result == null)
        {
            return null;
        }

        return result == current ? url : new Uri(result);
    }

    internal static string? ApplyInsteadOf(GitConfig config, string url, GitDirection direction, bool useDefaultIfEmpty)
    {
        const string Prefix = @"url";
        const string SuffixFetch = @"insteadof";
        const string SuffixPush = @"pushinsteadof";

        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(url);
        if (direction is not GitDirection.Fetch and not GitDirection.Push)
        {
            throw new ArgumentOutOfRangeException(nameof(direction), direction, "Invalid direction value");
        }

        (string regex, int suffixLen) = direction == GitDirection.Fetch
            ? ($@"^{Prefix}\..*\.{SuffixFetch}$", SuffixFetch.Length + 1)
            : ($@"^{Prefix}\..*\.{SuffixPush}$", SuffixPush.Length + 1);

        string? replacement = null;
        int matchLength = 0;
        foreach (var x in config.EnumerateRegex(regex))
        {
            if (x.Value == null || !url.StartsWith(x.Value))
                continue;

            int n = x.Value.Length;
            if (n <= matchLength)
                continue;

            matchLength = n;
            replacement = x.Name[(Prefix.Length + 1)..^suffixLen];
        }

        if (matchLength == 0)
        {
            return useDefaultIfEmpty ? url : null;
        }

        return string.Concat(replacement, url.AsSpan(matchLength));
    }

    internal static bool RemoteNameIsValid(ReadOnlySpan<char> remoteName)
    {
        if (remoteName.IsEmpty || remoteName.StartsWith('/') || remoteName.EndsWith('/'))
        {
            return false;
        }

        return GitRefSpec.ParseAndValidate($"refs/heads/test:refs/remotes/{remoteName}/test", true, null);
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
        GitRefSpec? matching = null;

        foreach (var spec in this.activeRefSpecs)
        {
            if (spec.Push)
            {
                continue;
            }

            if (spec.SourceMatchesNegative(referenceName))
            {
                return null;
            }

            if (matching == null && spec.SourceMatches(referenceName))
            {
                matching = spec;
            }
        }

        return matching;
    }

    internal GitRefSpec? MatchingDestinationRefSpec(string referenceName)
    {
        foreach (var spec in this.activeRefSpecs)
        {
            if (spec.Push)
                continue;

            if (spec.DestinationMatches(referenceName))
            {
                return spec;
            }
        }

        return null;
    }

    public void Stop()
    {
        throw new NotImplementedException();
    }

    public void Connect(GitDirection direction, GitRemoteConnectOptions options)
    {
        var transport = this.transport;

        var url = this.UrlForDirection(direction, options.Callbacks);

        transport ??= options.Callbacks?.GetTransportForRemote(this, url) ?? GitTransport.Create(this, url);

        transport.Connect(url, direction, options);

        this.transport = transport;
    }

    public async Task ConnectAsync(
        GitDirection direction,
        GitRemoteConnectOptions options,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var transport = this.transport;

        var url = this.UrlForDirection(direction, options.Callbacks);

        transport ??= options.Callbacks?.GetTransportForRemote(this, url) ?? GitTransport.Create(this, url);

        cancellationToken.ThrowIfCancellationRequested();

        await transport.ConnectAsync(url, direction, options, cancellationToken);

        this.transport = transport;
    }

    public void Disconnect()
    {
        throw new NotImplementedException();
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

    public GitRemote Clone()
    {
        var remote = new GitRemote(this.Repository, this.Name, this.Url, this.PushUrl, this.downloadTags)
        {
            pruneRefs = this.pruneRefs,
        };

        foreach (var spec in this.referenceSpecs)
        {
            remote.referenceSpecs.Add(spec);
        }

        return remote;
    }

    object ICloneable.Clone() => this.Clone();

    private static bool IsMalformedHTTPHeader(ReadOnlySpan<char> httpHeader)
    {
        return httpHeader.ContainsAny('\r', '\n') || httpHeader.IndexOf(':') < 1;
    }
}