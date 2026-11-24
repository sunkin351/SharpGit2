using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Remote;

namespace SharpGit2.Managed;

/// <summary>
/// Cloning repositories.
/// </summary>
public partial class GitRepository
{
    /// <summary>
    /// Clones a remote repository into a new (or empty) directory: creates the repository and an "origin" remote,
    /// fetches, points HEAD at the remote's default branch (or <see cref="GitCloneOptions.CheckoutBranch"/>) and
    /// checks it out.
    /// </summary>
    /// <param name="url">The URL or local path of the repository to clone.</param>
    /// <param name="localPath">The directory to clone into. It must not exist, or be empty.</param>
    /// <param name="options">The clone options, or null for the defaults.</param>
    /// <param name="cancellationToken">Cancels the clone.</param>
    /// <returns>The new repository.</returns>
    /// <remarks>
    /// When the clone fails, everything it created is removed again (but not a directory that already existed).
    /// </remarks>
    /// <exception cref="GitExistsException"><paramref name="localPath"/> exists and is not an empty directory.</exception>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="cancellationToken"/> was canceled, or <see cref="GitCheckoutOptions.Notify"/> canceled the checkout.
    /// </exception>
    public static Task<GitRepository> CloneAsync(
        string url,
        string localPath,
        GitCloneOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        return CloneRepositoryAsync(url, localPath, options, false, cancellationToken);
    }

    /// <summary>
    /// Clones a repository. <paramref name="useExisting"/> is set for submodules.
    /// </summary>
    /// <param name="cleanupOnFailure">
    /// Whether a failed clone removes what's in <paramref name="localPath"/> (all of it, or its contents when it existed
    /// before). <see cref="Submodule.GitSubmodule.CloneAsync"/> turns it off: its repository and working directory
    /// existed before the clone.
    /// </param>
    /// <param name="url">The URL or local path of the repository to clone.</param>
    /// <param name="localPath">The directory to clone into.</param>
    /// <param name="options">The clone options, or null for the defaults.</param>
    /// <param name="useExisting">Whether to clone into the existing repository at <paramref name="localPath"/>.</param>
    /// <param name="cancellationToken">Cancels the clone.</param>
    internal static async Task<GitRepository> CloneRepositoryAsync(
        string url,
        string localPath,
        GitCloneOptions? options,
        bool useExisting,
        CancellationToken cancellationToken,
        bool cleanupOnFailure = true)
    {
        using var activity = GitTrace.StartOperation(GitTrace.ActivityNames.Clone);

        if (activity != null && url != null)
        {
            GitTrace.TagRemote(activity, null, url);
            activity.SetTag(GitTrace.TagNames.Bare, options?.Bare ?? false);
            activity.SetTag(GitTrace.TagNames.Local, ShouldCloneLocal(url, options?.Local ?? default));
            activity.SetTag(GitTrace.TagNames.Depth, options?.FetchOptions?.Depth ?? 0);
        }

        try
        {
            return await CloneRepositoryCoreAsync(url!, localPath, options, useExisting, cancellationToken, cleanupOnFailure).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            GitTrace.Failed(activity, e);
            throw;
        }
    }

    private static async Task<GitRepository> CloneRepositoryCoreAsync(
        string url,
        string localPath,
        GitCloneOptions? options,
        bool useExisting,
        CancellationToken cancellationToken,
        bool cleanupOnFailure = true)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(localPath);

        options ??= new GitCloneOptions();

        // Enforce some behavior on fetch
        var fetchOptions = options.FetchOptions?.Copy() ?? new GitFetchOptions();
        fetchOptions.UpdateFlags &= ~GitRemoteUpdateFlags.FetchHead;

        if (fetchOptions.Depth == 0)
        {
            fetchOptions.DownloadTags = GitRemoteAutoTagOption.All;
        }

        // Cloning is only allowed into a new directory or an empty one
        if (Path.Exists(localPath) && !useExisting && !IsEmptyDirectory(localPath))
        {
            throw new GitExistsException($"'{localPath}' exists and is not an empty directory");
        }

        // The root directory is only removed on failure if it was created here
        bool keepRoot = Path.Exists(localPath);

        var repo = options.RepositoryCreate?.Invoke(localPath, options.Bare) ?? InitRepository(localPath, options.Bare);

        try
        {
            using var origin = CreateAndConfigureOrigin(repo, url, options);

            if (ShouldCloneLocal(url, options.Local))
            {
                await CloneLocalIntoAsync(repo, origin, options, fetchOptions, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await CloneIntoAsync(repo, origin, options, fetchOptions, cancellationToken).ConfigureAwait(false);
            }
        }
        catch
        {
            repo.Dispose();

            if (cleanupOnFailure)
            {
                RemoveClone(localPath, keepRoot);
            }

            throw;
        }

        return repo;
    }

    private static bool IsEmptyDirectory(string path)
    {
        return Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any();
    }

