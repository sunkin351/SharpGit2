using System.Buffers;
using System.Text;

using SharpGit2.Managed.Remote;
using SharpGit2.Managed.Remote.Transport;
using SharpGit2.Managed.Remote.Transport.Smart;

namespace SharpGit2.Managed.Tests.Network;

/// <summary>
/// Smart protocol parsing, driven through <see cref="GitSmartTransport"/> with a canned server response.
/// </summary>
public class SmartProtocolTests
{
    private const string MasterId = "a65fedf39aefe402d3bb6e24df4d4f5fe4547750";
    private const string TagId = "b25fa35b38051e4ae45d4222e795f9df2e43f1d1";
    private const string PeeledTagId = "e90810b8df3e80c413d903f631643c716887138d";

    private const string Capabilities =
        "multi_ack thin-pack side-band side-band-64k ofs-delta shallow deepen-since deepen-not deepen-relative no-progress include-tag "
        + "multi_ack_detailed allow-tip-sha1-in-want allow-reachable-sha1-in-want no-done symref=HEAD:refs/heads/master object-format=sha1 agent=git/2.47.0";

    private static string Pkt(string line) => $"{Encoding.UTF8.GetByteCount(line) + 4:x4}{line}";

    private const string Flush = "0000";

    private static string Advertisement() => string.Concat(
        Pkt($"{MasterId} HEAD\0{Capabilities}\n"),
        Pkt($"{MasterId} refs/heads/master\n"),
        Pkt($"{TagId} refs/tags/v1.0\n"),
        Pkt($"{PeeledTagId} refs/tags/v1.0^{{}}\n"),
        Flush);

    private static async Task<GitSmartTransport> ConnectAsync(string serverResponse, bool rpc)
    {
        var remote = GitRemote.CreateDetached("custom://example.com/repo.git");

        var transport = new GitSmartTransport(remote, _ => new CannedSubTransport(serverResponse), rpc);

        await transport.ConnectAsync("custom://example.com/repo.git", GitDirection.Fetch, null);

        return transport;
    }

    private static void AssertAdvertisedHeads(GitSmartTransport transport)
    {
        var heads = transport.EnumerateRemoteReferences().ToList();

        Assert.Equal(["HEAD", "refs/heads/master", "refs/tags/v1.0", "refs/tags/v1.0^{}"], heads.Select(h => h.Name));
        Assert.Equal(GitObjectID.Parse(MasterId), heads[0].Oid);
        Assert.Equal("refs/heads/master", heads[0].SymRefTarget);
        Assert.Null(heads[1].SymRefTarget);
        Assert.Equal(GitObjectID.Parse(PeeledTagId), heads[3].Oid);

        Assert.Equal(GitObjectIDType.SHA1, transport.OidType);
        Assert.Equal(GitRemoteCapabilities.TipOID | GitRemoteCapabilities.ReachableOid, transport.Capabilities);
    }

    [Fact]
    public async Task StatefulAdvertisement()
    {
        // git:// and ssh style: the advertisement ends with a single flush
        var transport = await ConnectAsync(Advertisement(), rpc: false);

        Assert.True(transport.IsConnected);
        AssertAdvertisedHeads(transport);

        transport.Dispose();
    }

    [Fact]
    public async Task StatelessRpcAdvertisement()
    {
        // HTTP style: a "# service=..." header and a flush come before the refs
        string response = Pkt("# service=git-upload-pack\n") + Flush + Advertisement();

        var transport = await ConnectAsync(response, rpc: true);

        Assert.True(transport.IsConnected);
        AssertAdvertisedHeads(transport);

        transport.Dispose();
    }

    [Fact]
    public async Task EmptyRepositoryAdvertisement()
    {
        string response = Pkt($"{new string('0', 40)} capabilities^{{}}\0{Capabilities}\n") + Flush;

        var transport = await ConnectAsync(response, rpc: false);

        Assert.Empty(transport.EnumerateRemoteReferences());

        transport.Dispose();
    }

