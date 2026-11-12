using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Remote;
using SharpGit2.Managed.Worktree;

namespace SharpGit2.Managed;

public partial class GitRepository
{
    /// <summary>
    /// Resolves a submodule URL: a relative one (<c>./</c> or <c>../</c>) is relative to the URL of the default remote,
    /// or to the working directory (a worktree's parent repository's one) without one.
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

        throw new GitException("invalid format for submodule URL");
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
    private GitRemote? SubmoduleDefaultRemote()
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
