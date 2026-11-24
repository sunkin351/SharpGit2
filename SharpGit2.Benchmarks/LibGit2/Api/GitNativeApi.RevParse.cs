#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// 
    /// </summary>
    /// <param name="revspec"></param>
    /// <param name="repository"></param>
    /// <param name="spec"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_revparse(
        GitRevSpec* revspec,
        Git2.Repository* repository,
        string spec);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="object_out"></param>
    /// <param name="reference_out"></param>
    /// <param name="repository"></param>
    /// <param name="spec"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_revparse_ext(
        Git2.Object** object_out,
        Git2.Reference** reference_out,
        Git2.Repository* repository,
        string spec);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="object_out"></param>
    /// <param name="repository"></param>
    /// <param name="spec"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_revparse_single(
        Git2.Object** object_out,
        Git2.Repository* repository,
        string spec);
}