    [Fact]
    public async Task Sha256Advertisement()
    {
        string sha256Id = string.Concat(Enumerable.Repeat("0123456789abcdef", 4));
        string caps = Capabilities.Replace("object-format=sha1", "object-format=sha256");

        string response = Pkt($"{sha256Id} refs/heads/main\0{caps}\n") + Flush;

        var transport = await ConnectAsync(response, rpc: false);

        var head = Assert.Single(transport.EnumerateRemoteReferences());
        Assert.Equal(GitObjectID.Parse(sha256Id, GitObjectIDType.SHA256), head.Oid);
        Assert.Equal(GitObjectIDType.SHA256, transport.OidType);

        transport.Dispose();
    }

    [Fact]
    public async Task CapabilitiesOnLaterRefIsAnError()
    {
        string response = string.Concat(
            Pkt($"{MasterId} HEAD\0{Capabilities}\n"),
            Pkt($"{MasterId} refs/heads/master\0{Capabilities}\n"),
            Flush);

        await Assert.ThrowsAsync<GitNetException>(() => ConnectAsync(response, rpc: false));
    }

    [Fact]
    public async Task RemoteErrorDuringAdvertisement()
    {
        var error = await Assert.ThrowsAsync<GitNetException>(() => ConnectAsync(Pkt("ERR access denied\n"), rpc: false));

        Assert.Contains("access denied", error.Message);
    }

    private static GitPacket ParseSingle(string line, GitObjectIDType oidType = GitObjectIDType.SHA1)
    {
        var data = new GitSmartTransport.PacketParseData { OidType = oidType, SeenCapabilities = true };
        var reader = new SequenceReader<byte>(new ReadOnlySequence<byte>(Encoding.UTF8.GetBytes(Pkt(line))));

        Assert.True(GitSmartTransport.TryParsePacket(ref reader, ref data, out var packet));
        Assert.Equal(0, reader.Remaining);

        return packet;
    }

    [Fact]
    public void ParseShallow()
    {
        var packet = Assert.IsType<GitPacketShallow>(ParseSingle($"shallow {MasterId}"));

        Assert.Equal(GitObjectID.Parse(MasterId), packet.Oid);
    }

    [Fact]
    public void ParseUnshallow()
    {
        var packet = Assert.IsType<GitPacketUnshallow>(ParseSingle($"unshallow {MasterId}"));

        Assert.Equal(GitObjectID.Parse(MasterId), packet.Oid);
    }

    [Theory]
    // The status is passed by name, as the enum is internal and a public test method can't take it
    [InlineData("", nameof(GitAckStatus.None))]
    [InlineData(" continue", nameof(GitAckStatus.Continue))]
    [InlineData(" common", nameof(GitAckStatus.Common))]
    [InlineData(" ready", nameof(GitAckStatus.Ready))]
    public void ParseAck(string suffix, string statusName)
    {
        var status = Enum.Parse<GitAckStatus>(statusName);

        var packet = Assert.IsType<GitPacketAck>(ParseSingle($"ACK {MasterId}{suffix}\n"));

        Assert.Equal(GitObjectID.Parse(MasterId), packet.Oid);
        Assert.Equal(status, packet.Status);
    }

    [Fact]
    public void IncompletePacketNeedsMoreData()
    {
        var data = new GitSmartTransport.PacketParseData { SeenCapabilities = true };
        byte[] bytes = Encoding.UTF8.GetBytes(Pkt($"ACK {MasterId}\n"));
        var reader = new SequenceReader<byte>(new ReadOnlySequence<byte>(bytes, 0, bytes.Length - 5));

        Assert.False(GitSmartTransport.TryParsePacket(ref reader, ref data, out _));
        Assert.Equal(0, reader.Consumed);
    }

    /// <summary>
    /// Returns a stream that plays back a fixed server response and swallows writes.
    /// </summary>
    private sealed class CannedSubTransport(string serverResponse) : IGitSmartSubTransport
    {
        private readonly byte[] response = Encoding.UTF8.GetBytes(serverResponse);

        public Stream Action(string url, GitSmartServiceType action) => new CannedStream(this.response);

        public void Close()
        {
        }

        public void Dispose()
        {
        }
    }

    private sealed class CannedStream(byte[] response) : Stream
    {
        private readonly MemoryStream input = new(response, false);

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => this.input.Read(buffer, offset, count);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => this.input.ReadAsync(buffer, cancellationToken);

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
        }
    }
}
