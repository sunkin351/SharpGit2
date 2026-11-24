#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{
    /// <summary>
    /// Native Signature: <c>int git_mempack_dump(git_buf *pack, git_repository *repo, git_odb_backend *backend)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_mempack_dump(GitBuffer* pack, Git2.Repository* repo, Git2.ObjectDatabaseBackend* backend);

    /// <summary>
    /// Native Signature: <c>int git_mempack_new(git_odb_backend **out)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_mempack_new(Git2.ObjectDatabaseBackend** mempack_out);

    /// <summary>
    /// Native Signature: <c>int git_mempack_reset(git_odb_backend *backend)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_mempack_reset(Git2.ObjectDatabaseBackend* backend);
}
