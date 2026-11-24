#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// Amend an existing commit by replacing only non-NULL values. 
    /// </summary>
    /// <param name="id">Pointer in which to store the OID of the newly created commit</param>
    /// <param name="commit_to_amend">The commit to amend</param>
    /// <param name="update_ref">
    /// If not NULL, name of the reference that will be updated to point to this commit.
    /// If the reference is not direct, it will be resolved to a direct reference.
    /// Use "HEAD" to update the HEAD of the current branch and make it point to this commit.
    /// If the reference doesn't exist yet, it will be created.
    /// If it does exist, the first parent must be the tip of this branch.
    /// </param>
    /// <param name="author">
    /// Signature with author and author time of the commit
    /// </param>
    /// <param name="committer">
    /// Signature with committer and commit time of the commit
    /// </param>
    /// <param name="message_encoding">
    /// The encoding for the message in the commit, represented with a standard encoding name.
    /// E.g. "UTF-8". If NULL, no encoding header is written and UTF-8 is assumed.
    /// </param>
    /// <param name="message">Full message for this commit</param>
    /// <param name="tree">
    /// An instance of a `git_tree` object that will be used as the tree for the commit.
    /// This tree object must also be owned by the same repository as <paramref name="commit_to_amend"/>.
    /// </param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// This creates a new commit that is exactly the same as the old commit, except that any non-NULL values will be updated.
    /// The new commit has the same parents as the old commit.
    /// <br/><br/>
    /// The <paramref name="update_ref"/> value works as in the regular <see cref="git_commit_create"/>,
    /// updating the ref to point to the newly rewritten commit. If you want to amend a commit that is not
    /// currently the tip of the branch and then rewrite the following commits to reach a ref, pass this as NULL
    /// and update the rest of the commit chain and ref separately.
    /// <br/><br/>
    /// Unlike <see cref="git_commit_create"/>, the <paramref name="author"/>, <paramref name="committer"/>, <paramref name="message"/>, <paramref name="message_encoding"/>,
    /// and <paramref name="tree"/> parameters can be null, in which case this will use the values from the original <paramref name="commit_to_amend"/>.
    /// <br/><br/>
    /// All parameters have the same meanings as in <see cref="git_commit_create"/>.
    /// </remarks>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_commit_amend(
        GitObjectID* id,
        Git2.Commit* commit_to_amend,
        string? update_ref,
        GitSignature* author,
        GitSignature* committer,
        string? message_encoding,
        byte* message,
        Git2.Tree* tree);

    /// <summary>
    /// Get the author of a commit
    /// </summary>
    /// <param name="commit">A previously loaded commit</param>
    /// <returns>The author of the commit</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitSignature* git_commit_author(Git2.Commit* commit);

    /// <summary>
    /// Get the author of a commit, using the mailmap to map names and email addresses to canonical real names and email addresses.
    /// </summary>
    /// <param name="signature_out">A pointer to store the resolved signature</param>
    /// <param name="commit">A previously loaded commit</param>
    /// <param name="mailmap">The mailmap to resolve with. (may be NULL)</param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// Call <see cref="git_signature_free"/> to free the signature.
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_commit_author_with_mailmap(GitSignature** signature_out, Git2.Commit* commit, Git2.MailMap* mailmap);

    /// <summary>
    /// Get the long "body" of the git commit message
    /// </summary>
    /// <param name="commit">A previously loaded commit</param>
    /// <returns>The body of a commit or NULL when no the message only consists of a summary</returns>
    /// <remarks>
    /// The returned message is the body of the commit, comprising everything but the first paragraph of the message.
    /// Leading and trailing whitespaces are trimmed.
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_commit_body(Git2.Commit* commit);

    /// <summary>
    /// Get the committer of a commit
    /// </summary>
    /// <param name="commit">A previously loaded commit</param>
    /// <returns>The committer of the commit</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitSignature* git_commit_committer(Git2.Commit* commit);

    /// <summary>
    /// Get the committer of a commit, using the mailmap to map names and email addresses to canonical real names and email addresses.
    /// </summary>
    /// <param name="signature_out">A pointer to store the resolved signature</param>
    /// <param name="commit">A previously loaded commit</param>
    /// <param name="mailmap">The mailmap to resolve with. (may be NULL)</param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// Call <see cref="git_signature_free"/> to free the signature.
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_commit_committer_with_mailmap(GitSignature** signature_out, Git2.Commit* commit, Git2.MailMap* mailmap);

    /// <summary>
    /// Create new commit in the repository
    /// </summary>
    /// <param name="id">Pointer in which to store the OID of the newly created commit</param>
    /// <param name="repository">Repository where to store the commit</param>
    /// <param name="update_ref">
    /// If not NULL, name of the reference that will be updated to point to this commit.
    /// If the reference is not direct, it will be resolved to a direct reference.
    /// Use "HEAD" to update the HEAD of the current branch and make it point to this commit.
    /// If the reference doesn't exist yet, it will be created.
    /// If it does exist, the first parent must be the tip of this branch.
    /// </param>
    /// <param name="author">Signature with author and author time of commit</param>
    /// <param name="committer">Signature with committer and * commit time of commit</param>
    /// <param name="message_encoding">
    /// The encoding for the message in the commit, represented with a standard encoding name.
    /// E.g. "UTF-8". If NULL, no encoding header is written and UTF-8 is assumed.
    /// </param>
    /// <param name="message">Full message for this commit</param>
    /// <param name="tree">
    /// An instance of a `git_tree` object that will be used as the tree for the commit.
    /// This tree object must also be owned by the given <paramref name="repository"/>.
    /// </param>
    /// <param name="parent_count">Number of parents for this commit</param>
    /// <param name="parents">
    /// Array of `parent_count` pointers to `git_commit` objects that will be used as the parents for this commit.
    /// This array may be NULL if `parent_count` is 0 (root commit).
    /// All the given commits must be owned by the `repo`.
    /// </param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// The created commit will be written to the Object Database and the given reference will be updated to point to it.
    /// <br/><br/>
    /// The message will not be cleaned up automatically. You can do that with the <see cref="git_message_prettify"/> function.
    /// </remarks>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_commit_create(
        GitObjectID* id,
        Git2.Repository* repository,
        string? update_ref,
        GitSignature* author,
        GitSignature* committer,
        string? message_encoding,
        byte* message,
        Git2.Tree* tree,
        nuint parent_count,
        Git2.Commit** parents);

    /// <summary>
    /// Create a commit and write it into a buffer
    /// </summary>
    /// <param name="buffer">The buffer into which to write the commit object content</param>
    /// <param name="repository">The repository where the referenced tree and parents live</param>
    /// <param name="author">Signature with author and author time of the commit</param>
    /// <param name="committer">Signature with committer and commit time of the commit</param>
    /// <param name="message_encoding">
    /// The encoding for the message in the commit, represented with a standard encoding name.
    /// E.g. "UTF-8". If NULL, no encoding header is written and UTF-8 is assumed.
    /// </param>
    /// <param name="message">Full message for this commit</param>
    /// <param name="tree">
    /// An instance of a `git_tree` object that will be used as the tree for the commit.
    /// This tree object must also be owned by the given <paramref name="repository"/>.
    /// </param>
    /// <param name="parent_count">Number of parents for this commit</param>
    /// <param name="parents">
    /// Array of `parent_count` pointers to `git_commit` objects that will be used as the parents for this commit.
    /// This array may be NULL if `parent_count` is 0 (root commit). All the given commits must be owned by the `repo`.
    /// </param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// Create a commit as with <see cref="git_commit_create"/>, but instead of writing it to the objectdb, write the contents of the object into a buffer.
    /// </remarks>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_commit_create_buffer(
        GitBuffer* buffer,
        Git2.Repository* repository,
        GitSignature* author,
        GitSignature* committer,
        string? message_encoding,
        byte* message,
        Git2.Tree* tree,
        nuint parent_count,
        Git2.Commit** parents);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="id"></param>
    /// <param name="repository"></param>
    /// <param name="commit_content"></param>
    /// <param name="signature"></param>
    /// <param name="signature_field"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_commit_create_with_signature(
        GitObjectID* id,
        Git2.Repository* repository,
        byte* commit_content,
        byte* signature,
        string? signature_field);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="commit_out"></param>
    /// <param name="commit"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_commit_dup(Git2.Commit** commit_out, Git2.Commit* commit);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="signature"></param>
    /// <param name="signed_data"></param>
    /// <param name="repository"></param>
    /// <param name="commit_id"></param>
    /// <param name="field"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_commit_extract_signature(
        GitBuffer* signature,
        GitBuffer* signed_data,
        Git2.Repository* repository,
        GitObjectID* commit_id,
        string? field);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="commit"></param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_commit_free(Git2.Commit* commit);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="header_out"></param>
    /// <param name="commit"></param>
    /// <param name="field"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_commit_header_field(
        GitBuffer* header_out,
        Git2.Commit* commit,
        string field);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="commit"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl), typeof(CallConvSuppressGCTransition)])]
    public static partial GitObjectID* git_commit_id(Git2.Commit* commit);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="commit_out"></param>
    /// <param name="repository"></param>
    /// <param name="id"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_commit_lookup(
        Git2.Commit** commit_out,
        Git2.Repository* repository,
        GitObjectID* id);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="commit_out"></param>
    /// <param name="repository"></param>
    /// <param name="id"></param>
    /// <param name="length"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_commit_lookup_prefix(
        Git2.Commit** commit_out,
        Git2.Repository* repository,
        GitObjectID* id,
        nuint length);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="commit"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_commit_message(Git2.Commit* commit);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="commit"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_commit_message_encoding(Git2.Commit* commit);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="commit"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_commit_message_raw(Git2.Commit* commit);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="ancestor"></param>
    /// <param name="commit"></param>
    /// <param name="n"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_commit_nth_gen_ancestor(Git2.Commit** ancestor, Git2.Commit* commit, uint n);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="commit"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl), typeof(CallConvSuppressGCTransition)])]
    public static partial Git2.Repository* git_commit_owner(Git2.Commit* commit);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="parent"></param>
    /// <param name="commit"></param>
    /// <param name="n"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_commit_parent(Git2.Commit** parent, Git2.Commit* commit, uint n);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="parent"></param>
    /// <param name="commit"></param>
    /// <param name="n"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitObjectID* git_commit_parent_id(Git2.Commit* commit, uint n);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="commit"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial uint git_commit_parentcount(Git2.Commit* commit);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="commit"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_commit_raw_header(Git2.Commit* commit);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="commit"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_commit_summary(Git2.Commit* commit);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="commit"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial ulong git_commit_time(Git2.Commit* commit);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="commit"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int git_commit_time_offset(Git2.Commit* commit);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="tree_out"></param>
    /// <param name="commit"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_commit_tree(Git2.Tree** tree_out, Git2.Commit* commit);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="commit"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitObjectID* git_commit_tree_id(Git2.Commit* commit);

    /// <summary>
    /// Commits the staged changes in the repository; this is a near analog to <c>git commit -m message</c>.
    /// </summary>
    /// <param name="id">pointer to store the new commit's object id</param>
    /// <param name="repository">repository to commit changes in</param>
    /// <param name="message">the commit message</param>
    /// <param name="options">options for creating the commit</param>
    /// <returns>0 on success, <see cref="GitError.Unchanged"/> if there were no changes to commit, or an error code</returns>
    /// <remarks>
    /// By default, empty commits are not allowed.
    /// <br/><br/>
    /// Native Signature: <c>int git_commit_create_from_stage(git_oid *id, git_repository *repo, const char *message, const git_commit_create_options *opts)</c>
    /// </remarks>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_commit_create_from_stage(GitObjectID* id, Git2.Repository* repository, string message, GitCommitCreateOptions* options);

    /// <summary>
    /// Free the commits contained in a commit array.
    /// </summary>
    /// <param name="array">The git_commitarray that contains commits to free</param>
    /// <remarks>
    /// This does not free the <c>git_commitarray</c> itself, since the library will never allocate that object directly itself.
    /// <br/><br/>
    /// Native Signature: <c>void git_commitarray_dispose(git_commitarray *array)</c>
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_commitarray_dispose(GitCommitArray* array);
}
