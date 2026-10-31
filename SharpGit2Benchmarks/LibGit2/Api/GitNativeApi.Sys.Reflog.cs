using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

#pragma warning disable IDE1006, CA1401

namespace SharpGit2Benchmarks.LibGit2;

public static unsafe partial class GitNativeApi
{

    /// <summary>
    /// Native Signature: <c>void git_reflog_entry__free(git_reflog_entry *entry)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_reflog_entry__free(Git2.RefLogEntry* entry);
}
