#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// Cherry-pick the given commit, producing changes in the index and working directory.
    /// </summary>
    /// <param name="repository">The repository to cherry-pick</param>
    /// <param name="commit">The commit to cherry-pick</param>
    /// <param name="options">The cherry-pick options (or null for defaults)</param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_cherrypick(Git2.Repository* repository, Git2.Commit* commit, GitCherrypickOptions* options);

    /// <summary>
    /// Cherry-picks the given commit against the given "our" commit, producing an index that reflects the result of the cherry-pick.
    /// </summary>
    /// <param name="index_out">Pointer to store the index result in</param>
    /// <param name="repository">The repository that contains the given commits</param>
    /// <param name="cherrypick_commit">The commit to cherry-pick</param>
    /// <param name="our_commit">The commit to cherry-pick against (eg, HEAD)</param>
    /// <param name="mainline">The parent of the `cherrypick_commit`, if it is a merge</param>
    /// <param name="options">The merge options (or null for defaults)</param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_cherrypick_commit(
        Git2.Index** index_out,
        Git2.Repository* repository,
        Git2.Commit* cherrypick_commit,
        Git2.Commit* our_commit,
        uint mainline,
        GitMergeOptions* options);

    /// <summary>
    /// Native Signature: <c>int git_cherrypick_options_init(git_cherrypick_options *opts, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_cherrypick_options_init(GitCherrypickOptions* opts, uint version);
}
