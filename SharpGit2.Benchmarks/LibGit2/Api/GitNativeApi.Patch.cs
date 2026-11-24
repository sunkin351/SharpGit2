#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// 
    /// </summary>
    /// <param name="patch"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_patch_free(Git2.Patch* patch);

    /// <summary>
    /// Directly generate a patch from the difference between a blob and a buffer.
    /// </summary>
    /// <param name="patch_out">The generated patch; NULL on error</param>
    /// <param name="old_blob">Blob for old side of diff, or NULL for empty blob</param>
    /// <param name="old_as_path">Treat old blob as if it had this filename; can be NULL</param>
    /// <param name="buffer">Raw data for new side of diff, or NULL for empty</param>
    /// <param name="buffer_length">Length of raw data for new side of diff</param>
    /// <param name="buffer_as_path">Treat buffer as if it had this filename; can be NULL</param>
    /// <param name="options">Options for diff, or NULL for default options</param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// This is just like <see cref="git_diff_blob_to_buffer"/> except it generates
    /// a patch object for the difference instead of directly making callbacks.
    /// You can use the standard Git Patch accessor functions to read the patch data,
    /// and you must call <see cref="git_patch_free(Git2.Patch*)"/> on the patch when
    /// you are done.
    /// </remarks>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_patch_from_blob_and_buffer(
        Git2.Patch** patch_out,
        Git2.Blob* old_blob,
        string? old_as_path,
        void* buffer,
        nuint buffer_length,
        string? buffer_as_path,
        GitDiffOptions* options);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="patch_out"></param>
    /// <param name="old_blob"></param>
    /// <param name="old_as_path"></param>
    /// <param name="new_blob"></param>
    /// <param name="new_as_path"></param>
    /// <param name="options"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_patch_from_blobs(
        Git2.Patch** patch_out,
        Git2.Blob* old_blob,
        string? old_as_path,
        Git2.Blob* new_blob,
        string? new_as_path,
        GitDiffOptions* options);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="patch_out"></param>
    /// <param name="old_buffer"></param>
    /// <param name="old_length"></param>
    /// <param name="old_as_path"></param>
    /// <param name="new_buffer"></param>
    /// <param name="new_length"></param>
    /// <param name="new_as_path"></param>
    /// <param name="options"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_patch_from_buffers(
        Git2.Patch** patch_out,
        void* old_buffer,
        nuint old_length,
        string? old_as_path,
        void* new_buffer,
        nuint new_length,
        string? new_as_path,
        GitDiffOptions* options);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="patch_out"></param>
    /// <param name="diff"></param>
    /// <param name="idx"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_patch_from_diff(
        Git2.Patch** patch_out,
        Git2.Diff* diff,
        nuint idx);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="patch"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitDiffDelta* git_patch_get_delta(Git2.Patch* patch);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="hunk_out"></param>
    /// <param name="lines_in_hunk"></param>
    /// <param name="patch"></param>
    /// <param name="hunk_idx"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_patch_get_hunk(
        GitDiffHunk** hunk_out,
        nuint* lines_in_hunk,
        Git2.Patch* patch,
        nuint hunk_idx);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="line_out"></param>
    /// <param name="patch"></param>
    /// <param name="hunk_idx"></param>
    /// <param name="line_of_hunk"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_patch_get_line_in_hunk(
        GitDiffLine** line_out,
        Git2.Patch* patch,
        nuint hunk_idx,
        nuint line_of_hunk);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="total_context"></param>
    /// <param name="total_additions"></param>
    /// <param name="total_deletions"></param>
    /// <param name="patch"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_patch_line_stats(
        nuint* total_context,
        nuint* total_additions,
        nuint* total_deletions,
        Git2.Patch* patch);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="patch"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial nuint git_patch_num_hunks(Git2.Patch* patch);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="patch"></param>
    /// <param name="hunk_idx"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int git_patch_num_lines_in_hunk(Git2.Patch* patch, nuint hunk_idx);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="patch"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial Git2.Repository* git_patch_owner(Git2.Patch* patch);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="patch"></param>
    /// <param name="print_cb"></param>
    /// <param name="payload"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_patch_print(
        Git2.Patch* patch,
        delegate* unmanaged[Cdecl]<GitDiffDelta*, GitDiffHunk*, GitDiffLine*, nint, int> print_cb,
        nint payload);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="patch"></param>
    /// <param name="include_context"></param>
    /// <param name="include_hunk_headers"></param>
    /// <param name="include_file_headers"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial nuint git_patch_size(Git2.Patch* patch, int include_context, int include_hunk_headers, int include_file_headers);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="buffer_out"></param>
    /// <param name="patch"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_patch_to_buf(GitBuffer* buffer_out, Git2.Patch* patch);
}
