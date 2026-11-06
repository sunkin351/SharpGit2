using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.RefSpec;
using SharpGit2.Managed.Remote;

namespace SharpGit2.Managed.Tests.Network.Remote;

public class RemoteCallbacks : IGitRemoteCallbacks
{
    public Action<ReadOnlySpan<char>>? sideBandProgress;

    public void SideBandProgress(ReadOnlySpan<char> messageString)
    {
        this.sideBandProgress?.Invoke(messageString);
    }

    public Action<GitRemoteCompletionType>? completion;

    public void Completion(GitRemoteCompletionType type)
    {
        this.completion?.Invoke(type);
    }

    public Func<string, string?, GitCredentialType, GitCredential>? credentials;

    public GitCredential? Credentials(string url, string? usernameFromUrl, GitCredentialType allowedTypes)
    {
        return this.credentials?.Invoke(url, usernameFromUrl, allowedTypes);
    }

    public Func<GitCertificate, bool, string, bool>? certificateCheck;

    public bool CertificateCheck(GitCertificate certificate, bool valid, string host)
    {
        return this.certificateCheck?.Invoke(certificate, valid, host) ?? false;
    }

    public Action<GitIndexerProgress>? transferProgress;

    public void TransferProgress(GitIndexerProgress stats)
    {
        this.transferProgress?.Invoke(stats);
    }

    public Action<uint, uint, long>? pushTransferProgress;

    public void PushTransferProgress(uint receivedObjects, uint totalObjects, long receivedBytes)
    {
        this.pushTransferProgress?.Invoke(receivedObjects, totalObjects, receivedBytes);
    }

    public Action<int, uint, uint>? packProgress;

    public void PackProgress(int stage, uint current, uint total)
    {
        this.packProgress?.Invoke(stage, current, total);
    }

    public delegate void UpdateReferenceHandler(string referenceName, in GitObjectID oldId, in GitObjectID newId, GitRefSpec? refSpec);

    public UpdateReferenceHandler? updateReference;

    public void UpdateReference(string referenceName, in GitObjectID oldId, in GitObjectID newId, GitRefSpec? refSpec)
    {
        this.updateReference?.Invoke(referenceName, in oldId, in newId, refSpec);
    }

    public Action<GitRemote, GitDirection>? remoteReady;

    public void RemoteReady(GitRemote gitRemote, GitDirection direction)
    {
        this.remoteReady?.Invoke(gitRemote, direction);
    }
}