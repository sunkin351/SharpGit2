#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// Directly run a diff between a blob and a buffer.
    /// </summary>
    /// <param name="oldBlob">Blob for old side of diff, or NULL for empty blob</param>
    /// <param name="old_as_path">Treat old blob as if it had this filename; can be NULL</param>
    /// <param name="buffer">Raw data for new side of diff, or NULL for empty</param>
    /// <param name="buffer_length">Length of raw data for new side of diff</param>
    /// <param name="buffer_as_path">Treat buffer as if it had this filename; can be NULL</param>
    /// <param name="options">Options for diff, or NULL for default options</param>
    /// <param name="file_cb">Callback for "file"; made once if there is a diff; can be NULL</param>
    /// <param name="binary_cb">Callback for binary files; can be NULL</param>
    /// <param name="hunk_cb">Callback for each hunk in diff; can be NULL</param>
    /// <param name="line_cb">Callback for each line in diff; can be NULL</param>
    /// <param name="payload">Payload passed to each callback function</param>
    /// <returns>0 on success, non-zero callback return value, or error code</returns>
    /// <remarks>
    /// 
    /// </remarks>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_diff_blob_to_buffer(
        Git2.Blob* oldBlob,
        string? old_as_path,
        byte* buffer,
        nuint buffer_length,
        string? buffer_as_path,
        GitDiffOptions* options,
        delegate* unmanaged[Cdecl]<GitDiffDelta*, float, nint, int> file_cb,
        delegate* unmanaged[Cdecl]<GitDiffDelta*, GitDiffBinary*, nint, int> binary_cb,
        delegate* unmanaged[Cdecl]<GitDiffDelta*, GitDiffHunk*, nint, int> hunk_cb,
        delegate* unmanaged[Cdecl]<GitDiffDelta*, GitDiffHunk*, GitDiffLine*, nint, int> line_cb,
        nint payload);

    /// <summary>
    /// Directly run a diff between two buffers.
    /// </summary>
    /// <param name="old_buffer">Raw data for old side of diff, or NULL for empty</param>
    /// <param name="old_length">Length of the raw data for old side of the diff</param>
    /// <param name="old_as_path">Treat old buffer as if it had this filename; can be NULL</param>
    /// <param name="new_buffer">Raw data for new side of diff, or NULL for empty</param>
    /// <param name="new_length">Length of raw data for new side of diff</param>
    /// <param name="new_as_path">Treat buffer as if it had this filename; can be NULL</param>
    /// <param name="options">Options for diff, or NULL for default options</param>
    /// <param name="file_cb">Callback for "file"; made once if there is a diff; can be NULL</param>
    /// <param name="binary_cb">Callback for binary files; can be NULL</param>
    /// <param name="hunk_cb">Callback for each hunk in diff; can be NULL</param>
    /// <param name="line_cb">Callback for each line in diff; can be NULL</param>
    /// <param name="payload">Payload passed to each callback function</param>
    /// <returns>0 on success, non-zero callback return value, or error code</returns>
    /// <remarks>
    /// 
    /// </remarks>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_diff_buffers(
        void* old_buffer,
        nuint old_length,
        string? old_as_path,
        void* new_buffer,
        nuint new_length,
        string? new_as_path,
        GitDiffOptions* options,
        delegate* unmanaged[Cdecl]<GitDiffDelta*, float, nint, int> file_cb,
        delegate* unmanaged[Cdecl]<GitDiffDelta*, GitDiffBinary*, nint, int> binary_cb,
        delegate* unmanaged[Cdecl]<GitDiffDelta*, GitDiffHunk*, nint, int> hunk_cb,
        delegate* unmanaged[Cdecl]<GitDiffDelta*, GitDiffHunk*, GitDiffLine*, nint, int> line_cb,
        nint payload);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="_out"></param>
    /// <param name="repository"></param>
    /// <param name="commit"></param>
    /// <param name="patch_no"></param>
    /// <param name="total_patches"></param>
    /// <param name="flags"></param>
    /// <param name="options"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_diff_commit_as_email(
        GitBuffer* _out,
        Git2.Repository* repository,
        Git2.Commit* commit,
        nuint patch_no,
        nuint total_patches,
        uint flags,
        GitDiffOptions* options);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="diff"></param>
    /// <param name="options"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_diff_find_similar(
        Git2.Diff* diff,
        GitDiffFindOptions* options);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="diff"></param>
    /// <param name="file_cb"></param>
    /// <param name="binary_cb"></param>
    /// <param name="hunk_cb"></param>
    /// <param name="line_cb"></param>
    /// <param name="payload"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_diff_foreach(
        Git2.Diff* diff,
        delegate* unmanaged[Cdecl]<GitDiffDelta*, float, nint, int> file_cb,
        delegate* unmanaged[Cdecl]<GitDiffDelta*, GitDiffBinary*, nint, int> binary_cb,
        delegate* unmanaged[Cdecl]<GitDiffDelta*, GitDiffHunk*, nint, int> hunk_cb,
        delegate* unmanaged[Cdecl]<GitDiffDelta*, GitDiffHunk*, GitDiffLine*, nint, int> line_cb,
        nint payload);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="_out"></param>
    /// <param name="diff"></param>
    /// <param name="options"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_diff_format_email(
        GitBuffer* _out,
        Git2.Diff* diff,
        GitDiffFormatEmailOptions* options);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="diff"></param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_diff_free(Git2.Diff* diff);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="diff_out"></param>
    /// <param name="content"></param>
    /// <param name="content_length"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_diff_from_buffer(
        Git2.Diff** diff_out,
        byte* content,
        nuint content_length);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="diff"></param>
    /// <param name="idx"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitDiffDelta* git_diff_get_delta(Git2.Diff* diff, nuint idx);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="stats_out"></param>
    /// <param name="diff"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_diff_get_stats(
        Git2.DiffStats** stats_out,
        Git2.Diff* diff);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="diff_out"></param>
    /// <param name="repository"></param>
    /// <param name="old_index"></param>
    /// <param name="new_index"></param>
    /// <param name="options"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_diff_index_to_index(
        Git2.Diff** diff_out,
        Git2.Repository* repository,
        Git2.Index* old_index,
        Git2.Index* new_index,
        GitDiffOptions* options);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="diff_out"></param>
    /// <param name="repository"></param>
    /// <param name="index"></param>
    /// <param name="options"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_diff_index_to_workdir(
        Git2.Diff** diff_out,
        Git2.Repository* repository,
        Git2.Index* index,
        GitDiffOptions* options);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="diff"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [return: MarshalAs(UnmanagedType.I4)]
    public static partial bool git_diff_is_sorted_icase(Git2.Diff* diff);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="onto"></param>
    /// <param name="from"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_diff_merge(Git2.Diff* onto, Git2.Diff* from);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="diff"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial nuint git_diff_num_deltas(Git2.Diff* diff);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="diff"></param>
    /// <param name="type"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial nuint git_diff_num_deltas_of_type(Git2.Diff* diff, GitDeltaType type);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="id_out"></param>
    /// <param name="diff"></param>
    /// <param name="options"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_diff_patchid(
        GitObjectID* id_out,
        Git2.Diff* diff,
        GitDiffPatchIdOptions* options);
    
    /// <summary>
    /// 
    /// </summary>
    /// <param name="diff"></param>
    /// <param name="format"></param>
    /// <param name="line_cb"></param>
    /// <param name="payload"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_diff_print(
        Git2.Diff* diff,
        GitDiffFormatType format,
        delegate* unmanaged[Cdecl]<GitDiffDelta*, GitDiffHunk*, GitDiffLine*, nint, int> line_cb,
        nint payload);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="stats"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial nuint git_diff_stats_deletions(Git2.DiffStats* stats);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="stats"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial nuint git_diff_stats_files_changed(Git2.DiffStats* stats);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="stats"></param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_diff_stats_free(Git2.DiffStats* stats);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="stats"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial nuint git_diff_stats_insertions(Git2.DiffStats* stats);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="output"></param>
    /// <param name="stats"></param>
    /// <param name="format"></param>
    /// <param name="width"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_diff_stats_to_buf(
        GitBuffer* output,
        Git2.DiffStats* stats,
        GitDiffStatsFormat format,
        nuint width);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="status"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte git_diff_status_char(GitDeltaType status);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="diff_out"></param>
    /// <param name="repository"></param>
    /// <param name="old_tree"></param>
    /// <param name="index"></param>
    /// <param name="options"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_diff_tree_to_index(
        Git2.Diff** diff_out,
        Git2.Repository* repository,
        Git2.Tree* old_tree,
        Git2.Index* index,
        GitDiffOptions* options);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="diff_out"></param>
    /// <param name="repository"></param>
    /// <param name="old_tree"></param>
    /// <param name="new_tree"></param>
    /// <param name="options"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_diff_tree_to_tree(
        Git2.Diff** diff_out,
        Git2.Repository* repository,
        Git2.Tree* old_tree,
        Git2.Tree* new_tree,
        GitDiffOptions* options);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="diff_out"></param>
    /// <param name="repository"></param>
    /// <param name="old_tree"></param>
    /// <param name="options"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_diff_tree_to_workdir(
        Git2.Diff** diff_out,
        Git2.Repository* repository,
        Git2.Tree* old_tree,
        GitDiffOptions* options);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="diff_out"></param>
    /// <param name="repository"></param>
    /// <param name="old_tree"></param>
    /// <param name="options"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_diff_tree_to_workdir_with_index(
        Git2.Diff** diff_out,
        Git2.Repository* repository,
        Git2.Tree* old_tree,
        GitDiffOptions* options);

    /// <summary>
    /// Native Signature: <c>int git_diff_blobs(const git_blob *old_blob, const char *old_as_path, const git_blob *new_blob, const char *new_as_path, const git_diff_options *options, git_diff_file_cb file_cb, git_diff_binary_cb binary_cb, git_diff_hunk_cb hunk_cb, git_diff_line_cb line_cb, void *payload)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_diff_blobs(Git2.Blob* old_blob, string old_as_path, Git2.Blob* new_blob, string new_as_path, GitDiffOptions* options, delegate* unmanaged[Cdecl]<GitDiffDelta*, float, nint, int> file_cb, delegate* unmanaged[Cdecl]<GitDiffDelta*, GitDiffBinary*, nint, int> binary_cb, delegate* unmanaged[Cdecl]<GitDiffDelta*, GitDiffHunk*, nint, int> hunk_cb, delegate* unmanaged[Cdecl]<GitDiffDelta*, GitDiffHunk*, GitDiffLine*, nint, int> line_cb, nint payload);

    /// <summary>
    /// Native Signature: <c>int git_diff_find_options_init(git_diff_find_options *opts, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_diff_find_options_init(GitDiffFindOptions* opts, uint version);

    /// <summary>
    /// Native Signature: <c>int git_diff_options_init(git_diff_options *opts, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_diff_options_init(GitDiffOptions* opts, uint version);

    /// <summary>
    /// Native Signature: <c>int git_diff_patchid_options_init(git_diff_patchid_options *opts, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_diff_patchid_options_init(GitDiffPatchIdOptions* opts, uint version);

    /// <summary>
    /// Native Signature: <c>int git_diff_to_buf(git_buf *out, git_diff *diff, git_diff_format_t format)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_diff_to_buf(GitBuffer* diff_out, Git2.Diff* diff, GitDiffFormatType format);
}
