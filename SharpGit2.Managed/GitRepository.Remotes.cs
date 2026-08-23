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
        throw new NotImplementedException();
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
}