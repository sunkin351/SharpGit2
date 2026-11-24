#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// Apply a diff to the given repository, making changes directly in the working directory, the index, or both.
    /// </summary>
    /// <param name="repository">the repository to apply to</param>
    /// <param name="diff">the diff to apply</param>
    /// <param name="location">the location to apply (workdir, index or both)</param>
    /// <param name="options">the options for the apply (or null for defaults)</param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// Native Signature:
    /// <code>
    /// int git_apply(git_repository *repo, git_diff *diff, git_apply_location_t location, const git_apply_options *options);
    /// </code>
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_apply(Git2.Repository* repository, Git2.Diff* diff, GitApplyLocationType location, GitApplyOptions* options);

    /// <summary>
    /// Apply a diff to a tree, and return the resulting image as an index.
    /// </summary>
    /// <param name="postimage_out">the postimage of the application</param>
    /// <param name="repository">the repository to apply</param>
    /// <param name="preimage">the tree to apply the diff to</param>
    /// <param name="diff">the diff to apply</param>
    /// <param name="options">the options for the apply (or null for defaults)</param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// Native Signature:
    /// <code>
    /// int git_apply_to_tree(git_index **out, git_repository *repo, git_tree *preimage, git_diff *diff, const git_apply_options *options);
    /// </code>
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_apply_to_tree(
        Git2.Index** postimage_out,
        Git2.Repository* repository,
        Git2.Tree* preimage,
        Git2.Diff* diff,
        GitApplyOptions* options);

    /// <summary>
    /// Native Signature: <c>int git_apply_options_init(git_apply_options *opts, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_apply_options_init(GitApplyOptions* opts, uint version);
}
