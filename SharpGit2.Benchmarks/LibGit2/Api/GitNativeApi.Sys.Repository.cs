#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

public static unsafe partial class GitNativeApi
{
    /// <summary>
    /// Native Signature: <c>int git_repository__cleanup(git_repository *repo)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_repository__cleanup(Git2.Repository* repo);

    /// <summary>
    /// Native Signature: <c>int git_repository_new(git_repository **out)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_repository_new(Git2.Repository** repository_out);

    /// <summary>
    /// Native Signature: <c>int git_repository_reinit_filesystem(git_repository *repo, int recurse_submodules)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_repository_reinit_filesystem(Git2.Repository* repo, int recurse_submodules);

    /// <summary>
    /// Native Signature: <c>int git_repository_set_bare(git_repository *repo)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_repository_set_bare(Git2.Repository* repo);

    /// <summary>
    /// Native Signature: <c>int git_repository_set_config(git_repository *repo, git_config *config)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_repository_set_config(Git2.Repository* repo, Git2.Config* config);

    /// <summary>
    /// Native Signature: <c>int git_repository_set_index(git_repository *repo, git_index *index)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_repository_set_index(Git2.Repository* repo, Git2.Index* index);

    /// <summary>
    /// Native Signature: <c>int git_repository_set_odb(git_repository *repo, git_odb *odb)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_repository_set_odb(Git2.Repository* repo, Git2.ObjectDatabase* odb);

    /// <summary>
    /// Native Signature: <c>int git_repository_set_refdb(git_repository *repo, git_refdb *refdb)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_repository_set_refdb(Git2.Repository* repo, Git2.ReferenceDatabase* refdb);

    /// <summary>
    /// Native Signature: <c>int git_repository_submodule_cache_all(git_repository *repo)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_repository_submodule_cache_all(Git2.Repository* repo);

    /// <summary>
    /// Native Signature: <c>int git_repository_submodule_cache_clear(git_repository *repo)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_repository_submodule_cache_clear(Git2.Repository* repo);
}
