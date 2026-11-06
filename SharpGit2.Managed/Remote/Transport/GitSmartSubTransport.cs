namespace SharpGit2.Managed.Remote.Transport;

internal class GitSmartSubTransport : IGitSmartSubTransport
{
    public GitSmartTransport Owner { get; }

    public GitSmartSubTransport(GitSmartTransport owner)
    {
        this.Owner = owner;
    }

    public void Dispose()
    {
        throw new NotImplementedException();
    }

    public Stream Action(string url, GitSmartServiceType action)
    {
        throw new NotImplementedException();
    }

    public void Close()
    {
        throw new NotImplementedException();
    }
}