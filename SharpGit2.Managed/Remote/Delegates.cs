using SharpGit2.Managed.Remote.Push;

namespace SharpGit2.Managed.Remote;

/// <summary>
/// Push Network progress notification callback
/// </summary>
public delegate void GitPushTransferProgressCallback(uint current, uint total, nuint bytes);

/// <summary>
/// Callback used to inform of upcoming updates.
/// </summary>
public delegate int GitPushNegotiationCallback(ReadOnlySpan<GitPushUpdate> updates);

/// <summary>
/// Called to report the status of each reference update the remote sends.
/// </summary>
public delegate void GitPushUpdateReferenceCallback(string referenceName, string status);

/// <summary>
/// Called right before a connection to the given URL is attempted. The callback may change the URL by setting the
/// <see cref="GitRemote.Url"/> property before the connection is made.
/// </summary>
public delegate void GitRemoteReadyCallback(GitRemote remote, GitDirection direction);