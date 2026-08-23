using System.Security.Cryptography.X509Certificates;

namespace SharpGit2.Managed.Remote;

public abstract class GitCertificate
{

}

public sealed class GitCertificateX509 : GitCertificate
{
    internal readonly X509Certificate certificate;

    public GitCertificateX509(X509Certificate certificate)
    {
        this.certificate = certificate;
    }
}