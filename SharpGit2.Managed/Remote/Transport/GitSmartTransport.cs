using System.Diagnostics;

using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Remote.Push;
using SharpGit2.Managed.Remote.Transport.Smart;

namespace SharpGit2.Managed.Remote.Transport;

public sealed class GitSmartTransport : GitTransport
{
    public GitRemote Owner { get; }

    public Uri? Url { get; private set; }

    private GitRemoteConnectOptionsInternal connectOptions;

    private GitDirection direction;

    private IGitSmartSubTransport wrapped;
    private Stream? currentStream;
    private SmartCapabilities capabilities;
    private GitValueList<object> references = new(16);
    private GitValueList<GitRemoteHead> heads = new(16);
    private GitValueList<object> common;
    private GitValueList<GitObjectID> shallowRoots;
    private volatile int cancelled;
    private Action<long> packetSizeCallback;
    private bool rpc;
    private bool haveRefs;
    private bool connected;
    private bool disposed;
    private readonly byte[] buffer = new byte[ushort.MaxValue + 1];
    private int bufferedSize = 0;

    public override GitRemoteCapabilities Capabilities
    {
        get
        {
            GitRemoteCapabilities result = 0;

            if (this.capabilities.PushOptions)
                result |= GitRemoteCapabilities.PushOptions;

            if (this.capabilities.WantTipSha1)
                result |= GitRemoteCapabilities.TipOID;

            if (this.capabilities.WantReachableSha1)
                result |= GitRemoteCapabilities.ReachableOid;

            return result;
        }
    }

    public override GitObjectIDType OidType
    {
        get
        {
            if (this.capabilities.ObjectFormat == null)
                return GitObjectIDType.Default;

            if (string.Equals("sha1", this.capabilities.ObjectFormat, StringComparison.OrdinalIgnoreCase))
                return GitObjectIDType.SHA1;

            if (string.Equals("sha256", this.capabilities.ObjectFormat, StringComparison.OrdinalIgnoreCase))
                return GitObjectIDType.SHA256;

            throw new GitNetException("Remote gave an invalid object ID format!");
        }
    }

    public override bool IsConnected => this.connected;

    public GitSmartTransport(GitRemote remote, GitSmartSubtransportCallback callback, bool rpc)
    {
        this.Owner = remote;
        this.rpc = rpc;

        this.wrapped = callback(this) ?? throw new GitNetException("Smart sub-transport create callback returned null!");
    }

    public override void Connect(Uri url, GitDirection direction, GitRemoteConnectOptions options)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        ArgumentNullException.ThrowIfNull(url);

        var service = direction switch
        {
            GitDirection.Fetch => GitSmartServiceType.UploadPackLS,
            GitDirection.Push => GitSmartServiceType.ReceivePackLS
        };

        this.ResetStream(true);

        this.connectOptions = options.NormalizeInternal(this.Owner.Repository);
        this.Url = url;
        this.direction = direction;

        this.currentStream = this.wrapped.Action(url, service);

        this.StoreRefs(this.rpc ? 2 : 1);

        if (this.rpc)
        {
            if (this.references.Count == 0 || this.references[0] is not GitPacketComment)
            {
                throw new GitNetException("Invalid response!");
            }

            this.references.RemoveAt(0);
        }

        this.haveRefs = true;

        if (this.references is not [GitPacketRef first, ..])
        {
            throw new GitNetException("Invalid response!");
        }

        var symrefs = new List<string>();
        if (TryDetectCapabilities(in first, ref this.capabilities, symrefs))
        {
            if (this.references.Count == 1 && first.Head.Name == "capabilities^{}" && first.Head.oid.IsZero)
            {
                this.references.Clear();
            }

            this.UpdateHeads(symrefs);
        }

        if (this.rpc)
        {
            this.ResetStream(false);
        }

