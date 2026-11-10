using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

using JetBrains.Annotations;

namespace SharpGit2.Managed.Remote;

/// <summary>
/// The decision of a certificate check callback.
/// </summary>
public enum GitCertificateCheckResult
{
    /// <summary>
    /// Leave the decision to the default validation: valid certificates are accepted, invalid ones are rejected.
    /// </summary>
    UseDefault,

    /// <summary>
    /// Accept the certificate, even if it is not valid.
    /// </summary>
    Accept,

    /// <summary>
    /// Reject the certificate, even if it is valid. The operation fails with a
    /// <see cref="GitNetCertificateException"/>.
    /// </summary>
    Reject
}

/// <summary>
/// Decides whether to trust a server's certificate.
/// </summary>
/// <param name="certificate">The server's certificate. Only valid during the call.</param>
/// <param name="valid">Whether the default validation accepted it.</param>
/// <param name="host">The host name that was connected to.</param>
/// <remarks>
/// The callback runs while the TLS connection is set up, so it cannot be asynchronous. Throwing from it fails the
/// operation with that exception.
/// </remarks>
public delegate GitCertificateCheckResult GitCertificateCheckCallback(GitCertificate certificate, bool valid, string host);

/// <summary>
/// A certificate presented by a server.
/// </summary>
[PublicAPI]
public abstract class GitCertificate
{
    private protected GitCertificate()
    {
    }
}

/// <summary>
/// The X.509 certificate of a TLS server.
/// </summary>
[PublicAPI]
public sealed class GitCertificateX509 : GitCertificate
{
    internal GitCertificateX509(X509Certificate2 certificate, X509Chain? chain, SslPolicyErrors policyErrors)
    {
        this.Certificate = certificate;
        this.Chain = chain;
        this.PolicyErrors = policyErrors;
    }

    /// <summary>
    /// The certificate. It is disposed after the callback returns; copy it to keep it.
    /// </summary>
    public X509Certificate2 Certificate { get; }

    /// <summary>
    /// The chain built by the default validation, if any.
    /// </summary>
    public X509Chain? Chain { get; }

    /// <summary>
    /// Why the default validation failed, or <see cref="SslPolicyErrors.None"/>.
    /// </summary>
    public SslPolicyErrors PolicyErrors { get; }

    /// <summary>
    /// The DER encoding of the certificate.
    /// </summary>
    public ReadOnlyMemory<byte> RawData => this.Certificate.RawData;
}

/// <summary>
/// The kinds of host key hash in a <see cref="GitCertificateHostKey"/>.
/// </summary>
[Flags]
public enum GitCertificateHostKeyHashes
{
    MD5 = 1 << 0,
    SHA1 = 1 << 1,
    SHA256 = 1 << 2,
    Raw = 1 << 3
}

/// <summary>
/// The kind of a raw SSH host key.
/// </summary>
public enum GitCertificateHostKeyType
{
    Unknown = 0,
    RSA = 1,
    DSS = 2,
    ECDSA256 = 3,
    ECDSA384 = 4,
    ECDSA521 = 5,
    ED25519 = 6
}

/// <summary>
/// An SSH server's host key.
/// </summary>
/// <remarks>SSH is not implemented yet; the type exists so the API is in place.</remarks>
[PublicAPI]
public sealed class GitCertificateHostKey : GitCertificate
{
    internal GitCertificateHostKey(
        GitCertificateHostKeyHashes available,
        ReadOnlyMemory<byte> md5,
        ReadOnlyMemory<byte> sha1,
        ReadOnlyMemory<byte> sha256,
        GitCertificateHostKeyType rawType,
        ReadOnlyMemory<byte> rawKey)
    {
        this.Available = available;
        this.MD5 = md5;
        this.SHA1 = sha1;
        this.SHA256 = sha256;
        this.RawType = rawType;
        this.RawKey = rawKey;
    }

    /// <summary>Which of the hashes and the raw key are filled in.</summary>
    public GitCertificateHostKeyHashes Available { get; }

    public ReadOnlyMemory<byte> MD5 { get; }

    public ReadOnlyMemory<byte> SHA1 { get; }

    public ReadOnlyMemory<byte> SHA256 { get; }

    public GitCertificateHostKeyType RawType { get; }

    public ReadOnlyMemory<byte> RawKey { get; }
}
