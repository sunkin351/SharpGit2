#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// Updates files in the index and the working tree to match the content of the commit pointed at by HEAD.
    /// </summary>
    /// <param name="repository">Repository to check out (must be non-bare)</param>
    /// <param name="options">specifies checkout options (may be NULL)</param>
    /// <returns>
    /// 0 on success, <see cref="GitError.UnbornBranch"/> if HEAD points to a non existing branch,
    /// non-zero value returned by <see cref="Native.GitCheckoutOptions.NotifyCallback"/>, or another error code.
    /// </returns>
    /// <remarks>
    /// Note that this is not the correct mechanism used to switch branches; do not change your HEAD and then call this method,
    /// that would leave you with checkout conflicts since your working directory would then appear to be dirty.
    /// Instead, checkout the target of the branch and then update HEAD using git_repository_set_head to point to the branch you checked out.
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_checkout_head(Git2.Repository* repository, GitCheckoutOptions* options);

    /// <summary>
    /// Updates files in the working tree to match the content of the index.
    /// </summary>
    /// <param name="repository">Repository into which to check out (must be non-bare)</param>
    /// <param name="index">Index to be checked out (or NULL to use repository index)</param>
    /// <param name="options">Specifies checkout options (may be NULL)</param>
    /// <returns>
    /// 0 on success, a non-zero return value from <see cref="Native.GitCheckoutOptions.NotifyCallback"/>,
    /// or an error code
    /// </returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_checkout_index(Git2.Repository* repository, Git2.Index* index, GitCheckoutOptions* options);

    /// <summary>
    /// Updates files in the index and working tree to match the content of the tree pointed at by the treeish.
    /// </summary>
    /// <param name="repository">Repository to check out (must be non-bare)</param>
    /// <param name="treeish">A commit, tag or tree which content will be used to update the working directory (or NULL to use HEAD)</param>
    /// <param name="options">Specifies checkout options (may be NULL)</param>
    /// <returns>
    /// 0 on success, a non-zero return value from <see cref="Native.GitCheckoutOptions.NotifyCallback"/>,
    /// or an error code
    /// </returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_checkout_tree(Git2.Repository* repository, Git2.Object* treeish, GitCheckoutOptions* options);

    /// <summary>
    /// Native Signature: <c>int git_checkout_options_init(git_checkout_options *opts, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_checkout_options_init(GitCheckoutOptions* opts, uint version);
}
