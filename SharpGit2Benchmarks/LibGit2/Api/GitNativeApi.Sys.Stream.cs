using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2Benchmarks.LibGit2.Native;

#pragma warning disable IDE1006, CA1401

namespace SharpGit2Benchmarks.LibGit2;

public static unsafe partial class GitNativeApi
{
    /// <summary>
    /// Native Signature: <c>int git_stream_register(git_stream_t type, git_stream_registration *registration)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_stream_register(GitStreamType type, GitStreamRegistration* registration);

    /// <summary>
    /// Native Signature: <c>int git_stream_register_tls(git_stream_cb ctor)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_stream_register_tls(delegate* unmanaged[Cdecl]<void**, byte*, byte*, int> ctor);
}
