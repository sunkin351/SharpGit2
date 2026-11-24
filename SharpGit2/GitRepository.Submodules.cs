using System.Collections;
using System.Diagnostics.CodeAnalysis;

using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Remote;
using SharpGit2.Managed.Submodule;
using SharpGit2.Managed.Worktree;

namespace SharpGit2.Managed;

// Submodules.
public partial class GitRepository
{
    /// <summary>
    /// The submodules of the repository; enumerating them gives every submodule sorted by name.
    /// </summary>
    /// <remarks>
    /// A submodule is found in <c>.gitmodules</c>, the index or the HEAD tree. Repositories in the working directory
    /// that aren't in any of them aren't submodules.
    /// </remarks>
    public SubmoduleCollection Submodules => new(this);

    /// <summary>The submodules of a repository, returned by <see cref="Submodules"/>.</summary>
    public readonly struct SubmoduleCollection(GitRepository parentRepository) : IEnumerable<GitSubmodule>
    {
        /// <summary>
        /// Looks a submodule up by name, or by path.
        /// </summary>
        /// <param name="name">The name or the path of the submodule; a trailing slash is allowed.</param>
        /// <exception cref="GitBareRepositoryException">The repository is bare.</exception>
        /// <exception cref="GitSubmoduleNotFoundException">There is no such submodule.</exception>
        /// <exception cref="GitSubmoduleExistsException">
        /// There is a repository at that path in the working directory, but it wasn't added as a submodule.
        /// </exception>
        /// <exception cref="GitSubmoduleInvalidNameException">The name isn't valid (and isn't a submodule's path).</exception>
        /// <exception cref="GitSubmoduleInvalidConfigException">The submodule's configuration has an invalid value.</exception>
        public GitSubmodule Lookup(string name)
        {
            return parentRepository.SubmoduleLookup(name);
        }

        /// <summary>
        /// Looks a submodule up by name, or by path.
        /// </summary>
        /// <returns>
        /// <see langword="false"/> when there is no such submodule, including a repository in the working directory
        /// that wasn't added as a submodule (where <see cref="Lookup"/> throws <see cref="GitSubmoduleExistsException"/>).
        /// </returns>
        /// <exception cref="GitBareRepositoryException">The repository is bare.</exception>
        /// <exception cref="GitSubmoduleInvalidNameException">The name isn't valid (and isn't a submodule's path).</exception>
        /// <exception cref="GitSubmoduleInvalidConfigException">The submodule's configuration has an invalid value.</exception>
        public bool TryLookup(string name, [NotNullWhen(true)] out GitSubmodule? submodule)
        {
            return parentRepository.SubmoduleTryLookup(name, out submodule);
        }

        /// <summary>
        /// The status of a submodule.
        /// </summary>
        /// <param name="name">The name or the path of the submodule.</param>
        /// <param name="ignore">
        /// Which changes to ignore; <see cref="GitSubmoduleIgnoreType.Unspecified"/> for the submodule's configured value.
        /// </param>
        /// <inheritdoc cref="Lookup" path="/exception"/>
        public GitSubmoduleStatus GetStatus(string name, GitSubmoduleIgnoreType ignore = GitSubmoduleIgnoreType.Unspecified)
        {
            return parentRepository.SubmoduleStatus(name, ignore);
        }

        /// <summary>
        /// Resolves a submodule URL: a relative one (<c>./</c> or <c>../</c>) is relative to the URL of the default
        /// remote, or to the working directory (a worktree's parent repository's one) without one.
        /// </summary>
        /// <exception cref="GitSubmoduleException">The URL is neither relative, absolute nor a URL.</exception>
        public string ResolveUrl(string url)
        {
            return parentRepository.SubmoduleResolveUrl(url);
        }

        /// <summary>
        /// Adds a submodule: writes its path and URL to <c>.gitmodules</c>, makes its repository (unless the path already
        /// has one) and initializes it (<see cref="GitSubmodule.Init"/>).
        /// </summary>
        /// <remarks>
        /// This is the first step of adding a submodule: then clone or fetch into its repository, and finish with
        /// <see cref="GitSubmodule.AddFinalize"/>.
        /// </remarks>
        /// <param name="url">The URL of the submodule's remote; a relative one is resolved like <see cref="ResolveUrl"/>.</param>
        /// <param name="path">The path of the submodule, relative to the working directory; it's also its name.</param>
        /// <param name="useGitLink">
        /// Whether the repository goes in <c>.git/modules/&lt;path&gt;</c>, with a gitlink in the submodule's directory
        /// (like git), instead of in <c>&lt;path&gt;/.git</c>.
        /// </param>
        /// <returns>The new submodule.</returns>
        /// <exception cref="GitSubmoduleExistsException">
        /// There is a submodule at that path already, or the index has the path (or something in it).
        /// </exception>
        /// <exception cref="GitSubmoduleException">The path isn't relative.</exception>
        /// <exception cref="GitBareRepositoryException">The repository is bare.</exception>
        public GitSubmodule AddSetup(string url, string path, bool useGitLink)
        {
            return parentRepository.SubmoduleAddSetup(url, path, useGitLink);
        }

        /// <summary>
        /// Sets <c>submodule.&lt;name&gt;.url</c> in <c>.gitmodules</c>. Loaded submodules aren't changed: look them up
        /// again, or <see cref="GitSubmodule.Reload"/> them.
        /// </summary>
        /// <exception cref="GitBareRepositoryException">The repository is bare.</exception>
        public void SetUrl(string name, string url)
        {
            parentRepository.SubmoduleSetUrl(name, url);
        }

        /// <summary>
        /// Sets <c>submodule.&lt;name&gt;.branch</c> in <c>.gitmodules</c>, or removes it for <see langword="null"/>.
        /// Loaded submodules aren't changed.
        /// </summary>
        /// <exception cref="GitBareRepositoryException">The repository is bare.</exception>
        /// <exception cref="GitConfigNotFoundException">Removing a branch that isn't set.</exception>
        public void SetBranch(string name, string? branch)
        {
            parentRepository.SubmoduleSetBranch(name, branch);
        }

        /// <summary>
        /// Sets <c>submodule.&lt;name&gt;.ignore</c> in <c>.gitmodules</c>.
        /// Loaded submodules aren't changed.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="ignore"/> is
        /// <see cref="GitSubmoduleIgnoreType.Unspecified"/>.</exception>
        /// <exception cref="GitBareRepositoryException">The repository is bare.</exception>
        public void SetIgnore(string name, GitSubmoduleIgnoreType ignore)
        {
            parentRepository.SubmoduleSetIgnore(name, ignore);
        }

        /// <summary>
        /// Sets <c>submodule.&lt;name&gt;.update</c> in <c>.gitmodules</c>.
        /// Loaded submodules aren't changed.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="update"/> is
        /// <see cref="GitSubmoduleUpdateType.Default"/>.</exception>
        /// <exception cref="GitBareRepositoryException">The repository is bare.</exception>
        public void SetUpdate(string name, GitSubmoduleUpdateType update)
        {
            parentRepository.SubmoduleSetUpdate(name, update);
        }

        /// <summary>
        /// Sets <c>submodule.&lt;name&gt;.fetchRecurseSubmodules</c> in <c>.gitmodules</c>. <see cref="GitSubmoduleRecurseType.No"/>
        /// removes the setting. Loaded submodules aren't changed.
        /// </summary>
        /// <exception cref="GitBareRepositoryException">The repository is bare.</exception>
        /// <exception cref="GitConfigNotFoundException"><see cref="GitSubmoduleRecurseType.No"/>
        /// when the setting isn't set.</exception>
        public void SetFetchRecurseSubmodules(string name, GitSubmoduleRecurseType recurse)
        {
            parentRepository.SubmoduleSetFetchRecurseSubmodules(name, recurse);
        }

        /// <summary>
        /// Loads every submodule and keeps them, so that <see cref="Lookup"/> doesn't read the configuration, the index
        /// and HEAD again for each submodule.
        /// </summary>
        /// <remarks>
        /// <para>
        /// While the cache is set, lookups return the same instances, and <see cref="GetStatus"/> doesn't refresh the
        /// commits recorded in the index and HEAD, so they may be stale.
        /// </para>
        /// <para>
        /// The cache is made of the repository's configuration, working directory, index and HEAD: whenever one of them
        /// changes, it may be out of date. Clear it with <see cref="ClearCache"/>.
        /// </para>
        /// </remarks>
        /// <exception cref="GitException">A submodule couldn't be loaded (an invalid <c>.gitmodules</c>, for example).</exception>
        public void CacheAll()
        {
            parentRepository.SubmoduleCacheAll();
        }

        /// <summary>
        /// Clears the cache made by <see cref="CacheAll"/>, if any.
        /// </summary>
        public void ClearCache()
        {
            parentRepository.SubmoduleCacheClear();
        }

        /// <inheritdoc cref="Submodules"/>
        /// <exception cref="GitBareRepositoryException">The repository is bare.</exception>
        /// <exception cref="GitException">A submodule couldn't be loaded (an invalid <c>.gitmodules</c>, for example).</exception>
        public IEnumerator<GitSubmodule> GetEnumerator()
        {
            return parentRepository.SubmoduleEnumerate().GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
    }

    /// <summary>
    /// The cache made by <see cref="SubmoduleCollection.CacheAll"/>.
    /// </summary>
    internal GitSubmoduleCache? SubmoduleCache => this._submoduleCache;

    /// <summary>
    /// Implements <see cref="SubmoduleCollection.Lookup"/>.
    /// </summary>
    internal GitSubmodule SubmoduleLookup(string name) => GitSubmodules.Lookup(this, name);

    /// <summary>
    /// Implements <see cref="SubmoduleCollection.TryLookup"/>.
    /// </summary>
    internal bool SubmoduleTryLookup(string name, [NotNullWhen(true)] out GitSubmodule? submodule)
    {
        var error = GitSubmodules.TryLookup(this, name, this._submoduleCache, out submodule);

        if (error == GitSubmoduleLookupError.InvalidSpec)
        {
            throw GitSubmodules.LookupException(error, name);
        }

        return error == GitSubmoduleLookupError.None;
    }

    /// <summary>
    /// Implements <see cref="SubmoduleCollection.GetStatus"/>.
    /// </summary>
    internal GitSubmoduleStatus SubmoduleStatus(string name, GitSubmoduleIgnoreType ignore)
        => GitSubmodules.Status(this, name, ignore);

    /// <summary>
    /// Implements <see cref="SubmoduleCollection.GetEnumerator"/>.
    /// </summary>
    internal IEnumerable<GitSubmodule> SubmoduleEnumerate() => GitSubmodules.Enumerate(this);

    /// <summary>
    /// Implements <see cref="SubmoduleCollection.CacheAll"/>.
    /// </summary>
    internal void SubmoduleCacheAll()
    {
        // Replaces the cache; a previous cache is simply dropped.
        this._submoduleCache = GitSubmoduleCache.Create(this);
    }

    /// <summary>
    /// Implements <see cref="SubmoduleCollection.ClearCache"/>.
    /// </summary>
    internal void SubmoduleCacheClear()
    {
        this._submoduleCache = null;
    }

    /// <summary>
    /// Implements <see cref="SubmoduleCollection.AddSetup"/>.
    /// </summary>
    internal GitSubmodule SubmoduleAddSetup(string url, string path, bool useGitLink)
        => GitSubmodules.AddSetup(this, url, path, useGitLink);

    /// <summary>
    /// Implements <see cref="SubmoduleCollection.SetUrl"/>.
    /// </summary>
    internal void SubmoduleSetUrl(string name, string url) => GitSubmodules.SetUrl(this, name, url);

    /// <summary>
    /// Implements <see cref="SubmoduleCollection.SetBranch"/>.
    /// </summary>
    internal void SubmoduleSetBranch(string name, string? branch) => GitSubmodules.SetBranch(this, name, branch);

    /// <summary>
    /// Implements <see cref="SubmoduleCollection.SetIgnore"/>.
    /// </summary>
    internal void SubmoduleSetIgnore(string name, GitSubmoduleIgnoreType ignore) => GitSubmodules.SetIgnore(this, name, ignore);

    /// <summary>
    /// Implements <see cref="SubmoduleCollection.SetUpdate"/>.
    /// </summary>
    internal void SubmoduleSetUpdate(string name, GitSubmoduleUpdateType update) => GitSubmodules.SetUpdate(this, name, update);

    /// <summary>
    /// Implements <see cref="SubmoduleCollection.SetFetchRecurseSubmodules"/>.
    /// </summary>
    internal void SubmoduleSetFetchRecurseSubmodules(string name, GitSubmoduleRecurseType recurse)
        => GitSubmodules.SetFetchRecurseSubmodules(this, name, recurse);

    /// <summary>
    /// Implements <see cref="SubmoduleCollection.ResolveUrl"/>.
    /// </summary>
    internal string SubmoduleResolveUrl(string url)
    {
        ArgumentNullException.ThrowIfNull(url);

        // Done on every platform, since a Windows user may have created the .gitmodules file.
        url = url.Replace('\\', '/');

        if (url.StartsWith("./") || url.StartsWith("../"))
        {
            return GitPath.ApplyRelative(this.SubmoduleUrlBase(), url);
        }

        if (url.Contains(':') || url.StartsWith('/'))
        {
            return url;
        }

        throw new GitSubmoduleException("invalid format for submodule URL");
    }

    // The base URL that relative submodule URLs are resolved against.
    private string SubmoduleUrlBase()
    {
        var remote = this.SubmoduleDefaultRemote();

        if (remote != null)
        {
            return remote.Url ?? throw new GitException($"Remote '{remote.Name}' has no URL!");
        }

        // Without a default remote, the working directory is the base.
        if (this.IsWorktree)
        {
            return GitWorktree.OpenFromRepository(this).ParentPath!;
        }

        return this.WorkingDirectory ?? throw new GitException("Cannot resolve a relative submodule URL in a bare repository without a default remote!");
    }

    // The remote of the upstream of the branch HEAD points to, or "origin"
    internal GitRemote? SubmoduleDefaultRemote()
    {
        var head = this.GetHead();

        if (head != null && head.IsBranch && this.BranchUpstreamName(head.ReferenceName) is { } upstreamName)
        {
            // An upstream that isn't a remote-tracking branch, or an ambiguous one, is an error.
            if (this.BranchRemoteName(upstreamName) is { } remoteName && this.Remotes.TryLookup(remoteName, out var remote))
            {
                return remote;
            }
        }

        return this.Remotes.TryLookup("origin", out var origin) ? origin : null;
    }
}
