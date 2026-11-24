#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// Get blame data for a file that has been modified in memory.
    /// The reference parameter is a pre-calculated blame for the
    /// in-odb history of the file. This means that once a file blame
    /// is completed (which can be expensive), updating the buffer
    /// blame is very fast.
    /// </summary>
    /// <param name="blame_out">pointer that will receive the resulting blame data</param>
    /// <param name="reference">cached blame from the history of the file (usually the output from git_blame_file)</param>
    /// <param name="buffer">the (possibly) modified contents of the file</param>
    /// <param name="bufferLength">number of valid bytes in the buffer</param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// Lines that differ between the buffer and the committed version
    /// are marked as having a zero OID for their final_commit_id.
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_blame_buffer(
        Git2.Blame** blame_out,
        Git2.Blame* reference,
        byte* buffer,
        nuint bufferLength);

    /// <summary>
    /// Get the blame for a single file.
    /// </summary>
    /// <param name="blame_out">pointer that will receive the blame object</param>
    /// <param name="repository">repository whose history is to be walked</param>
    /// <param name="path">path to file to consider</param>
    /// <param name="options">
    /// options for the blame operation. If NULL, this is treated as though GIT_BLAME_OPTIONS_INIT were passed.
    /// </param>
    /// <returns>
    /// 0 on success, or an error code
    /// </returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_blame_file(
        Git2.Blame** blame_out,
        Git2.Repository* repository,
        string path,
        GitBlameOptions* options);

    /// <summary>
    /// Free memory allocated by git_blame_file or git_blame_buffer.
    /// </summary>
    /// <param name="blame">the blame structure to free</param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_blame_free(Git2.Blame* blame);

    /// <summary>
    /// Gets the blame hunk at the given index.
    /// </summary>
    /// <param name="blame">the blame structure to query</param>
    /// <param name="index">index of the hunk to retrieve</param>
    /// <returns>the hunk at the given index, or NULL on error</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitBlameHunk* git_blame_get_hunk_byindex(
        Git2.Blame* blame,
        uint index);

    /// <summary>
    /// Gets the hunk that relates to the given line number in the newest commit.
    /// </summary>
    /// <param name="blame">the blame structure to query</param>
    /// <param name="lineNumber">the (1-based) line number to find a hunk for</param>
    /// <returns>the hunk that contains the given line, or NULL on error</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitBlameHunk* git_blame_get_hunk_byline(
        Git2.Blame* blame,
        nuint lineNumber);

    /// <summary>
    /// Gets the number of hunks that exist in the blame structure.
    /// </summary>
    /// <param name="blame">The blame structure to query.</param>
    /// <returns>The number of hunks.</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl), typeof(CallConvSuppressGCTransition)])]
    public static partial uint git_blame_get_hunk_count(Git2.Blame* blame);

    /// <summary>
    /// Native Signature: <c>int git_blame_options_init(git_blame_options *opts, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_blame_options_init(GitBlameOptions* opts, uint version);
}
