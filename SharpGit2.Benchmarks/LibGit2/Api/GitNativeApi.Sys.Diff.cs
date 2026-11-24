#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{
    /// <summary>
    /// Native Signature: <c>int git_diff_get_perfdata(git_diff_perfdata *out, const git_diff *diff)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_diff_get_perfdata(GitDiffPerformanceData* diff_out, Git2.Diff* diff);

    /// <summary>
    /// Native Signature: <c>int git_status_list_get_perfdata(git_diff_perfdata *out, const git_status_list *status)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_status_list_get_perfdata(GitDiffPerformanceData* status_out, Git2.StatusList* status);
}
