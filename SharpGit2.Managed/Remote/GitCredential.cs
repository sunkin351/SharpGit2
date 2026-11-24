using System.Net;

using JetBrains.Annotations;

namespace SharpGit2.Managed.Remote;

/// <summary>
/// The kinds of credential a server accepts.
/// </summary>
[Flags]
public enum GitCredentialType : uint
{
    /// <summary>
    /// A user name and password (HTTP Basic, NTLM or Digest). See <see cref="GitUserPassCredential"/>.
    /// </summary>
    UserPassPlaintext = 1,

    /// <summary>
    /// An SSH key read from files. See <see cref="GitSshKeyCredential"/>.
    /// </summary>
    SSHKey = 1 << 1,

    /// <summary>
    /// An SSH key with a custom signing callback. See <see cref="GitSshCustomCredential"/>.
    /// </summary>
    SSHCustom = 1 << 2,

    /// <summary>
    /// The current user's own identity, for NTLM or Negotiate (Kerberos). See <see cref="GitDefaultCredential"/>.
    /// </summary>
    Default = 1 << 3,

    /// <summary>
    /// SSH keyboard-interactive authentication. See <see cref="GitSshInteractiveCredential"/>.
    /// </summary>
    SSHInteractive = 1 << 4,

    /// <summary>
    /// Only a user name. See <see cref="GitUsernameCredential"/>.
    /// </summary>
    /// <remarks>
    /// Used as a pre-authentication step when the transport (e.g. SSH with no user name in its URL) does not know
    /// which user name to use.
    /// </remarks>
    Username = 1 << 5,

    /// <summary>
    /// An SSH key held in memory. See <see cref="GitSshKeyMemoryCredential"/>.
    /// </summary>
    SSHMemory = 1 << 6
}

/// <summary>
/// Which server a credential is requested for.
/// </summary>
public enum GitCredentialTarget
{
    /// <summary>The git server (HTTP 401).</summary>
    Remote,

    /// <summary>The proxy server (HTTP 407).</summary>
    Proxy
}

/// <summary>
/// A credential returned from <see cref="IGitRemoteCallbacks.GetCredentialsAsync"/> or
/// <see cref="GitProxyOptions.Credentials"/>.
/// </summary>
[PublicAPI]
public abstract class GitCredential
{
    private protected GitCredential()
    {
    }

    /// <summary>
    /// The kind of credential.
    /// </summary>
    public abstract GitCredentialType Type { get; }

    /// <summary>
    /// The user name the credential is for, if it has one.
    /// </summary>
    public virtual string? Username => null;

    /// <summary>
    /// Whether this credential can be used where <paramref name="allowedTypes"/> are accepted.
    /// </summary>
    internal virtual bool IsAllowed(GitCredentialType allowedTypes) => (allowedTypes & this.Type) != 0;
}

/// <summary>
/// A user name and password. Over HTTP it is sent with Basic authentication, or used for NTLM or Digest when the
/// server asks for those.
/// </summary>
/// <remarks>
/// For servers that use personal access tokens (GitHub, Gitea, Forgejo, GitLab, ...) pass the token as the
/// password.
/// </remarks>
[PublicAPI]
public sealed class GitUserPassCredential : GitCredential
{
    /// <summary>Creates a user name and password credential.</summary>
    /// <param name="username">The user name.</param>
    /// <param name="password">The password, or a personal access token.</param>
    public GitUserPassCredential(string username, string password)
    {
        ArgumentNullException.ThrowIfNull(username);
        ArgumentNullException.ThrowIfNull(password);

        this.Username = username;
        this.Password = password;
    }

    /// <inheritdoc/>
    public override GitCredentialType Type => GitCredentialType.UserPassPlaintext;

    /// <inheritdoc/>
    public override string Username { get; }

    /// <summary>The password, or personal access token.</summary>
    public string Password { get; }

    /// <summary>Returns the type and user name of the credential, without the password.</summary>
    public override string ToString() => $"{nameof(GitUserPassCredential)} {{ Username = {this.Username} }}";

