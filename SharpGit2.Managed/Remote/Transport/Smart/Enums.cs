namespace SharpGit2.Managed.Remote.Transport.Smart;

internal enum GitPacketType
{
    Command,
    Flush,
    Ref,
    Have,
    Ack,
    Nak,
    Comment,
    Error,
    Data,
    Progress,
    Ok,
    NG,
    Unpack,
    Shallow,
    Unshallow
}

internal enum GitAckStatus
{
    None,
    Continue,
    Common,
    Ready
}

