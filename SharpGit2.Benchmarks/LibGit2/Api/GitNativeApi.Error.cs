#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// 
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_error_clear();

    /// <summary>
    /// Return the last git_error object that was generated for the current thread.
    /// </summary>
    /// <returns>A git_error object</returns>
    /// <remarks>
    /// This function will never return NULL.
    /// <br/><br/>
    /// Callers should not rely on this to determine whether an error has occurred.
    /// For error checking, callers should examine the return codes of libgit2 functions.
    /// <br/><br/>
    /// This call can only reliably report error messages when an error has occurred.
    /// (It may contain stale information if it is called after a different function that succeeds.)
    /// <br/><br/>
    /// The memory for this object is managed by libgit2. It should not be freed.
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitErrorDetails* git_error_last();

    /// <summary>
    /// 
    /// </summary>
    /// <param name="errorClass"></param>
    /// <param name="message"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_error_set_str(GitErrorClass errorClass, string message);

    /// <summary>
    /// Native Signature: <c>void git_error_set_oom(void)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_error_set_oom();
}