    /// <summary>
    /// Answers a credential request with a user name and password: a <see cref="GitUserPassCredential"/>, or a
    /// <see cref="GitUsernameCredential"/> when the server asks for just a user name (SSH's first step).
    /// </summary>
    /// <remarks>
    /// The user name is <paramref name="username"/>, or else the one in the URL
    /// (<see cref="GitCredentialRequest.UsernameFromUrl"/>);
    /// a password in the URL has already been tried and rejected by the time the callback is asked, so it's ignored.
    /// The same credential is returned every time it's asked, even after it was rejected.
    /// </remarks>
    /// <param name="request">The credential request.</param>
    /// <param name="username">The user name, or null to use the one in the URL.</param>
    /// <param name="password">The password (or access token).</param>
    /// <returns>
    /// The credential, or null (giving up, which fails the operation) when there's no user name or the server accepts neither
    /// a user name nor a user name and password.
    /// </returns>
    public static GitCredential? FromRequest(GitCredentialRequest request, string? username, string password)
    {
        ArgumentNullException.ThrowIfNull(password);

        // The user name comes from the payload when given, else from the URL; with neither, there is no credential.
        string? effectiveUsername = username ?? request.UsernameFromUrl;

        if (effectiveUsername == null)
        {
            return null;
        }

        if ((request.AllowedTypes & GitCredentialType.Username) != 0)
        {
            return new GitUsernameCredential(effectiveUsername);
        }

        if ((request.AllowedTypes & GitCredentialType.UserPassPlaintext) == 0)
        {
            return null;
        }

        return new GitUserPassCredential(effectiveUsername, password);
    }

    /// <summary>
    /// A credential callback (for <see cref="IGitRemoteCallbacks.GetCredentialsAsync"/> or
    /// <see cref="GitProxyOptions.Credentials"/>) that answers with <see cref="FromRequest"/>.
    /// </summary>
    /// <param name="username">The user name, or null to use the one in the URL.</param>
    /// <param name="password">The password (or access token).</param>
    public static GitCredentialAcquireCallback Callback(string? username, string password)
    {
        ArgumentNullException.ThrowIfNull(password);

        return (request, _) => ValueTask.FromResult(FromRequest(request, username, password));
    }
}

/// <summary>
/// The current user's own identity, for servers using NTLM or Negotiate (Kerberos). Maps to
/// <see cref="CredentialCache.DefaultNetworkCredentials"/>.
/// </summary>
[PublicAPI]
public sealed class GitDefaultCredential : GitCredential
{
    /// <inheritdoc/>
    public override GitCredentialType Type => GitCredentialType.Default;
}

/// <summary>
/// Only a user name, for transports that need one before authenticating (SSH). HTTP does not use it.
/// </summary>
[PublicAPI]
public sealed class GitUsernameCredential : GitCredential
{
    /// <summary>Creates a user name credential.</summary>
    /// <param name="username">The user name.</param>
    public GitUsernameCredential(string username)
    {
        ArgumentNullException.ThrowIfNull(username);

        this.Username = username;
    }

    /// <inheritdoc/>
    public override GitCredentialType Type => GitCredentialType.Username;

    /// <inheritdoc/>
    public override string Username { get; }
}

/// <summary>
/// Hands authentication to .NET: the HTTP stack asks <see cref="Credentials"/> for each scheme the server offers
/// (Basic, Digest, NTLM, Negotiate). Use it for a <see cref="CredentialCache"/> or other custom
/// <see cref="ICredentials"/>.
/// </summary>
/// <remarks>
/// Accepted wherever <see cref="GitCredentialType.UserPassPlaintext"/> or <see cref="GitCredentialType.Default"/>
/// is. Only HTTP transports support it.
/// </remarks>
[PublicAPI]
public sealed class GitNetworkCredential : GitCredential
{
    /// <summary>Creates a credential that hands authentication to .NET.</summary>
    /// <param name="credentials">The credentials the HTTP stack asks for each authentication scheme.</param>
    public GitNetworkCredential(ICredentials credentials)
    {
        ArgumentNullException.ThrowIfNull(credentials);

        this.Credentials = credentials;
    }

