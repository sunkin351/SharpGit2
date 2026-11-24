#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// 
    /// </summary>
    /// <param name="transaction"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_transaction_commit(Git2.Transaction* transaction);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="transaction"></param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_transaction_free(Git2.Transaction* transaction);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="transaction"></param>
    /// <param name="refname"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_transaction_lock_ref(
        Git2.Transaction* transaction,
        string refname);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="transaction_out"></param>
    /// <param name="repository"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_transaction_new(Git2.Transaction** transaction_out, Git2.Repository* repository);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="transaction"></param>
    /// <param name="refname"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_transaction_remove(
        Git2.Transaction* transaction,
        string refname);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="transaction"></param>
    /// <param name="refname"></param>
    /// <param name="reflog"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_transaction_set_reflog(
        Git2.Transaction* transaction,
        string refname,
        Git2.RefLog* reflog);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="transaction"></param>
    /// <param name="refname"></param>
    /// <param name="target"></param>
    /// <param name="signature"></param>
    /// <param name="message"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_transaction_set_symbolic_target(
        Git2.Transaction* transaction,
        string refname,
        string target,
        GitSignature* signature,
        string message);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="transaction"></param>
    /// <param name="refname"></param>
    /// <param name="target"></param>
    /// <param name="signature"></param>
    /// <param name="message"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_transaction_set_target(
        Git2.Transaction* transaction,
        string refname,
        GitObjectID* target,
        GitSignature* signature,
        string message);
}
