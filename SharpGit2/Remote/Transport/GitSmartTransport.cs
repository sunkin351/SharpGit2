using System.Buffers;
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

/// <summary>
/// The transport speaking git's smart protocol, over a subtransport (<see cref="IGitSmartSubTransport"/>) that carries
/// the data: HTTP, the git:// protocol, or a custom one such as SSH.
/// </summary>
public sealed class GitSmartTransport : GitTransport
{
    internal static bool OffsetDeltaEnabled { get; set; }

    /// <summary>The remote the transport is for.</summary>
    public GitRemote Owner { get; }

    /// <summary>The URL the transport is connected to, or <see langword="null"/> before connecting.</summary>
    public string? Url { get; private set; }

    internal GitRemoteConnectOptionsInternal connectOptions;

    /// <summary>
    /// Increased whenever <see cref="connectOptions"/> is replaced, so sub-transports can rebuild state derived from
    /// it (the HTTP handler with its proxy, credentials and certificate callback).
    /// </summary>
    internal int connectOptionsVersion;

    private GitDirection direction;

    private IGitSmartSubTransport wrapped;
    private Stream? currentStream;
    private SmartCapabilities capabilities;
    private List<GitPacket> references = new(16);
    private GitValueList<GitRemoteHead> heads = new(16);
    private GitValueList<GitPacketAck> common;
    private GitValueList<GitObjectID> shallowRoots = new();
    private int cancelled;
    private Action<long>? packetSizeCallback;
    private bool rpc;
    private bool haveRefs;
    private bool connected;
    private bool disposed;
    private readonly byte[] buffer = new byte[ushort.MaxValue + 1];
    private PacketParseData parseData;
    private int bufferedSize = 0;
    private bool operationInProgress = false;

    /// <inheritdoc/>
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

    /// <inheritdoc/>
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

    /// <inheritdoc/>
    public override bool IsConnected => this.connected;

    /// <summary>Creates a smart protocol transport.</summary>
    /// <param name="remote">The remote the transport is for.</param>
    /// <param name="callback">Creates the subtransport carrying the data.</param>
    /// <param name="rpc">
    /// Whether the subtransport is stateless (like HTTP), with each request on its own connection, so the negotiation
    /// state is sent again with every request.
    /// </param>
    /// <exception cref="GitNetException"><paramref name="callback"/> returned <see langword="null"/>.</exception>
    public GitSmartTransport(GitRemote remote, GitSmartSubtransportCallback callback, bool rpc)
    {
        this.Owner = remote;
        this.rpc = rpc;

        this.wrapped = callback(this) ?? throw new GitNetException("Smart sub-transport create callback returned null!");
    }

    /// <inheritdoc/>
    public override async ValueTask ConnectAsync(
        string url,
        GitDirection direction,
        GitRemoteConnectOptions? options,
        CancellationToken cancelToken = default)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        ArgumentNullException.ThrowIfNull(url);

        cancelToken.ThrowIfCancellationRequested();

        var service = direction switch
        {
            GitDirection.Fetch => GitSmartServiceType.UploadPackLS,
            GitDirection.Push => GitSmartServiceType.ReceivePackLS,
            _ => throw new ArgumentOutOfRangeException(nameof(direction))
        };

        this.ResetStream(true);

        Interlocked.Exchange(ref this.cancelled, 0);
        this.connectOptions = GitRemoteConnectOptions.NormalizeInternal(options, this.Owner.Repository);
        this.connectOptionsVersion++;
        this.Url = url;
        this.direction = direction;

        this.currentStream = this.wrapped.Action(url, service);

        await this.StoreRefsAsync(this.rpc ? 2 : 1, cancelToken).ConfigureAwait(false);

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
            if (this.references.Count == 1 && first.Head is { Name: "capabilities^{}", Oid.IsZero: true })
            {
                this.references.Clear();
            }