    /// <summary>The credentials the HTTP stack asks for each authentication scheme.</summary>
    public ICredentials Credentials { get; }

    /// <inheritdoc/>
    public override GitCredentialType Type => GitCredentialType.UserPassPlaintext | GitCredentialType.Default;
}

/// <summary>
/// An SSH key read from files.
/// </summary>
/// <remarks>SSH is not implemented yet; the type exists so the API is in place.</remarks>
[PublicAPI]
public sealed class GitSshKeyCredential : GitCredential
{
    /// <summary>Creates an SSH key credential from key files.</summary>
    /// <param name="username">The user name.</param>
    /// <param name="publicKeyPath">The path of the public key file, or <see langword="null"/> to derive it from the private key.</param>
    /// <param name="privateKeyPath">The path of the private key file.</param>
    /// <param name="passphrase">The passphrase of the private key, or <see langword="null"/> if it has none.</param>
    public GitSshKeyCredential(string username, string? publicKeyPath, string privateKeyPath, string? passphrase)
    {
        ArgumentNullException.ThrowIfNull(username);
        ArgumentNullException.ThrowIfNull(privateKeyPath);

        this.Username = username;
        this.PublicKeyPath = publicKeyPath;
        this.PrivateKeyPath = privateKeyPath;
        this.Passphrase = passphrase;
    }

    /// <inheritdoc/>
    public override GitCredentialType Type => GitCredentialType.SSHKey;

    /// <inheritdoc/>
    public override string Username { get; }

    /// <summary>The path of the public key file, or <see langword="null"/> to derive it from the private key.</summary>
    public string? PublicKeyPath { get; }

    /// <summary>The path of the private key file.</summary>
    public string PrivateKeyPath { get; }

    /// <summary>The passphrase of the private key, or <see langword="null"/> if it has none.</summary>
    public string? Passphrase { get; }
}

/// <summary>
/// An SSH key held in memory.
/// </summary>
/// <remarks>SSH is not implemented yet; the type exists so the API is in place.</remarks>
[PublicAPI]
public sealed class GitSshKeyMemoryCredential : GitCredential
{
    /// <summary>Creates an SSH key credential from keys held in memory.</summary>
    /// <param name="username">The user name.</param>
    /// <param name="publicKey">The public key, or <see langword="null"/> to derive it from the private key.</param>
    /// <param name="privateKey">The private key.</param>
    /// <param name="passphrase">The passphrase of the private key, or <see langword="null"/> if it has none.</param>
    public GitSshKeyMemoryCredential(string username, string? publicKey, string privateKey, string? passphrase)
    {
        ArgumentNullException.ThrowIfNull(username);
        ArgumentNullException.ThrowIfNull(privateKey);

        this.Username = username;
        this.PublicKey = publicKey;
        this.PrivateKey = privateKey;
        this.Passphrase = passphrase;
    }

    /// <inheritdoc/>
    public override GitCredentialType Type => GitCredentialType.SSHMemory;

    /// <inheritdoc/>
    public override string Username { get; }

    /// <summary>The public key, or <see langword="null"/> to derive it from the private key.</summary>
    public string? PublicKey { get; }

    /// <summary>The private key.</summary>
    public string PrivateKey { get; }

    /// <summary>The passphrase of the private key, or <see langword="null"/> if it has none.</summary>
    public string? Passphrase { get; }
}

/// <summary>
/// One prompt of an SSH keyboard-interactive exchange.
/// </summary>
public readonly record struct GitSshInteractivePrompt(string Text, bool Echo);

/// <summary>
/// Answers the prompts of an SSH keyboard-interactive exchange; returns one response per prompt.
/// </summary>
public delegate string[] GitSshInteractiveCallback(string name, string instruction, IReadOnlyList<GitSshInteractivePrompt> prompts);

