namespace SharpGit2.Managed.Remote;

public interface IGitSmartSubTransport : IDisposable
{
    Stream Action(string url, GitSmartServiceType action);

    void Close();
}

public enum GitSmartServiceType
{
    UploadPackLS = 1,
    UploadPack = 2,
    ReceivePackLS = 3,
    ReceivePack = 4
}