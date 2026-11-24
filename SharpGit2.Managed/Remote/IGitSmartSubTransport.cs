namespace SharpGit2.Managed.Remote;

/// <summary>
/// Carries the data of git's smart protocol for a <see cref="Transport.GitSmartTransport"/>: opens a stream for each
/// service request.
/// </summary>
public interface IGitSmartSubTransport : IDisposable
{
    /// <summary>Opens a stream for a service request.</summary>
    /// <param name="url">The URL of the remote.</param>
    /// <param name="action">The service and step of the protocol.</param>
    /// <returns>A stream to write the request to and read the response from.</returns>
    Stream Action(string url, GitSmartServiceType action);

    /// <summary>Closes the connection.</summary>
    void Close();
}

/// <summary>A service request of git's smart protocol.</summary>
public enum GitSmartServiceType
{
    /// <summary>Lists the references to fetch (the advertisement of <c>git-upload-pack</c>).</summary>
    UploadPackLS = 1,
    /// <summary>Negotiates and downloads a pack (<c>git-upload-pack</c>).</summary>
    UploadPack = 2,
    /// <summary>Lists the references to push to (the advertisement of <c>git-receive-pack</c>).</summary>
    ReceivePackLS = 3,
    /// <summary>Sends the reference updates and the pack of a push (<c>git-receive-pack</c>).</summary>
    ReceivePack = 4
}