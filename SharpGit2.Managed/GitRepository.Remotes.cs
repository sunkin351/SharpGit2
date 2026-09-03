using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

using SharpGit2.Managed.RefSpec;
using SharpGit2.Managed.Remote;

namespace SharpGit2.Managed;

public partial class GitRepository
{
    internal IEnumerable<GitRemote> RemoteEnumerate()
    {
        throw new NotImplementedException();
    }

    internal IEnumerable<string> RemoteEnumerateNames()
    {
        throw new NotImplementedException();
    }

    internal bool RemoteExists(string name)
    {
        if (!GitRemote.RemoteNameIsValid(name))
        {
            return false;
        }

        return this.Config.EnumerateRegex($@"^remote\.{Regex.Escape(name)}\.(push)?url$").Any();
    }

    internal GitRemote RemoteCreate(string remoteName, Uri url, string? refSpec, GitRemoteCreateFlags flags)
    {
        ArgumentException.ThrowIfNullOrEmpty(remoteName);

        return GitRemote.Create(this, remoteName, url, refSpec, flags);
    }

    internal GitRemote RemoteCreateAnonymous(Uri url)
    {
        return GitRemote.Create(this, null, url, null, default);
    }

    /// <summary>
    /// Lookup a repository remote by name
    /// </summary>
    /// <param name="remoteName">The name of the remote</param>
    /// <returns>A new remote object containing all the information related to the remote known by <paramref name="remoteName"/></returns>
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

    private bool RemoteTryLookupInternal(string remoteName, [NotNullWhen(true)] out GitRemote? remote)
    {
        Debug.Assert(GitRemote.RemoteNameIsValid(remoteName));

        using var config = this.Config.CreateSnapshot();

        bool optionalSettingFound = false;

        string? url = config.GetString($"remote.{remoteName}.url");
        string? fetchUrl = null, pushUrl = null;

        if (!string.IsNullOrEmpty(url))
        {
            optionalSettingFound = true;

            fetchUrl = GitRemote.ApplyInsteadOf(config, url, GitDirection.Fetch, true);
            pushUrl = GitRemote.ApplyInsteadOf(config, url, GitDirection.Push, false);
        }

        url = config.GetString($"remote.{remoteName}.pushurl");

        if (!string.IsNullOrEmpty(url))
        {
            optionalSettingFound = true;

            pushUrl = GitRemote.ApplyInsteadOf(config, url, GitDirection.Fetch, true);
        }

        if (!optionalSettingFound)
        {
            remote = null;
            return false;
        }

        string? tagOpts = config.GetString($"remote.{remoteName}.tagopt");

        var autoTagOpt = tagOpts switch
        {
            "--no-tags" => GitRemoteAutoTagOption.None,
            "--tags" => GitRemoteAutoTagOption.All,
            _ => GitRemoteAutoTagOption.Auto
        };

        Uri? fetchUri = null, pushUri = null;
        if (fetchUrl != null && !Uri.TryCreate(fetchUrl, UriKind.Absolute, out fetchUri))
        {
            throw new GitConfigException("Could not parse remote fetch url!");
        }

        if (pushUrl != null && !Uri.TryCreate(pushUrl, UriKind.Absolute, out pushUri))
        {
            throw new GitConfigException("Could not parse remote push url!");
        }

        var remoteTmp = new GitRemote(this, remoteName, fetchUri, pushUri, autoTagOpt);

        foreach (var val in config.EnumerateMultiVar($"remote.{remoteName}.fetch"))
        {
            var spec = GitRefSpec.Parse(val.Value!, true);

            remoteTmp.referenceSpecs.Add(spec);
        }

        foreach (var val in config.EnumerateMultiVar($"remote.{remoteName}.push"))
        {
            var spec = GitRefSpec.Parse(val.Value!, false);

            remoteTmp.referenceSpecs.Add(spec);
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

    internal void RemoteSetUrl(string remote, Uri? url)
    {
        GitRemote.ThrowIfInvalidRemoteName(remote);

        var config = this.Config;
        string configName = $"remote.{remote}.url";

        if (url != null)
        {
            config.Set(configName, url.ToString());
        }
        else
        {
            config.DeleteEntry(configName);
        }
    }

    internal void RemoteSetPushUrl(string remote, Uri? url)
    {
        GitRemote.ThrowIfInvalidRemoteName(remote);

        var config = this.Config;
        string configName = $"remote.{remote}.pushurl";

        if (url != null)
        {
            config.Set(configName, url.ToString());
        }
        else
        {
            config.DeleteEntry(configName);
        }
    }

    private void RemoteAddSpec(string remote, string refSpec, bool fetch)
    {
        GitRemote.ThrowIfInvalidRemoteName(remote);

        if (!GitRefSpec.ParseAndValidate(refSpec, fetch, null))
        {
            throw new ArgumentException("Invalid reference spec!");
        }

        string configName = fetch ? $"remote.{remote}.fetch" : $"remote.{remote}.push";

        this.Config.SetMultiVar(configName, "$^", refSpec);
    }
}