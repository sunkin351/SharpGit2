using System.Buffers;
using System.Text;

using SharpGit2.Managed.Remote.Transport;
using SharpGit2.Managed.Remote.Transport.Smart;

namespace SharpGit2.Managed.Tests.Network;

/// <summary>
/// Parsing smart protocol packets with <see cref="GitSmartTransport.TryParsePacket"/>. The lines here get a trailing NUL,
/// so some packet lengths count it. A packet that is cut short is one <c>TryParsePacket</c> wants more data for.
/// </summary>
public sealed class SmartPacketTests
{
    private const string ZeroId = "0000000000000000000000000000000000000000";

    private static SequenceReader<byte> Reader(string line, bool addNul = true) =>
        new(new ReadOnlySequence<byte>(Encoding.Latin1.GetBytes(addNul ? line + "\0" : line)));

    private static GitPacket Parse(string line, bool seenCapabilities = false, bool addNul = true)
    {
        var data = new GitSmartTransport.PacketParseData { SeenCapabilities = seenCapabilities, OidType = seenCapabilities ? GitObjectIDType.SHA1 : null };
        var reader = Reader(line, addNul);

        Assert.True(GitSmartTransport.TryParsePacket(ref reader, ref data, out var packet), line);
        return packet;
    }

    private static void AssertFails(string line)
    {
        var data = new GitSmartTransport.PacketParseData();
        var reader = Reader(line);

        try
        {
            Assert.False(GitSmartTransport.TryParsePacket(ref reader, ref data, out _), $"'{line}' parsed");
        }
        catch (GitNetException)
        {
        }
    }

    private static string Text(byte[] data) => Encoding.Latin1.GetString(data);

