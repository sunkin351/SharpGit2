#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// 
    /// </summary>
    /// <param name="builder"></param>
    /// <param name="cb"></param>
    /// <param name="payload"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_packbuilder_foreach(
        Git2.PackBuilder* builder,
        delegate* unmanaged[Cdecl]<void*, nuint, nint, int> cb,
        nint payload);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="builder"></param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_packbuilder_free(Git2.PackBuilder* builder);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="builder"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitObjectID* git_packbuilder_hash(Git2.PackBuilder* builder);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="builder"></param>
    /// <param name="id"></param>
    /// <param name="name"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_packbuilder_insert(
        Git2.PackBuilder* builder,
        GitObjectID* id,
        string? name);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="builder"></param>
    /// <param name="id"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_packbuilder_insert_commit(
        Git2.PackBuilder* builder,
        GitObjectID* id);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="builder"></param>
    /// <param name="id"></param>
    /// <param name="name"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_packbuilder_insert_recur(
        Git2.PackBuilder* builder,
        GitObjectID* id,
        string? name);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="builder"></param>
    /// <param name="id"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_packbuilder_insert_tree(
        Git2.PackBuilder* builder,
        GitObjectID* id);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="builder"></param>
    /// <param name="walk"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_packbuilder_insert_walk(
        Git2.PackBuilder* builder,
        Git2.RevWalk* walk);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="builder"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_packbuilder_name(Git2.PackBuilder* builder);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="builder_out"></param>
    /// <param name="repository"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_packbuilder_new(Git2.PackBuilder** builder_out, Git2.Repository* repository);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="builder"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial nuint git_packbuilder_object_count(Git2.PackBuilder* builder);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="builder"></param>
    /// <param name="progress_cb"></param>
    /// <param name="payload"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_packbuilder_set_callbacks(
        Git2.PackBuilder* builder,
        delegate* unmanaged[Cdecl]<int, uint, uint, nint, int> progress_cb,
        nint payload);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="builder"></param>
    /// <param name="thread_count"></param>
    /// <returns>The number of threads that will be used</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial uint git_packbuilder_set_threads(Git2.PackBuilder* builder, uint thread_count);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="builder"></param>
    /// <param name="path"></param>
    /// <param name="mode"></param>
    /// <param name="progress_cb"></param>
    /// <param name="payload"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_packbuilder_write(
        Git2.PackBuilder* builder,
        string path,
        uint mode,
        delegate* unmanaged[Cdecl]<GitIndexerProgress*, nint, int> progress_cb,
        nint payload);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="buffer"></param>
    /// <param name="builder"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_packbuilder_write_buf(
        GitBuffer* buffer,
        Git2.PackBuilder* builder);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="builder"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial nuint git_packbuilder_written(Git2.PackBuilder* builder);
}
