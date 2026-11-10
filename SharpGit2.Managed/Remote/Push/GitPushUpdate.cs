namespace SharpGit2.Managed.Remote.Push;

/// <summary>
/// An update that a push is about to make on the remote.
/// </summary>
/// <param name="SourceReferenceName">The local reference (or expression) being pushed; empty when deleting.</param>
/// <param name="DestinationReferenceName">The reference to update on the remote.</param>
/// <param name="Source">What the remote reference points to now; zero when it does not exist yet.</param>
/// <param name="Destination">What it will point to; zero when it is being deleted.</param>
public readonly record struct GitPushUpdate(
    string SourceReferenceName,
    string DestinationReferenceName,
    GitObjectID Source,
    GitObjectID Destination);

/// <summary>
/// The server's answer for one pushed reference.
/// </summary>
/// <param name="Reference">The remote reference.</param>
/// <param name="Message">Why the server rejected the update, or null when it was accepted.</param>
public readonly record struct GitPushStatus(string Reference, string? Message)
{
    /// <summary>
    /// Whether the server accepted the update.
    /// </summary>
    public bool Accepted => this.Message == null;
}
