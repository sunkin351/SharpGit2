#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// 
    /// </summary>
    /// <param name="mailmap"></param>
    /// <param name="real_name"></param>
    /// <param name="real_email"></param>
    /// <param name="replace_name"></param>
    /// <param name="replace_email"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_mailmap_add_entry(Git2.MailMap* mailmap, string real_name, string real_email, string replace_name, string replace_email);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="mailmap"></param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_mailmap_free(Git2.MailMap* mailmap);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="mailmap_out"></param>
    /// <param name="buffer"></param>
    /// <param name="length"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_mailmap_from_buffer(Git2.MailMap** mailmap_out, byte* buffer, nuint length);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="mailmap_out"></param>
    /// <param name="buffer"></param>
    /// <param name="length"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_mailmap_from_repository(Git2.MailMap** mailmap_out, Git2.Repository* repository);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="mailmap_out"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_mailmap_new(Git2.MailMap** mailmap_out);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="real_name"></param>
    /// <param name="real_email"></param>
    /// <param name="mailmap"></param>
    /// <param name="name"></param>
    /// <param name="email"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_mailmap_resolve(byte** real_name, byte** real_email, Git2.MailMap* mailmap, byte* name, byte* email);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="signature_out"></param>
    /// <param name="mailmap"></param>
    /// <param name="signature"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_mailmap_resolve_signature(GitSignature** signature_out, Git2.MailMap* mailmap, GitSignature* signature);
}
