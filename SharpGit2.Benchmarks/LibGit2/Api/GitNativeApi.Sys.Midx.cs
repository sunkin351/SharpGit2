#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{
    /// <summary>
    /// Native Signature: <c>int git_midx_writer_add(git_midx_writer *w, const char *idx_path)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_midx_writer_add(Git2.MidxWriter* w, string idx_path);

    /// <summary>
    /// Native Signature: <c>int git_midx_writer_commit(git_midx_writer *w)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_midx_writer_commit(Git2.MidxWriter* w);

    /// <summary>
    /// Native Signature: <c>int git_midx_writer_dump(git_buf *midx, git_midx_writer *w)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_midx_writer_dump(GitBuffer* midx, Git2.MidxWriter* w);

    /// <summary>
    /// Native Signature: <c>void git_midx_writer_free(git_midx_writer *w)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_midx_writer_free(Git2.MidxWriter* w);

    /// <summary>
    /// Native Signature: <c>int git_midx_writer_new(git_midx_writer **out, const char *pack_dir)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_midx_writer_new(Git2.MidxWriter** midx_out, string pack_dir);
}
