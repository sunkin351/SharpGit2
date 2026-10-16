using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.Internal;
using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.RefSpec;
using SharpGit2.Managed.Remote.Push;
using SharpGit2.Managed.Remote.Transport.Smart;

namespace SharpGit2.Managed.Remote.Transport;

public sealed class GitSmartTransport : GitTransport
{
    internal static bool OffsetDeltaEnabled { get; set; }

    public GitRemote Owner { get; }

    public Uri? Url { get; private set; }

    internal GitRemoteConnectOptionsInternal connectOptions;

    private GitDirection direction;

    private IGitSmartSubTransport wrapped;
    private Stream? currentStream;
    private SmartCapabilities capabilities;
    private GitValueList<GitPacket> references = new(16);
    private GitValueList<GitRemoteHead> heads = new(16);
    private GitValueList<GitPacketAck> common;
    private GitValueList<GitObjectID> shallowRoots;
    private volatile int cancelled;
    private Action<long>? packetSizeCallback;
    private bool rpc;
    private bool haveRefs;
    private bool connected;
    private bool disposed;
    private readonly byte[] buffer = new byte[ushort.MaxValue + 1];
    private int bufferedSize = 0;
    private bool operationInProgress = false;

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

    public override void Connect(Uri url, GitDirection direction, GitRemoteConnectOptions? options)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        ArgumentNullException.ThrowIfNull(url);

        this.CancellationToken.ThrowIfCancellationRequested();

        using var cancelRegistration = this.CancellationToken.Register(state => Interlocked.Exchange(ref ((GitSmartTransport)state!).cancelled, 1), this);

        var service = direction switch
        {
            GitDirection.Fetch => GitSmartServiceType.UploadPackLS,
            GitDirection.Push => GitSmartServiceType.ReceivePackLS,
            _ => throw new ArgumentOutOfRangeException(nameof(direction))
        };

        this.ResetStream(true);

        this.connectOptions = GitRemoteConnectOptions.NormalizeInternal(options, this.Owner.Repository);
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

        var symrefs = new List<GitRefSpec>();
        if (TryDetectCapabilities(first, ref this.capabilities, symrefs))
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

    public override Task PushAsync(GitPush push, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        cancellationToken.ThrowIfCancellationRequested();

        throw new NotImplementedException();
    }

    public override void NegotiateFetch(GitRepository repository, in GitFetchNegotiation fetchData)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        ArgumentNullException.ThrowIfNull(repository);

        this.SetupCapabilities(in fetchData);
        this.SetupShallowRoots(in fetchData);

