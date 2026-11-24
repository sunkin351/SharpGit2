#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

public static unsafe partial class GitNativeApi
{
    /// <summary>
    /// Native Signature: <c>int git_refdb_backend_fs(git_refdb_backend **backend_out, git_repository *repo)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_refdb_backend_fs(Git2.ReferenceDatabaseBackend** backend_out, Git2.Repository* repo);

    /// <summary>
    /// Native Signature: <c>int git_refdb_init_backend(git_refdb_backend *backend, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_refdb_init_backend(Git2.ReferenceDatabaseBackend* backend, uint version);

    /// <summary>
    /// Native Signature: <c>int git_refdb_set_backend(git_refdb *refdb, git_refdb_backend *backend)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_refdb_set_backend(Git2.ReferenceDatabase* refdb, Git2.ReferenceDatabaseBackend* backend);
}