    /// <summary>
    /// Removes the contents of a directory, and the directory itself unless <paramref name="keepRoot"/> is set.
    /// </summary>
    private static void RemoveClone(string localPath, bool keepRoot)
    {
        if (!Directory.Exists(localPath))
        {
            return;
        }

        if (!keepRoot)
        {
            Directory.Delete(localPath, true);
            return;
        }

        foreach (string entry in Directory.EnumerateFileSystemEntries(localPath))
        {
            if (Directory.Exists(entry))
            {
                Directory.Delete(entry, true);
            }
            else
            {
                File.Delete(entry);
            }
        }
    }

    /// <summary>
    /// Creates the origin remote, with a local path made absolute.
    /// </summary>
    private static GitRemote CreateAndConfigureOrigin(GitRepository repo, string url, GitCloneOptions options)
    {
        // A local path that exists is stored as an absolute path
        if (!GitNetUrl.IsUrl(url) && !Path.IsPathRooted(url) && Path.Exists(url))
        {
            url = Path.GetFullPath(url);
        }

        return options.RemoteCreate?.Invoke(repo, Constants.GitRemoteOrigin, url)
            ?? repo.Remotes.Create(Constants.GitRemoteOrigin, url);
    }

    /// <summary>
    /// Whether a clone of <paramref name="urlOrPath"/> copies the objects instead of using a transport.
    /// </summary>
    internal static bool ShouldCloneLocal(string urlOrPath, GitCloneLocal local)
    {
        if (local == GitCloneLocal.NoLocal)
        {
            return false;
        }

        if (GitNetUrl.IsUrl(urlOrPath))
        {
            // With Auto, any URL is treated as remote
            if (local == GitCloneLocal.Auto || !GitNetUrl.IsLocalFileUrl(urlOrPath))
            {
                return false;
            }

            return Directory.Exists(GitNetUrl.FileUrlToPath(urlOrPath));
        }

        return Directory.Exists(urlOrPath);
    }

    /// <summary>
    /// Clones through a transport.
    /// </summary>
    private static async Task CloneIntoAsync(GitRepository repo, GitRemote origin, GitCloneOptions options, GitFetchOptions fetchOptions, CancellationToken cancellationToken)
    {
        if (!repo.IsEmpty())
        {
            throw new InvalidOperationException("the repository is not empty");
        }

        using var remote = origin.Clone();

        string reflogMessage = $"clone: from {remote.Url}";

        // Connect to the server to learn the remote's object format
        await remote.ConnectAsync(GitDirection.Fetch, GitRemoteConnectOptions.FromFetchOptions(fetchOptions), cancellationToken).ConfigureAwait(false);

        repo.SetObjectFormat(remote.ObjectIdType);

        await remote.FetchAsync(null, fetchOptions, reflogMessage, cancellationToken).ConfigureAwait(false);

        CheckoutBranch(repo, remote, options, reflogMessage);
    }

    /// <summary>
    /// Copies (or hard links) the source's object database, then fetches the
    /// references through the local transport.
    /// </summary>
    private static async Task CloneLocalIntoAsync(GitRepository repo, GitRemote remote, GitCloneOptions options, GitFetchOptions fetchOptions, CancellationToken cancellationToken)
    {
        if (!repo.IsEmpty())
        {
            throw new InvalidOperationException("the repository is not empty");
        }

        bool link = options.Local != GitCloneLocal.LocalNoLinks;

        // If the path is not rooted, it is relative to the current directory
        using (var source = Open(GitNetUrl.PathFromUrlOrPath(remote.Url!)))
        {
            // Match the target's object format to the source's, otherwise the copied object database could not be read.
            repo.SetObjectFormat(source.ObjectIdType);

            string sourceObjects = source.GetItemPath(GitRepositoryItemType.Objects);
            string targetObjects = repo.GetItemPath(GitRepositoryItemType.Objects);

            FileSystemHelpers.CopyDirectoryRecursive(sourceObjects, targetObjects, link && CanLink(source.RepositoryPath!, repo.RepositoryPath!));
        }

        // The object database was opened before the copy
        repo.ObjectDatabase.Refresh();

        string reflogMessage = $"clone: from {remote.Url}";

        await remote.FetchAsync(null, fetchOptions, reflogMessage, cancellationToken).ConfigureAwait(false);

        CheckoutBranch(repo, remote, options, reflogMessage);
    }

    /// <summary>
    /// Whether both repositories are on the same device.
    /// </summary>
    private static bool CanLink(string source, string destination)
    {
        if (OperatingSystem.IsWindows())
        {
            return false;
        }

        return FileSystemHelpers.p_stat(source, out var sourceStat)
            && FileSystemHelpers.p_stat(destination, out var destinationStat)
            && sourceStat.st_dev == destinationStat.st_dev;
    }

    /// <summary>
    /// Points HEAD at the branch the clone is to check out.
    /// </summary>
    private static void CheckoutBranch(GitRepository repo, GitRemote remote, GitCloneOptions options, string reflogMessage)
    {
        if (options.CheckoutBranch != null)
        {
            UpdateHeadToBranch(repo, remote, options.CheckoutBranch, reflogMessage);
        }
        else
        {
            // Point HEAD at the same reference as the remote's HEAD
            UpdateHeadToRemote(repo, remote, reflogMessage);
        }

        // Check out HEAD unless the clone is bare, the strategy is None, or HEAD is unborn
        if (!repo.IsBare && options.CheckoutOptions?.Strategy != GitCheckoutStrategy.None && !repo.IsHeadUnborn)
        {
            // A checkout canceled by the notify callback fails the clone, which then cleans up
            if (!repo.CheckoutHead(options.CheckoutOptions))
            {
                throw new OperationCanceledException("the checkout was canceled by the notify callback");
            }
        }
    }

