using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.CompilerServices;

using JetBrains.Annotations;

using SharpGit2.Managed.Config;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.RefSpec;
using SharpGit2.Managed.Remote.Push;
using SharpGit2.Managed.Remote.Transport;

namespace SharpGit2.Managed.Remote;

/// <summary>Which tags a fetch downloads (the <c>remote.&lt;name&gt;.tagOpt</c> setting).</summary>
public enum GitRemoteAutoTagOption
{
    /// <summary>Use the remote's configuration, or <see cref="Auto"/>.</summary>
    Unspecified,
    /// <summary>Download the tags that point to objects the fetch downloads, like git by default.</summary>
    Auto,
    /// <summary>Don't download tags beyond what the refspecs ask for (like <c>git fetch --no-tags</c>).</summary>
    None,
    /// <summary>Download all the tags (like <c>git fetch --tags</c>).</summary>
    All
}

/// <summary>
/// WARNING: GitRemote objects are not thread-safe. These objects should only be used in a single thread or async context.
/// </summary>
[PublicAPI]
public sealed partial class GitRemote : IDisposable, ICloneable
{
    /// <summary>The repository the remote belongs to, or <see langword="null"/> for a detached remote.</summary>
    public GitRepository? Repository { get; }

    /// <summary>The name of the remote, or <see langword="null"/> for an anonymous remote.</summary>
    public string? Name { get; }

    /// <summary>
    /// The url used for connecting to the remote repository.
    /// </summary>
    /// <remarks>
    /// This is a URL ("https://...", "file://..."), an scp-like SSH address ("user@host:path") or a local path,
    /// so it is kept as a string rather than a <see cref="Uri"/>.<br/>
    /// Setting this property will only set it for this object instance.
    /// To set it permanently for all future queries, use <see cref="GitRepository.RemoteCollection.SetUrl(string, string?)"/>
    /// </remarks>
    public string? Url { get; set; }

    /// <summary>
    /// The url used for pushing to the remote repository, or null to push to <see cref="Url"/>.
    /// </summary>
    /// <remarks>
    /// Setting this property will only set it for this object instance.
    /// To set it permanently for all future queries, use <see cref="GitRepository.RemoteCollection.SetPushUrl(string, string?)"/>
    /// </remarks>
    public string? PushUrl { get; set; }

    internal List<GitRemoteHead> references = new(32);
    internal GitValueList<GitRefSpec> referenceSpecs = new(2);
    internal GitValueList<GitRefSpec> activeRefSpecs = new(2);
    internal GitValueList<GitRefSpec> passiveRefSpecs = new(2);
    internal List<GitRemoteHead> localHeads = [];
    internal GitTransport? transport;
    internal GitPush? push;
    internal GitIndexerProgress stats = new();
    internal bool needPack;
    internal GitRemoteAutoTagOption downloadTags;
    internal bool pruneRefs;
    internal bool passedRefSpecs;
    internal GitFetchNegotiation negotiation;

    /// <summary>
    /// The fetch refspecs of this remote, as written.
    /// </summary>
    public ImmutableArray<string> FetchRefSpecs => this.CopyRefSpecs(push: false);

    /// <summary>
    /// The push refspecs of this remote, as written.
    /// </summary>
    public ImmutableArray<string> PushRefSpecs => this.CopyRefSpecs(push: true);

    /// <summary>
    /// The number of refspecs (fetch and push) of this remote.
    /// </summary>
    public int RefSpecCount => this.referenceSpecs.Count;

    /// <summary>
    /// Whether tags are downloaded when fetching.
    /// </summary>
    /// <remarks>
    /// To change it in the configuration, use <see cref="GitRepository.RemoteCollection.SetAutoTag"/>.
    /// </remarks>
    public GitRemoteAutoTagOption AutoTag => this.downloadTags;

    /// <summary>
    /// Whether remote-tracking references that no longer exist on the remote are removed when fetching.
    /// </summary>
    public bool PruneRefs => this.pruneRefs;

    /// <summary>
    /// Whether the remote is connected.
    /// </summary>
    public bool Connected => this.transport?.IsConnected ?? false;

