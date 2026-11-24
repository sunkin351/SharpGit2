#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// Add a new working tree
    /// </summary>
    /// <param name="worktree_out">Output pointer containing new working tree</param>
    /// <param name="repository">Repository to create working tree for</param>
    /// <param name="name">Name of the working tree</param>
    /// <param name="path">Path to create working tree at</param>
    /// <param name="options">Options to modify default behavior. May be NULL</param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// Add a new working tree for the repository, that is create the required data structures inside the repository and check out the current HEAD at path
    /// </remarks>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_worktree_add(
        Git2.Worktree** worktree_out,
        Git2.Repository* repository,
        string name,
        string path,
        GitWorktreeAddOptions* options);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="worktree"></param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_worktree_free(Git2.Worktree* worktree);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="reason"></param>
    /// <param name="worktree"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int git_worktree_is_locked(GitBuffer* reason, Git2.Worktree* worktree);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="worktree"></param>
    /// <param name="options"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int git_worktree_is_prunable(
        Git2.Worktree* worktree,
        GitWorktreePruneOptions* options);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="names_out"></param>
    /// <param name="repository"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_worktree_list(
        GitStringArray* names_out,
        Git2.Repository* repository);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="worktree"></param>
    /// <param name="reason"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_worktree_lock(
        Git2.Worktree* worktree,
        string reason);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="worktree_out"></param>
    /// <param name="repository"></param>
    /// <param name="name"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_worktree_lookup(
        Git2.Worktree** worktree_out,
        Git2.Repository* repository,
        string name);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="worktree"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_worktree_name(Git2.Worktree* worktree);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="worktree_out"></param>
    /// <param name="repository"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_worktree_open_from_repository(
        Git2.Worktree** worktree_out,
        Git2.Repository* repository);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="worktree"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_worktree_path(Git2.Worktree* worktree);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="worktree"></param>
    /// <param name="options"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_worktree_prune(
        Git2.Worktree* worktree,
        GitWorktreePruneOptions* options);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="worktree"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int git_worktree_unlock(Git2.Worktree* worktree);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="worktree"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_worktree_validate(Git2.Worktree* worktree);

    /// <summary>
    /// Native Signature: <c>int git_worktree_add_options_init(git_worktree_add_options *opts, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_worktree_add_options_init(GitWorktreeAddOptions* opts, uint version);

    /// <summary>
    /// Native Signature: <c>int git_worktree_prune_options_init(git_worktree_prune_options *opts, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_worktree_prune_options_init(GitWorktreePruneOptions* opts, uint version);
}
