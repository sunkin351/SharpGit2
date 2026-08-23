using JetBrains.Annotations;

namespace SharpGit2.Managed.Remote;

[Flags]
public enum GitCredentialType : uint
{
    /// <summary>
    /// A vanilla user/password request
    /// </summary>
    UserPassPlaintext = 1,

    /// <summary>
    /// An SSH key-based authentication request
    /// </summary>
    SSHKey = 1 << 1,

    /// <summary>
    /// An SSH public-key request whose signature is made by a callback the caller supplies.
    /// </summary>
    SSHCustom = 1 << 2,

    /// <summary>
    /// An NTLM/Negotiate-based authentication request.
    /// </summary>
    Default = 1 << 3,

    /// <summary>
    /// An SSH interactive authentication request
    /// </summary>
    SSHInteractive = 1 << 4,

    /// <summary>
    /// A credential that only supplies a user name
    /// </summary>
    /// <remarks>
    /// Used as a first step, before authentication, when the transport (for example SSH, with no user name in the URL)
    /// does not know which user name to use.
    /// </remarks>
    Username = 1 << 5,

    /// <summary>
    /// An SSH key-based authentication request, with the keys held in memory
    /// </summary>
    /// <remarks>
    /// The keys are read from memory instead of files. SSH is not implemented yet; the type exists so the API is in place.
    /// </remarks>
    SSHMemory = 1 << 6
}

[PublicAPI]
public abstract class GitCredential
{
    public bool HasUsername { get; }

    public string Username { get; }

    public static GitCredential CreatePlaintextUserPass(string username, string password)
    {
        throw new NotImplementedException();
    }

    public static GitCredential CreateDefault()
    {
        throw new NotImplementedException();
    }

    public static GitCredential CreateUsername(string username)
    {
        throw new NotImplementedException();
    }

    // public static GitCredential CreateSSH(Renci.SshNet.AuthenticationMethod authMethod)
    // {
    //     throw new NotImplementedException();
    // }


}