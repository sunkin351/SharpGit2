using SharpGit2.Managed.Config;
using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Submodule;

// Changing submodules: the setters, init, sync, add and repository init. Cloning and updating are elsewhere.
internal static partial class GitSubmodules
{
    /// <summary>
    /// Opens <c>.gitmodules</c> for writing, creating it when it's written to.
    /// </summary>
    /// <returns><see langword="null"/> without a working directory.</returns>
    private static GitConfig? OpenGitModulesForWrite(GitRepository repository)
    {
        return repository.WorkingDirectory == null
            ? null
            : GitConfig.OpenOnDisk(repository.GetWorkingDirectoryPath(GitModulesFile));
    }

    /// <summary>
    /// Sets (or, for <see langword="null"/>, deletes) <c>submodule.&lt;name&gt;.&lt;var&gt;</c> in <c>.gitmodules</c>.
    /// </summary>
    private static void WriteVariable(GitRepository repository, string name, string variable, string? value)
    {
        using var mods = OpenGitModulesForWrite(repository)
            ?? throw new GitBareRepositoryException(
                "cannot change submodules. This operation is not allowed against bare repositories.");

        string key = $"submodule.{name}.{variable}";

        if (value != null)
        {
            mods.Set(key, value);
        }
        else if (!mods.DeleteEntry(key))
        {
            // Deleting a key that doesn't exist is an error
            throw new GitConfigNotFoundException($"could not find key '{key}' to delete");
        }
    }

    // The values of the update setting in .gitmodules
    private static string? UpdateToString(GitSubmoduleUpdateType update) => update switch
    {
        GitSubmoduleUpdateType.Checkout => "checkout",
        GitSubmoduleUpdateType.Rebase => "rebase",
        GitSubmoduleUpdateType.Merge => "merge",
        GitSubmoduleUpdateType.None => "none",
        _ => null
    };

    // The values of the ignore setting in .gitmodules
    private static string? IgnoreToString(GitSubmoduleIgnoreType ignore) => ignore switch
    {
        GitSubmoduleIgnoreType.None => "none",
        GitSubmoduleIgnoreType.Untracked => "untracked",
        GitSubmoduleIgnoreType.Dirty => "dirty",
        GitSubmoduleIgnoreType.All => "all",
        _ => null
    };

    /// <summary>Sets the branch of a submodule in <c>.gitmodules</c>.</summary>
    internal static void SetBranch(GitRepository repository, string name, string? branch)
    {
        ArgumentNullException.ThrowIfNull(name);

        WriteVariable(repository, name, "branch", branch);
    }

    /// <summary>Sets the URL of a submodule in <c>.gitmodules</c>.</summary>
    internal static void SetUrl(GitRepository repository, string name, string url)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(url);

