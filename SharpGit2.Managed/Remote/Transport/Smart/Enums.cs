namespace SharpGit2.Managed.Remote.Transport.Smart;

public enum GitPacketType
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

public enum GitAckStatus
{
    None,
    Continue,
    Common,
    Ready
}

