using System.Diagnostics.CodeAnalysis;

using SharpGit2.Managed.Config;
using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Submodule;

/// <summary>
/// Why <see cref="GitSubmodules.TryLookup"/> found no submodule.
/// </summary>
internal enum GitSubmoduleLookupError
{
    None = 0,

    /// <summary>No such submodule.</summary>
    NotFound,

    /// <summary>A repository in the working directory that wasn't added.</summary>
    Exists,

    /// <summary>The name isn't valid (and isn't the path of a submodule).</summary>
    InvalidSpec
}

/// <summary>
/// Loading, lookup, enumeration and status of submodules.
/// </summary>
internal static partial class GitSubmodules
{
    internal const string GitModulesFile = ".gitmodules";

    // Messages for the not-found cases of Lookup
    private static string LookupErrorMessage(GitSubmoduleLookupError error, string name) => error switch
    {
        GitSubmoduleLookupError.NotFound => $"no submodule named '{name}'",
        GitSubmoduleLookupError.Exists => $"submodule '{name}' has not been added yet",
        _ => $"invalid submodule name: '{name}'"
    };

    /// <summary>
    /// Looks up a submodule, throwing the matching exception when it can't be found.
    /// </summary>
    /// <exception cref="GitSubmoduleNotFoundException">No such submodule.</exception>
    /// <exception cref="GitSubmoduleExistsException">A repository in the working directory that wasn't added.</exception>
    /// <exception cref="GitSubmoduleInvalidNameException">The name isn't valid.</exception>
    internal static GitSubmodule Lookup(GitRepository repository, string name)
    {
        var error = TryLookup(repository, name, repository.SubmoduleCache, out var submodule);

        return error == GitSubmoduleLookupError.None ? submodule! : throw LookupException(error, name);
    }

    /// <summary>
    /// The exception of a failed lookup (<see cref="TryLookup"/>), with its message.
    /// </summary>
    internal static GitSubmoduleException LookupException(GitSubmoduleLookupError error, string name) => error switch
    {
        GitSubmoduleLookupError.NotFound => new GitSubmoduleNotFoundException(LookupErrorMessage(error, name)),
        GitSubmoduleLookupError.Exists => new GitSubmoduleExistsException(LookupErrorMessage(error, name)),
        _ => new GitSubmoduleInvalidNameException(LookupErrorMessage(error, name))
    };

    /// <summary>
    /// Looks up a submodule using the cache. The "not found" outcomes are returned, other errors are thrown.
    /// </summary>
    /// <param name="name">The name or the path of the submodule; a trailing slash is allowed.</param>
    /// <param name="repository">The superproject.</param>
    /// <param name="cache">The submodule cache, or <see langword="null"/> to look up without one.</param>
    /// <param name="submodule">The submodule, when found.</param>
    internal static GitSubmoduleLookupError TryLookup(
        GitRepository repository,
        string name,
        GitSubmoduleCache? cache,
        out GitSubmodule? submodule)
    {
        ArgumentNullException.ThrowIfNull(name);

        submodule = null;

        if (repository.IsBare)
        {
            throw new GitBareRepositoryException("cannot get submodules without a working tree");
        }

        if (cache != null && cache.TryGet(name, out submodule))
        {
            return GitSubmoduleLookupError.None;
        }

        var sm = new GitSubmodule(repository, name);

        // Reload only when the name is valid. For a path, the names are looked up first, then the submodule is reloaded.
        bool validName = NameIsValid(repository, name);
        bool notFound = !validName;

        if (validName)
        {
            Reload(sm);
        }

        var location = Location(sm);

        // Not configured, or the lookup is by path. Location only uses the In* flags and must match exactly:
        // no flags at all, or a directory in the working directory that is in none of HEAD, the index or the configuration.
        if (location is 0 or GitSubmoduleStatus.InWorkDir)
        {
            string path = name.TrimEnd('/');
            string? foundName = null;

            using (var mods = OpenGitModules(repository))
            {
                if (mods != null)
                {
                    // The last "submodule.<name>.path" with this value wins
                    foreach (var entry in mods.EnumerateRegex(PathKeyPattern))
                    {
                        if (entry.Value == path)
                        {
                            foundName = SubmoduleNameFromKey(entry.Name);
                        }
                    }

                    notFound = false;
                }
            }

            // Without a .gitmodules, a name that isn't valid is reported as not found, and the working directory isn't checked
            // for a repository
            if (notFound)
            {
                return GitSubmoduleLookupError.NotFound;
            }

            if (foundName != null)
            {
                sm.name = foundName;
                sm.path = path;

                // Reload the submodule under the name found for its path
                Reload(sm);
            }
        }

        location = Location(sm);

        // If it's still not found, check the working directory for an exact match, as above
        if (location is 0 or GitSubmoduleStatus.InWorkDir)
        {
            var error = validName ? GitSubmoduleLookupError.NotFound : GitSubmoduleLookupError.InvalidSpec;

            // Even when it isn't configured, check whether there's a repository at the path
            if (repository.WorkingDirectory is { } workDir)
            {
                string repoPath = GitPath.PosixJoin(GitPath.PosixJoin(workDir, name), Constants.DotGit);

                GitPath.ValidatePathLength(repository, repoPath);

                if (Path.Exists(repoPath))
                {
                    error = GitSubmoduleLookupError.Exists;
                }
            }

            return error;
        }

        submodule = sm;
        return GitSubmoduleLookupError.None;
    }

