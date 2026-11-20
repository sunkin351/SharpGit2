using SharpGit2.Managed.Internal;
using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Remote.Push;

namespace SharpGit2.Managed.Remote.Transport;

/// <summary>
/// Fetches from a bundle file (made by <c>git bundle create</c>): a header listing what it requires and offers, and a
/// pack. It's chosen for a local path to a regular file that reads as a bundle, whatever its name (see
/// <see cref="Probe"/>); registering the "bundle" scheme (<see cref="GitTransport.Register"/>) replaces it.
/// </summary>
/// <remarks>
/// It can only fetch: pushing, shallow fetches and fetching into a shallow repository aren't supported. The whole
/// pack is read whatever is wanted (a bundle can't be sliced by refspec), and only the selected references are
/// updated.
/// </remarks>
internal sealed class GitBundleTransport : GitTransport
{
    private const int PackChunk = 65536;

    private readonly GitRemote owner;
    private FileStream? file;
    private GitBundleHeader header = new();
    private GitRemoteConnectOptionsInternal connectOptions;
    private volatile bool cancelled;
    private bool connected, haveReferences, verified, disposed;

    public GitBundleTransport(GitRemote owner)
    {
        this.owner = owner;
    }

    /// <summary>
    /// Whether <paramref name="url"/> is a local path, as opposed to an scp-like <c>host:path</c> address: a
    /// drive-rooted path on Windows, or one where no colon comes before the first separator.
    /// </summary>
    private static bool IsLocalPath(string url)
    {
        if (GitNetUrl.IsUrl(url))
        {
            return false;
        }

        if (OperatingSystem.IsWindows() && GitPath.RootOffset(url) > 0)
        {
            return true;
        }

        foreach (char c in url)
        {
            if (c == ':')
            {
                return false;
            }

            if (c == '/' || (OperatingSystem.IsWindows() && c == '\\'))
            {
                return true;
            }
        }

        return true;
    }

