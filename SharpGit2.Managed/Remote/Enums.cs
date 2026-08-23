using JetBrains.Annotations;

namespace SharpGit2.Managed.Remote;

/// <summary>
///
/// </summary>
[Flags, PublicAPI]
public enum GitRemoteRedirectType
{
    None = 1 << 0,
    Initial = 1 << 1,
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
[Flags, PublicAPI]
public enum GitRemoteCompletionType
{
    Download,
    Indexing,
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
    /// Don't build a fetch-spec from the name is none is set
    /// </summary>
    SkipDefaultFetchSpec = 1 << 1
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

public enum GitDirection
{
    Fetch = 0,
    Push = 1
}