        using (var writer = new ArrayPoolBufferWriter<byte>(4 * 1024))
        {
            Utf8BufferBuilder builder = new(writer);

            this.capabilities.BufferWants(in fetchData, ref builder);

            var walk = new GitRevWalk(repository);

            walk.PushGlob("refs/*", false, false, true);

            if (fetchData.Depth > 0)
            {
                builder.Flush();

                this.NegotiationStep(writer.WrittenSpan);

                if (!this.rpc)
                {
                    writer.FastClear();
                }

                while (true)
                {
                    GitPacket? packet = this.ReceivePacket();

                    if (packet == null)
                    {
                        break;
                    }

                    bool complete = false;
                    switch (packet)
                    {
                        case GitPacketShallow shallow:
                            this.shallowRoots.Add(shallow.Oid);
                            break;
                        case GitPacketUnshallow unshallow:
                            this.shallowRoots.Remove(unshallow.Oid);
                            break;
                        case GitPacketFlush:
                            complete = true;
                            break;
                        default:
                            throw new GitNetException("Unexpected packet type!");
                    }

                    if (complete)
                    {
                        break;
                    }
                }
            }

            // ACK extensions are only parsed. The first ACK is taken as enough common objects. Negotiation gives up
            // if no answer comes within the first 256 haves sent.

            for (int i = 0; i < 256;)
            {
                if (!walk.Next(out var oid))
                {
                    break;
                }

                builder.WriteHavePacket(in oid);

                i += 1;

                if (i % 20 == 0)
                {
                    if (this.cancelled != 0)
                    {
                        throw new OperationCanceledException("The fetch was cancelled by the user!");
                    }

                    builder.Write("0000"u8); // Flush packet
                    builder.Flush();

                    this.NegotiationStep(writer.WrittenSpan);

                    writer.FastClear();

                    if (this.capabilities.MultiAck || this.capabilities.MultiAckDetailed)
                    {
                        this.StoreCommon();
                    }
                    else
                    {
                        var packetType = this.ReceivePacket()?.PacketType ?? (GitPacketType)(-1);

                        if (packetType == GitPacketType.Ack)
                        {
                            break;
                        }

                        if (packetType == GitPacketType.Nak)
                        {
                            continue;
                        }

                        throw new GitNetException("Unexpected packet type!");
                    }
                }

                if (this.common.Count > 0)
                {
                    break;
                }

                if (i % 20 == 0 && this.rpc)
                {
                    this.capabilities.BufferWants(in fetchData, ref builder);

                    foreach (var pkt in this.common)
                    {
                        builder.WriteHavePacket(pkt.Oid);
                    }
                }
            }

            if (this.rpc && this.common.Count > 0)
            {
                this.capabilities.BufferWants(in fetchData, ref builder);

                foreach (var pkt in this.common)
                {
                    builder.WriteHavePacket(pkt.Oid);
                }
            }

            builder.Write("0009done\n"u8); // Done packet

            if (this.cancelled != 0)
            {
                throw new OperationCanceledException("The fetch was cancelled!");
            }

            this.NegotiationStep(writer.WrittenSpan);
        }