        WriteVariable(repository, name, "url", url);
    }

    /// <summary>Sets the ignore setting of a submodule in <c>.gitmodules</c>.</summary>
    internal static void SetIgnore(GitRepository repository, string name, GitSubmoduleIgnoreType ignore)
    {
        ArgumentNullException.ThrowIfNull(name);

        string value = IgnoreToString(ignore)
            ?? throw new ArgumentOutOfRangeException(nameof(ignore), ignore, "invalid value for ignore");

        WriteVariable(repository, name, "ignore", value);
    }

    /// <summary>Sets the update setting of a submodule in <c>.gitmodules</c>.</summary>
    internal static void SetUpdate(GitRepository repository, string name, GitSubmoduleUpdateType update)
    {
        ArgumentNullException.ThrowIfNull(name);

        string value = UpdateToString(update)
            ?? throw new ArgumentOutOfRangeException(nameof(update), update, "invalid value for update");

        WriteVariable(repository, name, "update", value);
    }

    /// <summary>
    /// Sets the fetch-recurse setting of a submodule in <c>.gitmodules</c>. <see cref="GitSubmoduleRecurseType.No"/> has
    /// no value of its own, so it's written by deleting the setting.
    /// </summary>
    internal static void SetFetchRecurseSubmodules(GitRepository repository, string name, GitSubmoduleRecurseType recurse)
    {
        ArgumentNullException.ThrowIfNull(name);

        string? value = recurse switch
        {
            GitSubmoduleRecurseType.OnDemand => "on-demand",
            GitSubmoduleRecurseType.Yes => "true",
            GitSubmoduleRecurseType.No => null,
            _ => throw new ArgumentOutOfRangeException(nameof(recurse), recurse, "invalid value for fetchRecurseSubmodules")
        };

        WriteVariable(repository, name, "fetchRecurseSubmodules", value);
    }

    /// <summary>
    /// Copies the URL (resolved) and the update setting (unless it's the default) to the repository's configuration.
    /// </summary>
    internal static void Init(GitSubmodule submodule, bool overwrite)
    {
        if (submodule.url == null)
        {
            throw new GitSubmoduleException($"no URL configured for submodule '{submodule.name}'");
        }

        var repository = submodule.Repository;
        var config = repository.Config;

        // write "submodule.NAME.url"
        string effectiveUrl = repository.SubmoduleResolveUrl(submodule.url);
        config.UpdateEntry($"submodule.{submodule.name}.url", effectiveUrl, overwrite, false);

        // write "submodule.NAME.update" if not default
        string? update = submodule.update == GitSubmoduleUpdateType.Checkout ? null : UpdateToString(submodule.update);
        config.UpdateEntry($"submodule.{submodule.name}.update", update, overwrite, false);
    }

    /// <summary>
    /// Copies the URL (resolved) to the repository's configuration if it's already there, and to the URL of the remote of
    /// the submodule's repository (if it's checked out).
    /// </summary>
    internal static void Sync(GitSubmodule submodule)
    {
        if (submodule.url == null)
        {
            throw new GitSubmoduleException($"no URL configured for submodule '{submodule.name}'");
        }

        var repository = submodule.Repository;

        // Copy the URL to the configuration only when that entry already exists
        string url = repository.SubmoduleResolveUrl(submodule.url);
        repository.Config.UpdateEntry($"submodule.{submodule.name}.url", url, true, true);

        if ((submodule.flags & (uint)GitSubmoduleStatus.InWorkDir) == 0)
        {
            return;
        }

        // If the submodule is checked out, update the URL of its remote
        using var subRepository = Open(submodule, bare: false);

        string key = TryLookupHeadRemoteName(subRepository) is { } remoteName
            ? $"remote.{remoteName}.url"
            : "remote.origin.url";

        subRepository.Config.UpdateEntry(key, url, true, false);
    }

    /// <summary>
    /// The remote of the upstream of the branch HEAD points to, or <see langword="null"/> when there is none or the lookup
    /// fails (the caller falls back to "origin").
    /// </summary>
    private static string? TryLookupHeadRemoteName(GitRepository repository)
    {
        try
        {
            // lookup and dereference HEAD; if it doesn't refer to a branch, there is no remote
            if (repository.GetHead() is not { IsBranch: true } head)
            {
                return null;
            }

            // lookup remote tracking branch of HEAD, then the remote of the remote tracking branch
            return repository.BranchUpstreamName(head.ReferenceName) is { } upstreamName
                ? repository.BranchRemoteName(upstreamName)
                : null;
        }
        catch (Exception e) when (e is GitException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Makes the repository of a submodule at <paramref name="path"/>, in <c>.git/modules/&lt;path&gt;</c> with a gitlink
    /// (the newer layout), or in <c>&lt;path&gt;/.git</c>.
    /// </summary>
    private static GitRepository RepositoryInit(GitRepository parent, string path, string url, bool useGitLink)
    {
        string workDir = parent.GetWorkingDirectoryPath(path);

        var options = new GitRepositoryInitOptions
        {
            Flags = GitRepositoryInitFlags.MakePath | GitRepositoryInitFlags.NoReinit,
            OriginUrl = url
        };

        // With a gitlink, the repository goes in <repo-dir>/modules/<path>/, and the submodule's directory holds a gitlink to
        // it. Otherwise the repository goes directly into <path>/.git
        if (useGitLink)
        {
            string repoDir = GitPath.PosixJoin(parent.GetItemPath(GitRepositoryItemType.Modules), path);

            options.WorkingDirectoryPath = workDir;
            options.Flags |= GitRepositoryInitFlags.RelativeGitlink;

            return GitRepository.InitRepository(repoDir, in options);
        }

        return GitRepository.InitRepository(workDir, in options);
    }

    /// <summary>
    /// Makes the submodule's repository, with the URL from the repository's configuration (<see cref="Init"/>) as its
    /// origin.
    /// </summary>
    internal static GitRepository RepositoryInit(GitSubmodule submodule, bool useGitLink)
    {
        var repository = submodule.Repository;

        // Look up the URL configured for the submodule
        string key = $"submodule.{submodule.name}.url";
        string configuredUrl = repository.Config.CreateSnapshot().GetString(key)
            ?? throw new GitConfigNotFoundException($"config value '{key}' was not found");

        return RepositoryInit(repository, submodule.path, configuredUrl, useGitLink);
    }

    /// <summary>
    /// Throws when the index has the path, or something under it.
    /// </summary>
    private static void ThrowIfPathOccupied(GitRepository repository, string path)
    {
        var index = repository.Index;

        if (index.TryFind(path, out _))
        {
            throw new GitSubmoduleExistsException($"File '{path}' already exists in the index");
        }

        if (index.TryFindPrefix(path.EndsWith('/') ? path : path + "/", out _))
        {
            throw new GitSubmoduleExistsException($"Directory '{path}' already exists in the index");
        }
    }

    /// <summary>
    /// Adds the submodule to <c>.gitmodules</c>, makes its repository (unless there's one already) and initializes it
    /// (<see cref="Init"/>).
    /// </summary>
    internal static GitSubmodule AddSetup(GitRepository repository, string url, string path, bool useGitLink)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(path);

        // Look up whether this submodule already has an entry; a failed lookup is treated as no entry
        bool exists;

        try
        {
            exists = TryLookup(repository, path, repository.SubmoduleCache, out _) == GitSubmoduleLookupError.None;
        }
        catch (Exception e) when (e is GitException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            exists = false;
        }

        if (exists)
        {
            throw new GitSubmoduleExistsException($"attempt to add submodule '{path}' that already exists");
        }

        // validate and normalize path
        if (repository.WorkingDirectory is { } workDir && path.StartsWith(workDir, StringComparison.Ordinal))
        {
            path = path[workDir.Length..];
        }

        if (GitPath.RootOffset(path) >= 0)
        {
            throw new GitSubmoduleException("submodule path must be a relative path");
        }

        ThrowIfPathOccupied(repository, path);

        // update .gitmodules
        using (var mods = OpenGitModulesForWrite(repository)
            ?? throw new GitBareRepositoryException("adding submodules to a bare repository is not supported"))
        {
            mods.Set($"submodule.{path}.path", path);
            mods.Set($"submodule.{path}.url", url);
        }

        // Make the submodule's repository, with an origin remote, unless it exists already. An existing repository is used as
        // it is.
        string fullPath = repository.GetWorkingDirectoryPath(path);

        if (!(Path.Exists(fullPath) && Path.Exists(Path.Combine(fullPath, Constants.DotGit))))
        {
            // resolve the actual URL to use
            string realUrl = repository.SubmoduleResolveUrl(url);

            RepositoryInit(repository, path, realUrl, useGitLink).Dispose();
        }

        var submodule = Lookup(repository, path);

        Init(submodule, false);

        return submodule;
    }

    /// <summary>
    /// Finishes adding a submodule: adds <c>.gitmodules</c> and the submodule to the index, and writes it.
    /// </summary>
    internal static void AddFinalize(GitSubmodule submodule)
    {
        submodule.Repository.Index.AddByPath(GitModulesFile);

        AddToIndex(submodule, writeIndex: true);
    }
}
