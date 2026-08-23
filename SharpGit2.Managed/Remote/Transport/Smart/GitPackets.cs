namespace SharpGit2.Managed.Remote.Transport.Smart;

internal struct GitPacketCommand
{
    public string Command;
    public string Path;
    public string Host;
}

internal struct GitPacketRef
{
    public GitRemoteHead Head;
    public string Capabilities;
}

internal struct GitPacketAck
{
    public GitObjectID Oid;
    public GitAckStatus Status;
}

internal struct GitPacketComment
{
    public string Comment;
}

internal struct GitPacketData
{
    public byte[] Data;
}

internal struct GitPacketProgress
{
    public byte[] Data;
}

internal struct GitPacketError
{
    public string Error;
}

internal struct GitPacketOk
{
    public string Reference;
}

internal struct GitPacketNG
{
    public string Reference;
    public string Message;
}

internal struct GitPacketUnpack
{
    public bool UnpackOk;
}

public struct GitPacketShallow
{
    public GitObjectID Oid;
}