    [Theory]
    [InlineData("0foobar")]
    [InlineData("00foobar")]
    [InlineData("000foobar")]
    [InlineData("0001")]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("0i00")]
    [InlineData("f")]
    public void ParsingGarbageFails(string line) => AssertFails(line);

    [Theory]
    [InlineData("0000")]
    [InlineData("0000foobar")]
    public void FlushParses(string line)
    {
        var data = new GitSmartTransport.PacketParseData();
        var reader = Reader(line);

        Assert.True(GitSmartTransport.TryParsePacket(ref reader, ref data, out var packet));
        Assert.IsType<GitPacketFlush>(packet);

        // endptr is just past the length
        Assert.Equal(4, reader.Consumed);
    }

    [Fact]
    public void DataPkt()
    {
        AssertFails("000foobar");
        AssertFails("0001o");
        AssertFails("0001\u0001");
        Assert.Equal("", Text(Assert.IsType<GitPacketData>(Parse("0005\u0001", true)).Data));
        AssertFails("0009\u0001o");
        Assert.Equal("data", Text(Assert.IsType<GitPacketData>(Parse("0009\u0001data", true)).Data));
        Assert.Equal("data\0", Text(Assert.IsType<GitPacketData>(Parse("000a\u0001data", true)).Data));
    }

    [Fact]
    public void SidebandProgressPkt()
    {
        AssertFails("0001\u0002");
        Assert.Equal("", Text(Assert.IsType<GitPacketProgress>(Parse("0005\u0002")).Data));
        AssertFails("0009\u0002o");
        Assert.Equal("data", Text(Assert.IsType<GitPacketProgress>(Parse("0009\u0002data")).Data));
        Assert.Equal("data\0", Text(Assert.IsType<GitPacketProgress>(Parse("000a\u0002data")).Data));
    }

    [Fact]
    public void SidebandErrPkt()
    {
        AssertFails("0001\u0003");
        Assert.Equal("", Assert.IsType<GitPacketError>(Parse("0005\u0003")).Error);
        AssertFails("0009\u0003o");
        Assert.Equal("data", Assert.IsType<GitPacketError>(Parse("0009\u0003data")).Error);
        Assert.Equal("data\0", Assert.IsType<GitPacketError>(Parse("000a\u0003data")).Error);
    }

    [Fact]
    public void AckPkt()
    {
        void AssertAck(string line, GitAckStatus status)
        {
            var packet = Assert.IsType<GitPacketAck>(Parse(line, true));
            Assert.Equal(GitObjectID.Parse(ZeroId, GitObjectIDType.SHA1), packet.Oid);
            Assert.Equal(status, packet.Status);
        }

        AssertAck($"0030ACK {ZeroId}", GitAckStatus.None);
        AssertAck($"0039ACK {ZeroId} continue", GitAckStatus.Continue);
        AssertAck($"0037ACK {ZeroId} common", GitAckStatus.Common);
        AssertAck($"0037ACK {ZeroId} ready", GitAckStatus.Ready);

        // These fail: they have no OIDs
        AssertFails("0007ACK");
        AssertFails("0008ACK ");

        // This one is missing a space, so it fails
        AssertFails("0036ACK00000000000000000x0000000000000000000000 ready");

        // The following have invalid OIDs, so they fail
        AssertFails("0037ACK 00000000000000000x0000000000000000000000 ready");
        AssertFails("0036ACK 000000000000000000000000000000000000000 ready");
        AssertFails("0036ACK 00000000000000000x0000000000000000000000ready");

        // This one has an invalid status, so it fails
        AssertFails($"0036ACK {ZeroId} read");
    }

    [Fact]
    public void NakPkt()
    {
        Assert.IsType<GitPacketNak>(Parse("0007NAK"));
        AssertFails("0007NaK");
        AssertFails("0007nak");
        Assert.IsType<GitPacketNak>(Parse("0007NAKfoobar"));
        AssertFails("0007nakfoobar");
        AssertFails("0007 NAK");
    }

    [Fact]
    public void ErrorPkt()
    {
        AssertFails("0007ERR");
        AssertFails("0008ERRx");
        Assert.Equal("", Assert.IsType<GitPacketError>(Parse("0008ERR ")).Error);
        Assert.Equal("ERRMSG", Assert.IsType<GitPacketError>(Parse("000EERR ERRMSG")).Error);
    }

    [Theory]
    [InlineData("0005#", "")]
    [InlineData("000B#foobar", "#fooba")]
    [InlineData("000C#foobar", "#foobar")]
    [InlineData("001A#this is a comment\nfoo", "#this is a comment\nfoo")]
    public void CommentPkt(string line, string expected) =>
        Assert.StartsWith(expected, Assert.IsType<GitPacketComment>(Parse(line)).Comment);

    [Fact]
    public void OkPkt()
    {
        void AssertOk(string line, string expected) => Assert.StartsWith(expected, Assert.IsType<GitPacketOk>(Parse(line)).Reference);

        AssertFails("0007ok\n");
        AssertOk("0007ok ", "");
        AssertOk("0008ok \n", "");
        AssertOk("0008ok x", "x");
        AssertOk("0009ok x\n", "x");
        AssertFails("001OK ref/foo/bar");
        AssertOk("0012ok ref/foo/bar", "ref/foo/bar");
        AssertFails("0013OK ref/foo/bar\n");
        AssertOk("0013ok ref/foo/bar\n", "ref/foo/bar");
    }

    [Fact]
    public void NgPkt()
    {
        void AssertNg(string line, string reference, string message)
        {
            var packet = Assert.IsType<GitPacketNG>(Parse(line));
            Assert.StartsWith(reference, packet.Reference);
            Assert.StartsWith(message, packet.Message);
        }

        AssertFails("0007ng\n");
        AssertFails("0008ng \n");
        AssertFails("000Bng ref\n");
        AssertNg("000Ang  x\n", "", "x");
        AssertNg("000Fng ref msg\n", "ref", "msg");
    }

    [Theory]
    [InlineData("000Dunpack ok", true)]
    [InlineData("000Dunpack ng error-msg", false)]
    [InlineData("000Aunpack", false)]
    [InlineData("0011unpack foobar", false)]
    [InlineData("0010unpack ng ok", false)]
    [InlineData("0010unpack okfoo", true)]
    public void UnpackPkt(string line, bool ok) => Assert.Equal(ok, Assert.IsType<GitPacketUnpack>(Parse(line)).UnpackOkay);

    [Fact]
    public void RefPkt()
    {
        void AssertRef(string line, string name, string? capabilities)
        {
            var packet = Assert.IsType<GitPacketRef>(Parse(line));
            Assert.Equal(GitObjectID.Parse(ZeroId, GitObjectIDType.SHA1), packet.Head.Oid);
            Assert.StartsWith(name, packet.Head.Name);

            if (capabilities == null)
            {
                Assert.Null(packet.Capabilities);
            }
            else
            {
                Assert.StartsWith(capabilities, packet.Capabilities ?? "");
            }
        }

        AssertFails($"002C{ZeroId}");
        AssertFails($"002D{ZeroId}\n");
        AssertFails($"0030{ZeroId}HEAD");
        AssertFails("004800000000x0000000000000000000000000000000 refs/heads/master\0multi_ack");
        AssertRef($"003F{ZeroId} refs/heads/master\0", "refs/heads/master", "");
        AssertRef($"0048{ZeroId} refs/heads/master\0multi_ack", "refs/heads/master", "multi_ack");
        AssertRef($"0046{ZeroId} refs/heads/master\0one two", "refs/heads/master", "one two");
        AssertRef($"0031{ZeroId} HEAD", "HEAD", null);
        AssertFails("0031000000000000000000000000000000000000000 HEAD");
        AssertRef($"0036{ZeroId} HEAD HEAD", "HEAD HEAD", null);
    }

    // Rejects an unknown object format ("object-format=bogus"). The packet ends with the capabilities, so its length is 0052.
    [Fact]
    public void RejectsUnknownObjectFormat()
    {
        var error = Assert.Throws<GitNetException>(() =>
        {
            var data = new GitSmartTransport.PacketParseData();
            var reader = Reader($"0052{ZeroId} refs/heads/master\0object-format=bogus", addNul: false);

            GitSmartTransport.TryParsePacket(ref reader, ref data, out _);
        });
        Assert.Equal("unknown remote object format 'bogus'", error.Message);
    }
}
