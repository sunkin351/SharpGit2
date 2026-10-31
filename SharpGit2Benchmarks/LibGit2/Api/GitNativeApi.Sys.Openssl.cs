using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

#pragma warning disable IDE1006, CA1401

namespace SharpGit2Benchmarks.LibGit2;

public static unsafe partial class GitNativeApi
{
    /// <summary>
    /// Native Signature: <c>int git_openssl_set_locking(void)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_openssl_set_locking();
}
