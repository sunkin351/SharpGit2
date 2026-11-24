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
    /// <param name="idx"></param>
    /// <param name="options"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_stash_apply(
        Git2.Repository* repository,
        nuint idx,
        GitStashApplyOptions* options);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="repository"></param>
    /// <param name="idx"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_stash_drop(
        Git2.Repository* repository,
        nuint idx);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="repository"></param>
    /// <param name="callback"></param>
    /// <param name="payload"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_stash_foreach(
        Git2.Repository* repository,
        delegate* unmanaged[Cdecl]<nuint, byte*, GitObjectID*, nint, int> callback,
        nint payload);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="repository"></param>
    /// <param name="idx"></param>
    /// <param name="options"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_stash_pop(
        Git2.Repository* repository,
        nuint idx,
        GitStashApplyOptions* options);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="id_out"></param>
    /// <param name="repository"></param>
    /// <param name="stasher"></param>
    /// <param name="message"></param>
    /// <param name="flags"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_stash_save(
        GitObjectID* id_out,
        Git2.Repository* repository,
        GitSignature* stasher,
        string? message,
        GitStashFlags flags);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="id_out"></param>
    /// <param name="repository"></param>
    /// <param name="options"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_stash_save_with_opts(
        GitObjectID* id_out,
        Git2.Repository* repository,
        GitStashSaveOptions* options);

    /// <summary>
    /// Native Signature: <c>int git_stash_apply_options_init(git_stash_apply_options *opts, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_stash_apply_options_init(GitStashApplyOptions* opts, uint version);

    /// <summary>
    /// Native Signature: <c>int git_stash_save_options_init(git_stash_save_options *opts, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_stash_save_options_init(GitStashSaveOptions* opts, uint version);
}
