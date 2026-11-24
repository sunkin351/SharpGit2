#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

public static unsafe partial class GitNativeApi
{
    /// <summary>
    /// Native Signature: <c>void * git_odb_backend_data_alloc(git_odb_backend *backend, size_t len)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void* git_odb_backend_data_alloc(Git2.ObjectDatabaseBackend* backend, nuint len);

    /// <summary>
    /// Native Signature: <c>void git_odb_backend_data_free(git_odb_backend *backend, void *data)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_odb_backend_data_free(Git2.ObjectDatabaseBackend* backend, void* data);

    /// <summary>
    /// Native Signature: <c>void * git_odb_backend_malloc(git_odb_backend *backend, size_t len)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void* git_odb_backend_malloc(Git2.ObjectDatabaseBackend* backend, nuint len);

    /// <summary>
    /// Native Signature: <c>int git_odb_init_backend(git_odb_backend *backend, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_odb_init_backend(Git2.ObjectDatabaseBackend* backend, uint version);
}
