#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

public static unsafe partial class GitNativeApi
{
    /// <summary>
    /// Native Signature: <c>int git_config_add_backend(git_config *cfg, git_config_backend *file, git_config_level_t level, const git_repository *repo, int force)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_config_add_backend(Git2.Config* cfg, Git2.ConfigBackend* file, GitConfigLevel level, Git2.Repository* repo, int force);

    /// <summary>
    /// Native Signature: <c>int git_config_init_backend(git_config_backend *backend, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_config_init_backend(Git2.ConfigBackend* backend, uint version);
}
