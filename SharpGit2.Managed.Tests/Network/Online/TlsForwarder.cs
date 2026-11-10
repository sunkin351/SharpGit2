using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace SharpGit2.Managed.Tests.Network.Online;

/// <summary>
/// A minimal HTTPS front end for the online tests: accepts TLS connections on a local port with a throwaway
/// self-signed certificate and passes the decrypted bytes to a plain HTTP server (the Forgejo test instance).
/// </summary>
/// <remarks>
/// The certificate only exists in memory and is never added to a trust store, so clients always see it as
/// untrusted, which is what the certificate tests need. The forwarder runs until the test process exits.
/// </remarks>
internal sealed class TlsForwarder
{
    private readonly TcpListener listener;
    private readonly X509Certificate2 certificate;
    private readonly string targetHost;
    private readonly int targetPort;

    private TlsForwarder(Uri target)
    {
        this.targetHost = target.Host;
        this.targetPort = target.Port;
        this.certificate = CreateCertificate();

        this.listener = new TcpListener(IPAddress.Loopback, 0);
        this.listener.Start();

        this.Url = $"https://localhost:{((IPEndPoint)this.listener.LocalEndpoint).Port}";
    }

    /// <summary>
    /// The HTTPS base URL that forwards to the target.
    /// </summary>
    public string Url { get; }

    /// <summary>
    /// Starts forwarding HTTPS connections to <paramref name="target"/>, an <c>http://</c> URL.
    /// </summary>
    public static TlsForwarder Start(Uri target)
    {
        if (target.Scheme != Uri.UriSchemeHttp)
        {
            throw new ArgumentException($"Can only forward to an http:// server, not '{target}'.", nameof(target));
        }

        var forwarder = new TlsForwarder(target);
        _ = Task.Run(forwarder.AcceptLoopAsync);

        return forwarder;
    }

    private async Task AcceptLoopAsync()
    {
        while (true)
        {
            TcpClient client;

            try
            {
                client = await this.listener.AcceptTcpClientAsync();
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (SocketException)
            {
                continue;
            }

            _ = Task.Run(() => this.ForwardAsync(client));
        }
    }

    private async Task ForwardAsync(TcpClient client)
    {
        using (client)
        await using (var tls = new SslStream(client.GetStream()))
        {
            try
            {
                await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = this.certificate });
            }
            catch (Exception ex) when (ex is IOException or AuthenticationException or SocketException)
            {
                // Expected whenever a test makes the client reject the certificate
                return;
            }

            using var upstream = new TcpClient();

            try
            {
                await upstream.ConnectAsync(this.targetHost, this.targetPort);
            }
            catch (SocketException)
            {
                return;
            }

            var plain = upstream.GetStream();

            // Either side closing ends the connection; disposing both streams stops the other copy
            await Task.WhenAny(CopyAsync(tls, plain), CopyAsync(plain, tls));
        }
    }

    private static async Task CopyAsync(Stream source, Stream destination)
    {
        try
        {
            await source.CopyToAsync(destination);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or SocketException)
        {
            // The other direction closed the connection
        }
    }

    private static X509Certificate2 CreateCertificate()
    {
        using var key = RSA.Create(2048);

        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1", "Server Authentication")], false));

        var now = DateTimeOffset.UtcNow;
        using var certificate = request.CreateSelfSigned(now.AddDays(-1), now.AddDays(1));

        // Round trip through PKCS#12 so the private key is usable by SslStream on every platform
        return X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pkcs12), null);
    }
}