        if (this.capabilities is { MultiAck: false, MultiAckDetailed: false })
        {
            var pktType = this.ReceivePacket().PacketType;

            if (pktType is not GitPacketType.Ack and not GitPacketType.Nak)
            {
                throw new GitNetException("Unexpected packet type received!");
            }
        }
        else
        {
            this.WaitWhileAck();
        }
    }

    private void StoreCommon()
    {
        while (true)
        {
            var packet = this.ReceivePacket();

            if (this.rpc && packet is GitPacketShallow or GitPacketUnshallow or GitPacketFlush)
            {
                continue;
            }

            if (packet is not GitPacketAck ack)
            {
                return;
            }

            this.common.Add(ack);
        }
    }

    private void WaitWhileAck()
    {
        while (true)
        {
            var packet = this.ReceivePacket();

            if (packet is GitPacketNak)
            {
                break;
            }

            if (packet is GitPacketAck { Status: not GitAckStatus.Continue and not GitAckStatus.Common and not GitAckStatus.Ready })
            {
                break;
            }
        }
    }

    private GitPacket ReceivePacket()
    {
        var oidType = this.Owner.Repository?.ObjectIdType ?? GitObjectIDType.SHA1;
        bool seenCapabilities = true;

        while (true)
        {
            if (this.bufferedSize > 0 && this.TryParsePacket(ref oidType, ref seenCapabilities, out GitPacket? packet))
            {
                return packet;
            }

            Receive();
        }

        void Receive()
        {

        }
    }

    private bool TryParsePacket(ref GitObjectIDType oidType, ref bool seenCapabilities, [NotNullWhen(true)] out GitPacket? packet)
    {
        ReadOnlySpan<byte> span = this.buffer.AsSpan(0, this.bufferedSize);

        if (span.Length < 4)
        {
            packet = null;
            return false;
        }

        var packetLength = span[..4];

        if (packetLength.ContainsAnyExcept(Utilities.HexCharactersUtf8))
        {
            if (packetLength.SequenceEqual("PACK"u8))
            {
                throw new GitNetException("Unexpected pack file!");
            }

            throw new GitNetException(
                $"Invalid packet length, contains invalid character(s)! (Hex Values: {packetLength[0]:x2} {packetLength[1]:x2} {packetLength[2]:x2} {packetLength[3]:x2})");
        }

        int length = int.Parse(packetLength, NumberStyles.HexNumber, null);

        if ((uint)length > (uint)span.Length)
        {
            packet = null;
            return false;
        }

        switch (length)
        {
            case 0:
                AdvanceBufferBy(4);
                packet = GitPacketFlush.Instance;
                return true;
            case < 4:
                throw new GitNetException("Invalid packet length!");
            case 4:
                throw new GitNetException("Invalid empty packet!");
        }

        span = span[4..length];

        const int SideBandData = 1,
            SideBandProgress = 2,
            SideBandError = 3;

        switch (span[0])
        {
            case SideBandData:
                packet = new GitPacketData()
                {
                    Data = span.ToArray()
                };

                AdvanceBufferBy(length);
                return true;
            case SideBandProgress:
                packet = new GitPacketProgress()
                {
                    Data = span.ToArray()
                };

                AdvanceBufferBy(length);
                return true;
            case SideBandError:
                packet = new GitPacketError()
                {
                    Error = Encoding.UTF8.GetString(span[1..])
                };

                AdvanceBufferBy(length);
                return true;
            default:
            {
                if (span.StartsWith("ACK"u8))
                {
                    if (span.Length <= 3 || span[3] != ' ')
                    {
                        ThrowInvalidACK();
                    }

                    var line = span[4..];

                    int hexSize = oidType.HexSize;

                    if (line.Length < hexSize || !GitObjectID.TryParse(line[..hexSize], out var oid, oidType))
                    {
                        ThrowInvalidACK();
                    }

                    line = line[hexSize..];
                    GitAckStatus status = GitAckStatus.None;

                    if (line.StartsWith((byte)' '))
                    {
                        line = line[1..];

                        if (line.StartsWith("continue"u8))
                        {
                            status = GitAckStatus.Continue;
                        }
                        else if (line.StartsWith("common"u8))
                        {
                            status = GitAckStatus.Common;
                        }
                        else if (line.StartsWith("ready"u8))
                        {
                            status = GitAckStatus.Ready;
                        }
                        else
                        {
                            Unsafe.SkipInit(out status);
                            ThrowInvalidACK();
                        }
                    }

                    packet = new GitPacketAck()
                    {
                        Status = status,
                        Oid = oid
                    };

                    static void ThrowInvalidACK()
                    {
                        throw new GitNetException("Error parsing ACK packet line!");
                    }
                }
                else if (span.StartsWith("NAK"u8))
                {
                    packet = GitPacketNak.Instance;
                }
                else if (span.StartsWith("ERR"u8))
                {
                    if (span.Length <= 3 || span[3] != ' ')
                    {
                        throw new GitNetException("Error parsing ERR packet line!");
                    }

                    packet = new GitPacketError()
                    {
                        Error = Encoding.UTF8.GetString(span[4..])
                    };
                }
                else if (span.StartsWith((byte)'#'))
                {
                    packet = new GitPacketComment()
                    {
                        Comment = Encoding.UTF8.GetString(span[1..])
                    };
                }
                else if (span.StartsWith("ok"u8))
                {
                    if (span.Length <= 2 || span[2] != ' ')
                    {
                        throw new GitNetException("Error parsing OK packet line!");
                    }

                    var line = span[3..];

                    if (line.EndsWith((byte)'\n'))
                    {
                        line = line[..^1];
                    }

                    packet = new GitPacketOk()
                    {
                        Reference = Encoding.UTF8.GetString(line)
                    };
                }
                else if (span.StartsWith("ng"u8))
                {
                    static void ThrowInvalidNG()
                    {
                        throw new GitNetException("Error parsing NG packet line!");
                    }

                    if (span.Length <= 2 || span[2] != ' ')
                    {
                        ThrowInvalidNG();
                    }

                    var line = span[3..];

                    int idx = line.IndexOf((byte)' ');

                    if (idx < 0)
                    {
                        ThrowInvalidNG();
                    }

                    ReadOnlySpan<byte> referenceSpan = line[..idx];

                    line = line[(idx + 1)..];

                    if ((idx = line.IndexOf((byte)'\n')) < 0)
                    {
                        ThrowInvalidNG();
                    }

                    packet = new GitPacketNG()
                    {
                        Reference = Encoding.UTF8.GetString(referenceSpan),
                        Message = Encoding.UTF8.GetString(line[..idx])
                    };
                }
                else if (span.StartsWith("unpack"u8))
                {
                    packet = new GitPacketUnpack()
                    {
                        UnpackOkay = span.StartsWith("unpack ok"u8)
                    };
                }
                else if (span.StartsWith("shallow"u8))
                {
                    if (span.Length <= 8 || span[8] != ' '
                        || span.Length - 8 != oidType.HexSize)
                    {
                        throw new GitNetException("Invalid shallow packet line!");
                    }

                    packet = new GitPacketShallow()
                    {
                        Oid = GitObjectID.Parse(span[8..])
                    };
                }
                else if (span.StartsWith("unshallow"u8))
                {
                    if ((uint)span.Length != (uint)oidType.HexSize + 10
                        || span[9] != ' '
                        || !GitObjectID.TryParse(span[10..], out var id, oidType))
                    {
                        throw new GitNetException("Invalid unshallow packet line!");
                    }

                    packet = new GitPacketUnshallow()
                    {
                        Oid = id
                    };
                }
                else // Ref Packet
                {
                    int idx;
                    if (!seenCapabilities)
                    {
                        int capsIndex = span.IndexOf(byte.MinValue);

                        ReadOnlySpan<byte> formatString = default;

                        if (capsIndex >= 0 && capsIndex < span.Length - 1)
                        {
                            capsIndex += 1;

                            var caps = span[capsIndex..];

                            var searchTerm = "object-format="u8;
                            int formatIdx;

                            if (caps.StartsWith(searchTerm))
                            {
                                formatIdx = 0;
                            }
                            else
                            {
                                searchTerm = " object-format="u8;
                                formatIdx = caps.IndexOf(searchTerm);
                            }

                            if (formatIdx >= 0)
                            {
                                formatIdx += searchTerm.Length;

                                formatString = caps.Slice(formatIdx);

                                idx = formatString.IndexOf((byte)' ');

                                if (idx >= 0)
                                {
                                    formatString = formatString.Slice(0, idx);
                                }
                            }
                        }

                        GitObjectIDType remoteOidType = GitObjectIDType.SHA1;
                        if (formatString.Length > 0)
                        {
                            if (formatString.SequenceEqual("sha1"u8))
                            {
                                remoteOidType = GitObjectIDType.SHA1;
                            }
                            else if (formatString.SequenceEqual("sha256"u8))
                            {
                                remoteOidType = GitObjectIDType.SHA256;
                            }
                            else
                            {
                                throw new GitNetException("Unknown remote object format!");
                            }
                        }

                        if (oidType == default)
                        {
                            oidType = remoteOidType;
                        }
                        else if (oidType != remoteOidType)
                        {
                            throw new GitNetException($"The local object format {oidType} does not match the remote object format {remoteOidType}!");
                        }
                    }

                    int oidHexSize = oidType.HexSize;

                    var line = span;

                    if (line.Length < oidHexSize || !GitObjectID.TryParse(line[..oidHexSize], out var head, oidType))
                    {
                        throw new GitNetException("Error parsing REF packet line!");
                    }

                    line = line[oidHexSize..];

                    if (!line.StartsWith((byte)' '))
                    {
                        throw new GitNetException("Error parsing REF packet line!");
                    }

                    line = line[1..];

                    if (line.EndsWith((byte)'\n'))
                    {
                        line = line[..^1];
                    }

                    idx = line.IndexOf(byte.MinValue);

                    string? capabilities = null;
                    if (idx >= 0)
                    {
                        if (seenCapabilities)
                        {
                            throw new GitNetException("Unexpected capabilities on REF packet line!");
                        }

                        capabilities = Encoding.UTF8.GetString(line[(idx + 1)..]);
                        line = line[..idx];
                    }

                    string name = Encoding.UTF8.GetString(line);

                    seenCapabilities = true;

                    packet = new GitPacketRef()
                    {
                        Capabilities = capabilities,
                        Head = new GitRemoteHead()
                        {
                            oid = head,
                            Name = name
                        }
                    };
                }

                break;
            }
        }

        AdvanceBufferBy(length);
        return true;

        void AdvanceBufferBy(int byteCount)
        {
            var buffer = this.buffer;
            var size = this.bufferedSize;

            Debug.Assert(byteCount <= size);

            if (byteCount < size)
            {
                Array.Copy(buffer, byteCount, buffer, 0, size - byteCount);
            }

            this.bufferedSize = size - byteCount;
        }
    }

    private void SetupCapabilities(in GitFetchNegotiation fetchData)
    {
        if (fetchData.Depth > 0)
        {
            if (!this.capabilities.Shallow)
            {
                throw new InvalidOperationException("Server doesn't support Shallow!");
            }
        }
        else
        {
            this.capabilities.Shallow = false;
        }
    }

    private void SetupShallowRoots(in GitFetchNegotiation fetchData)
    {
        this.shallowRoots.Clear();

        if (fetchData.ShallowRoots is { Length: > 0 } roots)
        {
            this.shallowRoots.AddRange(roots);
        }
    }

    public override IEnumerable<GitObjectID> GetShallowRoots()
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        return this.shallowRoots.ToArray();
    }

    private class NetworkPacketSizePayload
    {
        public IGitRemoteCallbacks Callbacks;
        public GitIndexerProgress Stats;
        public ulong lastFiredBytes;

        public void Callback(long received)
        {
            ulong current = this.Stats.AddReceivedBytes((ulong)received);

            if (current - this.lastFiredBytes > 100 * 1024)
            {
                this.lastFiredBytes = current;

                this.Callbacks.TransferProgress(this.Stats);
            }
        }
    }

    public override void DownloadPack(GitRepository repository, GitIndexerProgress stats)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        ArgumentNullException.ThrowIfNull(repository);

        var callbacks = this.connectOptions.Callbacks;

        stats.Clear();

        try
        {
            NetworkPacketSizePayload? npp = null;
            if (callbacks != null)
            {
                npp = new NetworkPacketSizePayload()
                {
                    Callbacks = callbacks,
                    Stats = stats
                };
                this.packetSizeCallback = npp.Callback;

                if (this.bufferedSize > 0 && this.cancelled == 0)
                {
                    try
                    {
                        this.packetSizeCallback(this.bufferedSize);
                    }
                    catch
                    {
                        this.cancelled = 1;
                        throw;
                    }
                }
            }

            using var writer = repository.ObjectDatabase.WritePack(callbacks == null ? null : callbacks.TransferProgress);

            if (this.capabilities is { SideBand: false, SideBand64k: false })
            {
                int received;
                do
                {
                    if (this.cancelled != 0)
                    {
                        throw new OperationCanceledException("The fetch was cancelled by the user!");
                    }

                    if (this.bufferedSize > 0)
                    {
                        writer.Append(this.buffer.AsSpan(0, this.bufferedSize), stats);
                    }

                    received = this.Receive();
                }
                while (received > 0);
            }
            else
            {
                while (true)
                {
                    var packet = this.ReceivePacket();

                    if (this.cancelled != 0)
                    {
                        throw new OperationCanceledException();
                    }

                    if (packet is GitPacketProgress progressPacket)
                    {
                        this.connectOptions.Callbacks?.SideBandProgress(Encoding.UTF8.GetString(progressPacket.Data));
                    }
                    else if (packet is GitPacketData dataPacket)
                    {
                        if (dataPacket.Data.Length > 0)
                        {
                            writer.Append(dataPacket.Data, stats);
                        }
                    }
                    else if (packet is GitPacketFlush)
                    {
                        break;
                    }
                }

                if (npp != null && stats.ReceivedBytes > npp.lastFiredBytes)
                {
                    callbacks!.TransferProgress(stats);
                }
            }

            writer.Commit(stats);
        }
        finally
        {
            this.packetSizeCallback = null;
        }
    }

    internal void StoreRefs(int flushes)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        this.references.Clear();

        int flush = 0;

        do
        {
            var packet = this.ReceivePacket();

            if (packet is GitPacketError error)
            {
                throw new GitNetException($"Remote Error: {error.Error}");
            }

            if (packet is GitPacketFlush)
            {
                flush += 1;
            }
            else
            {
                this.references.Add(packet);
            }
        }
        while (flush < flushes);
    }

    internal int Receive()
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        byte[] buffer = this.buffer;
        int endOfBuffer = this.bufferedSize;

        if (endOfBuffer == buffer.Length)
            throw new GitNetException("Out of buffer space!");

        int read = this.currentStream!.Read(buffer, endOfBuffer, buffer.Length - endOfBuffer);

        if (read <= 0)
        {
            throw new GitNetException("Unexpected end of stream!");
        }

        Debug.Assert(endOfBuffer + read <= buffer.Length);

        this.bufferedSize = endOfBuffer + read;

        if (this.packetSizeCallback != null && this.cancelled == 0)
        {
            this.packetSizeCallback(read);
        }

        return read;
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

    internal void UpdateHeads(List<GitRefSpec> symRefs)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        throw new NotImplementedException();
    }

    internal static bool TryDetectCapabilities(GitPacketRef? packet, ref SmartCapabilities caps, List<GitRefSpec> symRefs)
    {
        string? capsStr = packet?.Capabilities;
        if (capsStr is null)
        {
            return false;
        }

        ReadOnlySpan<char> capsSpan = capsStr;

        foreach (var range in capsSpan.Split(' '))
        {
            var capNameSpan = capsSpan[range];

            if (capNameSpan.Length == 0)
            {
                continue;
            }

            switch (capNameSpan)
            {
                case "ofs-delta":
                    if (OffsetDeltaEnabled)
                    {
                        caps.Common = true;
                        caps.OffsetDelta = true;
                    }

                    break;
                case "multi_ack_detailed":
                    caps.Common = true;
                    caps.MultiAckDetailed = true;
                    break;

                case "multi_ack":
                    caps.Common = true;
                    caps.MultiAck = true;
                    break;

                case "include-tag":
                    caps.Common = true;
                    caps.IncludeTag = true;
                    break;

                case "side-band-64k":
                    caps.Common = true;
                    caps.SideBand64k = true;
                    break;

                case "side-band":
                    caps.Common = true;
                    caps.SideBand = true;
                    break;

                case "delete-refs":
                    caps.Common = true;
                    caps.DeleteRefs = true;
                    break;

                case "push-options":
                    caps.Common = true;
                    caps.PushOptions = true;
                    break;

                case "thin-pack":
                    caps.Common = true;
                    caps.ThinPack = true;
                    break;

                case "allow-tip-sha1-in-want":
                    caps.Common = true;
                    caps.WantTipSha1 = true;
                    break;

                case "allow-reachable-sha1-in-want":
                    caps.Common = true;
                    caps.WantReachableSha1 = true;
                    break;

                case "shallow":
                    caps.Common = true;
                    caps.Shallow = true;
                    break;

                default:
                {
                    const string SymRefName = "symref";
                    if (capNameSpan.StartsWith(SymRefName))
                    {
                        if (capNameSpan.Length <= SymRefName.Length || capNameSpan[SymRefName.Length] != '=')
                        {
                            throw new GitNetException("Remote sent invalid Symref!");
                        }

                        GitRefSpec mapping;
                        try
                        {
                            mapping = GitRefSpec.Parse(capNameSpan[(SymRefName.Length + 1)..].ToString(), true);
                        }
                        catch (Exception e)
                        {
                            throw new GitNetException("Remote sent invalid Symref!", e);
                        }

                        symRefs.Add(mapping);
                        break;
                    }

                    const string objectFormatName = "object-format=";
                    if (capNameSpan.StartsWith(objectFormatName))
                    {
                        caps.ObjectFormat = capNameSpan[objectFormatName.Length..].ToString();
                        break;
                    }

                    const string agentName = "agent=";
                    if (capNameSpan.StartsWith(agentName))
                    {
                        caps.Agent = capNameSpan[agentName.Length..].ToString();
                        break;
                    }

                    break;
                }
            }
        }

        return true;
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

        public bool OffsetDelta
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

        public void BufferWants(in GitFetchNegotiation fetchData, ref Utf8BufferBuilder buffer)
        {
            var oidType = fetchData.Refs.Length > 0 ? fetchData.Refs[0].oid.IdType : GitObjectIDType.SHA1;

            var oidHexSize = oidType.HexSize;

            const string PacketWantPrefix = "want ";

            int wantLength = GitPacketHelpers.PacketLengthSize + PacketWantPrefix.Length + oidHexSize + 1; // the additional 1 is for LF
            int i = 0;

            using var tempBuffer = new ArrayPoolBufferWriter<byte>();

            var builder = new Utf8BufferBuilder(tempBuffer);

            ReadOnlySpan<GitRemoteHead> refs = fetchData.Refs.AsSpan();

            if (this.Common)
            {
                for (; i < refs.Length; ++i)
                {
                    if (!refs[i].Local)
                    {
                        break;
                    }
                }

                var head = refs[i];

                builder.Write("want "u8);

                builder.Write(head.oid);

                // Prefer multi_ack_detailed
                if (this.MultiAckDetailed)
                {
                    builder.Write(" multi_ack_detailed"u8);
                }
                else if (this.MultiAck)
                {
                    builder.Write(" multi_ack"u8);
                }

                // Prefer side-band-64k is the server supports both
                if (this.SideBand64k)
                {
                    builder.Write(" side-band-64k"u8);
                }
                else if (this.SideBand)
                {
                    builder.Write(" side-band"u8);
                }

                if (this.IncludeTag)
                {
                    builder.Write(" include-tag"u8);
                }

                if (this.ThinPack)
                {
                    builder.Write(" thin-pack"u8);
                }

                if (this.OffsetDelta)
                {
                    builder.Write(" ofs-delta"u8);
                }

                if (this.Shallow)
                {
                    builder.Write(" shallow"u8);
                }

                builder.Write('\n');

                builder.Flush();

                int len = tempBuffer.WrittenCount + 4;
                if ((uint)len > ushort.MaxValue)
                {
                    throw new GitNetException($"Tried to produce packet with invalid capabilities length {len}!");
                }

                buffer.Write(len, "x4");
                buffer.Write(tempBuffer.WrittenSpan);

                tempBuffer.FastClear();

                i += 1;
            }

            for (; i < refs.Length; ++i)
            {
                if (refs[i].Local)
                {
                    continue;
                }

                builder.Write("want "u8);
                builder.Write(refs[i].oid);
                builder.Write('\n');
                builder.Flush();

                Debug.Assert(checked((uint)tempBuffer.WrittenCount + 4) <= ushort.MaxValue);

                buffer.Write(tempBuffer.WrittenCount + 4, "x4");
                buffer.Write(tempBuffer.WrittenSpan);
                tempBuffer.FastClear();
            }

            foreach (var root in fetchData.ShallowRoots)
            {
                builder.Write("shallow "u8);
                builder.Write(root);
                builder.Write('\n');
                builder.Flush();

                var span = tempBuffer.WrittenSpan;
                Debug.Assert(checked(span.Length + 4) <= ushort.MaxValue);

                buffer.Write(span.Length + 4, "x4");
                buffer.Write(span);
                tempBuffer.FastClear();
            }

            if (fetchData.Depth > 0)
            {
                builder.Write("deepen "u8);
                builder.Write(fetchData.Depth);
                builder.Write('\n');
                builder.Flush();

                var span = tempBuffer.WrittenSpan;
                Debug.Assert(checked(span.Length + 4) <= ushort.MaxValue);

                buffer.Write(span.Length + 4, "x4");
                buffer.Write(span);
            }

            buffer.Write("0000"u8); // Flush
        }
    }

    internal struct PacketParseData
    {
        public GitObjectIDType OidType;
        public bool SeenCapabilities;
    }
}