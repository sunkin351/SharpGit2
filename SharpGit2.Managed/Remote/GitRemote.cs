using System.Collections.Immutable;
using System.Diagnostics;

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

/// <summary>
/// WARNING: GitRemote objects are not thread-safe. These objects should only be used in a single thread or async context.
/// </summary>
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
    internal GitValueList<GitRemoteHead> localHeads;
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

    private bool operationInProgress;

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

        await transport.ConnectAsync(url, direction, options, cancellationToken).ConfigureAwait(false);

        this.transport = transport;
    }

    public void Stop()
    {
        throw new NotImplementedException();
    }

    public void Disconnect()
    {
        throw new NotImplementedException();
    }

    public IEnumerable<GitRemoteHead> EnumerateRemoteReferences()
    {
        var transport = this.transport ?? throw new InvalidOperationException("This remote is not connected!");

        return transport.EnumerateRemoteReferences();
    }

    public IAsyncEnumerable<GitRemoteHead> EnumerateRemoteReferencesAsync()
    {
        var transport = this.transport ?? throw new InvalidOperationException("This remote is not connected!");

        return transport.EnumerateRemoteReferencesAsync();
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

    internal GitRefSpec? MatchingRefSpec(string referenceName)
    {
        GitRefSpec? match = null;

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

            if (match == null && spec.SourceMatches(referenceName))
            {
                match = spec;
            }
        }

        return match;
    }

    internal GitRefSpec? MatchDestinationRefSpec(string referenceName)
    {
        foreach (var spec in this.activeRefSpecs)
        {
            if (spec.Push)
            {
                continue;
            }

            if (spec.DestinationMatches(referenceName))
            {
                return spec;
            }
        }

        return null;
    }

    internal string GetDefaultBranch()
    {
        throw new NotImplementedException();
    }

    internal void NegotiateFetch(in GitFetchOptions options)
    {
        var transport = this.transport;

        Debug.Assert(transport != null);

        this.needPack = false;

        this.FilterWants(in options);

        if (!this.needPack)
        {
            return;
        }

        this.negotiation.Refs = [.. this.references];

        this.negotiation.ShallowRoots = this.Repository?.GetShallowRoots() ?? [];

        transport.NegotiateFetch(this.Repository, in this.negotiation);

        this.negotiation.Refs = default;
        this.negotiation.ShallowRoots = null!;
    }

    private static readonly GitRefSpec FetchTagsSpec = GitRefSpec.Parse("refs/tags/*:refs/tags/*", true),
        HeadSpec = GitRefSpec.Parse("HEAD", true);

    private void FilterWants(in GitFetchOptions options)
    {
        var oidMask = GitRemoteCapabilities.TipOID | GitRemoteCapabilities.ReachableOid;

        var tagOpts = options.DownloadTags;
        if (tagOpts == GitRemoteAutoTagOption.Unspecified)
        {
            tagOpts = this.downloadTags;
        }

        this.references.Clear();

        if (this.activeRefSpecs.Count == 0)
        {
            HeadSpec.DoWhatIMeanOnce(this.references, ref this.activeRefSpecs);
        }

        List<GitRemoteHead> heads = [.. this.EnumerateRemoteReferences()];

        var remoteCapabilities = this.Capabilities;

        // Handle remote heads
        foreach (var head in heads)
        {
            this.MaybeWant(head, tagOpts);
        }

        int oidHexSize = this.Repository.ObjectIdType.HexSize;
        foreach (var spec in this.activeRefSpecs)
        {
            if (spec.Source.Length != oidHexSize || spec.Source.ContainsAnyExcept(Utilities.HexCharacters))
            {
                continue;
            }

            if ((remoteCapabilities & oidMask) == 0)
            {
                throw new GitNetException("Cannot fetch a specific object from the remote repository!");
            }

            this.MaybeWantOid(spec);
        }

        this.MarkLocal();
    }

    private void MarkLocal()
    {
        var odb = this.Repository!.ObjectDatabase;

        if (this.negotiation.Depth != 0 /* a depth of 0 means the full history */)
        {
            this.needPack = true;
        }
        else
        {
            bool needPack = false;
            foreach (var head in this.references)
            {
                if (odb.Exists(in head.oid))
                {
                    head.Local = true;
                }
                else
                {
                    needPack = true;
                }
            }

            if (needPack) // Original behavior, doesn't write unless it's writing true
            {
                this.needPack = true;
            }
        }
    }

    private void MaybeWant(GitRemoteHead head, GitRemoteAutoTagOption tagOpts)
    {
        GitReference.ThrowIfInvalidReferenceName(head.Name, GitReferenceFormat.AllowOneLevel);

        if ((tagOpts == GitRemoteAutoTagOption.All && FetchTagsSpec.SourceMatches(head.Name)) || this.MatchingRefSpec(head.Name) != null)
        {
            this.references.Add(head);
        }
    }

    private void MaybeWantOid(GitRefSpec spec)
    {
        var head = new GitRemoteHead()
        {
            oid = GitObjectID.Parse(spec.Source, this.Repository.ObjectIdType)
        };

        if (spec.Destination != null)
        {
            head.Name = spec.Destination;
        }

        this.localHeads.Add(head);
        this.references.Add(head);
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

    private void SetOperationInProgress()
    {
        if (Interlocked.CompareExchange(ref this.operationInProgress, true, false))
        {
            throw new InvalidOperationException("An operation on this GitRemote is already in progress!");
        }
    }

    private void ClearOperationInProgress()
    {
        Interlocked.Exchange(ref this.operationInProgress, false);
    }
}