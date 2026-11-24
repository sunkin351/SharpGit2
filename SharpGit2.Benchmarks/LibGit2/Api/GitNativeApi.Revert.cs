#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// 
    /// </summary>
    /// <param name="repository"></param>
    /// <param name="target"></param>
    /// <param name="options"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_revert(
        Git2.Repository* repository,
        Git2.Commit* target,
        GitRevertOptions* options);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="index_out"></param>
    /// <param name="repository"></param>
    /// <param name="revert_commit"></param>
    /// <param name="our_commit"></param>
    /// <param name="mainline"></param>
    /// <param name="merge_options"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_revert_commit(
        Git2.Index** index_out,
        Git2.Repository* repository,
        Git2.Commit* revert_commit,
        Git2.Commit* our_commit,
        uint mainline,
        GitMergeOptions* merge_options);

    /// <summary>
    /// Native Signature: <c>int git_revert_options_init(git_revert_options *opts, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_revert_options_init(GitRevertOptions* opts, uint version);
}
