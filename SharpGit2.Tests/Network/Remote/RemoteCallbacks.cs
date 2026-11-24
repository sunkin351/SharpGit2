using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.RefSpec;
using SharpGit2.Managed.Remote;
using SharpGit2.Managed.Remote.Push;
using SharpGit2.Managed.Remote.Transport;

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

    public Func<GitCredentialRequest, GitCredential?>? credentials;

    public ValueTask<GitCredential?> GetCredentialsAsync(GitCredentialRequest request, CancellationToken cancellationToken)
    {
        return ValueTask.FromResult(this.credentials?.Invoke(request));
    }

    public Func<GitCertificate, bool, string, GitCertificateCheckResult>? certificateCheck;

    public GitCertificateCheckResult CertificateCheck(GitCertificate certificate, bool valid, string host)
    {
        return this.certificateCheck?.Invoke(certificate, valid, host) ?? GitCertificateCheckResult.UseDefault;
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

    public Func<GitRemote, string, GitTransport?>? transport;

    public GitTransport? GetTransportForRemote(GitRemote remote, string url)
    {
        return this.transport?.Invoke(remote, url);
    }

    public Action<GitRemote, GitDirection>? remoteReady;

    public void RemoteReady(GitRemote gitRemote, GitDirection direction)
    {
        this.remoteReady?.Invoke(gitRemote, direction);
    }

    public Action<IReadOnlyList<GitPushUpdate>>? pushNegotiation;

    public void PushNegotiation(IReadOnlyList<GitPushUpdate> updates)
    {
        this.pushNegotiation?.Invoke(updates);
    }

    public Action<string, string?>? pushUpdateReference;

    public void PushUpdateReference(string referenceName, string? status)
    {
        this.pushUpdateReference?.Invoke(referenceName, status);
    }
}
