using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.RefSpec;
using SharpGit2.Managed.Remote.Push;
using SharpGit2.Managed.Remote.Transport;

namespace SharpGit2.Managed.Remote;

/// <summary>
/// Callbacks for the progress and decisions of an operation with a remote (connecting, fetching and pushing).
/// </summary>
/// <remarks>
/// Members with a default implementation are optional. Throwing from a callback fails the operation with that exception.
/// </remarks>
public interface IGitRemoteCallbacks
{
    /// <summary>Receives the progress messages the server sends ("Counting objects: ...").</summary>
    /// <param name="messageString">The message, as sent (it may end with a carriage return to overwrite the line).</param>
    void SideBandProgress(ReadOnlySpan<char> messageString);

    /// <summary>Called when a stage of the operation finishes.</summary>
    /// <param name="type">The stage that finished.</param>
    void Completion(GitRemoteCompletionType type);

    /// <summary>
    /// Supplies credentials when the git server asks for them.
    /// </summary>
    /// <remarks>
    /// Return a credential whose type is in <see cref="GitCredentialRequest.AllowedTypes"/>, or null to give up
    /// (the operation then fails with a <see cref="GitNetAuthException"/>). Throw to fail it with your own exception.
    /// <br/><br/>
    /// The callback is asked again each time the server rejects the credential it returned, with
    /// <see cref="GitCredentialRequest.Attempt"/> increased and <see cref="GitCredentialRequest.Rejected"/> set,
    /// so stop returning the same credential once it has been rejected. Credentials embedded in the remote URL are
    /// tried once before the callback is asked. The default implementation returns null.
    /// </remarks>
    ValueTask<GitCredential?> GetCredentialsAsync(GitCredentialRequest request, CancellationToken cancellationToken)
        => ValueTask.FromResult<GitCredential?>(null);

    /// <summary>
    /// Called for every TLS connection to the git server, to make the final decision about its certificate.
    /// The default implementation returns <see cref="GitCertificateCheckResult.UseDefault"/>.
    /// </summary>
    /// <param name="certificate">The server's certificate. Only valid during the call.</param>
    /// <param name="valid">Whether the default validation accepted it.</param>
    /// <param name="host">The host name that was connected to.</param>
    /// <remarks>
    /// This runs while the TLS connection is set up, so it cannot be asynchronous. Throw to fail the operation with
    /// your own exception.
    /// </remarks>
    GitCertificateCheckResult CertificateCheck(GitCertificate certificate, bool valid, string host)
        => GitCertificateCheckResult.UseDefault;

    /// <summary>Receives the progress of downloading and indexing a pack.</summary>
    /// <param name="stats">The progress so far.</param>
    void TransferProgress(GitIndexerProgress stats);

    /// <summary>Receives the progress of sending the pack of a push.</summary>
    /// <param name="receivedObjects">The number of objects sent so far.</param>
    /// <param name="totalObjects">The number of objects in the pack.</param>
    /// <param name="receivedBytes">The number of bytes sent so far.</param>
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

    /// <summary>Called before connecting, once the URL is about to be chosen; the remote's URLs can still be changed.</summary>
    /// <param name="gitRemote">The remote.</param>
    /// <param name="direction">Whether the connection is for fetching or pushing.</param>
    void RemoteReady(GitRemote gitRemote, GitDirection direction);

    /// <summary>
    /// Called once during a push, after working out what to update and before the pack is built and sent.
    /// </summary>
    /// <param name="updates">The updates that will be sent to the remote.</param>
    /// <remarks>Throw to cancel the push before anything is sent.</remarks>
    void PushNegotiation(IReadOnlyList<GitPushUpdate> updates)
    {
    }

    /// <summary>
    /// Called after a push with the server's answer for each reference.
    /// </summary>
    /// <param name="referenceName">The remote reference.</param>
    /// <param name="status">Null when the server accepted the update, otherwise the reason it rejected it.</param>
    /// <remarks>
    /// A rejected update does not make the push throw, so check here (or <see cref="GitPush.Status"/>) whether
    /// every reference was updated. Throw to fail the push.
    /// </remarks>
    void PushUpdateReference(string referenceName, string? status)
    {
    }

    /// <summary>Supplies the transport to connect with, instead of the one registered for the URL's scheme.</summary>
    /// <param name="remote">The remote.</param>
    /// <param name="url">The URL to connect to.</param>
    /// <returns>The transport, or <see langword="null"/> (the default) to use the registered one.</returns>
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