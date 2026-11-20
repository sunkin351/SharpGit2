using System.Collections.Frozen;

using JetBrains.Annotations;

using SharpGit2.Managed.Internal;
using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Remote.Push;

namespace SharpGit2.Managed.Remote.Transport;

[PublicAPI]
public abstract class GitTransport : IAsyncDisposable
{
    private static readonly FrozenDictionary<string, Func<GitRemote, GitTransport>> BuiltInTransports = new Dictionary<string, Func<GitRemote, GitTransport>>(StringComparer.OrdinalIgnoreCase)
    {
        { "git", remote => CreateSmart(remote, CreateSmartGitSubTransport, false) },
        { "http", remote => CreateSmart(remote, CreateSmartHTTPSubTransport, true) },
        { "https", remote => CreateSmart(remote, CreateSmartHTTPSubTransport, true) },
        { "file", CreateLocal },
        { "ssh", remote => CreateSmart(remote, CreateSmartSSHSubTransport, false) },
        { "ssh+git", remote => CreateSmart(remote, CreateSmartSSHSubTransport, false) },
        { "git+ssh", remote => CreateSmart(remote, CreateSmartSSHSubTransport, false) },
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, Func<GitRemote, GitTransport>> CustomTransports = new(StringComparer.OrdinalIgnoreCase);

    private static readonly Lock CustomTransportsLock = new();

    /// <summary>
    /// Registers a custom transport for URLs of the form "<paramref name="urlScheme"/>://...".
    /// </summary>
    /// <remarks>
    /// Registering the "ssh" scheme also makes it handle scp-like addresses (<c>user@host:path</c>).
    /// </remarks>
    /// <exception cref="GitTransportExistsException">A custom transport is already registered for this scheme.</exception>
    public static void Register(string urlScheme, Func<GitRemote, GitTransport> transportCreate)
    {
        ArgumentException.ThrowIfNullOrEmpty(urlScheme);
        ArgumentNullException.ThrowIfNull(transportCreate);

        lock (CustomTransportsLock)
        {
            if (!CustomTransports.TryAdd(urlScheme, transportCreate))
            {
                throw new GitTransportExistsException($"A transport for the scheme '{urlScheme}' is already registered!");
            }
        }
    }

    public static bool Unregister(string urlScheme)
    {
        lock (CustomTransportsLock)
        {
            return CustomTransports.Remove(urlScheme);
        }
    }

    /// <summary>
    /// Creates the transport that handles <paramref name="url"/>.
    /// </summary>
    /// <exception cref="GitNetException">No transport handles this URL.</exception>
    public static GitTransport Create(GitRemote remote, string url)
    {
        ArgumentNullException.ThrowIfNull(remote);
        ArgumentNullException.ThrowIfNull(url);

        var func = FindTransportByUrl(url) ?? throw new GitNetException("Unsupported URL protocol!");

        return func(remote);
    }

    public static GitTransport CreateDummy(GitRemote remote)
    {
        throw new NotImplementedException();
    }

    public static GitTransport CreateLocal(GitRemote remote)
    {
        return new GitLocalTransport(remote);
    }

    private static GitTransport CreateSmart(GitRemote remote, GitSmartSubtransportCallback callback, bool rpc)
    {
        return new GitSmartTransport(remote, callback, rpc);
    }

    public delegate IGitSmartSubTransport GitSmartSubtransportCallback(GitSmartTransport transport);

    public static GitTransport CreateBundle(GitRemote remote)
    {
        return new GitBundleTransport(remote);
    }

    /// <summary>
    /// The transport for bundles. A custom transport registered under the "bundle" scheme takes precedence
    /// over the built-in transport for any path detected as a bundle.
    /// </summary>
    private static Func<GitRemote, GitTransport> BundleTransport() => FindTransportByScheme("bundle") ?? CreateBundle;

    /// <summary>
    /// Finds the transport for a URL. Bundles are recognized by their contents, not by a scheme
    /// (see <see cref="GitBundleTransport.Probe"/>).
    /// </summary>
    /// <exception cref="GitOSException">A file that may be a bundle can't be read.</exception>
    internal static Func<GitRemote, GitTransport>? FindTransportByUrl(string url)
    {
        bool bundleProbed = false;

        if (GitNetUrl.TryGetScheme(url, out var scheme))
        {
            var found = FindTransportByScheme(scheme.ToString());

            if (found != null)
            {
                return found;
            }
        }

        // On Windows, an absolute local path ("C:\repo") can look like an scp-like SSH address,
        // so a path to an existing directory wins.
        if (OperatingSystem.IsWindows() && Directory.Exists(url))
        {
            return CreateLocal;
        }

        // Check for a bundle before the colon test, so a drive letter isn't read as an SSH host
        if (OperatingSystem.IsWindows() && GitPath.RootOffset(url) > 0)
        {
            bundleProbed = true;

            if (GitBundleTransport.Probe(url))
            {
                return BundleTransport();
            }
        }

        // scp-like SSH address: "user@host:path"
        if (url.Contains(':') && !GitNetUrl.IsUrl(url))
        {
            return FindTransportByScheme("ssh");
        }

        // A bundle is an ordinary file, so the directory checks do not apply to it
        if (!bundleProbed && GitBundleTransport.Probe(url))
        {
            return BundleTransport();
        }

        if (!OperatingSystem.IsWindows() && Directory.Exists(url))
        {
            return CreateLocal;
        }

        return null;
    }

    private static Func<GitRemote, GitTransport>? FindTransportByScheme(string scheme)
    {
        lock (CustomTransportsLock)
        {
            if (CustomTransports.TryGetValue(scheme, out var custom))
            {
                return custom;
            }
        }

        return BuiltInTransports.GetValueOrDefault(scheme);
    }

    public static IGitSmartSubTransport CreateSmartHTTPSubTransport(GitTransport owner)
    {
        return new GitSmartHttpSubTransport((GitSmartTransport)owner);
    }

    public static IGitSmartSubTransport CreateSmartGitSubTransport(GitTransport owner)
    {
        return new GitSmartGitSubTransport((GitSmartTransport)owner);
    }

    public static IGitSmartSubTransport CreateSmartSSHSubTransport(GitTransport owner)
    {
        throw new NotSupportedException("The SSH transport is not supported yet. Register a custom transport for the \"ssh\" scheme to use SSH remotes.");
    }

    public abstract GitRemoteCapabilities Capabilities { get; }

    public abstract GitObjectIDType OidType { get; }

    public abstract bool IsConnected { get; }

    public abstract ValueTask ConnectAsync(
        string url,
        GitDirection direction,
        GitRemoteConnectOptions? options,
        CancellationToken cancelToken = default);

    public abstract void Close();

    /// <summary>
    /// Asks a running operation to stop as soon as possible.
    /// </summary>
    /// <remarks>
    /// May be called from another thread while an operation is in progress.
    /// </remarks>
    public virtual void Cancel()
    {
    }

    public abstract void Dispose();

    public virtual ValueTask DisposeAsync()
    {
        try
        {
            this.Dispose();
            return ValueTask.CompletedTask;
        }
        catch (Exception e)
        {
            return ValueTask.FromException(e);
        }
    }

    public abstract void SetConnectOptions(GitRemoteConnectOptions options);

    public abstract IEnumerable<GitRemoteHead> EnumerateRemoteReferences();

    public virtual IAsyncEnumerable<GitRemoteHead> EnumerateRemoteReferencesAsync(CancellationToken cancel = default)
    {
        cancel.ThrowIfCancellationRequested();

        return this.EnumerateRemoteReferences().ToAsyncEnumerable();
    }

    public abstract ValueTask PushAsync(GitPush push, CancellationToken cancellationToken = default);

    public abstract ValueTask NegotiateFetchAsync(GitRepository repository, GitFetchNegotiation fetchData, CancellationToken cancelToken);

    public abstract IEnumerable<GitObjectID> GetShallowRoots();

    public abstract ValueTask DownloadPackAsync(GitRepository repository, GitIndexerProgress stats, CancellationToken cancelToken);
}