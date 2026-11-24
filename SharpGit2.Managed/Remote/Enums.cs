using JetBrains.Annotations;

namespace SharpGit2.Managed.Remote;

/// <summary>
/// Which HTTP redirects to follow (the <c>http.followRedirects</c> setting). Unset (0) uses the configuration.
/// </summary>
[Flags, PublicAPI]
public enum GitRemoteRedirectType
{
    /// <summary>Don't follow any redirect.</summary>
    None = 1 << 0,
    /// <summary>Follow a redirect of the first request only, the reference advertisement (the default of git).</summary>
    Initial = 1 << 1,
    /// <summary>Follow every redirect.</summary>
    All = 1 << 2
}

/// <summary>
/// How to handle reference updates
/// </summary>
[Flags, PublicAPI]
public enum GitRemoteUpdateFlags
{
    /// <summary>
    /// Write the fetch results to FETCH_HEAD
    /// </summary>
    FetchHead = 1,

    /// <summary>
    /// Also report tips that didn't change to the callback that receives the reference updates.
    /// </summary>
    ReportUnchanged = 1 << 1
}

/// <summary>
/// Passed to the completion callback to say which operation finished.
/// </summary>
[PublicAPI]
public enum GitRemoteCompletionType
{
    /// <summary>Downloading the pack finished.</summary>
    Download,
    /// <summary>Indexing the pack finished.</summary>
    Indexing,
    /// <summary>The operation failed.</summary>
    Error
}

/// <summary>
/// Remote creation option flags
/// </summary>
[Flags, PublicAPI]
public enum GitRemoteCreateFlags
{
    /// <summary>
    /// Ignore the repository 'apply.insteadOf' configuration
    /// </summary>
    SkipInsteadOf = 1 << 0,

    /// <summary>
    /// Don't build a fetch-spec from the name if none is set
    /// </summary>
    SkipDefaultFetchSpec = 1 << 1
}

/// <summary>
/// Options for <see cref="GitRemote.Create(string, GitRemoteCreateOptions?)"/>.
/// </summary>
[PublicAPI]
public sealed class GitRemoteCreateOptions
{
    /// <summary>
    /// The repository the remote belongs to, or <see langword="null"/> for a detached remote.
    /// </summary>
    public GitRepository? Repository { get; set; }

    /// <summary>
    /// The remote's name, or <see langword="null"/> for an anonymous remote. A named remote with a repository is
    /// saved to the repository's configuration.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// The fetch refspec, or <see langword="null"/> for the default one of a named remote
    /// ("+refs/heads/*:refs/remotes/&lt;name&gt;/*").
    /// </summary>
    public string? FetchSpec { get; set; }

    /// <summary>Options for creating the remote.</summary>
    public GitRemoteCreateFlags Flags { get; set; }
}

/// <summary>
/// A remote's capabilities
/// </summary>
[Flags, PublicAPI]
public enum GitRemoteCapabilities
{
    /// <summary>
    /// The remote can fetch an advertised object by its ID.
    /// </summary>
    TipOID = 1 << 0,
    /// <summary>
    /// Remote supports fetching an individual reachable object
    /// </summary>
    ReachableOid = 1 << 1,
    /// <summary>
    /// Remote supports push options
    /// </summary>
    PushOptions = 1 << 2,
}

/// <summary>The direction of a connection to a remote.</summary>
public enum GitDirection
{
    /// <summary>Fetching from the remote.</summary>
    Fetch = 0,
    /// <summary>Pushing to the remote.</summary>
    Push = 1
}