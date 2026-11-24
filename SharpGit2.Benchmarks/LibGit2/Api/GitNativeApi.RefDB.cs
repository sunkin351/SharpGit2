#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// 
    /// </summary>
    /// <param name="refdb"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_refdb_compress(Git2.ReferenceDatabase* refdb);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="refdb"></param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_refdb_free(Git2.ReferenceDatabase* refdb);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="refdb"></param>
    /// <param name="repository"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_refdb_new(Git2.ReferenceDatabase** refdb, Git2.Repository* repository);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="refdb"></param>
    /// <param name="repository"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_refdb_open(Git2.ReferenceDatabase** refdb, Git2.Repository* repository);
}
