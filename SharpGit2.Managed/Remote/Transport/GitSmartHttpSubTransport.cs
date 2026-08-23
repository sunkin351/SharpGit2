namespace SharpGit2.Managed.Remote.Transport;

public class GitSmartHttpSubTransport : IGitSmartSubTransport
{
    public GitSmartTransport Owner { get; }

    public GitSmartHttpSubTransport(GitSmartTransport owner)
    {
        this.Owner = owner;
    }

    public void Dispose()
    {
        throw new NotImplementedException();
    }

    public Stream Action(Uri url, GitSmartServiceType action)
    {
        throw new NotImplementedException();
    }

    public void Close()
    {
        throw new NotImplementedException();
    }
}