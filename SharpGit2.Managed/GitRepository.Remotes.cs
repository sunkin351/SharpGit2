using System.Collections;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

using JetBrains.Annotations;

using SharpGit2.Managed.Config;
using SharpGit2.Managed.RefSpec;
using SharpGit2.Managed.Remote;

namespace SharpGit2.Managed;

public partial class GitRepository
{
    /// <summary>The remotes configured in the repository.</summary>
    public RemoteCollection Remotes => new(this);

    /// <summary>The remotes configured in a repository, returned by <see cref="Remotes"/>.</summary>
    [PublicAPI]
    public readonly struct RemoteCollection(GitRepository parentRepository) : IEnumerable<GitRemote>
    {
        /// <summary>Enumerates the remotes, sorted by name.</summary>
        /// <returns>An enumerator over the remotes.</returns>
        public IEnumerator<GitRemote> GetEnumerator()
        {
            return parentRepository.RemoteEnumerate().GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();

        /// <summary>
        /// The names of all remotes, sorted.
        /// </summary>
        public IEnumerable<string> EnumerateNames()
        {
            return parentRepository.RemoteEnumerateNames();
        }

        /// <summary>
        /// Create a new remote for this repository
        /// </summary>
        /// <param name="remoteName">The name of the remote.</param>
        /// <param name="url">The URL of the remote.</param>
        /// <param name="fetchSpec">
        /// The fetch refspec, or <see langword="null"/> for the default one ("+refs/heads/*:refs/remotes/&lt;name&gt;/*").
        /// </param>
        /// <param name="flags">Options for creating the remote.</param>
        /// <returns>The newly created remote object</returns>
        /// <exception cref="GitRemoteExistsException">Thrown when a remote of name <paramref name="remoteName"/> already exists</exception>
        /// <exception cref="ArgumentNullException">When <paramref name="url"/> is passed as null</exception>
        public GitRemote Create(string remoteName, string url, string? fetchSpec = null, GitRemoteCreateFlags flags = default)
        {
            return parentRepository.RemoteCreate(remoteName, url, fetchSpec, flags);
        }

        /// <summary>Looks up a remote by its name.</summary>
        /// <param name="remoteName">The name of the remote.</param>
        /// <returns>The remote.</returns>
        /// <exception cref="GitRemoteNotFoundException">No remote of name <paramref name="remoteName"/> exists.</exception>
        public GitRemote Lookup(string remoteName)
        {
            return parentRepository.RemoteLookup(remoteName);
        }

        /// <summary>Looks up a remote by its name.</summary>
        /// <param name="remoteName">The name of the remote.</param>
        /// <param name="remote">The remote.</param>
        /// <returns><see langword="false"/> if no remote of name <paramref name="remoteName"/> exists.</returns>
        public bool TryLookup(string remoteName, [NotNullWhen(true)] out GitRemote? remote)
        {
            return parentRepository.RemoteTryLookup(remoteName, out remote);
        }

        /// <summary>
        /// Renames a remote: moves its configuration, its remote-tracking references and the upstream settings
        /// of branches that track it.
        /// </summary>
        /// <returns>
        /// The fetch refspecs that are not in the default form ("+refs/heads/*:refs/remotes/&lt;name&gt;/*") and
        /// so were left unchanged; the caller may want to update them by hand.
        /// </returns>
        /// <exception cref="GitRemoteNotFoundException">No remote of name <paramref name="remoteName"/> exists.</exception>
        /// <exception cref="ArgumentException"><paramref name="newName"/> is not a valid remote name.</exception>
        /// <exception cref="GitRemoteExistsException">A remote of name <paramref name="newName"/> already exists.</exception>
        public IReadOnlyList<string> Rename(string remoteName, string newName)
        {
            return parentRepository.RemoteRename(remoteName, newName);
        }

        /// <summary>
        /// Deletes a remote: its configuration, its remote-tracking references and the upstream settings of
        /// branches that track it.
        /// </summary>
        /// <exception cref="GitRemoteNotFoundException">No remote of name <paramref name="remoteName"/> exists.</exception>
        public void Delete(string remoteName)
        {
            parentRepository.RemoteDelete(remoteName);
        }

        /// <summary>
        /// Appends a push refspec to the remote's configuration.
        /// </summary>
        public void AddPush(string remoteName, string refSpec)
        {
            parentRepository.RemoteAddSpec(remoteName, refSpec, false);
        }

        /// <summary>
        /// Sets whether tags are downloaded when fetching from the remote.
        /// </summary>
        public void SetAutoTag(string remoteName, GitRemoteAutoTagOption value)
        {
            parentRepository.RemoteSetAutoTag(remoteName, value);
        }

        /// <summary>
        /// Sets the remote's fetch URL in the configuration, or removes it when <paramref name="url"/> is null.
        /// </summary>
        public void SetUrl(string remoteName, string? url)
        {
            parentRepository.RemoteSetUrl(remoteName, url);
        }

        /// <summary>
        /// Sets the remote's push URL in the configuration, or removes it when <paramref name="url"/> is null.
        /// </summary>
        public void SetPushUrl(string remoteName, string? url)
        {
            parentRepository.RemoteSetPushUrl(remoteName, url);
        }

        /// <summary>
        /// Appends a fetch refspec to the remote's configuration.
        /// </summary>
        public void AddFetch(string remoteName, string refSpec)
        {
            parentRepository.RemoteAddSpec(remoteName, refSpec, true);
        }
    }

    /// <summary>
    /// Reads the FETCH_HEAD file written by the last fetch.
    /// </summary>
    /// <exception cref="FileNotFoundException">There is no FETCH_HEAD file.</exception>
    /// <exception cref="GitFetchHeadException">The file is malformed.</exception>
    public IReadOnlyList<GitFetchHeadEntry> ReadFetchHead()
    {
        return GitFetchHead.Read(this);
    }

    internal IEnumerable<GitRemote> RemoteEnumerate()
    {
        foreach (string name in this.RemoteEnumerateNames())
        {
            if (this.RemoteTryLookup(name, out var remote))
            {
                yield return remote;
            }
        }
    }

    /// <summary>
    /// Lists the names of all remotes that have a url or pushurl entry, sorted.
    /// </summary>
    internal IEnumerable<string> RemoteEnumerateNames()
    {
        const string Prefix = "remote.";

        var names = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var entry in this.Config.EnumerateRegex(@"^remote\..*\.(push)?url$"))
        {
            string name = entry.Name;
            int suffixLength = name.EndsWith(".url", StringComparison.Ordinal) ? ".url".Length : ".pushurl".Length;

            names.Add(name[Prefix.Length..^suffixLength]);
        }

        return names;
    }

