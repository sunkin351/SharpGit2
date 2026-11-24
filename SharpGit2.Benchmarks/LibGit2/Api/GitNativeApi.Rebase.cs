#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// Aborts a rebase that is currently in progress, resetting the repository and working directory to their state before rebase began.
    /// </summary>
    /// <param name="rebase">The rebase that is in-progress</param>
    /// <returns>0 on success, <see cref="GitError.NotFound"/> is a rebase is not in progress, or another error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_rebase_abort(Git2.Rebase* rebase);

    /// <summary>
    /// Commits the current patch. You must have resolved any conflicts that were introduced during the patch application from the <see cref="git_rebase_next"/> invocation.
    /// </summary>
    /// <param name="id">Pointer in which to store the OID of the newly created commit</param>
    /// <param name="rebase">The rebase that is in-progress</param>
    /// <param name="author">The author of the updated commit, or NULL to keep the author from the original commit</param>
    /// <param name="committer">The committer of the rebase</param>
    /// <param name="message_encoding">
    /// The encoding for the message in the commit, represented with a standard encoding name.<br/>
    /// If message is NULL, this should also be NULL, and the encoding from the original commit will be maintained.<br/>
    /// If message is specified, this may be NULL to indicate that "UTF-8" is to be used.
    /// </param>
    /// <param name="message">The message for this commit, or NULL to use the message from the original commit.</param>
    /// <returns>
    /// 0 on success, <see cref="GitError.Unmerged"/> if there are unmerged changes in the index,
    /// <see cref="GitError.Applied"/> if the current commit has already been applied to the upstream and there is nothing to commit,
    /// or another error code
    /// </returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_rebase_commit(
        GitObjectID* id,
        Git2.Rebase* rebase,
        GitSignature* author,
        GitSignature* committer,
        byte* message_encoding,
        byte* message);

    /// <summary>
    /// Finishes a rebase that is currently in progress once all patches have been applied.
    /// </summary>
    /// <param name="rebase">The rebase that is in-progress</param>
    /// <param name="signature">The identity that is finishing the rebase (optional)</param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_rebase_finish(
        Git2.Rebase* rebase,
        GitSignature* signature);

    /// <summary>
    /// Frees the <see cref="Git2.Rebase"/>* object.
    /// </summary>
    /// <param name="rebase"></param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_rebase_free(Git2.Rebase* rebase);

    /// <summary>
    /// Initializes a rebase operation to rebase the changes in <paramref name="branch"/> relative to <paramref name="upstream"/> onto another branch.
    /// To begin the rebase process, call <see cref="git_rebase_next(Native.GitRebaseOperation**, Git2.Rebase*)"/>. When you have finished with this object, call git_rebase_free.
    /// </summary>
    /// <param name="rebase_out">Pointer to store the rebase object</param>
    /// <param name="repository">The repository to perform the rebase</param>
    /// <param name="branch">The terminal commit to rebase, or NULL to rebase the current branch</param>
    /// <param name="upstream">The commit to begin rebasing from, or NULL to rebase all reachable commits</param>
    /// <param name="onto">The branch to rebase onto, or NULL to rebase onto the given upstream</param>
    /// <param name="options">Options to specify how rebase is performed, or NULL</param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_rebase_init(
        Git2.Rebase** rebase_out,
        Git2.Repository* repository,
        Git2.AnnotatedCommit* branch,
        Git2.AnnotatedCommit* upstream,
        Git2.AnnotatedCommit* onto,
        GitRebaseOptions* options);

    /// <summary>
    /// Gets the index produced by the last operation, which is the result of <see cref="git_rebase_next(Native.GitRebaseOperation**, Git2.Rebase*)"/>
    /// and which will be committed by the next invocation of <see cref="git_rebase_commit(GitObjectID*, Git2.Rebase*, Native.GitSignature*, Native.GitSignature*, byte*, byte*)"/>.
    /// This is useful for resolving conflicts in an in-memory rebase before committing them. You must call <see cref="git_index_free(Git2.Index*)"/>
    /// when you are finished with this.
    /// <br/><br/>
    /// This is only applicable for in-memory rebases; for rebases within a working directory, the changes were applied to the repository's index.
    /// </summary>
    /// <param name="index_out">The result index of the last operation.</param>
    /// <param name="rebase">The in-progress rebase.</param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_rebase_inmemory_index(
        Git2.Index** index_out,
        Git2.Rebase* rebase);

    /// <summary>
    /// Performs the next rebase operation and returns the information about it.
    /// If the operation is one that applies a patch (which is any operation except <see cref="GitRebaseOperationType.Exec"/>)
    /// then the patch will be applied and the index and working directory will be updated with the changes.
    /// If there are conflicts, you will need to address those before committing the changes.
    /// </summary>
    /// <param name="operation">Pointer to store the rebase operation that is to be performed next</param>
    /// <param name="rebase">The rebase in progress</param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_rebase_next(
        GitRebaseOperation** operation,
        Git2.Rebase* rebase);

    /// <summary>
    /// Gets the "onto" ID for merge rebases.
    /// </summary>
    /// <param name="rebase">The in-progress rebase.</param>
    /// <returns>A `const git_oid*` representing the "onto" ID, do not modify/write to</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitObjectID* git_rebase_onto_id(Git2.Rebase* rebase);

    /// <summary>
    /// Gets the "onto" ref name for merge rebases.
    /// </summary>
    /// <param name="rebase">The in-progress rebase</param>
    /// <returns>The "onto" ref name</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_rebase_onto_name(Git2.Rebase* rebase);

    /// <summary>
    /// Opens an existing rebase that was previously started by either an invocation of
    /// <see cref="git_rebase_init(Git2.Rebase**, Git2.Repository*, Git2.AnnotatedCommit*, Git2.AnnotatedCommit*, Git2.AnnotatedCommit*, Native.GitRebaseOptions*)"/>
    /// or by another client.
    /// </summary>
    /// <param name="rebase_out">Pointer to store the rebase object</param>
    /// <param name="repository">The repository that has a rebase in-progress</param>
    /// <param name="options">Options to specify how rebase is performed</param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_rebase_open(
        Git2.Rebase** rebase_out,
        Git2.Repository* repository,
        GitRebaseOptions* options);

    /// <summary>
    /// Gets the rebase operation specified by the given index.
    /// </summary>
    /// <param name="rebase">The in-progress rebase</param>
    /// <param name="idx">The index of the rebase operation to retrieve</param>
    /// <returns>The rebase operation or NULL if <paramref name="idx"/> was out of bounds</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitRebaseOperation* git_rebase_operation_byindex(Git2.Rebase* rebase, nuint idx);

    /// <summary>
    /// Gets the index of the rebase operation that is currently being applied.
    /// If the first operation has not yet been applied (because you have called
    /// <see cref="git_rebase_init(Git2.Rebase**, Git2.Repository*, Git2.AnnotatedCommit*, Git2.AnnotatedCommit*, Git2.AnnotatedCommit*, Native.GitRebaseOptions*)"/>
    /// but not yet <see cref="git_rebase_next(Native.GitRebaseOperation**, Git2.Rebase*)"/>) then this returns <see cref="nuint.MaxValue"/>
    /// </summary>
    /// <param name="rebase">The in-progress rebase</param>
    /// <returns>The index of the rebase operation currently being applied</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial nuint git_rebase_operation_current(Git2.Rebase* rebase);

    /// <summary>
    /// Gets the count of rebase operations that are to be applied.
    /// </summary>
    /// <param name="rebase">The in-progress rebase</param>
    /// <returns>The number of rebase operations in total</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial nuint git_rebase_operation_entrycount(Git2.Rebase* rebase);

    /// <summary>
    /// Gets the original "HEAD" ID for merge rebases.
    /// </summary>
    /// <param name="rebase">The in-progress rebase.</param>
    /// <returns>The original "HEAD" ID, do not modify</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitObjectID* git_rebase_orig_head_id(Git2.Rebase* rebase);

    /// <summary>
    /// Gets the original "HEAD" ref name for merge rebases.
    /// </summary>
    /// <param name="rebase">The in-progress rebase</param>
    /// <returns>The original "HEAD" ref name</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_rebase_orig_head_name(Git2.Rebase* rebase);

    /// <summary>
    /// Native Signature: <c>int git_rebase_options_init(git_rebase_options *opts, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_rebase_options_init(GitRebaseOptions* opts, uint version);
}
