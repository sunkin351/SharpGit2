#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// Sets the system tracing configuration to the specified level with the specified callback.
    /// When system events occur at a level equal to, or lower than, the given level they will be
    /// reported to the given callback.
    /// </summary>
    /// <param name="level">Level to set tracing to</param>
    /// <param name="">Function to call with trace data</param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_trace_set(GitTraceLevel level, delegate* unmanaged[Cdecl]<GitTraceLevel, byte*, void> callback);
}
