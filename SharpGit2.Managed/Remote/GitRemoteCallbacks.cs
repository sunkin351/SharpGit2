using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.RefSpec;
using SharpGit2.Managed.Remote.Transport;

namespace SharpGit2.Managed.Remote;

public interface IGitRemoteCallbacks
{
    void SideBandProgress(ReadOnlySpan<char> messageString);

    void Completion(GitRemoteCompletionType type);

    /// <summary>
    /// The callback that supplies a credential when authentication is needed.
    /// </summary>
    /// <remarks>
    /// It is called whenever authentication is needed, until it succeeds or an error is reported. Return a
    /// <see cref="GitCredential"/> of one of the allowed types. The callback must stop returning credentials that were
    /// rejected, or it keeps being called with the same failure.
    /// </remarks>
    /// <param name="url">The resource that needs a credential.</param>
    /// <param name="usernameFromUrl">
    ///     The user name embedded in the remote URL ("user@host"), or null if the URL has none.
    /// </param>
    /// <param name="allowedTypes">The credential types that may be returned.</param>
    /// <returns>The credential.</returns>
    GitCredential? Credentials(string url, string? usernameFromUrl, GitCredentialType allowedTypes);

    /// <summary>
    /// Called when certificate verification fails, so the callback can decide whether the connection proceeds.
    /// </summary>
    /// <param name="certificate">The server's certificate.</param>
    /// <param name="valid">Whether the default validation accepted it.</param>
    /// <param name="host">The host name that was connected to.</param>
    /// <returns>The decision about the connection.</returns>
    bool CertificateCheck(GitCertificate certificate, bool valid, string host);

    void TransferProgress(GitIndexerProgress stats);

    void PushTransferProgress(uint receivedObjects, uint totalObjects, long receivedBytes);

    /// <summary>
    /// Called with progress information while a pack is built.
    /// </summary>
    /// <remarks>
    /// It is called inline with the pack building, so a slow callback slows the build down.
    /// </remarks>
    /// <param name="stage">The stage the pack builder is in.</param>
    /// <param name="current">The number of objects done so far.</param>
    /// <param name="total">The total number of objects</param>
    void PackProgress(int stage, uint current, uint total);

    void RemoteReady(GitRemote gitRemote, GitDirection direction);

    GitTransport? GetTransportForRemote(GitRemote remote, string url) => null;

    /// <summary>
    /// Called when fetching (or pruning) changes a local reference.
    /// </summary>
    /// <param name="referenceName">The local reference that changed.</param>
    /// <param name="oldId">Its previous target, or a zero ID when it was created.</param>
    /// <param name="newId">Its new target, or a zero ID when it was deleted.</param>
    /// <param name="refSpec">The refspec that caused the update, or null (e.g. when pruning).</param>
    /// <remarks>Throw to abort the operation.</remarks>
    void UpdateReference(string referenceName, in GitObjectID oldId, in GitObjectID newId, GitRefSpec? refSpec)
    {
    }
}