    /// <summary>
    /// Points HEAD at the same reference as the remote's HEAD.
    /// </summary>
    private static void UpdateHeadToRemote(GitRepository repo, GitRemote remote, string reflogMessage)
    {
        var refs = remote.EnumerateRemoteReferences().ToList();

        // The source is empty or has an unborn HEAD
        if (refs.Count == 0 || refs[0].Name != Constants.GitHeadFile)
        {
            UpdateHeadToDefault(repo);
            return;
        }

        // The remote has a HEAD; find the branch it points to
        var remoteHeadId = refs[0].Oid;

        string? branch = remote.GetDefaultBranch();

        if (branch == null)
        {
            repo.SetHeadDetached(in remoteHeadId);
            return;
        }

        UpdateRemoteHead(repo, remote, branch, reflogMessage);

        UpdateHeadToNewBranch(repo, in remoteHeadId, branch, reflogMessage);
    }

    /// <summary>
    /// HEAD stays unborn, but its branch tracks origin.
    /// </summary>
    private static void UpdateHeadToDefault(GitRepository repo)
    {
        string initialBranch = repo.GetInitialBranch();

        if (!initialBranch.StartsWith(Constants.RefsHeadsDir, StringComparison.Ordinal))
        {
            throw new GitException($"invalid initial branch '{initialBranch}'");
        }

        SetupTrackingConfig(repo, initialBranch[Constants.RefsHeadsDir.Length..], Constants.GitRemoteOrigin, initialBranch);
    }

    /// <summary>
    /// Points "refs/remotes/&lt;remote&gt;/HEAD" at the remote-tracking branch of
    /// <paramref name="target"/>.
    /// </summary>
    private static void UpdateRemoteHead(GitRepository repo, GitRemote remote, string target, string reflogMessage)
    {
        // Find the remote-tracking reference name for the local branch
        var refSpec = remote.MatchingRefSpec(target);

        if (refSpec == null || !refSpec.TryTransform(target, out string? remoteBranchName))
        {
            throw new GitNetException("the remote's default branch does not fit the refspec configuration");
        }

        string remoteHeadName = $"{Constants.RefsRemotesDir}{remote.Name}/{Constants.GitHeadFile}";

        repo.References.Create(remoteHeadName, remoteBranchName, true, reflogMessage);
    }

    /// <summary>
    /// Creates the branch tracking origin and points HEAD at it.
    /// </summary>
    private static void UpdateHeadToNewBranch(GitRepository repo, in GitObjectID target, string name, string reflogMessage)
    {
        if (name.StartsWith(Constants.RefsHeadsDir, StringComparison.Ordinal))
        {
            name = name[Constants.RefsHeadsDir.Length..];
        }

        GitReference branch;

        try
        {
            branch = CreateTrackingBranch(repo, in target, name, reflogMessage);
        }
        catch (GitExistsException)
        {
            // If it already exists, the user's refspec created it, so ignore it
            return;
        }

        repo.SetHead(branch.ReferenceName);
    }

    /// <summary>
    /// Creates the local branch that tracks the remote branch.
    /// </summary>
    private static GitReference CreateTrackingBranch(GitRepository repo, in GitObjectID target, string branchName, string reflogMessage)
    {
        // Find the target commit
        repo.Objects.LookupCommit(in target);

        // Create the new branch
        var branch = repo.References.Create(Constants.RefsHeadsDir + branchName, in target, false, reflogMessage);

        SetupTrackingConfig(repo, branchName, Constants.GitRemoteOrigin, branch.ReferenceName);

        return branch;
    }

    /// <summary>
    /// Sets the upstream remote and merge configuration of the branch.
    /// </summary>
    private static void SetupTrackingConfig(GitRepository repo, string branchName, string remoteName, string mergeTarget)
    {
        var config = repo.Config;

        config.Set($"branch.{branchName}.remote", remoteName);
        config.Set($"branch.{branchName}.merge", mergeTarget);
    }

    /// <summary>
    /// Points HEAD at the given branch.
    /// </summary>
    private static void UpdateHeadToBranch(GitRepository repo, GitRemote remote, string branch, string reflogMessage)
    {
        var remoteReference = repo.References.Lookup($"{Constants.RefsRemotesDir}{remote.Name}/{branch}");

        UpdateHeadToNewBranch(repo, remoteReference.DirectTarget, branch, reflogMessage);

        string? defaultBranch = remote.GetDefaultBranch();

        if (defaultBranch == null || remote.MatchingRefSpec(defaultBranch) == null)
        {
            return;
        }

        UpdateRemoteHead(repo, remote, defaultBranch, reflogMessage);
    }
}
