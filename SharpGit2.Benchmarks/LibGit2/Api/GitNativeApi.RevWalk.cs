#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// 
    /// </summary>
    /// <param name="walk"></param>
    /// <param name="hide_cb"></param>
    /// <param name="payload"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_revwalk_add_hide_cb(
        Git2.RevWalk* walk,
        delegate* unmanaged[Cdecl]<GitObjectID*, nint, int> hide_cb,
        nint payload);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="walk"></param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_revwalk_free(Git2.RevWalk* walk);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="walk"></param>
    /// <param name="commit_id"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_revwalk_hide(Git2.RevWalk* walk, GitObjectID* commit_id);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="walk"></param>
    /// <param name="glob"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_revwalk_hide_glob(Git2.RevWalk* walk, string glob);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="walk"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_revwalk_hide_head(Git2.RevWalk* walk);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="walk"></param>
    /// <param name="refname"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_revwalk_hide_ref(Git2.RevWalk* walk, string refname);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="walk_out"></param>
    /// <param name="repository"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_revwalk_new(Git2.RevWalk** walk_out, Git2.Repository* repository);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="id_out"></param>
    /// <param name="walk"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_revwalk_next(GitObjectID* id_out, Git2.RevWalk* walk);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="walk"></param>
    /// <param name="id"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_revwalk_push(Git2.RevWalk* walk, GitObjectID* id);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="walk"></param>
    /// <param name="glob"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_revwalk_push_glob(Git2.RevWalk* walk, string glob);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="walk"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_revwalk_push_head(Git2.RevWalk* walk);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="walk"></param>
    /// <param name="range"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_revwalk_push_range(Git2.RevWalk* walk, string range);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="walk"></param>
    /// <param name="refname"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_revwalk_push_ref(Git2.RevWalk* walk, string refname);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="walk"></param>
    /// <param name="id"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial Git2.Repository* git_revwalk_repository(Git2.RevWalk* walk);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="walk"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_revwalk_reset(Git2.RevWalk* walk);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="walk"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_revwalk_simplify_first_parent(Git2.RevWalk* walk);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="walk"></param>
    /// <param name="sort_mode"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_revwalk_sorting(
        Git2.RevWalk* walk,
        GitSortType sort_mode);
}