    /// <summary>
    /// The object format of the remote repository.
    /// </summary>
    /// <remarks>Still available after <see cref="Disconnect"/>.</remarks>
    /// <exception cref="GitNetException">The remote has never connected.</exception>
    public GitObjectIDType ObjectIdType => this.TransportOrThrow().OidType;

    /// <summary>
    /// The capabilities of the remote.
    /// </summary>
    /// <exception cref="GitNetException">The remote has never connected.</exception>
    public GitRemoteCapabilities Capabilities => this.TransportOrThrow().Capabilities;

    private bool operationInProgress;

    internal GitRemote(GitRepository? repo, string? name, string? url, string? pushUrl, GitRemoteAutoTagOption downloadTags)
    {
        this.Repository = repo;
        this.Name = name;
        this.Url = url;
        this.PushUrl = pushUrl;
        this.downloadTags = downloadTags;
    }

    /// <summary>
    /// Disconnects and frees the transport.
    /// </summary>
    public void Dispose()
    {
        if (this.transport is { } transport)
        {
            this.Disconnect();

            transport.Dispose();
            this.transport = null;
        }
    }

    /// <summary>
    /// Gets the refspec at <paramref name="index"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is not less than
    /// <see cref="RefSpecCount"/>.</exception>
    public GitRefSpec GetRefSpec(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, this.referenceSpecs.Count);