    private const string PathKeyPattern = @"^submodule\..*\.path$";

    // The <name> of "submodule.<name>.<variable>": between the first and the last dot
    private static string SubmoduleNameFromKey(string key)
    {
        int firstDot = key.IndexOf('.');
        int lastDot = key.LastIndexOf('.');

        return key.Substring(firstDot + 1, lastDot - firstDot - 1);
    }

    /// <summary>
    /// Whether a name is valid: it can be used as a directory in <c>.git/modules</c> without escaping it.
    /// </summary>
    internal static bool NameIsValid(GitRepository repository, string name)
    {
        return GitPath.PathStringIsValid(repository, name.Replace('\\', '/'), default, GitPath.DefaultValidation);
    }

    /// <summary>
    /// Whether a path is valid: like a name, but empty components are allowed.
    /// </summary>
    private static bool PathIsValid(GitRepository repository, string path)
    {
        var flags = GitPath.DefaultValidation & ~GitPath.ValidationFlags.RejectEmptyComponent;

        return GitPath.PathStringIsValid(repository, path.Replace('\\', '/'), default, flags);
    }

    /// <summary>
    /// Loads the names of the submodules by path, from <c>submodule.*.path</c>.
    /// </summary>
    private static Dictionary<string, string> LoadSubmoduleNames(GitRepository repository, GitConfig config)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var entry in config.EnumerateRegex(PathKeyPattern))
        {
            string value = entry.Value ?? "";

            if (names.ContainsKey(value))
            {
                throw new GitSubmoduleException($"duplicated submodule path '{value}'");
            }

            string name = SubmoduleNameFromKey(entry.Name);

            if (!NameIsValid(repository, name) || !PathIsValid(repository, value))
            {
                continue;
            }

            names.Add(value, name);
        }

        return names;
    }

    /// <summary>
    /// Gets the submodule with the name from the cache, or creates it and adds it to the cache.
    /// </summary>
    private static GitSubmodule GetOrCreate(GitRepository repository, GitSubmoduleCache cache, string name)
    {
        if (!cache.TryGet(name, out var submodule))
        {
            submodule = new GitSubmodule(repository, name);
            cache.Put(submodule.name, submodule);
        }

        return submodule;
    }

    /// <summary>
    /// Adds the commits of the index's gitlinks to the submodules, creating the ones that aren't in the cache yet.
    /// </summary>
    private static void FromIndex(GitRepository repository, GitSubmoduleCache cache, GitIndex index, GitConfig config)
    {
        var names = LoadSubmoduleNames(repository, config);

        foreach (var entry in GitIterator.ForIndex(repository, index, default).Enumerate())
        {
            if (cache.TryGet(entry.Path, out var submodule))
            {
                if (GitIndexEntry.IsGitLinkMode(entry.Mode))
                {
                    UpdateFromIndexEntry(submodule, in entry);
                }
                else
                {
                    submodule.flags |= GitSubmodule.IndexNotSubmodule;
                }
            }
            else if (GitIndexEntry.IsGitLinkMode(entry.Mode))
            {
                string name = names.GetValueOrDefault(entry.Path, entry.Path);

                UpdateFromIndexEntry(GetOrCreate(repository, cache, name), in entry);
            }
        }
    }

    /// <summary>
    /// Adds the commits of HEAD's gitlinks to the submodules, creating the ones that aren't in the cache yet.
    /// </summary>
    private static void FromHead(GitRepository repository, GitSubmoduleCache cache, GitTree head, GitConfig config)
    {
        var names = LoadSubmoduleNames(repository, config);

        foreach (var entry in GitIterator.ForTree(head, default).Enumerate())
        {
            if (cache.TryGet(entry.Path, out var submodule))
            {
                if (GitIndexEntry.IsGitLinkMode(entry.Mode))
                {
                    UpdateFromHeadData(submodule, entry.Mode, in entry.Id);
                }
                else
                {
                    submodule.flags |= GitSubmodule.HeadNotSubmodule;
                }
            }
            else if (GitIndexEntry.IsGitLinkMode(entry.Mode))
            {
                string name = names.GetValueOrDefault(entry.Path, entry.Path);

                UpdateFromHeadData(GetOrCreate(repository, cache, name), entry.Mode, in entry.Id);
            }
        }
    }

    /// <summary>
    /// Loads every submodule into <paramref name="cache"/>, from <c>.gitmodules</c>, the index, HEAD and the working
    /// directory.
    /// </summary>
    internal static void Map(GitSubmoduleCache cache, GitRepository repository)
    {
        // Read the index and HEAD, which may be missing: failures are ignored
        GitIndex? index = null;
        GitTree? head = null;

        try
        {
            index = repository.GetIndexIfAvailable();
        }
        catch (GitException)
        {
        }

        try
        {
            head = repository.GetHeadTree();
        }
        catch (GitException)
        {
        }

        bool hasWorkDir = repository.WorkingDirectory != null;

        if (!hasWorkDir)
        {
            return;
        }

        // add submodule information from .gitmodules
        using var mods = GitModulesSnapshot(repository);

        if (mods == null)
        {
            return;
        }

        // Add the submodules configured in .gitmodules
        foreach (var entry in mods)
        {
            LoadEach(repository, cache, mods, entry);
        }

        // add back submodule information from index
        if (index != null)
        {
            FromIndex(repository, cache, index, mods);
        }

        // add submodule information from HEAD
        if (head != null)
        {
            FromHead(repository, cache, head, mods);
        }

        // Scan the working directories of the submodules, shallowly
        foreach (var submodule in cache.Values)
        {
            LoadFromWorkDirLite(submodule);
        }
    }

    /// <summary>
    /// Adds the submodule that a <c>.gitmodules</c> entry configures, unless the cache has it already.
    /// </summary>
    private static void LoadEach(GitRepository repository, GitSubmoduleCache cache, GitConfig mods, GitConfigEntry entry)
    {
        const string Prefix = "submodule.";

        if (!entry.Name.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return;
        }

        int propertyDot = entry.Name.LastIndexOf('.');

        // No property, or an empty name
        if (propertyDot <= Prefix.Length)
        {
            return;
        }

        string name = entry.Name[Prefix.Length..propertyDot];

        // An invalid name is skipped
        if (!NameIsValid(repository, name))
        {
            return;
        }

        // Create and load a submodule the first time its name is seen. A name that's already in the cache was loaded
        // before, so it's skipped.
        if (cache.Contains(name))
        {
            return;
        }

        var submodule = new GitSubmodule(repository, name);

        ReadConfig(submodule, mods);

        // A submodule with an invalid path is skipped
        if (!PathIsValid(repository, submodule.path))
        {
            return;
        }

        cache.Put(submodule.name, submodule);
    }

    /// <summary>
    /// Every submodule, sorted by name.
    /// </summary>
    internal static List<GitSubmodule> Enumerate(GitRepository repository)
    {
        if (repository.IsBare)
        {
            throw new GitBareRepositoryException("cannot get submodules without a working tree");
        }

        var cache = new GitSubmoduleCache();

        Map(cache, repository);

        var snapshot = new List<GitSubmodule>(cache.Values);

        snapshot.Sort(static (a, b) => string.CompareOrdinal(a.name, b.name));

        return snapshot;
    }

    /// <summary>
    /// Opens the submodule's repository, and updates its working directory flags and id.
    /// </summary>
    internal static GitRepository Open(GitSubmodule submodule, bool bare)
    {
        var parent = submodule.Repository;

        string workDir = parent.WorkingDirectory ?? throw new GitBareRepositoryException(
            "cannot open submodule repository. This operation is not allowed against bare repositories.");

        string path = GitPath.PosixJoin(GitPath.PosixJoin(workDir, submodule.path), Constants.DotGit);

        submodule.flags &= ~((uint)GitSubmoduleStatus.InWorkDir | GitSubmodule.WorkDirIdValid | GitSubmodule.WorkDirScanned);

        var flags = GitRepositoryOpenFlags.NoSearch | (bare ? GitRepositoryOpenFlags.Bare : 0);

        GitRepository subRepository;

        try
        {
            subRepository = GitRepository.Open(path, flags, workDir);
        }
        catch (Exception e) when (e is GitException or IOException or UnauthorizedAccessException)
        {
            if (Path.Exists(path))
            {
                submodule.flags |= GitSubmodule.WorkDirScanned | (uint)GitSubmoduleStatus.InWorkDir;
            }
            else if (Directory.Exists(GitPath.PosixJoin(workDir, submodule.path)))
            {
                // remove "/.git"
                submodule.flags |= GitSubmodule.WorkDirScanned;
            }

            throw;
        }

        // The submodule opened, so it's in the working directory; read the id of its HEAD
        submodule.flags |= (uint)GitSubmoduleStatus.InWorkDir | GitSubmodule.WorkDirScanned;

        try
        {
            if (subRepository.References.TryNameToId(Constants.GitHeadFile, out var headId))
            {
                submodule.workDirId = headId;
                submodule.flags |= GitSubmodule.WorkDirIdValid;
            }
        }
        catch (GitException)
        {
        }

        return subRepository;
    }

    /// <summary>
    /// Opens the submodule's repository like <see cref="Open"/>, but returns null instead of throwing on failure.
    /// </summary>
    private static GitRepository? TryOpen(GitSubmodule submodule, bool bare)
    {
        try
        {
            return Open(submodule, bare);
        }
        catch (Exception e) when (e is GitException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Loads the commit checked out in the submodule's working directory, unless it's already known.
    /// </summary>
    internal static GitObjectID? WorkDirId(GitSubmodule submodule)
    {
        // Load it unless a valid id is already known
        if ((submodule.flags & GitSubmodule.WorkDirIdValid) == 0)
        {
            // Opening the submodule reads the id of its HEAD, if possible
            TryOpen(submodule, bare: true)?.Dispose();
        }

        return (submodule.flags & GitSubmodule.WorkDirIdValid) != 0 ? submodule.workDirId : null;
    }

    /// <summary>
    /// Records the index entry of a submodule: its commit, or that the path isn't a submodule when the entry isn't a
    /// gitlink.
    /// </summary>
    private static void UpdateFromIndexEntry(GitSubmodule submodule, in GitIndexEntry entry)
    {
        bool alreadyFound = (submodule.flags & (uint)GitSubmoduleStatus.InIndex) != 0;

        if (!GitIndexEntry.IsGitLinkMode(entry.Mode))
        {
            if (!alreadyFound)
            {
                submodule.flags |= GitSubmodule.IndexNotSubmodule;
            }
        }
        else
        {
            if (alreadyFound)
            {
                submodule.flags |= GitSubmodule.IndexMultipleEntries;
            }
            else
            {
                submodule.indexId = entry.Id;
            }

            submodule.flags |= (uint)GitSubmoduleStatus.InIndex | GitSubmodule.IndexIdValid;
        }
    }

    /// <summary>
    /// Refreshes the submodule's index entry from the index.
    /// </summary>
    private static void UpdateIndex(GitSubmodule submodule)
    {
        var index = submodule.Repository.GetIndexIfAvailable()
            ?? throw new GitIndexException("the repository has no index");

        submodule.flags &= ~((uint)GitSubmoduleStatus.InIndex | GitSubmodule.IndexIdValid);

        if (index.TryGetByPath(submodule.path, 0, out var entry))
        {
            UpdateFromIndexEntry(submodule, in entry);
        }
    }

    /// <summary>
    /// Records the HEAD entry of a submodule: its commit, or that the path isn't a submodule when the entry isn't a
    /// gitlink.
    /// </summary>
    private static void UpdateFromHeadData(GitSubmodule submodule, uint mode, in GitObjectID id)
    {
        if (!GitIndexEntry.IsGitLinkMode(mode))
        {
            submodule.flags |= GitSubmodule.HeadNotSubmodule;
        }
        else
        {
            submodule.headId = id;
            submodule.flags |= (uint)GitSubmoduleStatus.InHead | GitSubmodule.HeadIdValid;
        }
    }

    /// <summary>
    /// Refreshes the submodule's HEAD entry from the superproject's HEAD tree.
    /// </summary>
    private static void UpdateHead(GitSubmodule submodule)
    {
        submodule.flags &= ~((uint)GitSubmoduleStatus.InHead | GitSubmodule.HeadIdValid);

        // If the path can't be found in HEAD's tree, there is nothing to record
        GitTreeEntry? entry;

        try
        {
            if (!submodule.Repository.GetHeadTree().TryGetEntryByPath(submodule.path, out entry))
            {
                return;
            }
        }
        catch (GitException)
        {
            return;
        }

        UpdateFromHeadData(submodule, (uint)entry.FileModeRaw, in entry.Oid);
    }

    /// <summary>
    /// Reads the submodule's configuration, and its state, again.
    /// </summary>
    internal static void Reload(GitSubmodule submodule)
    {
        var repository = submodule.Repository;

        if (!NameIsValid(repository, submodule.name))
        {
            // A warning would be right here, but the library has no API to report one
            throw new GitSubmoduleInvalidConfigException($"invalid value for submodule name: '{submodule.name}'");
        }

        if (repository.IsBare)
        {
            return;
        }

        // refresh config data
        using (var mods = GitModulesSnapshot(repository))
        {
            if (mods != null)
            {
                ReadConfig(submodule, mods);
            }
        }

        // refresh wd data
        submodule.flags &= ~((uint)GitSubmoduleStatus.InWorkDir | GitSubmodule.WorkDirIdValid
                             | (uint)GitSubmoduleStatus.WorkDirFlags);

        LoadFromWorkDirLite(submodule);
        UpdateIndex(submodule);
        UpdateHead(submodule);

        if (!PathIsValid(repository, submodule.path))
        {
            // A warning would be right here, but the library has no API to report one
            throw new GitSubmoduleInvalidConfigException($"invalid value for submodule 'path' property: '{submodule.path}'");
        }
    }

    /// <summary>
    /// The status of the submodule, and its ids (zero when missing).
    /// </summary>
    internal static GitSubmoduleStatus Status(
        GitSubmodule submodule,
        GitSubmoduleIgnoreType ignore,
        out GitObjectID headId,
        out GitObjectID indexId,
        out GitObjectID workDirId)
    {
        var status = Status(submodule, ignore);
        var zero = new GitObjectID(submodule.Repository.ObjectIdType);

        headId = (submodule.flags & GitSubmodule.HeadIdValid) != 0 ? submodule.headId : zero;
        indexId = (submodule.flags & GitSubmodule.IndexIdValid) != 0 ? submodule.indexId : zero;
        workDirId = (submodule.flags & GitSubmodule.WorkDirIdValid) != 0 ? submodule.workDirId : zero;

        return status;
    }

    /// <summary>
    /// The status of the submodule, without its ids.
    /// </summary>
    internal static GitSubmoduleStatus Status(GitSubmodule submodule, GitSubmoduleIgnoreType ignore)
    {
        if (ignore == GitSubmoduleIgnoreType.Unspecified)
        {
            ignore = submodule.ignore;
        }

        // only return location info if ignore == all
        if (ignore == GitSubmoduleIgnoreType.All)
        {
            return (GitSubmoduleStatus)submodule.flags & GitSubmoduleStatus.InFlags;
        }

        // Refreshing the index and HEAD is skipped when a submodule cache is in use: reading the HEAD tree is expensive, and
        // that would undo much of the benefit of caching.
        if (submodule.Repository.SubmoduleCache == null)
        {
            // refresh the index OID
            UpdateIndex(submodule);

            // refresh the HEAD OID
            UpdateHead(submodule);
        }

        GitRepository? subRepository;

        // With ignore Dirty, the working directory's files aren't examined; the repository is only opened bare
        if (ignore == GitSubmoduleIgnoreType.Dirty)
        {
            // Opening the repository bare loads the working directory id
            TryOpen(submodule, bare: true)?.Dispose();
            subRepository = null;
        }
        else
        {
            subRepository = TryOpen(submodule, bare: false);
        }

        using (subRepository)
        {
            var status = (GitSubmoduleStatus)GitSubmodule.ClearInternal(submodule.flags);

            GetIndexStatus(ref status, submodule);
            GetWorkDirStatus(ref status, submodule, subRepository, ignore);

            return status;
        }
    }

    /// <summary>
    /// The status of the named submodule.
    /// </summary>
    internal static GitSubmoduleStatus Status(GitRepository repository, string name, GitSubmoduleIgnoreType ignore)
    {
        ArgumentNullException.ThrowIfNull(name);

        return Status(Lookup(repository, name), ignore);
    }

    /// <summary>
    /// Where the submodule was found: the <c>In*</c> flags, without looking at the working directory or refreshing
    /// anything.
    /// </summary>
    internal static GitSubmoduleStatus Location(GitSubmodule submodule)
    {
        return Status(submodule, GitSubmoduleIgnoreType.All);
    }

    /// <summary>
    /// Adds the commit checked out in the submodule to the superproject's index, with the commit's time as the entry's
    /// times.
    /// </summary>
    internal static void AddToIndex(GitSubmodule submodule, bool writeIndex)
    {
        var repository = submodule.Repository;

        // Clear the working directory id, so that opening the submodule loads it again
        submodule.flags &= ~GitSubmodule.WorkDirIdValid;

        var index = repository.GetIndexIfAvailable() ?? throw new GitIndexException("the repository has no index");
        string path = repository.GetWorkingDirectoryPath(submodule.path);

        using var subRepository = Open(submodule, bare: false);

        // read stat information for submodule working directory
        if (!FileSystemHelpers.p_stat(path, out var stat))
        {
            throw new GitSubmoduleException("cannot add submodule without working directory");
        }

        var entry = new GitIndexEntry { Path = submodule.path };
        GitIndex.InitFromStat(ref entry, in stat, !index.DistrustFileMode);

        // Opening the submodule has set the working directory id, if possible
        if ((submodule.flags & GitSubmodule.WorkDirIdValid) == 0)
        {
            throw new GitSubmoduleException("cannot add submodule without HEAD to index");
        }

        entry.Id = submodule.workDirId;

        var head = subRepository.Objects.LookupCommit(in submodule.workDirId);
        int time = (int)head.CommitTime.ToUnixTimeSeconds();

        entry.ChangeTime = new GitIndexTime(time, 0);
        entry.ModifiedTime = new GitIndexTime(time, 0);

        // add it
        index.Add(in entry);

        // Adding resolves a conflict, so the conflict entries move to the resolve-undo data (REUC)
        index.ConflictToReuc(entry.Path);

        // write it, if requested
        if (writeIndex)
        {
            index.Write();

            submodule.indexId = submodule.workDirId;
        }
    }

    /// <summary>
    /// Parses an <c>ignore</c> setting value.
    /// </summary>
    /// <exception cref="GitSubmoduleInvalidConfigException">The value isn't valid.</exception>
    internal static GitSubmoduleIgnoreType ParseIgnore(string? value)
    {
        return TryParseIgnore(value, out var ignore)
            ? ignore
            : throw new GitSubmoduleInvalidConfigException(ConfigErrorMessage("ignore", value));
    }

    /// <summary>
    /// Parses an <c>ignore</c> setting value without throwing: an invalid value gives
    /// <see cref="GitSubmoduleIgnoreType.None"/>.
    /// </summary>
    internal static bool TryParseIgnore(string? value, out GitSubmoduleIgnoreType ignore)
    {
        // _sm_ignore_map
        switch (value?.ToLowerInvariant())
        {
            case "none":
                ignore = GitSubmoduleIgnoreType.None;
                return true;
            case "untracked":
                ignore = GitSubmoduleIgnoreType.Untracked;
                return true;
            case "dirty":
                ignore = GitSubmoduleIgnoreType.Dirty;
                return true;
            case "all":
                ignore = GitSubmoduleIgnoreType.All;
                return true;
        }

        if (GitConfig.TryParseBoolean(value, out bool boolean))
        {
            ignore = boolean ? GitSubmoduleIgnoreType.All : GitSubmoduleIgnoreType.None;
            return true;
        }

        ignore = GitSubmoduleIgnoreType.None;
        return false;
    }

    /// <summary>
    /// Parses an <c>update</c> setting value.
    /// </summary>
    /// <exception cref="GitSubmoduleInvalidConfigException">The value isn't valid.</exception>
    internal static GitSubmoduleUpdateType ParseUpdate(string? value)
    {
        // _sm_update_map
        switch (value?.ToLowerInvariant())
        {
            case "checkout":
                return GitSubmoduleUpdateType.Checkout;
            case "rebase":
                return GitSubmoduleUpdateType.Rebase;
            case "merge":
                return GitSubmoduleUpdateType.Merge;
            case "none":
                return GitSubmoduleUpdateType.None;
        }

        if (GitConfig.TryParseBoolean(value, out bool boolean))
        {
            return boolean ? GitSubmoduleUpdateType.Checkout : GitSubmoduleUpdateType.None;
        }

        throw new GitSubmoduleInvalidConfigException(ConfigErrorMessage("update", value));
    }

    /// <summary>
    /// Parses a <c>fetchRecurseSubmodules</c> setting value.
    /// </summary>
    /// <exception cref="GitSubmoduleInvalidConfigException">The value isn't valid.</exception>
    private static GitSubmoduleRecurseType ParseRecurse(string? value)
    {
        // _sm_recurse_map
        if (string.Equals(value, "on-demand", StringComparison.OrdinalIgnoreCase))
        {
            return GitSubmoduleRecurseType.OnDemand;
        }

        if (GitConfig.TryParseBoolean(value, out bool boolean))
        {
            return boolean ? GitSubmoduleRecurseType.Yes : GitSubmoduleRecurseType.No;
        }

        throw new GitSubmoduleInvalidConfigException(ConfigErrorMessage("recurse", value));
    }

    // The message for an invalid setting value
    private static string ConfigErrorMessage(string property, string? value)
        => $"invalid value for submodule '{property}' property: '{value}'";

    // Whether a value starts with a dash, like a command-line option
    private static bool LooksLikeCommandLineOption(string? value) => value is ['-', ..];

    /// <summary>
    /// Reads the submodule's settings from its entries in <c>.gitmodules</c>.
    /// </summary>
    private static void ReadConfig(GitSubmodule submodule, GitConfig config)
    {
        bool inConfig = false;

        // TODO: Check path in the index. An entry there that is not a gitlink should be dropped, which is also
        // what git does.

        if (GetValue(config, submodule.name, "path") is { } path)
        {
            inConfig = true;

            // A warning would be right here, but the library has no API to report one
            if (!LooksLikeCommandLineOption(path))
            {
                // TODO: on a case-insensitive filesystem, this comparison should ignore case
                if (!string.Equals(submodule.name, path, StringComparison.Ordinal))
                {
                    submodule.path = path;
                }
            }
        }

        if (GetValue(config, submodule.name, "url") is { } url)
        {
            // A warning would be right here, but the library has no API to report one
            if (!LooksLikeCommandLineOption(url))
            {
                inConfig = true;
                submodule.url = url;
            }
        }

        if (GetValue(config, submodule.name, "branch") is { } branch)
        {
            inConfig = true;
            submodule.branch = branch;
        }

        if (GetValue(config, submodule.name, "update") is { } update)
        {
            inConfig = true;
            submodule.update = ParseUpdate(update);
            submodule.updateDefault = submodule.update;
        }

        if (GetValue(config, submodule.name, "fetchRecurseSubmodules") is { } fetchRecurse)
        {
            inConfig = true;
            submodule.fetchRecurse = ParseRecurse(fetchRecurse);
            submodule.fetchRecurseDefault = submodule.fetchRecurse;
        }

        if (GetValue(config, submodule.name, "ignore") is { } ignore)
        {
            inConfig = true;
            submodule.ignore = ParseIgnore(ignore);
            submodule.ignoreDefault = submodule.ignore;
        }

        if (inConfig)
        {
            submodule.flags |= (uint)GitSubmoduleStatus.InConfig;
        }

        // Reads a value of the submodule's settings
        static string? GetValue(GitConfig config, string name, string field)
            => config.GetString($"submodule.{name}.{field}");
    }

    /// <summary>
    /// Sets the working directory flags from the submodule's directory, without opening its repository.
    /// </summary>
    private static void LoadFromWorkDirLite(GitSubmodule submodule)
    {
        string path = submodule.Repository.GetWorkingDirectoryPath(submodule.path);

        if (Directory.Exists(path))
        {
            submodule.flags |= GitSubmodule.WorkDirScanned;
        }

        if (Path.Exists(GitPath.PosixJoin(path, Constants.DotGit)))
        {
            submodule.flags |= (uint)GitSubmoduleStatus.InWorkDir;
        }
    }

    /// <summary>
    /// A snapshot of <c>.gitmodules</c> (empty when it doesn't exist), or <see langword="null"/> without a working
    /// directory.
    /// </summary>
    private static GitConfig? GitModulesSnapshot(GitRepository repository)
    {
        if (repository.WorkingDirectory == null)
        {
            return null;
        }

        string path = repository.GetWorkingDirectoryPath(GitModulesFile);

        using var mods = GitConfig.OpenOnDisk(path);

        return mods.CreateSnapshot();
    }

    /// <summary>
    /// Opens <c>.gitmodules</c> if it exists and can be parsed.
    /// </summary>
    private static GitConfig? OpenGitModules(GitRepository repository)
    {
        if (repository.WorkingDirectory == null)
        {
            return null;
        }

        string path = repository.GetWorkingDirectoryPath(GitModulesFile);

        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return GitConfig.OpenOnDisk(path);
        }
        catch (GitConfigException)
        {
            // Only a malformed file fails to open here
            return null;
        }
    }

    /// <summary>
    /// The index part of the status: whether the submodule's commit in HEAD and in the index is added, deleted or modified.
    /// </summary>
    private static void GetIndexStatus(ref GitSubmoduleStatus status, GitSubmodule submodule)
    {
        var headId = submodule.HeadId;
        var indexId = submodule.IndexId;

        status &= ~GitSubmoduleStatus.IndexFlags;

        if (headId is not { } head)
        {
            if (indexId != null)
            {
                status |= GitSubmoduleStatus.IndexAdded;
            }
        }
        else if (indexId is not { } index)
        {
            status |= GitSubmoduleStatus.IndexDeleted;
        }
        else if (!GitObjectID.Equals(in head, in index))
        {
            status |= GitSubmoduleStatus.IndexModified;
        }
    }

    /// <summary>
    /// The working directory part of the status: whether the checked out commit differs from the index, and whether the
    /// submodule's repository has changes.
    /// </summary>
    private static void GetWorkDirStatus(
        ref GitSubmoduleStatus status,
        GitSubmodule submodule,
        GitRepository? subRepository,
        GitSubmoduleIgnoreType ignore)
    {
        var indexId = submodule.IndexId;
        GitObjectID? workDirId = (submodule.flags & GitSubmodule.WorkDirIdValid) != 0 ? submodule.workDirId : null;

        status &= ~GitSubmoduleStatus.WorkDirFlags;

        if (indexId is not { } index)
        {
            if (workDirId != null)
            {
                status |= GitSubmoduleStatus.WorkDirAdded;
            }
        }
        else if (workDirId is not { } workDir)
        {
            if ((submodule.flags & GitSubmodule.WorkDirScanned) != 0
                && (submodule.flags & (uint)GitSubmoduleStatus.InWorkDir) == 0)
            {
                status |= GitSubmoduleStatus.WorkDirUninitialized;
            }
            else
            {
                status |= GitSubmoduleStatus.WorkDirDeleted;
            }
        }
        else if (!GitObjectID.Equals(in index, in workDir))
        {
            status |= GitSubmoduleStatus.WorkDirModified;
        }

        // Without a repository, there is nothing more to check
        if (subRepository == null)
        {
            return;
        }

        // The diffs below could stop at the first change; for now they are counted in full
        var options = new GitDiffOptions();

        if (ignore == GitSubmoduleIgnoreType.None)
        {
            options.Flags |= GitDiffOptionFlags.IncludeUntracked;
        }

        GitIndex? subIndex = null;

        try
        {
            subIndex = subRepository.GetIndexIfAvailable();
        }
        catch (GitException)
        {
        }

        // If HEAD isn't unborn, diff HEAD against the index
        if (TryGetHeadTree(subRepository, out var subHead))
        {
            // perform head to index diff on submodule
            try
            {
                if (GitDiff.TreeToIndex(subRepository, subHead, subIndex, options).Count > 0)
                {
                    status |= GitSubmoduleStatus.WorkDirIndexModified;
                }
            }
            catch (GitException)
            {
            }
        }

        // perform index-to-workdir diff on submodule
        try
        {
            var diff = GitDiff.IndexToWorkDir(subRepository, subIndex, options);
            int untracked = diff.CountOf(GitDeltaType.Untracked);

            if (untracked > 0)
            {
                status |= GitSubmoduleStatus.WorkDirUntracked;
            }

            if (diff.Count != untracked)
            {
                status |= GitSubmoduleStatus.WorkDirWorkDirModified;
            }
        }
        catch (GitException)
        {
        }

        static bool TryGetHeadTree(GitRepository repository, [NotNullWhen(true)] out GitTree? tree)
        {
            try
            {
                tree = repository.GetHeadTree();
                return true;
            }
            catch (GitException)
            {
                tree = null;
                return false;
            }
        }
    }
}