        this.connected = true;
    }

    public override void Cancel()
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        this.cancelled = 1;
    }

    public override void Close()
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        GitSmartServiceType service = this.direction switch
        {
            GitDirection.Fetch => GitSmartServiceType.UploadPack,
            GitDirection.Push => GitSmartServiceType.ReceivePack
        };

        if (this.connected && !this.rpc)
        {
            this.currentStream!.Write("0000"u8);
        }

        this.ResetStream(true);

        this.common.Clear();

        this.Url = null;
        this.connected = false;
    }

    public override void Dispose()
    {
        if (this.disposed)
            return;

        this.Close();

        this.wrapped.Dispose();

        this.heads.Clear();
        this.references.Clear();
        this.connectOptions = default;
        this.shallowRoots.Clear();
        this.capabilities.Agent = null;
        this.capabilities.ObjectFormat = null;
        this.disposed = true;
    }

    public override void SetConnectOptions(GitRemoteConnectOptions options)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        throw new NotImplementedException();
    }

    public override IEnumerable<GitRemoteHead> EnumerateRemoteReferences()
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        return [.. this.heads.GetSpan()];
    }

    public override void Push(GitPush push)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        throw new NotImplementedException();
    }

    public override void NegotiateFetch(GitRepository repository, in GitFetchNegotiation fetchData)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        throw new NotImplementedException();
    }

    public override IEnumerable<GitObjectID> GetShallowRoots()
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        throw new NotImplementedException();
    }

    public override void DownloadPack(GitRepository repository, ref GitIndexerProgress stats)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        throw new NotImplementedException();
    }

    internal void StoreRefs(int flushes)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        throw new NotImplementedException();
    }

    internal void Receive()
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        throw new NotImplementedException();
    }

    internal void NegotiationStep(ReadOnlySpan<byte> data)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        if (this.direction != GitDirection.Fetch)
        {
            throw new InvalidOperationException("This operation is only valid for fetch!");
        }

        var stream = this.GetActionStream(GitSmartServiceType.UploadPack);

        stream.Write(data);
    }

    internal Stream GetPushStream()
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        return this.GetActionStream(GitSmartServiceType.ReceivePack);
    }

    private Stream GetActionStream(GitSmartServiceType service)
    {
        if (this.rpc)
        {
            this.ResetStream(false);
        }

        var stream = this.wrapped.Action(this.Url!, service);

        if (!stream.CanRead || !stream.CanWrite)
        {
            throw new GitInternalException(
                $"Stream returned from {nameof(IGitSmartSubTransport)}.{nameof(IGitSmartSubTransport.Action)}() must be a duplex stream (readable and writable).");
        }

        if (!(this.rpc || this.currentStream == null || this.currentStream == stream))
        {
            throw new GitInternalException($"Stateful implementations of {nameof(IGitSmartSubTransport)} must return the same stream object!");
        }

        this.currentStream = stream;

        return stream;
    }

    internal void UpdateHeads(List<string> symRefs)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        throw new NotImplementedException();
    }

    internal static bool TryDetectCapabilities(in GitPacketRef packet, ref SmartCapabilities caps, List<string> symRefs)
    {
        throw new NotImplementedException();
    }

    internal GitCredential? GetCredentials(string? user, GitCredentialType methods)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        if (this.connectOptions.Callbacks is { } callbacks)
        {
            Debug.Assert(this.Url != null);

            return callbacks.Credentials(this.Url, user, methods);
        }

        return null;
    }

    internal bool CertificateCheck(GitCertificate certificate, bool valid, string hostName)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        if (this.connectOptions.Callbacks is { } callbacks)
        {
            return callbacks.CertificateCheck(certificate, valid, hostName);
        }

        return false;
    }

    private void ResetStream(bool closeSubTransport)
    {
        if (this.currentStream is { } stream)
        {
            stream.Dispose();
            this.currentStream = null;
        }

        if (closeSubTransport)
        {
            this.Url = null;

            this.wrapped.Close();
        }

        this.capabilities.Agent = null;
        this.capabilities.ObjectFormat = null;
    }

    internal struct SmartCapabilities
    {
        public uint CapabilityFlags;
        public string? ObjectFormat;
        public string? Agent;

        public bool Common
        {
            get => (this.CapabilityFlags & (1u << 0)) != 0;
            set => this.CapabilityFlags = value ? this.CapabilityFlags | (1u << 0) : this.CapabilityFlags & ~(1u << 0);
        }

        public bool OfsDelta
        {
            get => (this.CapabilityFlags & (1u << 1)) != 0;
            set => this.CapabilityFlags = value ? this.CapabilityFlags | (1u << 1) : this.CapabilityFlags & ~(1u << 1);
        }

        public bool MultiAck
        {
            get => (this.CapabilityFlags & (1u << 2)) != 0;
            set => this.CapabilityFlags = value ? this.CapabilityFlags | (1u << 2) : this.CapabilityFlags & ~(1u << 2);
        }

        public bool MultiAckDetailed
        {
            get => (this.CapabilityFlags & (1u << 3)) != 0;
            set => this.CapabilityFlags = value ? this.CapabilityFlags | (1u << 3) : this.CapabilityFlags & ~(1u << 3);
        }

        public bool SideBand
        {
            get => (this.CapabilityFlags & (1u << 4)) != 0;
            set => this.CapabilityFlags = value ? this.CapabilityFlags | (1u << 4) : this.CapabilityFlags & ~(1u << 4);
        }

        public bool SideBand64k
        {
            get => (this.CapabilityFlags & (1u << 5)) != 0;
            set => this.CapabilityFlags = value ? this.CapabilityFlags | (1u << 5) : this.CapabilityFlags & ~(1u << 5);
        }

        public bool IncludeTag
        {
            get => (this.CapabilityFlags & (1u << 6)) != 0;
            set => this.CapabilityFlags = value ? this.CapabilityFlags | (1u << 6) : this.CapabilityFlags & ~(1u << 6);
        }

        public bool DeleteRefs
        {
            get => (this.CapabilityFlags & (1u << 7)) != 0;
            set => this.CapabilityFlags = value ? this.CapabilityFlags | (1u << 7) : this.CapabilityFlags & ~(1u << 7);
        }

        public bool ReportStatus
        {
            get => (this.CapabilityFlags & (1u << 8)) != 0;
            set => this.CapabilityFlags = value ? this.CapabilityFlags | (1u << 8) : this.CapabilityFlags & ~(1u << 8);
        }

        public bool ThinPack
        {
            get => (this.CapabilityFlags & (1u << 9)) != 0;
            set => this.CapabilityFlags = value ? this.CapabilityFlags | (1u << 9) : this.CapabilityFlags & ~(1u << 9);
        }

        public bool WantTipSha1
        {
            get => (this.CapabilityFlags & (1u << 10)) != 0;
            set => this.CapabilityFlags = value ? this.CapabilityFlags | (1u << 10) : this.CapabilityFlags & ~(1u << 10);
        }

        public bool WantReachableSha1
        {
            get => (this.CapabilityFlags & (1u << 11)) != 0;
            set => this.CapabilityFlags = value ? this.CapabilityFlags | (1u << 11) : this.CapabilityFlags & ~(1u << 11);
        }

        public bool Shallow
        {
            get => (this.CapabilityFlags & (1u << 12)) != 0;
            set => this.CapabilityFlags = value ? this.CapabilityFlags | (1u << 12) : this.CapabilityFlags & ~(1u << 12);
        }

        public bool PushOptions
        {
            get => (this.CapabilityFlags & (1u << 13)) != 0;
            set => this.CapabilityFlags = value ? this.CapabilityFlags | (1u << 13) : this.CapabilityFlags & ~(1u << 13);
        }
    }

    internal struct PacketParseData
    {
        public GitObjectIDType OidType;
        public bool SeenCapabilities;
    }
}