#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// Frees an annotated commit.
    /// </summary>
    /// <param name="commit">annotated commit to free</param>
    /// <remarks>
    /// Native Signature:
    /// <code>
    /// void git_annotated_commit_free(git_annotated_commit *commit);
    /// </code>
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_annotated_commit_free(Git2.AnnotatedCommit* commit);

    /// <summary>
    /// Create an annotated commit from the given fetch head data.
    /// The resulting annotated commit must be freed with <see cref="git_annotated_commit_free"/>.
    /// </summary>
    /// <param name="commit_out">pointer to store the git_annotated_commit result in</param>
    /// <param name="repository">repository that contains the given commit</param>
    /// <param name="branchName">name of the (remote) branch</param>
    /// <param name="remoteUrl">url of the remote</param>
    /// <param name="id">the commit object id of the remote branch</param>
    /// <returns>
    /// 0 on success, or an error code
    /// </returns>
    /// <remarks>
    /// Native Signature:
    /// <code>
    /// int git_annotated_commit_from_fetchhead(git_annotated_commit **out, git_repository *repo, const char *branch_name, const char *remote_url, const git_oid *id);
    /// </code>
    /// </remarks>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_annotated_commit_from_fetchhead(
        Git2.AnnotatedCommit** commit_out,
        Git2.Repository* repository,
        string branchName,
        string remoteUrl,
        GitObjectID* id);

    ///<inheritdoc cref="git_annotated_commit_from_fetchhead(Git2.AnnotatedCommit**, Git2.Repository*, string, string, GitObjectID*)"/>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_annotated_commit_from_fetchhead(
        Git2.AnnotatedCommit** commit_out,
        Git2.Repository* repository,
        string branchName,
        string remoteUrl,
        in GitObjectID id);

    /// <summary>
    /// Creates an annotated commit from the given reference.
    /// The resulting annotated commit must be freed with <see cref="git_annotated_commit_free"/>.
    /// </summary>
    /// <param name="commit_out">pointer to store the git_annotated_commit result in</param>
    /// <param name="repo">repository that contains the given reference</param>
    /// <param name="reference">reference to use to lookup the annotated commit</param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// Native Signature:
    /// <code>
    /// int git_annotated_commit_from_ref(git_annotated_commit **out, git_repository *repo, const git_reference *ref);
    /// </code>
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_annotated_commit_from_ref(Git2.AnnotatedCommit** commit_out, Git2.Repository* repo, Git2.Reference* reference);

    /// <summary>
    /// Creates an annotated commit from a revision string.
    /// </summary>
    /// <param name="commit_out">pointer to store the git_annotated_commit result in</param>
    /// <param name="repo">repository that contains the given commit</param>
    /// <param name="revspec">the extended sha syntax string to use to lookup the commit</param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// See <c>man gitrevisions</c>, or http://git-scm.com/docs/git-rev-parse.html#_specifying_revisions for information on the syntax accepted.
    /// <br/><br/>
    /// Native Signature:
    /// <code>
    /// int git_annotated_commit_from_revspec(git_annotated_commit **out, git_repository *repo, const char *revspec);
    /// </code>
    /// </remarks>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_annotated_commit_from_revspec(Git2.AnnotatedCommit** commit_out, Git2.Repository* repo, string revspec);

    /// <summary>
    /// Gets the commit ID that the given annotated commit referes to.
    /// </summary>
    /// <param name="commit">the given annotated commit</param>
    /// <returns>The commit ID</returns>
    /// <remarks>
    /// Native Signature:
    /// <code>
    /// const git_oid * git_annotated_commit_id(const git_annotated_commit *commit);
    /// </code>
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitObjectID* git_annotated_commit_id(Git2.AnnotatedCommit* commit);

    /// <summary>
    /// Creates an annotated commit from the given id.
    /// The resulting annotated commit must be freed with <see cref="git_annotated_commit_free"/>.
    /// </summary>
    /// <param name="commit_out">pointer to store the git_annotated_commit result in</param>
    /// <param name="repo">repository that contains the given commit</param>
    /// <param name="id">the commit object id to lookup</param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// An annotated commit contains information about how it was looked up,
    /// which may be useful for functions like merge or rebase to provide context
    /// to the operation. For example, conflict files will include the name of the
    /// source or target branches being merged. It is therefore preferable to use
    /// the most specific function (e.g. <see cref="git_annotated_commit_from_ref"/>)
    /// instead of this one when that data is known.
    /// <br/><br/>
    /// Native Signature:
    /// <code>
    /// int git_annotated_commit_lookup(git_annotated_commit **out, git_repository *repo, const git_oid *id);
    /// </code>
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_annotated_commit_lookup(Git2.AnnotatedCommit** commit_out, Git2.Repository* repo, GitObjectID* id);

    ///<inheritdoc cref="git_annotated_commit_lookup"/>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_annotated_commit_lookup(Git2.AnnotatedCommit** commit_out, Git2.Repository* repo, in GitObjectID id);

    /// <summary>
    /// Get the refname that the given annotated commit referes to.
    /// </summary>
    /// <param name="commit">the given annotated commit</param>
    /// <returns>The ref name</returns>
    /// <remarks>
    /// Native Signature:
    /// <code>
    /// const char * git_annotated_commit_ref(const git_annotated_commit *commit);
    /// </code>
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_annotated_commit_ref(Git2.AnnotatedCommit* commit);
}