    internal bool RemoteExists(string name)
    {
        if (!GitRemote.RemoteNameIsValid(name))
        {
            return false;
        }

        return this.Config.EnumerateRegex($@"^remote\.{Regex.Escape(name)}\.(push)?url$").Any();
    }

    internal GitRemote RemoteCreate(string remoteName, string url, string? refSpec, GitRemoteCreateFlags flags)
    {
        ArgumentException.ThrowIfNullOrEmpty(remoteName);

        return GitRemote.Create(this, remoteName, url, refSpec, flags);
    }

    internal GitRemote RemoteCreateAnonymous(string url)
    {
        return GitRemote.Create(this, null, url, null, default);
    }

    /// <summary>
    /// Lookup a repository remote by name
    /// </summary>
    /// <param name="remoteName">The name of the remote</param>
    /// <returns>A new remote object containing all the information related to the remote known by <paramref name="remoteName"/></returns>
    /// <exception cref="ArgumentException"><paramref name="remoteName"/> is not a valid remote name.</exception>
    /// <exception cref="GitRemoteNotFoundException"></exception>
    internal GitRemote RemoteLookup(string remoteName)
    {
        GitRemote.ThrowIfInvalidRemoteName(remoteName);

        if (!this.RemoteTryLookupInternal(remoteName, out var remote))
        {
            throw new GitRemoteNotFoundException($"A remote with the name '{remoteName}' could not be found!");
        }

        return remote;
    }

    internal bool RemoteTryLookup(string remoteName, [NotNullWhen(true)] out GitRemote? remote)
    {
        if (!GitRemote.RemoteNameIsValid(remoteName))
        {
            remote = null;
            return false;
        }

        return this.RemoteTryLookupInternal(remoteName, out remote);
    }

