using System.Net;
using System.Net.Sockets;
using System.Text;

namespace SharpGit2.Managed.Remote.Transport;

/// <summary>
/// Smart sub-transport for git:// URLs (the git daemon protocol): a plain TCP connection, by default to port 9418,
/// with no encryption or authentication. Uses a <see cref="Socket"/> directly.
/// </summary>
/// <remarks>
/// It's stateful: the advertisement and the rest of the exchange (upload-pack or receive-pack) share one
/// connection. Differences from the other sub-transports:
/// <list type="bullet">
/// <item><description>
/// The connection is opened (asynchronously, and cancelable) on the stream's first read or write, not in
/// <see cref="Action"/>.
/// </description></item>
/// <item><description>
/// The request's "host=" is the URL's whole host and port, as git sends it; a port is kept, and IPv6 addresses work.
/// </description></item>
/// <item><description>
/// A push connects to port 9418 when the URL has no port, like a fetch.
/// </description></item>
/// <item><description>A request too long for a packet throws.</description></item>
/// </list>
/// </remarks>
internal sealed class GitSmartGitSubTransport : IGitSmartSubTransport
{
    private const string PrefixGit = "git://";
    private const string CommandUploadPack = "git-upload-pack";
    private const string CommandReceivePack = "git-receive-pack";

    /// <summary>The git daemon's port.</summary>
    internal const int DefaultPort = 9418;

    // The most a packet line can hold, less its 4-byte length prefix
    private const int MaxRequestLength = 65520;

    private readonly GitSmartTransport owner;
    private GitProtoStream? currentStream;

    public GitSmartGitSubTransport(GitSmartTransport owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        this.owner = owner;
    }

    // _git_action
    public Stream Action(string url, GitSmartServiceType action)
    {
        ArgumentNullException.ThrowIfNull(url);

        switch (action)
        {
            case GitSmartServiceType.UploadPackLS:
                return this.OpenStream(url, CommandUploadPack);

            case GitSmartServiceType.ReceivePackLS:
                return this.OpenStream(url, CommandReceivePack);

            // _git_uploadpack, _git_receivepack: the rest of the exchange is on the advertisement's connection
            case GitSmartServiceType.UploadPack:
                return this.currentStream ?? throw new GitNetException("must call UPLOADPACK_LS before UPLOADPACK");

            case GitSmartServiceType.ReceivePack:
                return this.currentStream ?? throw new GitNetException("must call RECEIVEPACK_LS before RECEIVEPACK");

            default:
                throw new ArgumentOutOfRangeException(nameof(action));
        }
    }

    // _git_uploadpack_ls, _git_receivepack_ls
    private GitProtoStream OpenStream(string url, string command)
    {
        string streamUrl = url.StartsWith(PrefixGit, StringComparison.Ordinal) ? url[PrefixGit.Length..] : url;

        // Parse the URL, which must have a host
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.DnsSafeHost.Length == 0)
        {
            throw new GitNetException($"malformed URL '{url}'");
        }

        byte[] request = GenerateRequest(command, streamUrl);
        int port = uri.IsDefaultPort || uri.Port < 0 ? DefaultPort : uri.Port;

        this.currentStream?.Dispose();
        this.currentStream = new GitProtoStream(this, uri.DnsSafeHost, port, request);

        return this.currentStream;
    }

    /// <summary>
    /// The request that starts the exchange: a packet line "<c>command /path\0host=host[:port]\0</c>".
    /// </summary>
    internal static byte[] GenerateRequest(string command, string streamUrl)
    {
        int slash = streamUrl.IndexOf('/');

        if (slash < 0)
        {
            throw new GitNetException("malformed URL");
        }

        // The host as written in the URL, port included, goes into the request's "host="
        var host = streamUrl.AsSpan(0, slash);
        var repo = streamUrl.AsSpan(slash);

        // "/~user/repo" asks for "~user/repo"
        if (repo.Length > 1 && repo[1] == '~')
        {
            repo = repo[1..];
        }

        int length = 4 + Encoding.UTF8.GetByteCount(command) + 1 + Encoding.UTF8.GetByteCount(repo) + 1
                     + "host=".Length + Encoding.UTF8.GetByteCount(host) + 1;

        if (length > MaxRequestLength)
        {
            throw new GitNetException("the URL is too long for a git:// request");
        }

        return Encoding.UTF8.GetBytes($"{length:x4}{command} {repo}\0host={host}\0");
    }

    // _git_close: the stream is disposed before (GitSmartTransport.ResetStream)
    public void Close()
    {
    }

    // _git_free
    public void Dispose()
    {
        this.currentStream?.Dispose();
        this.currentStream = null;
    }

    /// <summary>
    /// The connection of one exchange. It connects, and sends the request, on the first read or write.
    /// </summary>
    private sealed class GitProtoStream(GitSmartGitSubTransport owner, string host, int port, byte[] request) : Stream
    {
        private Socket? socket;
        private NetworkStream? io;
        private bool sentCommand;
        private bool disposed;

        public override bool CanRead => !this.disposed;

        public override bool CanWrite => !this.disposed;

        public override bool CanSeek => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        // Opens the socket to the host, then sends the request
        private async ValueTask<NetworkStream> EnsureConnectedAsync(CancellationToken cancellationToken)
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);

            if (this.io == null)
            {
                GitTrace.Connecting(host, port);

                var newSocket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };

                try
                {
                    await newSocket.ConnectAsync(new DnsEndPoint(host, port), cancellationToken).ConfigureAwait(false);
                }
                catch (SocketException e)
                {
                    newSocket.Dispose();
                    throw new GitNetException($"failed to connect to {host}:{port}: {e.Message}", e);
                }
                catch
                {
                    newSocket.Dispose();
                    throw;
                }

                this.socket = newSocket;
                this.io = new NetworkStream(newSocket, ownsSocket: true);
            }

            if (!this.sentCommand)
            {
                await this.io.WriteAsync(request, cancellationToken).ConfigureAwait(false);
                this.sentCommand = true;
            }

            return this.io;
        }

        private NetworkStream EnsureConnected() => this.EnsureConnectedAsync(CancellationToken.None).AsTask().GetAwaiter().GetResult();

        // Reads from the connection, connecting first if needed
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var stream = await this.EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);

            return await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            this.ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(Span<byte> buffer) => this.EnsureConnected().Read(buffer);

        public override int Read(byte[] buffer, int offset, int count) => this.Read(buffer.AsSpan(offset, count));

        // Writes to the connection, connecting first if needed
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var stream = await this.EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);

            await stream.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            this.WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Write(ReadOnlySpan<byte> buffer) => this.EnsureConnected().Write(buffer);

        public override void Write(byte[] buffer, int offset, int count) => this.Write(buffer.AsSpan(offset, count));

        public override void Flush() => this.io?.Flush();

        public override Task FlushAsync(CancellationToken cancellationToken) => this.io?.FlushAsync(cancellationToken) ?? Task.CompletedTask;

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        // Closes the socket and detaches from the transport
        protected override void Dispose(bool disposing)
        {
            if (disposing && !this.disposed)
            {
                this.disposed = true;

                if (ReferenceEquals(owner.currentStream, this))
                {
                    owner.currentStream = null;
                }

                this.io?.Dispose();
                this.socket?.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
