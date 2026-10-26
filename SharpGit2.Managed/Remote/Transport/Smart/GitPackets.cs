using System.Buffers;

using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Remote.Transport.Smart;

internal static class GitPacketHelpers
{
    public const int PacketLengthSize = 4;
    public const int PacketMaxSize = ushort.MaxValue;

    public static void WriteHavePacket(this IBufferWriter<byte> buffer, in GitObjectID oid)
    {
        var builder = new Utf8BufferBuilder(buffer);

        builder.WriteHavePacket(in oid);

        builder.Flush();
    }

    public static void WriteHavePacket(this ref Utf8BufferBuilder builder, in GitObjectID oid)
    {
        var prefix = "have "u8;

        builder.Write(4 + prefix.Length + oid.IdType.HexSize + 1, "x4");
        builder.Write(prefix);
        builder.Write(oid);
        builder.Write('\n');
    }
}

internal abstract class GitPacket
{
    public abstract GitPacketType PacketType { get; }
}

internal sealed class GitPacketFlush : GitPacket
{
    public static readonly GitPacketFlush Instance = new();

    private GitPacketFlush()
    {
    }

    public override GitPacketType PacketType => GitPacketType.Flush;
}

internal sealed class GitPacketCommand : GitPacket
{
    public override GitPacketType PacketType => GitPacketType.Command;

    public required string Command { get; init; }
    public required string Path { get; init; }
    public required string Host { get; init; }
}

internal sealed class GitPacketRef : GitPacket
{
    public override GitPacketType PacketType => GitPacketType.Ref;

    public required GitRemoteHead Head { get; init; }
    public required string? Capabilities { get; init; }
}

internal sealed class GitPacketAck : GitPacket
{
    public override GitPacketType PacketType => GitPacketType.Ack;
    public required GitObjectID Oid { get; init; }
    public required GitAckStatus Status { get; init; }
}

internal sealed class GitPacketNak : GitPacket
{
    public static readonly GitPacketNak Instance = new();

    private GitPacketNak()
    {
    }

    public override GitPacketType PacketType => GitPacketType.Nak;
}

internal sealed class GitPacketComment : GitPacket
{
    public override GitPacketType PacketType => GitPacketType.Comment;

    public required string Comment { get; init; }
}

internal sealed class GitPacketData : GitPacket
{
    public override GitPacketType PacketType => GitPacketType.Data;

    public required byte[] Data { get; init; }
}

internal sealed class GitPacketProgress : GitPacket
{
    public override GitPacketType PacketType => GitPacketType.Progress;

    public required byte[] Data { get; init; }
}

internal sealed class GitPacketError : GitPacket
{
    public override GitPacketType PacketType => GitPacketType.Error;

    public required string Error { get; init; }
}

internal sealed class GitPacketOk : GitPacket
{
    public override GitPacketType PacketType => GitPacketType.Ok;

    public required string Reference { get; init; }
}

internal sealed class GitPacketNG : GitPacket
{
    public override GitPacketType PacketType => GitPacketType.NG;

    public required string Reference { get; init; }
    public required string Message { get; init; }
}

internal sealed class GitPacketUnpack : GitPacket
{
    public override GitPacketType PacketType => GitPacketType.Unpack;

    public required bool UnpackOkay { get; init; }
}

internal sealed class GitPacketShallow : GitPacket
{
    public override GitPacketType PacketType => GitPacketType.Shallow;

    public required GitObjectID Oid { get; init; }
}

internal sealed class GitPacketUnshallow : GitPacket
{
    public override GitPacketType PacketType => GitPacketType.Unshallow;

    public required GitObjectID Oid { get; init; }
}
