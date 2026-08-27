using SharpGit2.Managed.Config;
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

    internal GitRemote? RemoteLookup(string remoteName)
    {
        GitRemote.ThrowIfInvalidRemoteName(remoteName);

        using var config = this.Config.CreateSnapshot();

        bool optionalSettingFound = false;

        string? url = config.GetString($"remote.{remoteName}.url");
        string? fetchUrl = null, pushUrl = null;

        if (!string.IsNullOrEmpty(url))
        {
            optionalSettingFound = true;

            fetchUrl = RemoteApplyInsteadOf(config, url, GitDirection.Fetch, true);
            pushUrl = RemoteApplyInsteadOf(config, url, GitDirection.Push, false);
        }

        url = config.GetString($"remote.{remoteName}.pushurl");

        if (!string.IsNullOrEmpty(url))
        {
            optionalSettingFound = true;

            pushUrl = RemoteApplyInsteadOf(config, url, GitDirection.Fetch, true);
        }

        if (!optionalSettingFound)
        {
            return null;
        }

        var tagOpts = config.GetString($"remote.{remoteName}.tagopt");
        var autoTagOpt = GitRemoteAutoTagOption.Auto;

        if (tagOpts == "--no-tags")
        {
            autoTagOpt = GitRemoteAutoTagOption.None;
        }
        else if (tagOpts == "--tags")
        {
            autoTagOpt = GitRemoteAutoTagOption.All;
        }

        GitRemote remote;
        try
        {
            remote = new GitRemote(this, remoteName, fetchUrl == null ? null : new Uri(fetchUrl), pushUrl == null ? null : new Uri(pushUrl), autoTagOpt);
        }
        catch (FormatException e) // Catch issues with parsing the urls
        {
            throw new GitConfigException("Failed to parse remote urls!", e);
        }

        foreach (var val in config.EnumerateMultiVar($"remote.{remoteName}.fetch"))
        {
            var spec = GitRefSpec.Parse(val.Value!, true);

            remote.referenceSpecs.Add(spec);
        }

        foreach (var val in config.EnumerateMultiVar($"remote.{remoteName}.push"))
        {
            var spec = GitRefSpec.Parse(val.Value!, false);

            remote.referenceSpecs.Add(spec);
        }

        bool? prune = config.GetBoolean($"remote.{remoteName}.prune") ?? config.GetBoolean("fetch.prune");

        if (prune.HasValue)
        {
            remote.pruneRefs = prune.GetValueOrDefault();
        }

        foreach (var spec in remote.referenceSpecs)
        {
            spec.DoWhatIMeanOnce(remote.references, ref remote.activeRefSpecs);
        }

        return remote;
    }

    internal void RemoteSetUrl(string remote, string url)
    {
        throw new NotImplementedException();
    }

    internal void RemoteSetPushUrl(string remote, string url)
    {
        throw new NotImplementedException();
    }

    private void RemoteAddFetch(string remote, string refSpec)
    {
        throw new NotImplementedException();
    }

    private static string? RemoteApplyInsteadOf(GitConfig config, string url, GitDirection direction, bool useDefaultIfEmpty)
    {
        const string Prefix = @"url";
        const string SuffixFetch = @"insteadof";
        const string SuffixPush = @"pushinsteadof";

        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(url);
        if (direction is not GitDirection.Fetch and not GitDirection.Push)
        {
            throw new ArgumentOutOfRangeException(nameof(direction), direction, "Invalid direction value");
        }

        (string regex, int suffixLen) = direction == GitDirection.Fetch
            ? ($@"^{Prefix}\..*\.{SuffixFetch}$", SuffixFetch.Length + 1)
            : ($@"^{Prefix}\..*\.{SuffixPush}$", SuffixPush.Length + 1);

        string? replacement = null;
        int matchLength = 0;
        foreach (var x in config.EnumerateGlob(regex))
        {
            if (x.Value == null || !url.StartsWith(x.Value))
                continue;

            int n = x.Value.Length;
            if (n <= matchLength)
                continue;

            matchLength = n;
            replacement = x.Name[(Prefix.Length + 1)..^suffixLen];
        }

        if (matchLength == 0)
        {
            return useDefaultIfEmpty ? url : null;
        }

        return string.Concat(replacement, url.AsSpan(matchLength));
    }
}