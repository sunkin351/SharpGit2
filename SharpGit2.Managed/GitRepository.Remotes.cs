namespace SharpGit2.Managed;

public partial class GitRepository
{
    internal GitRemote? RemoteLookup(string remoteName)
    {
        throw new NotImplementedException();
    }

    internal IEnumerable<GitRemote> RemoteEnumerate()
    {
        throw new NotImplementedException();
    }
    
    internal IEnumerable<string> RemoteEnumerateNames()
    {
        throw new NotImplementedException();
    }
}