#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// Describe a commit
    /// </summary>
    /// <param name="result">Pointer to store the result. You must free this once you're done with it.</param>
    /// <param name="committish">A committish to describe.</param>
    /// <param name="options">The lookup options (or NULL for defaults)</param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// Perform the describe operation on the given committish object.
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_describe_commit(
        Git2.DescribeResult** result,
        Git2.Object* committish,
        GitDescribeOptions* options);

    /// <summary>
    /// Print the describe result to a buffer
    /// </summary>
    /// <param name="format_out">The buffer to store the result</param>
    /// <param name="result"></param>
    /// <param name="options"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_describe_format(
        GitBuffer* format_out,
        Git2.DescribeResult* result,
        GitDescribeFormatOptions* options);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="result"></param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_describe_result_free(Git2.DescribeResult* result);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="result_out"></param>
    /// <param name="repository"></param>
    /// <param name="options"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_describe_workdir(
        Git2.DescribeResult** result_out,
        Git2.Repository* repository,
        GitDescribeOptions* options);

    /// <summary>
    /// Native Signature: <c>int git_describe_format_options_init(git_describe_format_options *opts, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_describe_format_options_init(GitDescribeFormatOptions* opts, uint version);

    /// <summary>
    /// Native Signature: <c>int git_describe_options_init(git_describe_options *opts, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_describe_options_init(GitDescribeOptions* opts, uint version);
}
