#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// 
    /// </summary>
    /// <param name="ahead"></param>
    /// <param name="behind"></param>
    /// <param name="repository"></param>
    /// <param name="local"></param>
    /// <param name="upstream"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_graph_ahead_behind(
        nuint* ahead,
        nuint* behind,
        Git2.Repository* repository,
        GitObjectID* local,
        GitObjectID* upstream);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="repository"></param>
    /// <param name="commit"></param>
    /// <param name="ancestor"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int git_graph_descendant_of(
        Git2.Repository* repository,
        GitObjectID* commit,
        GitObjectID* ancestor);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="repository"></param>
    /// <param name="commit"></param>
    /// <param name="descendant_array"></param>
    /// <param name="length"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_graph_reachable_from_any(
        Git2.Repository* repository,
        GitObjectID* commit,
        GitObjectID* descendant_array,
        nuint length);
}