        return this.referenceSpecs[index];
    }

    private ImmutableArray<string> CopyRefSpecs(bool push)
    {
        var builder = ImmutableArray.CreateBuilder<string>(this.referenceSpecs.Count);

        foreach (var spec in this.referenceSpecs)
        {
            if (spec.Push == push)
            {
                builder.Add(spec.InputString);
            }
        }

        return builder.ToImmutable();
    }

    private GitTransport TransportOrThrow()
    {
        return this.transport ?? throw new GitNetException("This remote has never connected!");
    }

    /// <summary>
    /// Creates an in-memory remote without a name, which is not saved to the repository configuration.
    /// </summary>
    public static GitRemote CreateAnonymous(GitRepository repo, string url)
    {
        ArgumentNullException.ThrowIfNull(repo);

        return Create(repo, null, url, null, default);
    }

    /// <summary>
    /// Creates a remote without a repository. Only connecting and listing the remote's references are possible.
    /// </summary>
    public static GitRemote CreateDetached(string url)
    {
        return Create(null, null, url, null, default);
    }

    /// <summary>
    /// Creates a remote from the given options: named and saved to the configuration of
    /// <see cref="GitRemoteCreateOptions.Repository"/>, anonymous (a repository but no name) or detached (no
    /// repository).
    /// </summary>
    /// <exception cref="ArgumentException">The name is not a valid remote name, or <paramref name="url"/> is
    /// empty.</exception>
    /// <exception cref="GitRemoteExistsException">The repository already has a remote of that name.</exception>
    public static GitRemote Create(string url, GitRemoteCreateOptions? options = null)
    {
        return Create(options?.Repository, options?.Name, url, options?.FetchSpec, options?.Flags ?? default);
    }

    /// <summary>
    /// Creates a remote from its parts, checking that the name is valid and that the repository has no
    /// remote of that name yet.
    /// </summary>
    internal static GitRemote Create(GitRepository? repository, string? remoteName, string url, string? fetchSpec, GitRemoteCreateFlags flags)
    {
        ArgumentNullException.ThrowIfNull(url);

        if (remoteName != null)
        {
            ThrowIfInvalidRemoteName(remoteName);

            if (repository != null && repository.RemoteExists(remoteName))
            {
                throw new GitRemoteExistsException($"remote '{remoteName}' already exists");
            }
        }

        // Without a repository, the 'insteadOf' rules come from the global, XDG and system configuration
        using var configReadOnly = repository != null
            ? repository.Config.CreateSnapshot()
            : (flags & GitRemoteCreateFlags.SkipInsteadOf) == 0 ? GitConfig.OpenDefault() : null;

        string canonicalUrl = CanonicalizeUrl(url);

        var remote = new GitRemote(repository, remoteName, null, null,
            remoteName == null ? GitRemoteAutoTagOption.None : GitRemoteAutoTagOption.Auto);

        if (configReadOnly != null && (flags & GitRemoteCreateFlags.SkipInsteadOf) == 0)
        {
            remote.Url = ApplyInsteadOf(configReadOnly, canonicalUrl, GitDirection.Fetch, true);
            remote.PushUrl = ApplyInsteadOf(configReadOnly, canonicalUrl, GitDirection.Push, false);
        }
        else
        {
            remote.Url = canonicalUrl;
        }

        if (remoteName != null && repository != null)
        {
            repository.Config.Set($"remote.{remoteName}.url", canonicalUrl);
        }

        if (fetchSpec != null || (remoteName != null && (flags & GitRemoteCreateFlags.SkipDefaultFetchSpec) == 0))
        {
            fetchSpec ??= DefaultFetchSpecForName(remoteName);

            remote.referenceSpecs.Add(GitRefSpec.Parse(fetchSpec, true));

            // Only written for named remotes with a repository
            if (remoteName != null && repository != null)
            {
                repository.Config.SetMultiVar($"remote.{remoteName}.fetch", "$^", fetchSpec);

                bool? prune = configReadOnly!.GetBoolean($"remote.{remoteName}.prune") ?? configReadOnly.GetBoolean("fetch.prune");

                if (prune.HasValue)
                {
                    remote.pruneRefs = prune.GetValueOrDefault();
                }
            }

            foreach (var spec in remote.referenceSpecs)
            {
                spec.DoWhatIMeanOnce(remote.references, ref remote.activeRefSpecs);
            }
        }

        return remote;
    }

    /// <summary>
    /// Canonicalizes a remote URL: on Windows, a UNC path is turned into //server/path form.
    /// </summary>
    internal static string CanonicalizeUrl(string url)
    {
        if (string.IsNullOrEmpty(url))
        {
            throw new ArgumentException("Cannot set an empty URL!", nameof(url));
        }

        // Convert a UNC path like \\server\path to //server/path, as core git does.
        if (OperatingSystem.IsWindows()
            && url.Length > 2 && url[0] == '\\' && url[1] == '\\' && char.IsAsciiLetterOrDigit(url[2]))
        {
            return url.Replace('\\', '/');
        }

        return url;
    }

    internal static string DefaultFetchSpecForName(ReadOnlySpan<char> name)
    {
        return $"+refs/heads/*:refs/remotes/{name}/*";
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

    /// <summary>
    /// Determines whether a name can be used for a remote: <c>refs/heads/test:refs/remotes/&lt;name&gt;/test</c> must
    /// be a valid fetch refspec.
    /// </summary>
    public static bool IsValidRemoteName(string? remoteName)
    {
        return RemoteNameIsValid(remoteName);
    }

    [SkipLocalsInit]
    internal static bool RemoteNameIsValid(ReadOnlySpan<char> remoteName)
    {
        if (remoteName.IsEmpty || remoteName.StartsWith('/') || remoteName.EndsWith('/'))
        {
            return false;
        }

        using var refSpec = new ConcatenatedChars(
            stackalloc char[ConcatenatedChars.StackLimit],
            "refs/heads/test:refs/remotes/",
            remoteName,
            "/test");

        return GitRefSpec.ParseAndValidate(refSpec.Span, true, null);
    }

    internal static void ThrowIfInvalidRemoteName(ReadOnlySpan<char> remoteName)
    {
        if (!RemoteNameIsValid(remoteName))
        {
            throw new ArgumentException($"Remote name '{remoteName}' is not valid!");
        }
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

    /// <summary>
    /// Opens a connection to the remote.
    /// </summary>
    /// <remarks>
    /// The transport is chosen from <see cref="IGitRemoteCallbacks.GetTransportForRemote"/>, then from the URL.
    /// Once a transport exists it is reused for later connections.
    /// </remarks>
    public async Task ConnectAsync(
        GitDirection direction,
        GitRemoteConnectOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        using var activity = GitTrace.StartOperation(GitTrace.ActivityNames.Connect);
        activity?.SetTag(GitTrace.TagNames.Direction, direction == GitDirection.Push ? "push" : "fetch");

        try
        {
            await this.ConnectCoreAsync(direction, options, activity, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            GitTrace.Failed(activity, e);
            throw;
        }
    }

    private async Task ConnectCoreAsync(
        GitDirection direction,
        GitRemoteConnectOptions? options,
        Activity? activity,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var transport = this.transport;

        var url = this.UrlForDirection(direction, options?.Callbacks);
        GitTrace.TagRemote(activity, this.Name, url);

        transport ??= options?.Callbacks?.GetTransportForRemote(this, url) ?? GitTransport.Create(this, url);

        try
        {
            await transport.ConnectAsync(url, direction, options, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // The transport is freed when connecting fails
            transport.Dispose();

            if (transport == this.transport)
            {
                this.transport = null;
            }

            throw;
        }

        this.transport = transport;
    }

    /// <summary>
    /// Asks a running download or upload to stop.
    /// </summary>
    /// <remarks>
    /// May be called from another thread. Prefer passing a <see cref="CancellationToken"/> to the operation.
    /// </remarks>
    public void Stop()
    {
        this.transport?.Cancel();
    }

    /// <summary>
    /// Closes the connection to the remote.
    /// </summary>
    /// <remarks>
    /// The references advertised by the remote stay available through <see cref="EnumerateRemoteReferences"/>.
    /// </remarks>
    public void Disconnect()
    {
        if (this.Connected)
        {
            this.transport!.Close();
        }
    }

    /// <summary>
    /// The references the remote advertised when connecting.
    /// </summary>
    /// <exception cref="GitNetException">The remote has never connected.</exception>
    public IEnumerable<GitRemoteHead> EnumerateRemoteReferences()
    {
        return this.TransportOrThrow().EnumerateRemoteReferences();
    }

    /// <inheritdoc cref="EnumerateRemoteReferences"/>
    public IAsyncEnumerable<GitRemoteHead> EnumerateRemoteReferencesAsync(CancellationToken cancellationToken = default)
    {
        return this.TransportOrThrow().EnumerateRemoteReferencesAsync(cancellationToken);
    }

    internal string UrlForDirection(GitDirection direction, IGitRemoteCallbacks? callbacks)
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

    internal string HTTPProxy(string url)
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

    /// <summary>
    /// Gets the name of the remote's default branch (e.g. "refs/heads/main").
    /// </summary>
    /// <remarks>
    /// The name comes from HEAD's symbolic target when the remote sent one. Otherwise it is guessed from the branches
    /// that point at the same commit as HEAD, preferring the local default branch name. The remote must have been connected.
    /// </remarks>
    /// <returns>The branch name, or null when the remote has no HEAD or no branch matches it.</returns>
    /// <exception cref="GitNetException">The remote has never connected.</exception>
    public string? GetDefaultBranch()
    {
        var heads = this.EnumerateRemoteReferences().ToList();

        if (heads.Count == 0 || heads[0].Name != Constants.GitHeadFile)
        {
            return null;
        }

        // HEAD is the first head, so when it names its target, that is the answer
        if (heads[0].SymRefTarget is { } target)
        {
            return target;
        }

        // Without symref information, look for the branches pointing at HEAD's commit. Return
        // the first one, unless the local default branch is one of them.
        string localDefault = this.Repository?.GetInitialBranch() ?? Constants.RefsHeadsDir + Constants.GitDefaultBranch;
        var headId = heads[0].Oid;
        GitRemoteHead? guess = null;

        for (int i = 1; i < heads.Count; ++i)
        {
            var head = heads[i];

            if (head.Oid != headId || !head.Name.StartsWith(Constants.RefsHeadsDir, StringComparison.Ordinal))
            {
                continue;
            }

            if (guess == null)
            {
                guess = head;
                continue;
            }

            if (head.Name == localDefault)
            {
                guess = head;
                break;
            }
        }

        return guess?.Name;
    }

    /// <summary>Creates a copy of the remote, with its URLs, refspecs and settings but without a connection.</summary>
    /// <returns>The copy.</returns>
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