#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{
    /// <summary>
    /// Native Signature: <c>int git_smart_subtransport_git(git_smart_subtransport **out, git_transport *owner, void *param)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_smart_subtransport_git(Git2.SmartSubtransport** smart_out, Git2.Transport* owner, nint param);

    /// <summary>
    /// Native Signature: <c>int git_smart_subtransport_http(git_smart_subtransport **out, git_transport *owner, void *param)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_smart_subtransport_http(Git2.SmartSubtransport** smart_out, Git2.Transport* owner, nint param);

    /// <summary>
    /// Native Signature: <c>int git_smart_subtransport_ssh(git_smart_subtransport **out, git_transport *owner, void *param)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_smart_subtransport_ssh(Git2.SmartSubtransport** smart_out, Git2.Transport* owner, nint param);


    /// <summary>
    /// Native Signature: <c>int git_transport_init(git_transport *opts, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_transport_init(Git2.Transport* opts, uint version);

    /// <summary>
    /// Native Signature: <c>int git_transport_local(git_transport **out, git_remote *owner, void *payload)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_transport_local(Git2.Transport** transport_out, Git2.Remote* owner, nint payload);

    /// <summary>
    /// Native Signature: <c>int git_transport_new(git_transport **out, git_remote *owner, const char *url)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_transport_new(Git2.Transport** transport_out, Git2.Remote* owner, string url);

    /// <summary>
    /// Native Signature: <c>int git_transport_register(const char *prefix, git_transport_cb cb, void *param)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_transport_register(string prefix, delegate* unmanaged[Cdecl]<Git2.Transport**, Git2.Remote*, nint, int> cb, nint param);

    /// <summary>
    /// Native Signature: <c>int git_transport_remote_connect_options(git_remote_connect_options *out, git_transport *transport)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_transport_remote_connect_options(GitRemoteConnectOptions* transport_out, Git2.Transport* transport);

    /// <summary>
    /// Native Signature: <c>int git_transport_smart(git_transport **out, git_remote *owner, void *payload)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_transport_smart(Git2.Transport** transport_out, Git2.Remote* owner, nint payload);

    /// <summary>
    /// Native Signature: <c>int git_transport_smart_certificate_check(git_transport *transport, git_cert *cert, int valid, const char *hostname)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int git_transport_smart_certificate_check(Git2.Transport* transport, Git2.Certificate* cert, int valid, string hostname);

    /// <summary>
    /// Native Signature: <c>int git_transport_smart_credentials(git_credential **out, git_transport *transport, const char *user, int methods)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_transport_smart_credentials(Git2.Credential** transport_out, Git2.Transport* transport, string user, int methods);

    /// <summary>
    /// Native Signature: <c>int git_transport_ssh_with_paths(git_transport **out, git_remote *owner, void *payload)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_transport_ssh_with_paths(Git2.Transport** transport_out, Git2.Remote* owner, nint payload);

    /// <summary>
    /// Native Signature: <c>int git_transport_unregister(const char *prefix)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_transport_unregister(string prefix);
}
