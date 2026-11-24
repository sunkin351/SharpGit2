namespace SharpGit2.Managed.Remote;

/// <summary>
/// Describes a reference advertised by a remote server, as listed when the remote's references are enumerated.
/// </summary>
public sealed class GitRemoteHead
{
    /// <summary>
    /// Whether the object is available locally. Set during fetch negotiation.
    /// </summary>
    public bool IsLocal { get; internal set; }

    /// <summary>
    /// The object ID the remote reference points to.
    /// </summary>
    public GitObjectID Oid { get; internal set; }

    /// <summary>
    /// The object ID of the local reference with the same name, if any. Set during fetch negotiation.
    /// </summary>
    public GitObjectID LocalOid { get; internal set; }

    /// <summary>
    /// The name of the reference on the remote.
    /// </summary>
    public string Name { get; internal set; } = "";

    /// <summary>
    /// The target of this reference when the server reports it as symbolic; otherwise null.
    /// </summary>
    public string? SymRefTarget { get; internal set; }

    /// <summary>Returns the id and name of the reference, as in a reference advertisement.</summary>
    public override string ToString() => $"{this.Oid} {this.Name}";
}
