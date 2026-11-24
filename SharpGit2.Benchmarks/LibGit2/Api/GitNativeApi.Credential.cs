#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// Create a "default" credential usable for Negotiate mechanisms like NTLM or Kerberos authentication.
    /// </summary>
    /// <param name="credential_out">The newly created credential object.</param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_credential_default_new(Git2.Credential** credential_out);

    /// <summary>
    /// Free a credential.
    /// </summary>
    /// <param name="credential">the object to free</param>
    /// <remarks>
    /// This is only necessary if you own the object; that is, if you are a transport.
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_credential_free(Git2.Credential* credential);

    /// <summary>
    /// Return the username associated with a credential object.
    /// </summary>
    /// <param name="credential">object to check</param>
    /// <returns>the credential username, or NULL if not applicable</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_credential_get_username(Git2.Credential* credential);

    /// <summary>
    /// Check whether a credential object contains username information.
    /// </summary>
    /// <param name="credential">object to check</param>
    /// <returns>1 if the credential object has non-NULL username, 0 otherwise</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [return: MarshalAs(UnmanagedType.I4)]
    public static partial bool git_credential_has_username(Git2.Credential* credential);

    /// <summary>
    /// Create an ssh key credential with a custom signing function.
    /// </summary>
    /// <param name="credential_out">The newly created credential object.</param>
    /// <param name="username">Username to use to authenticate</param>
    /// <param name="public_key">The bytes of the public key.</param>
    /// <param name="public_key_length">The length of the public key in bytes.</param>
    /// <param name="sign_callback">The callback method to sign the data during the challenge.</param>
    /// <param name="payload">Additional data to pass to the callback.</param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// This lets you use your own function to sign the challenge.
    /// 
    /// This function and its credential type is provided for completeness and wraps <c>libssh2_userauth_publickey()</c>,
    /// which is undocumented. The supplied credential parameter will be internally duplicated.
    /// </remarks>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_credential_ssh_custom_new(
        Git2.Credential** credential_out,
        string username,
        byte* public_key,
        nuint public_key_length,
        delegate* unmanaged[Cdecl]<void*, byte**, nuint*, byte*, nuint, void**, int> sign_callback,
        nint payload);

    /// <summary>
    /// Create a new ssh keyboard-interactive based credential object.
    /// The supplied credential parameter will be internally duplicated.
    /// </summary>
    /// <param name="credential_out">The newly created credential object.</param>
    /// <param name="username">Username to use to authenticate.</param>
    /// <param name="prompt_callback">The callback method used for prompts.</param>
    /// <param name="payload">Additional data to pass to the callback.</param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_credential_ssh_interactive_new(
        Git2.Credential** credential_out,
        string username,
        delegate* unmanaged[Cdecl]<byte*, int, byte*, int, int, void*, void*, void**, void> prompt_callback,
        void* payload);

    /// <summary>
    /// Create a new ssh key credential object used for querying an ssh-agent.
    /// The supplied credential parameter will be internally duplicated.
    /// </summary>
    /// <param name="credential_out">The newly created credential object.</param>
    /// <param name="username">Username to use to authenticate</param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_credential_ssh_key_from_agent(
        Git2.Credential** credential_out,
        string username);

    /// <summary>
    /// Create a new ssh key credential object reading the keys from memory.
    /// </summary>
    /// <param name="credential_out">The newly created credential object.</param>
    /// <param name="username">Username to use to authenticate.</param>
    /// <param name="public_key">The public key of the credential.</param>
    /// <param name="private_key">The private key of the credential.</param>
    /// <param name="pass_phrase">The passphrase of the credential.</param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_credential_ssh_key_memory_new(
        Git2.Credential** credential_out,
        string username,
        string? public_key,
        string private_key,
        string? pass_phrase);

    /// <summary>
    /// Create a new passphrase-protected ssh key credential object. The supplied credential parameter will be internally duplicated.
    /// </summary>
    /// <param name="credential_out">The newly created credential object.</param>
    /// <param name="username">Username to use to authenticate</param>
    /// <param name="public_key">The path to the public key of the credential.</param>
    /// <param name="private_key">The path to the private key of the credential.</param>
    /// <param name="pass_phrase">The passphrase of the credential.</param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_credential_ssh_key_new(
        Git2.Credential** credential_out,
        string username,
        string? public_key,
        string private_key,
        string? pass_phrase);

    /// <summary>
    /// Create a credential to specify a username.
    /// </summary>
    /// <param name="credential_out">The newly created credential object.</param>
    /// <param name="username">The username to authenticate with</param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// This is used with ssh authentication to query for the username if none is specified in the url.
    /// </remarks>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_credential_username_new(Git2.Credential** credential_out, string username);

    /// <summary>
    /// Stock callback usable as a git_credential_acquire_cb.
    /// This calls <see cref="git_credential_userpass_plaintext_new(Git2.Credential**, string, string)"/> unless the
    /// protocol has not specified <see cref="GitCredentialType.UserPassPlainText"/>
    /// as an allowed type.
    /// </summary>
    /// <remarks>
    /// The payload provided when specifying this callback is interpreted as a <see cref="Native.GitCredentialUserPassPayload"/> pointer.
    /// <br/><br/>
    /// This is provided as a function pointer to allow passing it as a parameter to certain libgit2 methods.
    /// </remarks>
    public static readonly delegate* unmanaged[Cdecl]<Git2.Credential**, byte*, byte*, GitCredentialType, nint, int> git_credential_userpass;

    /// <summary>
    /// Create a new plain-text username and password credential object. The supplied credential parameter will be internally duplicated.
    /// </summary>
    /// <param name="credential_out">The newly created credential object.</param>
    /// <param name="username">The username of the credential.</param>
    /// <param name="password">The password of the credential.</param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_credential_userpass_plaintext_new(Git2.Credential** credential_out, string username, string password);
}