            this.UpdateHeads(symrefs);
        }

        // Later packets (negotiation, report-status) never carry capabilities.
        this.parseData = new PacketParseData
        {
            OidType = this.Owner.Repository?.ObjectIdType ?? this.parseData.OidType,
            SeenCapabilities = true
        };

        if (this.rpc)
        {
            this.ResetStream(false);
        }

        this.connected = true;
    }

    /// <inheritdoc/>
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

    /// <inheritdoc/>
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

    /// <summary>
    /// Applies the connect options to this transport.
    /// </summary>
    public override void SetConnectOptions(GitRemoteConnectOptions options)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        if (!this.connected)
        {
            throw new GitNetException("Cannot reconfigure a transport that is not connected!");
        }

        this.connectOptions = GitRemoteConnectOptions.NormalizeInternal(options, this.Owner.Repository);
        this.connectOptionsVersion++;
    }

    /// <inheritdoc/>
    public override IEnumerable<GitRemoteHead> EnumerateRemoteReferences()
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        if (!this.haveRefs)
        {
            throw new GitNetException("The transport has not yet loaded the refs!");
        }

        return [.. this.heads.GetSpan()];
    }

    /// <inheritdoc/>
    public override void Cancel()
    {
        Interlocked.Exchange(ref this.cancelled, 1);
    }

    /// <inheritdoc/>
    public override async ValueTask PushAsync(GitPush push, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        cancellationToken.ThrowIfCancellationRequested();

        var callbacks = this.connectOptions.Callbacks;

        using var packetLine = new ArrayPoolBufferWriter<byte>(1024);

        var packbuilder_payload = new PushPackBuilderStream()
        {
            builder = push.PackBuilder
        };

        if (callbacks != null)
        {
            packbuilder_payload.callback = callbacks.PushTransferProgress;
        }

        bool needPack = false;
        foreach (var spec in push.Specs)
        {
            if (!string.IsNullOrEmpty(spec.RefSpec.Source))
            {
                needPack = true;
            }
        }

        if (needPack)
        {
            // Prepare the pack before sending its header, so the connection doesn't time out
            packbuilder_payload.builder.Prepare();
        }

        packbuilder_payload.stream = this.GetPushStream();

        GenPacketLine(packetLine, push, this.capabilities.ObjectFormat != null);

        packbuilder_payload.stream.Write(packetLine.WrittenSpan);

        if (needPack)
        {
            push.PackBuilder.WriteTo(packbuilder_payload);
        }

        // Nothing was sent, or the server doesn't report status, so the pack counts as unpacked
        // successfully.

        if (push.Specs.Count == 0 || !push.ReportStatus)
        {
            push.UnpackOk = true;
        }
        else
        {
            await this.ParseReportAsync(push, callbacks, cancellationToken).ConfigureAwait(false);
        }

        // If progress is being reported, send the final progress report
        callbacks?.PushTransferProgress((uint)push.PackBuilder.WrittenObjects, (uint)push.PackBuilder.ObjectCount, packbuilder_payload.lastBytes);

        if (push.Status.Count > 0)
        {
            UpdateRefsFromReport(this.references, push.specs, push.status);
            this.UpdateHeads(null);
        }

        return;

        static void GenPacketLine(IBufferWriter<byte> writer, GitPush push, bool sendObjectFormat)
        {
            using var buffer = new ArrayPoolBufferWriter<byte>();

            var builder = new Utf8BufferBuilder(buffer);

            for (int i = 0; i < push.Specs.Count; ++i)
            {
                var spec = push.Specs[i];

                builder.Write(spec.OldOid);
                builder.Write(' ');
                builder.Write(spec.NewOid);
                builder.Write(' ');
                builder.Write(spec.RefSpec.Destination);

                if (i == 0)
                {
                    builder.Write('\0');

                    // Core git always starts their capabilities with a space
                    if (push.ReportStatus)
                    {
                        builder.Write(" report-status"u8);
                    }

                    if (push.RemotePushOptions.Count > 0)
                    {
                        builder.Write(" push-options"u8);
                    }

                    builder.Write(" side-band-64k"u8);

                    // The object format is sent whenever the server advertised one: git's receive-pack assumes SHA-1
                    // unless told otherwise, and refuses the push of a SHA-256 repository.
                    if (sendObjectFormat)
                    {
                        builder.Write(" object-format="u8);
                        builder.Write(GitRepository.GetObjectFormatName(push.Repository.ObjectIdType));
                    }
                }

                builder.Write('\n');
                builder.Flush();

                var span = writer.GetSpan(4);
                bool success = (buffer.WrittenCount + 4).TryFormat(span, out int written, "x4");
                Debug.Assert(success && written == 4);
                writer.Advance(4);

                writer.Write(buffer.WrittenSpan);
                buffer.FastClear();
            }

            if (push.RemotePushOptions.Count > 0)
            {
                writer.Write("0000"u8);

                foreach (string option in push.RemotePushOptions)
                {
                    uint bytes = (uint)Encoding.UTF8.GetByteCount(option);

                    // TODO: Enforce this as argument validation
                    Debug.Assert(bytes + 4 <= ushort.MaxValue);

                    var span = writer.GetSpan(4);
                    bool success = (bytes + 4).TryFormat(span, out int written, "x4");
                    Debug.Assert(success && written == 4);
                    writer.Advance(4);

                    written = (int)Encoding.UTF8.GetBytes(option, writer);
                    Debug.Assert(written == bytes);
                }
            }

            writer.Write("0000"u8);
        }
    }

    /// <summary>
    /// Reads the server's report-status, which may be wrapped in side-band packets.
    /// </summary>
    private async ValueTask ParseReportAsync(GitPush push, IGitRemoteCallbacks? callbacks, CancellationToken cancellationToken)
    {
        // Holds a report line split across side-band packets
        var sideBandBuffer = new ArrayBufferWriter<byte>();
        PacketParseData reportParseData = default;

        while (true)
        {
            var packet = await this.ReceivePacketAsync(cancellationToken).ConfigureAwait(false);

            switch (packet)
            {
                case GitPacketData dataPacket:
                    // This side-band packet carries other packets
                    AddPushReportSideBandPacket(push, dataPacket.Data, sideBandBuffer, ref reportParseData);
                    break;
                case GitPacketError errorPacket:
                    throw new GitNetException("report-status: Error reported: " + errorPacket.Error);
                case GitPacketProgress progressPacket:
                    callbacks?.SideBandProgress(Encoding.UTF8.GetString(progressPacket.Data));
                    break;
                case GitPacketFlush:
                    // Data left in the buffer means the server sent a partial pkt-line
                    if (sideBandBuffer.WrittenCount > 0)
                    {
                        throw new GitNetException("incomplete pack data pkt-line");
                    }

                    return;
                default:
                    AddPushReportPacket(push, packet);
                    break;
            }
        }
    }

    /// <summary>
    /// Adds one report packet. Returns false for a flush, which ends the report.
    /// </summary>
    private static bool AddPushReportPacket(GitPush push, GitPacket packet)
    {
        switch (packet)
        {
            case GitPacketOk okPacket:
                push.AddStatus(okPacket.Reference, null);
                return true;
            case GitPacketNG ngPacket:
                push.AddStatus(ngPacket.Reference, ngPacket.Message);
                return true;
            case GitPacketUnpack unpackPacket:
                push.UnpackOk = unpackPacket.UnpackOkay;
                return true;
            case GitPacketFlush:
                return false;
            default:
                throw new GitNetException("report-status: protocol error");
        }
    }

    /// <summary>
    /// Parses the report lines in a side-band packet, buffering a line that continues in the next packet.
    /// </summary>
    private static void AddPushReportSideBandPacket(GitPush push, byte[] data, ArrayBufferWriter<byte> buffer, ref PacketParseData parseData)
    {
        bool readingFromBuffer = buffer.WrittenCount > 0;
        ReadOnlyMemory<byte> lines = data;

        if (readingFromBuffer)
        {
            // A partial line was buffered earlier: add this packet to the buffer and parse the whole line
            buffer.Write(data);
            lines = buffer.WrittenMemory;
        }

        var reader = new SequenceReader<byte>(new ReadOnlySequence<byte>(lines));

        while (reader.Remaining > 0)
        {
            if (!TryParsePacket(ref reader, ref parseData, out var packet))
            {
                // The inner packet is split across multiple side-band packets
                break;
            }

            AddPushReportPacket(push, packet);
        }

        byte[] rest = lines.Span[(int)reader.Consumed..].ToArray();

        buffer.Clear();
        buffer.Write(rest);
    }

    private static void UpdateRefsFromReport(
        List<GitPacket> references,
        List<GitPushSpec> pushSpecs,
        List<GitPushStatus> pushReport)
    {
        if (pushSpecs.Count != pushReport.Count)
        {
            throw new GitNetException("report-status: Protocol Error");
        }

        // Both lists are sorted ordinally by reference name, so they can be matched by position
        pushSpecs.Sort();
        pushReport.Sort((x, y) => string.CompareOrdinal(x.Reference, y.Reference));

        int i = 0;
        for (int count = pushSpecs.Count; i < count; ++i)
        {
            var spec = pushSpecs[i];
            var status = pushReport[i];

            if (spec.RefSpec.Destination != status.Reference)
            {
                throw new GitNetException("report-status: Protocol Error");
            }
        }

        Comparison<GitPacket> sortCompare = (x, y) => string.CompareOrdinal(
            ((GitPacketRef)x).Head.Name,
            ((GitPacketRef)y).Head.Name);

        try
        {
            references.Sort(sortCompare);
        }
        catch (InvalidCastException)
        {
            throw new GitNetException("report-status: Protocol Error"); // Packets other than GitPacketRef were found in the list
        }

        i = 0;
        int j = 0, initialRefCount = references.Count;

        while (i < pushSpecs.Count && j < initialRefCount)
        {
            var spec = pushSpecs[i];
            var status = pushReport[i];
            var reference = (GitPacketRef)references[j];

            int cmp = string.CompareOrdinal(spec.RefSpec.Destination, reference.Head.Name);

            i += Unsafe.BitCast<bool, byte>(cmp <= 0);
            j += Unsafe.BitCast<bool, byte>(cmp >= 0);

            if (status.Message == null)
            {
                if (cmp == 0)
                {
                    reference.Head.Oid = spec.NewOid;
                }
                else if (cmp < 0)
                {
                    var added = new GitPacketRef()
                    {
                        Head = new GitRemoteHead() { Oid = spec.NewOid, Name = spec.RefSpec.Destination! },
                        Capabilities = null
                    };

                    references.Add(added);
                }
            }
        }

        for (; i < pushSpecs.Count; ++i)
        {
            var spec = pushSpecs[i];
            var status = pushReport[i];

            if (status.Message == null)
            {
                var added = new GitPacketRef()
                {
                    Head = new GitRemoteHead() { Oid = spec.NewOid, Name = spec.RefSpec.Destination! },
                    Capabilities = null
                };

                references.Add(added);
            }
        }

        references.RemoveAll(x => ((GitPacketRef)x).Head.Oid.IsZero);
        references.Sort(sortCompare);
    }

    private sealed class PushPackBuilderStream : GitWriteStream
    {
        public Stream stream;
        public GitPackBuilder builder;
        public Action<uint, uint, long>? callback;
        public long lastBytes;
        public DateTime lastProgressReportTime;

        public override void Flush()
        {
            this.stream.Flush();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            this.Write(buffer.AsSpan(offset, count));
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            this.stream.Write(buffer);

            if (this.callback != null)
            {
                var currentTime = DateTime.UtcNow;
                var elapsed = currentTime - this.lastProgressReportTime;

                this.lastBytes += buffer.Length;

                if (elapsed >= TimeSpan.FromSeconds(0.5))
                {
                    this.lastProgressReportTime = currentTime;
                    this.callback((uint)this.builder.WrittenObjects, (uint)this.builder.ObjectCount, this.lastBytes);
                }
            }
        }
    }

    /// <inheritdoc/>
    public override async ValueTask NegotiateFetchAsync(GitRepository repository, GitFetchNegotiation fetchData, CancellationToken cancelToken)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        ArgumentNullException.ThrowIfNull(repository);

        // The repository's object format is read now, not when connecting: a clone only sets it after connecting
        this.parseData = new PacketParseData { OidType = repository.ObjectIdType, SeenCapabilities = true };

        this.SetupCapabilities(in fetchData);
        this.SetupShallowRoots(in fetchData);

        using (var writer = new ArrayPoolBufferWriter<byte>(4 * 1024))
        {
            this.capabilities.BufferWants(in fetchData, writer);

            var walk = new GitRevWalk(repository);

            walk.PushGlob("refs/*", false, false, true);

            if (fetchData.Depth > 0)
            {
                this.NegotiationStep(writer.WrittenSpan);

                if (!this.rpc)
                {
                    writer.FastClear();
                }

                while (true)
                {
                    var packet = await this.ReceivePacketAsync(cancelToken).ConfigureAwait(false);

                    bool complete = false;
                    switch (packet)
                    {
                        case GitPacketShallow shallow:
                            AddShallowRoot(ref this.shallowRoots, shallow.Oid);
                            break;
                        case GitPacketUnshallow unshallow:
                            RemoveShallowRoot(ref this.shallowRoots, unshallow.Oid);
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

                writer.WriteHavePacket(in oid);

                i += 1;

                if (i % 20 == 0)
                {
                    if (Volatile.Read(ref this.cancelled) != 0)
                    {
                        throw new OperationCanceledException("The fetch was cancelled by the user!");
                    }

                    writer.Write("0000"u8); // Flush packet

                    this.NegotiationStep(writer.WrittenSpan);

                    writer.FastClear();

                    if (this.capabilities.MultiAck || this.capabilities.MultiAckDetailed)
                    {
                        await this.StoreCommonAsync(cancelToken).ConfigureAwait(false);
                    }
                    else
                    {
                        var packetType = (await this.ReceivePacketAsync(cancelToken).ConfigureAwait(false)).PacketType;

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

                if (this.rpc && i % 20 == 0)
                {
                    this.capabilities.BufferWants(in fetchData, writer);

                    var builder = new Utf8BufferBuilder(writer);

                    foreach (var pkt in this.common)
                    {
                        builder.WriteHavePacket(pkt.Oid);
                    }

                    builder.Flush();
                }
            }

            if (this.rpc && this.common.Count > 0)
            {
                this.capabilities.BufferWants(in fetchData, writer);

                var builder = new Utf8BufferBuilder(writer);

                foreach (var pkt in this.common)
                {
                    builder.WriteHavePacket(pkt.Oid);
                }

                builder.Flush();
            }

            writer.Write("0009done\n"u8); // Done packet

            if (Volatile.Read(ref this.cancelled) != 0)
            {
                throw new OperationCanceledException("The fetch was cancelled!");
            }

            this.NegotiationStep(writer.WrittenSpan);
        }

        if (this.capabilities is { MultiAck: false, MultiAckDetailed: false })
        {
            var pktType = (await this.ReceivePacketAsync(cancelToken).ConfigureAwait(false)).PacketType;

            if (pktType is not GitPacketType.Ack and not GitPacketType.Nak)
            {
                throw new GitNetException("Unexpected packet type received!");
            }
        }
        else
        {
            await this.WaitWhileAckAsync(cancelToken);
        }
    }

    private async ValueTask StoreCommonAsync(CancellationToken cancelToken)
    {
        while (true)
        {
            var packet = await this.ReceivePacketAsync(cancelToken).ConfigureAwait(false);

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

    private async ValueTask WaitWhileAckAsync(CancellationToken cancelToken)
    {
        while (true)
        {
            var packet = await this.ReceivePacketAsync(cancelToken).ConfigureAwait(false);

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

    private async ValueTask<GitPacket> ReceivePacketAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            if (this.bufferedSize > 0)
            {
                var reader = new SequenceReader<byte>(new ReadOnlySequence<byte>(this.buffer, 0, this.bufferedSize));

                if (TryParsePacket(ref reader, ref this.parseData, out GitPacket? packet))
                {
                    int consumed = (int)reader.Consumed;

                    byte[] buffer = this.buffer;
                    int size = this.bufferedSize;

                    Debug.Assert(consumed <= size);

                    if (consumed < size)
                    {
                        Array.Copy(buffer, consumed, buffer, 0, size - consumed);
                    }

                    this.bufferedSize = size - consumed;

                    return packet;
                }
            }

            await this.ReceiveAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    internal static bool TryParsePacket(
        ref SequenceReader<byte> reader,
        ref PacketParseData parseData,
        [NotNullWhen(true)] out GitPacket? packet)
    {
        InlineArray4<byte> hexLength = default;
        Span<byte> packetLength = hexLength;

        if (!reader.TryCopyTo(packetLength)) // Does not advance
        {
            packet = null;
            return false;
        }

        reader.Advance(4);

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

        switch (length)
        {
            case 0:
                packet = GitPacketFlush.Instance;
                return true;
            case < 4:
                throw new GitNetException("Invalid packet length!");
            case 4:
                throw new GitNetException("Invalid empty packet!");
        }

        if (!reader.TryReadExact(length - 4, out var packetSequence)) // Advances
        {
            reader.Rewind(4);
            packet = null;
            return false;
        }

        const int SideBandData = 1,
            SideBandProgress = 2,
            SideBandError = 3;

        var packetReader = new SequenceReader<byte>(packetSequence);

        bool success = packetReader.TryRead(out byte firstVal);
        Debug.Assert(success);

        static byte[] ReadRemainingToArray(ref SequenceReader<byte> reader)
        {
            byte[] array = new byte[reader.Remaining];

            bool success = reader.TryCopyTo(array);
            Debug.Assert(success);

            reader.Advance(array.Length);

            return array;
        }

        switch (firstVal)
        {
            case SideBandData:
                packet = new GitPacketData()
                {
                    Data = ReadRemainingToArray(ref packetReader)
                };

                break;
            case SideBandProgress:
                packet = new GitPacketProgress()
                {
                    Data = ReadRemainingToArray(ref packetReader)
                };

                break;
            case SideBandError:
                packet = new GitPacketError()
                {
                    Error = Encoding.UTF8.GetString(packetReader.UnreadSequence)
                };

                break;
            default:
            {
                byte[]? poolArray = null;

                try
                {
                    ReadOnlySpan<byte> span;

                    if (packetSequence.IsSingleSegment)
                    {
                        span = packetSequence.FirstSpan;
                    }
                    else
                    {
                        int length2 = checked((int)(uint)packetSequence.Length); // Expected to be well within a 32-bit integer's range
                        poolArray = ArrayPool<byte>.Shared.Rent(length2);

                        packetSequence.CopyTo(poolArray);

                        span = poolArray.AsSpan(0, length2);
                    }

                    packet = ParseTextPacket(span, ref parseData);
                }
                finally
                {
                    if (poolArray is not null)
                    {
                        ArrayPool<byte>.Shared.Return(poolArray);
                    }
                }

                break;
            }
        }

        return true;

        static GitPacket ParseTextPacket(
            ReadOnlySpan<byte> span,
            ref PacketParseData parseData)
        {
            // Before the first ref line the object format is unknown; SHA-1 is git's default.
            var oidType = parseData.OidType ?? GitObjectIDType.SHA1;

            switch ((char)span[0])
            {
                case 'A':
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

                        return new GitPacketAck()
                        {
                            Status = status,
                            Oid = oid
                        };

                        static void ThrowInvalidACK()
                        {
                            throw new GitNetException("Error parsing ACK packet line!");
                        }
                    }

                    break;
                case 'N':
                    if (span.StartsWith("NAK"u8))
                    {
                        return GitPacketNak.Instance;
                    }

                    break;
                case 'E':
                    if (span.StartsWith("ERR"u8))
                    {
                        if (span.Length <= 3 || span[3] != ' ')
                        {
                            throw new GitNetException("Error parsing ERR packet line!");
                        }

                        return new GitPacketError()
                        {
                            Error = Encoding.UTF8.GetString(span[4..])
                        };
                    }

                    break;
                case '#':
                    // A comment packet keeps the whole line, '#' included
                    return new GitPacketComment()
                    {
                        Comment = Encoding.UTF8.GetString(span)
                    };

                case 'o':
                    if (span.StartsWith("ok"u8))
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

                        return new GitPacketOk()
                        {
                            Reference = Encoding.UTF8.GetString(line)
                        };
                    }

                    break;
                case 'n':
                    if (span.StartsWith("ng"u8))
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

                        return new GitPacketNG()
                        {
                            Reference = Encoding.UTF8.GetString(referenceSpan),
                            Message = Encoding.UTF8.GetString(line[..idx])
                        };
                    }

                    break;
                case 'u':
                    if (span.StartsWith("unpack"u8))
                    {
                        return new GitPacketUnpack()
                        {
                            UnpackOkay = span.StartsWith("unpack ok"u8)
                        };
                    }

                    if (span.StartsWith("unshallow"u8))
                    {
                        if ((uint)span.Length != (uint)oidType.HexSize + 10
                            || span[9] != ' '
                            || !GitObjectID.TryParse(span[10..], out var id, oidType))
                        {
                            throw new GitNetException("Invalid unshallow packet line!");
                        }

                        return new GitPacketUnshallow()
                        {
                            Oid = id
                        };
                    }

                    break;
                case 's':
                    if (span.StartsWith("shallow"u8))
                    {
                        if (span.Length <= 8 || span[7] != ' '
                                             || span.Length - 8 != oidType.HexSize
                                             || !GitObjectID.TryParse(span[8..], out var shallowId, oidType))
                        {
                            throw new GitNetException("Invalid shallow packet line!");
                        }

                        return new GitPacketShallow()
                        {
                            Oid = shallowId
                        };
                    }

                    break;
            }

            // Ref Packet
            string? capabilities = ParseRefPacket(span, ref parseData, out var head, out string name);

            return new GitPacketRef()
            {
                Capabilities = capabilities,
                Head = new GitRemoteHead()
                {
                    Oid = head,
                    Name = name
                }
            };
        }

        static string? ParseRefPacket(
            ReadOnlySpan<byte> span,
            ref PacketParseData parseData,
            out GitObjectID head,
            out string name)
        {
            int idx;
            if (!parseData.SeenCapabilities)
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
                        throw new GitNetException($"unknown remote object format '{Encoding.UTF8.GetString(formatString)}'");
                    }
                }

                if (parseData.OidType is not { } localOidType)
                {
                    parseData.OidType = remoteOidType;
                }
                else if (localOidType != remoteOidType)
                {
                    throw new GitNetException($"The local object format {localOidType} does not match the remote object format {remoteOidType}!");
                }
            }

            var oidType = parseData.OidType ?? GitObjectIDType.SHA1;
            int oidHexSize = oidType.HexSize;

            var line = span;

            if (line.Length < oidHexSize || !GitObjectID.TryParse(line[..oidHexSize], out head, oidType))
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
                if (parseData.SeenCapabilities)
                {
                    throw new GitNetException("Unexpected capabilities on REF packet line!");
                }

                capabilities = Encoding.UTF8.GetString(line[(idx + 1)..]);
                line = line[..idx];
            }

            name = Encoding.UTF8.GetString(line);

            parseData.SeenCapabilities = true;
            return capabilities;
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

    /// <summary>
    /// Adds <paramref name="id"/> unless it's already there (a server may repeat a "shallow" line).
    /// </summary>
    internal static void AddShallowRoot(ref GitValueList<GitObjectID> roots, in GitObjectID id)
    {
        if (roots.FindIndex(id) < 0)
        {
            roots.Add(id);
        }
    }

    /// <summary>
    /// Removes <paramref name="id"/>, keeping the order of the others.
    /// </summary>
    /// <returns>Whether it was there.</returns>
    internal static bool RemoveShallowRoot(ref GitValueList<GitObjectID> roots, in GitObjectID id)
    {
        int index = roots.FindIndex(id);

        if (index < 0)
        {
            return false;
        }

        roots.RemoveAt(index);
        return true;
    }

    private void SetupShallowRoots(in GitFetchNegotiation fetchData)
    {
        this.shallowRoots.Clear();

        if (fetchData.ShallowRoots is { Length: > 0 } roots)
        {
            this.shallowRoots.AddRange(roots);
        }
    }

    /// <inheritdoc/>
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

    /// <inheritdoc/>
    public override async ValueTask DownloadPackAsync(GitRepository repository, GitIndexerProgress stats, CancellationToken cancelToken)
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

                if (this.bufferedSize > 0 && !cancelToken.IsCancellationRequested)
                {
                    this.packetSizeCallback(this.bufferedSize);
                }
            }

            // A shallow pack lacks the parents of its shallow commits on purpose, so it can't pass the connectivity check
            // (git skips it for shallow fetches too)
            using var writer = repository.ObjectDatabase.WritePack(
                callbacks == null ? null : callbacks.TransferProgress,
                verifyConnectivity: this.shallowRoots.Count == 0);

            if (this.capabilities is { SideBand: false, SideBand64k: false })
            {
                int received;
                do
                {
                    if (Volatile.Read(ref this.cancelled) != 0)
                    {
                        throw new OperationCanceledException("The fetch was cancelled by the user!");
                    }

                    if (this.bufferedSize > 0)
                    {
                        writer.Append(this.buffer.AsSpan(0, this.bufferedSize), stats);
                        this.bufferedSize = 0;
                    }

                    received = await this.ReceiveAsync(cancelToken).ConfigureAwait(false);
                }
                while (received > 0);
            }
            else
            {
                while (true)
                {
                    var packet = await this.ReceivePacketAsync(cancelToken).ConfigureAwait(false);

                    if (Volatile.Read(ref this.cancelled) != 0)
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

    internal async ValueTask StoreRefsAsync(int flushes, CancellationToken cancelToken)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        this.references.Clear();

        // The advertisement starts with an unknown object format, and the first ref line carries the capabilities.
        this.parseData = default;

        int flush = 0;

        do
        {
            var packet = await this.ReceivePacketAsync(cancelToken).ConfigureAwait(false);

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

    internal async ValueTask<int> ReceiveAsync(CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        token.ThrowIfCancellationRequested();

        byte[] buffer = this.buffer;
        int endOfBuffer = this.bufferedSize;

        if (endOfBuffer == buffer.Length)
            throw new GitNetException("Out of buffer space!");

        int read = await this.currentStream!.ReadAsync(buffer.AsMemory(endOfBuffer, buffer.Length - endOfBuffer), token).ConfigureAwait(false);

        if (read <= 0)
        {
            throw new GitNetException("Unexpected end of stream!");
        }

        Debug.Assert(endOfBuffer + read <= buffer.Length);

        this.bufferedSize = endOfBuffer + read;

        if (this.packetSizeCallback != null && !token.IsCancellationRequested)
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

    internal void UpdateHeads(List<GitRefSpec>? symRefs)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        this.heads.Clear();

        foreach (var packet in this.references)
        {
            if (packet is not GitPacketRef referencePacket)
            {
                continue;
            }

            if (symRefs is not null)
            {
                foreach (var spec in symRefs)
                {
                    string name = referencePacket.Head.Name;
                    if (spec.SourceMatches(name) && spec.TryTransform(name, out string? transformed))
                    {
                        referencePacket.Head.SymRefTarget = transformed;
                    }
                }
            }

            this.heads.Add(referencePacket.Head);
        }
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

    /// <summary>
    /// Asks the user's credential callback, for sub-transports that authenticate themselves.
    /// </summary>
    /// <returns>The credential, or null when there is no callback or it gave up.</returns>
    public ValueTask<GitCredential?> GetCredentialsAsync(GitCredentialRequest request, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        return this.connectOptions.Callbacks?.GetCredentialsAsync(request, cancellationToken)
               ?? ValueTask.FromResult<GitCredential?>(null);
    }

    /// <summary>
    /// Asks the user's certificate check callback, for sub-transports that set up their own TLS connections.
    /// </summary>
    public GitCertificateCheckResult CertificateCheck(GitCertificate certificate, bool valid, string hostName)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        return this.connectOptions.Callbacks?.CertificateCheck(certificate, valid, hostName)
               ?? GitCertificateCheckResult.UseDefault;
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

            // The capabilities stay known across the requests of a stateless (HTTP) connection
            this.capabilities.ObjectFormat = null;
            this.capabilities.Agent = null;
        }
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

        public void BufferWants(in GitFetchNegotiation fetchData, IBufferWriter<byte> buffer)
        {
            var builderDest = new Utf8BufferBuilder(buffer);

            var oidType = fetchData.Refs.Length > 0 ? fetchData.Refs[0].Oid.IdType : GitObjectIDType.SHA1;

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
                    if (!refs[i].IsLocal)
                    {
                        break;
                    }
                }

                var head = refs[i];

                builder.Write("want "u8);

                builder.Write(head.Oid);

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

                builderDest.Write(len, "x4");
                builderDest.Write(tempBuffer.WrittenSpan);

                tempBuffer.FastClear();

                i += 1;
            }

            for (; i < refs.Length; ++i)
            {
                if (refs[i].IsLocal)
                {
                    continue;
                }

                builder.Write("want "u8);
                builder.Write(refs[i].Oid);
                builder.Write('\n');
                builder.Flush();

                Debug.Assert(checked((uint)tempBuffer.WrittenCount + 4) <= ushort.MaxValue);

                builderDest.Write(tempBuffer.WrittenCount + 4, "x4");
                builderDest.Write(tempBuffer.WrittenSpan);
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

                builderDest.Write(span.Length + 4, "x4");
                builderDest.Write(span);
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

                builderDest.Write(span.Length + 4, "x4");
                builderDest.Write(span);
            }

            builderDest.Write("0000"u8); // Flush
            builderDest.Flush();
        }
    }

    /// <summary>
    /// The state kept while parsing packets: the object ID type and whether the capabilities have been seen.
    /// </summary>
    internal struct PacketParseData
    {
        /// <summary>
        /// The object format, or null when not known yet (before the first ref line).
        /// </summary>
        public GitObjectIDType? OidType;

        public bool SeenCapabilities;
    }
}