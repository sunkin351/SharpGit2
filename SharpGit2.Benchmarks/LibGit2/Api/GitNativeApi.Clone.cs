#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// Clone a remote repository.
    /// </summary>
    /// <param name="repo_out">pointer that will receive the resulting repository object</param>
    /// <param name="url">the remote repository to clone</param>
    /// <param name="local_path">local directory to clone to</param>
    /// <param name="options">configuration options for the clone. If NULL, the function works as though GIT_OPTIONS_INIT were passed</param>
    /// <returns>
    /// 0 on success, any non-zero return value from a callback function,
    /// or a negative value to indicate an error (use `git_error_last` for a detailed error message)
    /// </returns>
    /// <remarks>
    /// By default this creates its repository and initial remote to match git's defaults.
    /// You can use the options in the callback to customize how these are created.
    /// </remarks>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_clone(Git2.Repository** repo_out, string url, string local_path, GitCloneOptions* options);

    ///<inheritdoc cref="git_clone(Git2.Repository**, string, string, Native.GitCloneOptions*)"/>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_clone(Git2.Repository** repo_out, string url, string local_path, in GitCloneOptions options);

    /// <summary>
    /// Native Signature: <c>int git_clone_options_init(git_clone_options *opts, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_clone_options_init(GitCloneOptions* opts, uint version);
}