    /// <summary>
    /// Whether <paramref name="url"/> is a local path to a bundle: a regular file whose header parses (a well-formed
    /// bundle that can't be used counts, so that connecting can say why).
    /// </summary>
    /// <exception cref="GitOSException">The file can't be read.</exception>
    internal static bool Probe(string url)
    {
        if (!IsLocalPath(url))
        {
            return false;
        }

        // Only regular files can be bundles: special files may block or have side effects
        if (!FileSystemHelpers.p_stat(url, out var stat) || !stat.st_mode.IsRegularFile)
        {
            return false;
        }

        FileStream stream;

        try
        {
            stream = new FileStream(url, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new GitOSException($"failed to open '{url}'", e);
        }

        using (stream)
        {
            try
            {
                GitBundleParser.Parse(stream);
                return true;
            }
            catch (GitBundleException)
            {
                return false;
            }
        }
    }

    /// <summary>A bundle serves the tips it advertises, but not other reachable objects it doesn't hold.</summary>
    public override GitRemoteCapabilities Capabilities => GitRemoteCapabilities.TipOID;

    /// <summary>The bundle's object format; stays available after <see cref="Close"/>.</summary>
    public override GitObjectIDType OidType => this.header.ObjectIdType;

    public override bool IsConnected => this.connected;

    // Releases the file and returns the transport to its unconnected state
    private void Reset()
    {
        this.file?.Dispose();
        this.file = null;

        this.header = new GitBundleHeader();

        this.connected = false;
        this.haveReferences = false;
        this.verified = false;
        this.cancelled = false;
    }

    // Opens the bundle for fetching and reads its header
    public override ValueTask ConnectAsync(string url, GitDirection direction, GitRemoteConnectOptions? options, CancellationToken cancelToken = default)
    {
        try
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);
            ArgumentNullException.ThrowIfNull(url);

            if (this.connected)
            {
                return ValueTask.CompletedTask;
            }

            if (direction != GitDirection.Fetch)
            {
                throw new NotSupportedException("the bundle transport does not support pushing");
            }

            this.connectOptions = GitRemoteConnectOptions.NormalizeInternal(options, this.owner.Repository);
            cancelToken.ThrowIfCancellationRequested();

            this.Reset();

            try
            {
                try
                {
                    this.file = new FileStream(url, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.None);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    throw new GitOSException($"failed to open bundle '{url}'", e);
                }

                var parsed = GitBundleParser.Parse(this.file);

                if (parsed.UnsupportedReason is { } reason)
                {
                    throw new NotSupportedException(reason);
                }

                // The file is now at the start of the pack, which follows the header
                this.header = parsed;
                MoveHeadFirst(this.header.References);

                this.connected = true;
                this.haveReferences = true;
            }
            catch
            {
                this.Reset();
                throw;
            }

            return ValueTask.CompletedTask;
        }
        catch (Exception e)
        {
            return ValueTask.FromException(e);
        }
    }

    /// <summary>
    /// Advertises a recorded HEAD first, like the smart transports, keeping the order of the others.
    /// </summary>
    private static void MoveHeadFirst(List<GitRemoteHead> references)
    {
        int index = references.FindIndex(r => r.Name == Constants.GitHeadFile);

        if (index > 0)
        {
            var head = references[index];
            references.RemoveAt(index);
            references.Insert(0, head);
        }
    }

    // Stores the connect options; only allowed while connected
    public override void SetConnectOptions(GitRemoteConnectOptions options)
    {
        if (!this.connected)
        {
            throw new GitNetException("cannot reconfigure a transport that is not connected");
        }

        this.connectOptions = GitRemoteConnectOptions.NormalizeInternal(options, this.owner.Repository);
    }

    // Returns the references the bundle advertises, once connected
    public override IEnumerable<GitRemoteHead> EnumerateRemoteReferences()
    {
        if (!this.haveReferences)
        {
            throw new GitNetException("the transport has not yet loaded the refs");
        }

        return this.header.References;
    }

    // Pushing to a bundle is not supported
    public override ValueTask PushAsync(GitPush push, CancellationToken cancellationToken = default) =>
        ValueTask.FromException(new NotSupportedException("the bundle transport does not support pushing"));

    // Checks a fetch request against the bundle, starting from a clean state each time
    public override ValueTask NegotiateFetchAsync(GitRepository repository, GitFetchNegotiation fetchData, CancellationToken cancelToken)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(repository);

            // A verification result must not carry over between attempts or repositories
            this.verified = false;

            if (this.cancelled)
            {
                this.cancelled = false;
                throw new OperationCanceledException("the fetch was cancelled");
            }

            cancelToken.ThrowIfCancellationRequested();

            if (fetchData.Depth != GitFetchOptions.DepthFull)
            {
                throw new NotSupportedException("shallow fetch is not supported by the bundle transport");
            }

            // Writing the remote's empty shallow roots would wipe the destination's "shallow" file, so a shallow repository
            // is refused here
            if (fetchData.ShallowRoots is { Length: > 0 })
            {
                throw new NotSupportedException("cannot fetch a bundle into a shallow repository");
            }

            if (repository.ObjectIdType != this.header.ObjectIdType)
            {
                throw new GitNetException(
                    $"the bundle uses {TypeName(this.header.ObjectIdType)} object ids, but the repository uses {TypeName(repository.ObjectIdType)}");
            }

            GitBundleParser.CheckPrerequisites(this.header, repository);

            this.verified = true;

            return ValueTask.CompletedTask;
        }
        catch (Exception e)
        {
            return ValueTask.FromException(e);
        }
    }

    private static string TypeName(GitObjectIDType type) => type == GitObjectIDType.SHA256 ? "sha256" : "sha1";

    // Negotiation established that neither side is shallow, so there are no shallow roots
    public override IEnumerable<GitObjectID> GetShallowRoots() => [];

    // Writes the pack from the bundle into the repository
    public override async ValueTask DownloadPackAsync(GitRepository repository, GitIndexerProgress stats, CancellationToken cancelToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(stats);

        if (!this.connected || this.file is not { } stream)
        {
            throw new GitNetException("the bundle is not open");
        }

        if (!this.verified)
        {
            throw new GitNetException("the bundle has not been verified against this repository");
        }

        // Connect left the file at the pack, but an earlier download may have moved it, so a retry starts at the
        // pack's offset
        stream.Seek(this.header.PackOffset, SeekOrigin.Begin);

        // Thin-pack bases are looked up in this repository while the pack is written, so an incremental bundle's deltas
        // find their prerequisites here
        var callbacks = this.connectOptions.Callbacks;
        using var writePack = repository.ObjectDatabase.WritePack(callbacks == null ? null : callbacks.TransferProgress);

        stats.Clear();

        byte[] buffer = new byte[PackChunk];

        while (true)
        {
            if (this.cancelled)
            {
                this.cancelled = false;
                throw new OperationCanceledException("the fetch was cancelled");
            }

            int read = await stream.ReadAsync(buffer, cancelToken).ConfigureAwait(false);

            if (read == 0)
            {
                break;
            }

            stats.ReceivedBytes += (ulong)read;
            writePack.Append(buffer.AsSpan(0, read), stats, cancelToken);
        }

        // Only a cleanly finished bundle may publish the pack
        writePack.Commit(stats, cancelToken);
    }

    // Cancellation only sets a flag; the download checks it between reads
    public override void Cancel() => this.cancelled = true;

    // The advertised references stay available after disconnecting
    public override void Close()
    {
        this.file?.Dispose();
        this.file = null;

        this.connected = false;
        this.verified = false;
        this.cancelled = false;
    }

    // Releases the bundle file and marks the transport as disposed
    public override void Dispose()
    {
        if (this.disposed)
        {
            return;
        }

        this.Reset();
        this.disposed = true;
    }
}