    /// <summary>
    /// Reads a remote from its configuration; a remote exists when it has a url or pushurl entry.
    /// </summary>
    private bool RemoteTryLookupInternal(string remoteName, [NotNullWhen(true)] out GitRemote? remote)
    {
        Debug.Assert(GitRemote.RemoteNameIsValid(remoteName));

        using var config = this.Config.CreateSnapshot();

        string? fetchUrl = null, pushUrl = null;

        // A remote exists when it has a url or pushurl entry, even an empty one
        bool urlFound = config.TryGetEntry($"remote.{remoteName}.url", out var urlEntry);

        if (urlFound && !string.IsNullOrEmpty(urlEntry!.Value))
        {
            fetchUrl = GitRemote.ApplyInsteadOf(config, urlEntry.Value, GitDirection.Fetch, true);
            pushUrl = GitRemote.ApplyInsteadOf(config, urlEntry.Value, GitDirection.Push, false);
        }

        bool pushUrlFound = config.TryGetEntry($"remote.{remoteName}.pushurl", out var pushUrlEntry);

        if (!urlFound && !pushUrlFound)
        {
            remote = null;
            return false;
        }

        if (pushUrlFound && !string.IsNullOrEmpty(pushUrlEntry!.Value))
        {
            // The fetch 'insteadOf' rules are applied to an explicit pushurl
            pushUrl = GitRemote.ApplyInsteadOf(config, pushUrlEntry.Value, GitDirection.Fetch, true);
        }

        var autoTagOpt = config.GetString($"remote.{remoteName}.tagopt") switch
        {
            "--no-tags" => GitRemoteAutoTagOption.None,
            "--tags" => GitRemoteAutoTagOption.All,
            _ => GitRemoteAutoTagOption.Auto
        };

        var remoteTmp = new GitRemote(this, remoteName, fetchUrl, pushUrl, autoTagOpt);

        foreach (var val in config.EnumerateMultiVar($"remote.{remoteName}.fetch"))
        {
            remoteTmp.referenceSpecs.Add(GitRefSpec.Parse(val.Value!, true));
        }

        foreach (var val in config.EnumerateMultiVar($"remote.{remoteName}.push"))
        {
            remoteTmp.referenceSpecs.Add(GitRefSpec.Parse(val.Value!, false));
        }

        bool? prune = config.GetBoolean($"remote.{remoteName}.prune") ?? config.GetBoolean("fetch.prune");

        if (prune.HasValue)
        {
            remoteTmp.pruneRefs = prune.GetValueOrDefault();
        }

        foreach (var spec in remoteTmp.referenceSpecs)
        {
            spec.DoWhatIMeanOnce(remoteTmp.references, ref remoteTmp.activeRefSpecs);
        }

        remote = remoteTmp;
        return true;
    }

    internal void RemoteSetUrl(string remote, string? url)
    {
        GitRemote.ThrowIfInvalidRemoteName(remote);

        var config = this.Config;
        string configName = $"remote.{remote}.url";

        if (url != null)
        {
            config.Set(configName, GitRemote.CanonicalizeUrl(url));
        }
        else
        {
            config.DeleteEntry(configName);
        }
    }

    internal void RemoteSetPushUrl(string remote, string? url)
    {
        GitRemote.ThrowIfInvalidRemoteName(remote);

        var config = this.Config;
        string configName = $"remote.{remote}.pushurl";

        if (url != null)
        {
            config.Set(configName, GitRemote.CanonicalizeUrl(url));
        }
        else
        {
            config.DeleteEntry(configName);
        }
    }

    /// <summary>
    /// Adds a refspec to the remote's configuration, as a fetch or a push refspec.
    /// </summary>
    internal void RemoteAddSpec(string remote, string refSpec, bool fetch)
    {
        GitRemote.ThrowIfInvalidRemoteName(remote);
        ArgumentNullException.ThrowIfNull(refSpec);

        if (!GitRefSpec.ParseAndValidate(refSpec, fetch, null))
        {
            throw new ArgumentException($"Invalid reference spec '{refSpec}'!", nameof(refSpec));
        }

        string configName = fetch ? $"remote.{remote}.fetch" : $"remote.{remote}.push";

        // "$^" never matches, so the value is always added
        this.Config.SetMultiVar(configName, "$^", refSpec);
    }

