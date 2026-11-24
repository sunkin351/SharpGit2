#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// Get a pointer to one of the entries in the status list.
    /// </summary>
    /// <param name="statuslist">Existing status list object</param>
    /// <param name="idx">Position of the entry</param>
    /// <returns>Pointer to the entry; NULL if out of bounds</returns>
    /// <remarks>
    /// The entry is not modifiable and should not be freed.
    /// <br/><br/>
    /// Native Signature:
    /// <code>
    /// const git_status_entry *git_status_byindex(git_status_list *statuslist, size_t idx);
    /// </code>
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitStatusEntry* git_status_byindex(Git2.StatusList* statuslist, nuint idx);

    /// <summary>
    /// Get file status for a single file.
    /// </summary>
    /// <param name="status_flags">
    /// Output combination of <see cref="GitStatusFlags"/>
    /// values for file
    /// </param>
    /// <param name="repository">A repository object</param>
    /// <param name="path">
    /// The exact path to retrieve status for relative to the
    /// repository working directory
    /// </param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// This tries to get status for the filename that you give.
    /// If no files match that name (in either the HEAD, index,
    /// or working directory), this returns <see cref="GitError.NotFound"/>.
    /// <br/><br/>
    /// If the name matches multiple files (for example, if the
    /// <paramref name="path"/> names a directory or if running
    /// on a case- insensitive filesystem and yet the HEAD has
    /// two entries that both match the path), then this returns
    /// <see cref="GitError.Ambiguous"/> because it cannot give
    /// correct results.
    /// <br/><br/>
    /// This does not do any sort of rename detection. Renames
    /// require a set of targets and because of the path filtering,
    /// there is not enough information to check renames correctly.
    /// To check file status with rename detection, there is no
    /// choice but to do a full <see cref="git_status_list_new(Git2.StatusList**, Git2.Repository*, Native.GitStatusOptions*)"/>
    /// and scan through looking for the path that you are interested in.
    /// </remarks>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_status_file(GitStatusFlags* status_flags, Git2.Repository* repository, string path);

    /// <summary>
    /// Gather file statuses and run a callback for each one.
    /// </summary>
    /// <param name="repository">A repository object</param>
    /// <param name="callback">The function to call on each file</param>
    /// <param name="payload">Pointer to pass through to callback function</param>
    /// <returns>0 on success, non-zero callback return value, or an error code</returns>
    /// <remarks>
    /// The callback is passed the path of the file,
    /// the status (a combination of the <see cref="GitStatusFlags"/> values above)
    /// and the payload data pointer passed into this function.
    /// <br/><br/>
    /// If the callback returns a non-zero value, this function
    /// will stop looping and return that value to caller.
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_status_foreach(
        Git2.Repository* repository,
        delegate* unmanaged[Cdecl]<byte*, GitStatusFlags, nint, int> callback,
        nint payload);

    /// <summary>
    /// Gather file status information and run callbacks as requested.
    /// </summary>
    /// <param name="repository">The repository object</param>
    /// <param name="options">Status options structure</param>
    /// <param name="callback">The function to call on each file</param>
    /// <param name="payload">Pointer to pass through to callback function</param>
    /// <returns>0 on success, non-zero callback return value, or an error code</returns>
    /// <remarks>
    /// This is an extended version of the <c>git_status_foreach()</c> API
    /// that allows for more granular control over which paths will be processed
    /// and in what order. See the <see cref="Native.GitStatusOptions"/> structure for
    /// details about the additional controls that this makes available.
    /// <br/><br/>
    /// Note that if a <c>pathspec</c> is given via <paramref name="options"/>
    /// to filter the status, then the results from rename detection (if you enable if)
    /// may not be accurate. To do rename detection properly, this must be called with
    /// no <c>pathspec</c> so that all files can be considered.
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_status_foreach_ext(
        Git2.Repository* repository,
        GitStatusOptions* options,
        delegate* unmanaged[Cdecl]<byte*, GitStatusFlags, nint, int> callback,
        nint payload);

    /// <summary>
    /// Gets the count of status entries in this list.
    /// </summary>
    /// <param name="statuslist">An existing status list object</param>
    /// <returns>The number of status entries</returns>
    /// <remarks>
    /// If there are no changes in status (at least according the options given when the status list was created), this can return 0.
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial nuint git_status_list_entrycount(Git2.StatusList* statuslist);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="statuslist"></param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_status_list_free(Git2.StatusList* statuslist);

    /// <summary>
    /// Gather file status information and populate the <see cref="Git2.StatusList"/>.
    /// </summary>
    /// <param name="statuslist_out"></param>
    /// <param name="repository"></param>
    /// <param name="options"></param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// Note that if a pathspec is given in the <see cref="Native.GitStatusOptions"/> to filter the status,
    /// then the results from rename detection (if you enable it) may not be accurate.
    /// To do rename detection properly, this must be called with no pathspec so that
    /// all files can be considered.
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_status_list_new(
        Git2.StatusList** statuslist_out,
        Git2.Repository* repository,
        GitStatusOptions* options);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="ignored"></param>
    /// <param name="repository"></param>
    /// <param name="path"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_status_should_ignore(int* ignored, Git2.Repository* repository, string path);

    /// <summary>
    /// Native Signature: <c>int git_status_options_init(git_status_options *opts, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_status_options_init(GitStatusOptions* opts, uint version);
}
