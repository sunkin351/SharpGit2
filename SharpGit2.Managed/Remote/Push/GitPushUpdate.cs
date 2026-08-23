namespace SharpGit2.Managed.Remote.Push;

/// <summary>
/// Describes one reference update that a push will make on the remote.
/// </summary>
public struct GitPushUpdate
{
    /// <summary>
    /// The source name of the reference
    /// </summary>
    public string SourceReferenceName;
    /// <summary>
    /// The name of the reference to update on the remote
    /// </summary>
    public string DestinationReferenceName;

    /// <summary>
    /// The current target of the reference
    /// </summary>
    public GitObjectID Source;
    /// <summary>
    /// The new target for the reference
    /// </summary>
    public GitObjectID Destination;
}