    /// <summary>
    /// Writes the remote's auto-tag option to its configuration entry (tagopt).
    /// </summary>
    internal void RemoteSetAutoTag(string remote, GitRemoteAutoTagOption value)
    {
        GitRemote.ThrowIfInvalidRemoteName(remote);

        string configName = $"remote.{remote}.tagopt";

        switch (value)
        {
            case GitRemoteAutoTagOption.None:
                this.Config.Set(configName, "--no-tags");
                break;
            case GitRemoteAutoTagOption.All:
                this.Config.Set(configName, "--tags");
                break;
            case GitRemoteAutoTagOption.Auto:
                this.Config.DeleteEntry(configName);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(value), value, "Invalid value for the tagopt setting!");
        }
    }

    /// <summary>
    /// Renames a remote's configuration, branch settings and remote-tracking references.
    /// </summary>
    /// <returns>
    /// The fetch refspecs that were not in the default form and so were not updated.
    /// </returns>
    internal IReadOnlyList<string> RemoteRename(string name, string newName)
    {
        var remote = this.RemoteLookup(name);

        GitRemote.ThrowIfInvalidRemoteName(newName);

        if (this.RemoteExists(newName))
        {
            throw new GitRemoteExistsException($"remote '{newName}' already exists");
        }

        GitConfig.RenameSection(this, $"remote.{name}", $"remote.{newName}");

        this.RemoteUpdateBranchConfig(name, newName);

        this.RemoteRenameReferences(name, newName);

        return this.RemoteRenameFetchRefSpecs(remote, newName);
    }

    /// <summary>
    /// Points the "branch.*.remote" entries that name the old remote at the new name.
    /// </summary>
    private void RemoteUpdateBranchConfig(string oldName, string newName)
    {
        var config = this.Config;

        var entries = config.EnumerateRegex(@"^branch\..+\.remote$")
            .Where(entry => entry.Value == oldName)
            .Select(entry => entry.Name)
            .ToList();

        foreach (string entryName in entries)
        {
            config.Set(entryName, newName);
        }
    }

    /// <summary>
    /// Moves the remote-tracking references from the old name to the new one: "refs/remotes/old/*" becomes
    /// "refs/remotes/new/*".
    /// </summary>
    private void RemoteRenameReferences(string oldName, string newName)
    {
        string oldNamespace = $"{Constants.RefsRemotesDir}{oldName}/";
        string newNamespace = $"{Constants.RefsRemotesDir}{newName}/";
        string logMessage = $"renamed remote {oldName} to {newName}";

        var names = this.References.EnumerateReferenceNames(oldNamespace + "*").ToList();

        foreach (string referenceName in names)
        {
            if (!referenceName.StartsWith(oldNamespace, StringComparison.Ordinal)
                || !this.References.TryLookup(referenceName, out var reference))
            {
                continue;
            }

            var renamed = reference.Rename(newNamespace + referenceName[oldNamespace.Length..], true, logMessage);

            // Handle refs like origin/HEAD -> origin/master
            if (renamed.ReferenceType == GitReferenceType.Symbolic
                && renamed.SymbolicTarget is { } target
                && target.StartsWith(oldNamespace, StringComparison.Ordinal))
            {
                renamed.SetTarget(newNamespace + target[oldNamespace.Length..], logMessage);
            }
        }
    }

    /// <summary>
    /// Rewrites the fetch refspecs that are in the default form to the new name.
    /// </summary>
    private List<string> RemoteRenameFetchRefSpecs(GitRemote remote, string newName)
    {
        var problems = new List<string>();
        string oldDefault = GitRemote.DefaultFetchSpecForName(remote.Name);

        foreach (var spec in remote.referenceSpecs)
        {
            if (spec.Push)
            {
                continue;
            }

            // Only refspecs in the default form are moved to the new name
            if (spec.InputString != oldDefault)
            {
                problems.Add(spec.InputString);
                continue;
            }

            this.Config.Set($"remote.{newName}.fetch", GitRemote.DefaultFetchSpecForName(newName));
        }

        return problems;
    }

    /// <summary>
    /// Deletes a remote: removes the remote's configuration, its remote-tracking references and the upstream
    /// settings of branches that track it.
    /// </summary>
    /// <exception cref="GitRemoteNotFoundException">No remote of this name exists.</exception>
    internal void RemoteDelete(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        this.RemoteRemoveBranchConfig(name);
        this.RemoteRemoveTrackingReferences(name);

        GitConfig.RenameSection(this, $"remote.{name}", null);
    }

    /// <summary>
    /// Removes the "branch.*.remote" and "branch.*.merge" entries that name the remote.
    /// </summary>
    private void RemoteRemoveBranchConfig(string remoteName)
    {
        var config = this.Config;

        var branchEntries = config.EnumerateRegex(@"^branch\..+\.remote$")
            .Where(entry => entry.Value == remoteName)
            .Select(entry => entry.Name)
            .ToList();

        foreach (string entryName in branchEntries)
        {
            // "branch.<name>.remote" -> "<name>"
            string branch = entryName[(entryName.IndexOf('.') + 1)..entryName.LastIndexOf('.')];

            config.DeleteEntry($"branch.{branch}.merge");
            config.DeleteEntry($"branch.{branch}.remote");
        }
    }

    /// <summary>
    /// Removes every reference matching the destination of one of the remote's refspecs, as written in the
    /// configuration.
    /// </summary>
    private void RemoteRemoveTrackingReferences(string remoteName)
    {
        var remote = this.RemoteLookup(remoteName);

        foreach (var spec in remote.referenceSpecs)
        {
            var matching = this.References.EnumerateReferenceNames()
                .Where(spec.DestinationMatches)
                .ToList();

            foreach (string referenceName in matching)
            {
                this.References.Remove(referenceName);
            }
        }
    }
}
