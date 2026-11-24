using System.Collections.Frozen;

using JetBrains.Annotations;

using SharpGit2.Managed.Internal;
using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Remote.Push;

namespace SharpGit2.Managed.Remote.Transport;

/// <summary>
/// Carries the git protocol between the repository and a remote: lists the remote references, negotiates and
/// downloads packs, and pushes.
/// </summary>
/// <remarks>
/// Built-in transports handle "http", "https", "git" and "file" URLs, local paths and bundles. Register a custom one
/// with <see cref="Register"/>. A transport is used for one connection: <see cref="ConnectAsync"/>, then the
/// operations, then <see cref="Close"/>.
/// </remarks>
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
    /// <param name="urlScheme">The URL scheme, without "://"; compared case-insensitively.</param>
    /// <param name="transportCreate">Creates a transport for a remote.</param>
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

    /// <summary>Removes the custom transport registered for a URL scheme.</summary>
    /// <param name="urlScheme">The URL scheme, without "://".</param>
    /// <returns><see langword="false"/> if no custom transport was registered for <paramref name="urlScheme"/>.</returns>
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
    /// <param name="remote">The remote the transport is for.</param>
    /// <param name="url">The URL to connect to.</param>
    /// <returns>The transport.</returns>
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

    /// <summary>Creates the transport for repositories on the local file system.</summary>
    /// <param name="remote">The remote the transport is for.</param>
    /// <returns>The transport.</returns>
    public static GitTransport CreateLocal(GitRemote remote)
    {
        return new GitLocalTransport(remote);
    }

    private static GitTransport CreateSmart(GitRemote remote, GitSmartSubtransportCallback callback, bool rpc)
    {
        return new GitSmartTransport(remote, callback, rpc);
    }

    /// <summary>Creates the subtransport that carries the data of a smart protocol transport.</summary>
    /// <param name="transport">The smart protocol transport the subtransport is for.</param>
    /// <returns>The subtransport.</returns>
    public delegate IGitSmartSubTransport GitSmartSubtransportCallback(GitSmartTransport transport);

    /// <summary>Creates the transport that fetches from a bundle file.</summary>
    /// <param name="remote">The remote the transport is for.</param>
    /// <returns>The transport.</returns>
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

    /// <summary>Creates the HTTP(S) subtransport of the smart protocol.</summary>
    /// <param name="owner">The smart protocol transport (a <see cref="GitSmartTransport"/>).</param>
    /// <returns>The subtransport.</returns>
    public static IGitSmartSubTransport CreateSmartHTTPSubTransport(GitTransport owner)
    {
        return new GitSmartHttpSubTransport((GitSmartTransport)owner);
    }

    /// <summary>Creates the git:// subtransport of the smart protocol.</summary>
    /// <param name="owner">The smart protocol transport (a <see cref="GitSmartTransport"/>).</param>
    /// <returns>The subtransport.</returns>
    public static IGitSmartSubTransport CreateSmartGitSubTransport(GitTransport owner)
    {
        return new GitSmartGitSubTransport((GitSmartTransport)owner);
    }

    /// <summary>Creates the SSH subtransport of the smart protocol. Not supported yet.</summary>
    /// <param name="owner">The smart protocol transport.</param>
    /// <returns>Doesn't return.</returns>
    /// <exception cref="NotSupportedException">Always: SSH is not supported yet.</exception>
    public static IGitSmartSubTransport CreateSmartSSHSubTransport(GitTransport owner)
    {
        throw new NotSupportedException("The SSH transport is not supported yet. Register a custom transport for the \"ssh\" scheme to use SSH remotes.");
    }

    /// <summary>What the remote supports, known once connected.</summary>
    public abstract GitRemoteCapabilities Capabilities { get; }

    /// <summary>The object ID type of the remote repository, known once connected.</summary>
    public abstract GitObjectIDType OidType { get; }

    /// <summary>Whether the transport is connected.</summary>
    public abstract bool IsConnected { get; }

    /// <summary>Connects to the remote and reads its reference advertisement.</summary>
    /// <param name="url">The URL to connect to.</param>
    /// <param name="direction">Whether the connection is for fetching or pushing.</param>
    /// <param name="options">Callbacks, proxy and headers for the connection, or <see langword="null"/> for none.</param>
    /// <param name="cancelToken">Cancels the connection.</param>
    /// <returns>A task completing once connected.</returns>
    public abstract ValueTask ConnectAsync(
        string url,
        GitDirection direction,
        GitRemoteConnectOptions? options,
        CancellationToken cancelToken = default);

    /// <summary>Closes the connection.</summary>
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

    /// <summary>Closes the connection and releases the resources of the transport.</summary>
    public abstract void Dispose();

    /// <summary>Closes the connection and releases the resources of the transport; by default, calls <see cref="Dispose"/>.</summary>
    /// <returns>A task completing once disposed.</returns>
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

    /// <summary>Replaces the connection options (callbacks, proxy and headers) of a transport.</summary>
    /// <param name="options">The options.</param>
    public abstract void SetConnectOptions(GitRemoteConnectOptions options);

    /// <summary>Enumerates the references the remote advertised when connecting.</summary>
    /// <returns>The references.</returns>
    public abstract IEnumerable<GitRemoteHead> EnumerateRemoteReferences();

    /// <summary>Enumerates the references the remote advertised when connecting.</summary>
    /// <param name="cancel">Cancels the enumeration.</param>
    /// <returns>The references.</returns>
    public virtual IAsyncEnumerable<GitRemoteHead> EnumerateRemoteReferencesAsync(CancellationToken cancel = default)
    {
        cancel.ThrowIfCancellationRequested();

        return this.EnumerateRemoteReferences().ToAsyncEnumerable();
    }

    /// <summary>Sends a push: the reference updates and the pack of objects the remote lacks.</summary>
    /// <param name="push">The push to send.</param>
    /// <param name="cancellationToken">Cancels the push.</param>
    /// <returns>A task completing once the remote answered.</returns>
    public abstract ValueTask PushAsync(GitPush push, CancellationToken cancellationToken = default);

    /// <summary>Tells the remote which objects are wanted and which the repository already has, before downloading the pack.</summary>
    /// <param name="repository">The repository fetching.</param>
    /// <param name="fetchData">The wanted references, depth and shallow settings of the fetch.</param>
    /// <param name="cancelToken">Cancels the negotiation.</param>
    /// <returns>A task completing once negotiated.</returns>
    public abstract ValueTask NegotiateFetchAsync(GitRepository repository, GitFetchNegotiation fetchData, CancellationToken cancelToken);

    /// <summary>Gets the shallow commits the remote reported during the negotiation, to record in the "shallow" file.</summary>
    /// <returns>The ids of the shallow commits.</returns>
    public abstract IEnumerable<GitObjectID> GetShallowRoots();

    /// <summary>Downloads the negotiated pack and writes it into the repository's object database.</summary>
    /// <param name="repository">The repository fetching.</param>
    /// <param name="stats">Receives the progress of the download and indexing.</param>
    /// <param name="cancelToken">Cancels the download.</param>
    /// <returns>A task completing once the pack is stored.</returns>
    public abstract ValueTask DownloadPackAsync(GitRepository repository, GitIndexerProgress stats, CancellationToken cancelToken);
}