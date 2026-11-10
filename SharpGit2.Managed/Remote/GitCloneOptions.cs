using JetBrains.Annotations;

namespace SharpGit2.Managed.Remote;

/// <summary>
/// Options for <see cref="GitRepository.CloneAsync"/>.
/// </summary>
[PublicAPI]
public sealed class GitCloneOptions
{
    /// <summary>
    /// How to check out the working directory after the fetch. Ignored for bare clones.
    /// </summary>
    /// <remarks>
    /// Checkout is not implemented yet, so a non-bare clone of a repository with commits needs
    /// <see cref="GitCheckoutStrategy.None"/>.
    /// </remarks>
    public GitCheckoutOptions CheckoutOptions { get; set; }

    /// <summary>
    /// Options for the fetch. FETCH_HEAD is never written, and all tags are fetched unless
    /// <see cref="GitFetchOptions.Depth"/> is set.
    /// </summary>
    public GitFetchOptions? FetchOptions { get; set; }

    /// <summary>
    /// Whether to create a bare repository.
    /// </summary>
    public bool Bare { get; set; }

    /// <summary>
    /// Whether a local source is cloned by copying (or hard linking) its objects, or through the local transport.
    /// </summary>
    public GitCloneLocal Local { get; set; }

    /// <summary>
    /// The branch to check out, or null for the remote's default branch.
    /// </summary>
    public string? CheckoutBranch { get; set; }

    /// <summary>
    /// Creates the repository, given the path and whether it should be bare; null for
    /// <see cref="GitRepository.InitRepository"/>.
    /// </summary>
    public Func<string, bool, GitRepository>? RepositoryCreate { get; set; }

    /// <summary>
    /// Creates the remote, given the repository, the name ("origin") and the URL; null for
    /// <see cref="GitRepository.RemoteCollection.Create(string, string, string?, GitRemoteCreateFlags)"/>.
    /// </summary>
    public Func<GitRepository, string, string, GitRemote>? RemoteCreate { get; set; }
}

/// <summary>
/// How a clone treats a local source.
/// </summary>
public enum GitCloneLocal
{
    /// <summary>
    /// A local path is cloned by copying its objects, hard linking them when possible; a "file://" URL goes through
    /// the local transport.
    /// </summary>
    Auto,

    /// <summary>
    /// Copy the objects (hard linking when possible) for a local path or a "file://" URL.
    /// </summary>
    Local,

    /// <summary>
    /// Always go through a transport.
    /// </summary>
    NoLocal,

    /// <summary>
    /// Like <see cref="Local"/>, but copy instead of hard linking.
    /// </summary>
    LocalNoLinks
}
