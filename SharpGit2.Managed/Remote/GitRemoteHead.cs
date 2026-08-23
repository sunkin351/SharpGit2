namespace SharpGit2.Managed.Remote;

/// <summary>
/// Describes a reference advertised by a remote server, as listed when the remote's references are enumerated.
/// </summary>
public struct GitRemoteHead
{
    /// <summary>
    /// Is this available locally?
    /// </summary>
    public bool Local;

    public GitObjectID oid, loid;

    public string Name;

    /// <summary>
    /// The target of this reference when the server reports it as symbolic; otherwise null.
    /// </summary>
    public string? SymRefTarget;
}