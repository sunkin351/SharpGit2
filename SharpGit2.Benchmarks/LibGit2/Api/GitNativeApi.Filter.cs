#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// 
    /// </summary>
    /// <param name="result_out"></param>
    /// <param name="filters"></param>
    /// <param name="blob"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_filter_list_apply_to_blob(GitBuffer* result_out, Git2.FilterList* filters, Git2.Blob* blob);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="result_out"></param>
    /// <param name="filters"></param>
    /// <param name="repository"></param>
    /// <param name="path"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_filter_list_apply_to_file(GitBuffer* result_out, Git2.FilterList* filters, Git2.Repository* repository, string path);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="filters"></param>
    /// <param name="name"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [return: MarshalAs(UnmanagedType.I4)]
    public static partial bool git_filter_list_contains(Git2.FilterList* filters, string name);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="filters"></param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_filter_list_free(Git2.FilterList* filters);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="filters"></param>
    /// <param name="repository"></param>
    /// <param name="blob"></param>
    /// <param name="path"></param>
    /// <param name="mode"></param>
    /// <param name="flags"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_filter_list_load(
        Git2.FilterList** filters,
        Git2.Repository* repository,
        Git2.Blob* blob,
        string path,
        GitFilterMode mode,
        GitFilterFlags flags);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="filters"></param>
    /// <param name="repository"></param>
    /// <param name="blob"></param>
    /// <param name="path"></param>
    /// <param name="mode"></param>
    /// <param name="options"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_filter_list_load_ext(
        Git2.FilterList** filters,
        Git2.Repository* repository,
        Git2.Blob* blob,
        string path,
        GitFilterMode mode,
        GitFilterOptions* options);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="filters"></param>
    /// <param name="blob"></param>
    /// <param name="target"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_filter_list_stream_blob(
        Git2.FilterList* filters,
        Git2.Blob* blob,
        GitWriteStream* target);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="filters"></param>
    /// <param name="buffer"></param>
    /// <param name="length"></param>
    /// <param name="target"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_filter_list_stream_buffer(
        Git2.FilterList* filters,
        byte* buffer,
        nuint length,
        GitWriteStream* target);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="filters"></param>
    /// <param name="repository"></param>
    /// <param name="path"></param>
    /// <param name="target"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_filter_list_stream_file(
        Git2.FilterList* filters,
        Git2.Repository* repository,
        string path,
        GitWriteStream* target);

    /// <summary>
    /// Native Signature: <c>int git_filter_list_apply_to_buffer(git_buf *out, git_filter_list *filters, const char *in, size_t in_len)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_filter_list_apply_to_buffer(GitBuffer* filter_out, Git2.FilterList* filters, string input, nuint in_len);
}
