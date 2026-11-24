#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// 
    /// </summary>
    /// <param name="refdb"></param>
    /// <param name="id"></param>
    /// <param name="committer"></param>
    /// <param name="message"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_reflog_append(
        Git2.RefLog* refdb,
        GitObjectID* id,
        GitSignature* committer,
        string message);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="repository"></param>
    /// <param name="name"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_reflog_delete(
        Git2.Repository* repository,
        string name);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="refdb"></param>
    /// <param name="idx"></param>
    /// <param name="rewrite_previous_entry"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_reflog_drop(
        Git2.RefLog* refdb,
        nuint idx,
        int rewrite_previous_entry);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="reflog"></param>
    /// <param name="idx"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial Git2.RefLogEntry* git_reflog_entry_byindex(Git2.RefLog* reflog, nuint idx);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="entry"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitSignature* git_reflog_entry_committer(Git2.RefLogEntry* entry);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="entry"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitObjectID* git_reflog_entry_id_new(Git2.RefLogEntry* entry);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="entry"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitObjectID* git_reflog_entry_id_old(Git2.RefLogEntry* entry);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="entry"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_reflog_entry_message(Git2.RefLogEntry* entry);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="reflog"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial nuint git_reflog_entrycount(Git2.RefLog* reflog);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="reflog"></param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_reflog_free(Git2.RefLog* reflog);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="reflog"></param>
    /// <param name="repository"></param>
    /// <param name="name"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_reflog_read(Git2.RefLog** reflog, Git2.Repository* repository, string name);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="repository"></param>
    /// <param name="old_name"></param>
    /// <param name="new_name"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_reflog_rename(Git2.Repository* repository, string old_name, string new_name);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="reflog"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_reflog_write(Git2.RefLog* reflog);
}
