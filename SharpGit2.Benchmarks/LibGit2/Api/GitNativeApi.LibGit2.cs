#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// Init the global state
    /// </summary>
    /// <returns>
    /// The number of initializations of the library, or an error code.
    /// </returns>
    /// <remarks>
    /// This function must be called before any other libgit2 function
    /// in order to set up global state and threading.
    /// <br/><br/>
    /// This function may be called multiple times - it will return the
    /// number of times the initialization has been called (including
    /// this one) that have not subsequently been shutdown.
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int git_libgit2_init();

    /// <summary>
    /// Shutdown the global state
    /// </summary>
    /// <returns>
    /// The number of remaining initializations of the library, or an error code.
    /// </returns>
    /// <remarks>
    /// Clean up the global state and threading context after calling it as many
    /// times as <see cref="git_libgit2_init"/> was called - it will return the
    /// number of remainining initializations that have not been shutdown (after this one).
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int git_libgit2_shutdown();

    /// <summary>
    /// Query compile time options for libgit2.
    /// </summary>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitFeatures git_libgit2_features();

    /// <summary>
    /// Return the version of the libgit2 library being currently used.
    /// </summary>
    /// <param name="major">Store the major version number</param>
    /// <param name="minor">Store the minor version number</param>
    /// <param name="rev">Store the revision (patch) number</param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_libgit2_version(int* major, int* minor, int* rev);

    /// <summary>
    /// Native Signature: <c>const char * git_libgit2_prerelease(void)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_libgit2_prerelease();
}
