#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

using SharpGit2.Benchmarks.LibGit2.Marshalling;
using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// 
    /// </summary>
    /// <param name="pathspec"></param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_pathspec_free(Git2.PathSpec* pathspec);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="list_out"></param>
    /// <param name="diff"></param>
    /// <param name="flags"></param>
    /// <param name="pathspec"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_pathspec_match_diff(
        Git2.PathSpecMatchList** list_out,
        Git2.Diff* diff,
        GitPathSpecFlags flags,
        Git2.PathSpec* pathspec);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="list_out"></param>
    /// <param name="index"></param>
    /// <param name="flags"></param>
    /// <param name="pathspec"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_pathspec_match_index(
        Git2.PathSpecMatchList** list_out,
        Git2.Index* index,
        GitPathSpecFlags flags,
        Git2.PathSpec* pathspec);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="match_list"></param>
    /// <param name="pos"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitDiffDelta* git_pathspec_match_list_diff_entry(Git2.PathSpecMatchList* match_list, nuint pos);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="match_list"></param>
    /// <param name="pos"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_pathspec_match_list_entry(Git2.PathSpecMatchList* match_list, nuint pos);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="match_list"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial nuint git_pathspec_match_list_entrycount(Git2.PathSpecMatchList* match_list);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="match_list"></param>
    /// <param name="pos"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_pathspec_match_list_failed_entry(Git2.PathSpecMatchList* match_list, nuint pos);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="match_list"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial nuint git_pathspec_match_list_failed_entrycount(Git2.PathSpecMatchList* match_list);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="match_list"></param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_pathspec_match_list_free(Git2.PathSpecMatchList* match_list);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="list_out"></param>
    /// <param name="tree"></param>
    /// <param name="flags"></param>
    /// <param name="pathspec"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_pathspec_match_tree(
        Git2.PathSpecMatchList** list_out,
        Git2.Tree* tree,
        GitPathSpecFlags flags,
        Git2.PathSpec* pathspec);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="list_out"></param>
    /// <param name="repository"></param>
    /// <param name="flags"></param>
    /// <param name="pathspec"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_pathspec_match_workdir(
        Git2.PathSpecMatchList** list_out,
        Git2.Repository* repository,
        GitPathSpecFlags flags,
        Git2.PathSpec* pathspec);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="pathspec_out"></param>
    /// <param name="pathspec"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_pathspec_new(
        Git2.PathSpec** pathspec_out,
        [MarshalUsing(typeof(StringArrayMarshaller))] string[] pathspec);

    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_pathspec_new(
        Git2.PathSpec** pathspec_out,
        GitStringArray* pathspec);

    /// <summary>
    /// Native Signature: <c>int git_pathspec_matches_path(const git_pathspec *ps, uint32_t flags, const char *path)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_pathspec_matches_path(Git2.PathSpec* ps, uint flags, string path);
}