/// <summary>
/// SSH keyboard-interactive authentication.
/// </summary>
/// <remarks>SSH is not implemented yet; the type exists so the API is in place.</remarks>
[PublicAPI]
public sealed class GitSshInteractiveCredential : GitCredential
{
    /// <summary>Creates an SSH keyboard-interactive credential.</summary>
    /// <param name="username">The user name.</param>
    /// <param name="prompt">Answers the prompts of the server.</param>
    public GitSshInteractiveCredential(string username, GitSshInteractiveCallback prompt)
    {
        ArgumentNullException.ThrowIfNull(username);
        ArgumentNullException.ThrowIfNull(prompt);

        this.Username = username;
        this.Prompt = prompt;
    }

    /// <inheritdoc/>
    public override GitCredentialType Type => GitCredentialType.SSHInteractive;

    /// <inheritdoc/>
    public override string Username { get; }

    /// <summary>Answers the prompts of the server.</summary>
    public GitSshInteractiveCallback Prompt { get; }
}

/// <summary>
/// Signs data for SSH public-key authentication with a key the caller holds (e.g. in an agent or hardware token).
/// </summary>
public delegate byte[] GitSshSignCallback(ReadOnlySpan<byte> data);

/// <summary>
/// An SSH public key with a custom signing callback.
/// </summary>
/// <remarks>SSH is not implemented yet; the type exists so the API is in place.</remarks>
[PublicAPI]
public sealed class GitSshCustomCredential : GitCredential
{
    /// <summary>Creates an SSH credential that signs with a callback.</summary>
    /// <param name="username">The user name.</param>
    /// <param name="publicKey">The public key, in the SSH wire format.</param>
    /// <param name="sign">Signs the data the server sends.</param>
    public GitSshCustomCredential(string username, byte[] publicKey, GitSshSignCallback sign)
    {
        ArgumentNullException.ThrowIfNull(username);
        ArgumentNullException.ThrowIfNull(publicKey);
        ArgumentNullException.ThrowIfNull(sign);

        this.Username = username;
        this.PublicKey = publicKey;
        this.Sign = sign;
    }

    /// <inheritdoc/>
    public override GitCredentialType Type => GitCredentialType.SSHCustom;

    /// <inheritdoc/>
    public override string Username { get; }

    /// <summary>The public key, in the SSH wire format.</summary>
    public byte[] PublicKey { get; }

    /// <summary>Signs the data the server sends.</summary>
    public GitSshSignCallback Sign { get; }
}

/// <summary>
/// Describes a request for credentials.
/// </summary>
/// <param name="Url">The URL that needs authentication, without any user name or password embedded in it.</param>
/// <param name="UsernameFromUrl">The user name embedded in the URL ("user@host"), or null.</param>
/// <param name="AllowedTypes">The kinds of credential the server accepts.</param>
/// <param name="Target">Whether the git server or the proxy is asking.</param>
/// <param name="Attempt">
/// How many times the callback has been asked for this server, counting this request: 1 the first time, 2 or more
/// after the credential it returned was rejected.
/// </param>
/// <param name="Rejected">
/// The credential the server just rejected, or null. On the first attempt this can be the user name and password
/// embedded in the URL, which are tried before the callback is asked.
/// </param>
public readonly record struct GitCredentialRequest(
    string Url,
    string? UsernameFromUrl,
    GitCredentialType AllowedTypes,
    GitCredentialTarget Target,
    int Attempt,
    GitCredential? Rejected);

/// <summary>
/// Supplies credentials. Return null to give up, which fails the operation with a
/// <see cref="GitNetAuthException"/>; throw to fail it with your own exception.
/// </summary>
/// <remarks>
/// The callback is asked again each time the server rejects what it returned, so stop returning the same
/// credential once <see cref="GitCredentialRequest.Attempt"/> shows it does not work.
/// </remarks>
public delegate ValueTask<GitCredential?> GitCredentialAcquireCallback(GitCredentialRequest request, CancellationToken cancellationToken);
