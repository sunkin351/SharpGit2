#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// Merges the given commit(s) into HEAD, writing the results into the working directory.
    /// Any changes are staged for commit and any conflicts are written to the index.
    /// Callers should inspect the repository's index after this completes,
    /// resolve any conflicts and prepare a commit.
    /// </summary>
    /// <param name="repository">the repository to merge</param>
    /// <param name="their_heads">the heads to merge into</param>
    /// <param name="their_heads_count">the number of heads to merge</param>
    /// <param name="merge_options">merge options</param>
    /// <param name="checkout_options">checkout options</param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// For compatibility with git, the repository is put into a merging state.
    /// Once the commit is done (or if the user wishes to abort), you should clear
    /// this state by calling <see cref="git_repository_state_cleanup(Git2.Repository*)"/>.
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_merge(
        Git2.Repository* repository,
        Git2.AnnotatedCommit** their_heads,
        nuint their_heads_count,
        GitMergeOptions* merge_options,
        GitCheckoutOptions* checkout_options);

    /// <summary>
    /// Analyzes the given branch(es) and determines the opportunities for merging them into the HEAD of the repository.
    /// </summary>
    /// <param name="analysis_out">analysis enumeration that the result is written into</param>
    /// <param name="preference_out">One of the `git_merge_preference_t` flag.</param>
    /// <param name="repository">the repository to merge</param>
    /// <param name="their_heads">the heads to merge into</param>
    /// <param name="their_heads_count">the number of heads to merge</param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_merge_analysis(
        GitMergeAnalysisResult* analysis_out,
        GitMergePreference* preference_out,
        Git2.Repository* repository,
        Git2.AnnotatedCommit** their_heads,
        nuint their_heads_count);

    /// <summary>
    /// Analyzes the given branch(es) and determines the opportunities for merging them into a reference.
    /// </summary>
    /// <param name="analysis_out">analysis enumeration that the result is written into</param>
    /// <param name="preference_out">One of the `git_merge_preference_t` flags.</param>
    /// <param name="repository">the repository to merge</param>
    /// <param name="our_ref">the reference to perform the analysis from</param>
    /// <param name="their_heads">the heads to merge into</param>
    /// <param name="their_heads_count">the number of heads to merge</param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_merge_analysis_for_ref(
        GitMergeAnalysisResult* analysis_out,
        GitMergePreference* preference_out,
        Git2.Repository* repository,
        Git2.Reference* our_ref,
        Git2.AnnotatedCommit** their_heads,
        nuint their_heads_count);

    /// <summary>
    /// Find a merge base between two commits
    /// </summary>
    /// <param name="id_out">the OID of a merge base between <paramref name="one"/> and <paramref name="two"/></param>
    /// <param name="repository">the repository where the commits exist</param>
    /// <param name="one">The first commit</param>
    /// <param name="two">The second commit</param>
    /// <returns>0 on success, <see cref="GitError.NotFound"/> if not found, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_merge_base(
        GitObjectID* id_out,
        Git2.Repository* repository,
        GitObjectID* one,
        GitObjectID* two);

    /// <summary>
    /// Find a merge base given a list of commits
    /// </summary>
    /// <param name="id_out">The OID of a merge base considering all the commits</param>
    /// <param name="repository">The repository where the commits exist</param>
    /// <param name="length">The number of commits provided in <paramref name="input_array"/></param>
    /// <param name="input_array">Object ID's of the commits</param>
    /// <returns>0 on success, <see cref="GitError.NotFound"/> if not found, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_merge_base_many(
        GitObjectID* id_out,
        Git2.Repository* repository,
        nuint length,
        GitObjectID* input_array);

    /// <summary>
    /// Find a merge base in preparation for an octopus merge
    /// </summary>
    /// <param name="id_out">The OID of a merge base considering all the commits</param>
    /// <param name="repository">The repository where the commits exist</param>
    /// <param name="length">The number of commits provided in <paramref name="input_array"/></param>
    /// <param name="input_array">Object ID's of the commits</param>
    /// <returns>0 on success, <see cref="GitError.NotFound"/> if not found, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_merge_base_octopus(
        GitObjectID* id_out,
        Git2.Repository* repository,
        nuint length,
        GitObjectID* input_array);

    /// <summary>
    /// Find merge bases between two commits
    /// </summary>
    /// <param name="ids_out">Array in which to store the resulting ids</param>
    /// <param name="repository">The repository where the commits exist</param>
    /// <param name="one">The first commit</param>
    /// <param name="two">The second commit</param>
    /// <returns>0 on success, <see cref="GitError.NotFound"/> if not found, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_merge_bases(
        GitObjectIDArray* ids_out,
        Git2.Repository* repository,
        GitObjectID* one,
        GitObjectID* two);

    /// <summary>
    /// Find all merge bases given a list of commits
    /// </summary>
    /// <param name="id_out">Array in which to store the resulting ids</param>
    /// <param name="repository">The repository where the commits exist</param>
    /// <param name="length">The number of commits provided in <paramref name="input_array"/></param>
    /// <param name="input_array">Object ID's of the commits</param>
    /// <returns>0 on success, <see cref="GitError.NotFound"/> if not found, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_merge_bases_many(
        GitObjectIDArray* id_out,
        Git2.Repository* repository,
        nuint length,
        GitObjectID* input_array);

    /// <summary>
    /// Merge two commits, producing a <see cref="Git2.Index"/> that reflects the result of the merge.
    /// The index may be written as-is to the working directory or checked out.
    /// If the index is to be converted to a tree, the caller should resolve any conflicts
    /// that arose as part of the merge.
    /// </summary>
    /// <param name="index_out">Pointer to store the index result in</param>
    /// <param name="repository">Repository that contains the given trees</param>
    /// <param name="our_commit">The commit that reflects the destination tree</param>
    /// <param name="their_commit">the commit to merge into <paramref name="our_commit"/></param>
    /// <param name="options">The merge options (or null for defaults)</param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_merge_commits(
        Git2.Index** index_out,
        Git2.Repository* repository,
        Git2.Commit* our_commit,
        Git2.Commit* their_commit,
        GitMergeOptions* options);

    /// <summary>
    /// Merge two files as they exist in the in-memory data structures,
    /// using the given common ancestor as the baseline, producing a
    /// <see cref="GitMergeFileResult"/> that reflects the merge result.
    /// <paramref name="result"/> must be freed with <see cref="git_merge_file_result_free"/>.
    /// </summary>
    /// <param name="result">The <see cref="Native.GitMergeFileResult"/> to be filled in</param>
    /// <param name="ancestor">The contents of the ancestor file</param>
    /// <param name="ours">The contents of the file in "our" side</param>
    /// <param name="theirs">The contents of the file in "their" side</param>
    /// <param name="options">The merge file options or `NULL` for defaults</param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// Note that this function does not reference a repository and any configuration must be passed as 
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_merge_file(
        GitMergeFileResult* result,
        GitMergeFileInput* ancestor,
        GitMergeFileInput* ours,
        GitMergeFileInput* theirs,
        GitMergeFileOptions* options);

    /// <summary>
    /// Merge two files as they exist in the index, using the given common ancestor as the baseline, producing a
    /// <see cref="Native.GitMergeFileResult"/> that reflects the merge result. The <see cref="Native.GitMergeFileResult"/>
    /// must be freed with <see cref="git_merge_file_result_free"/>.
    /// </summary>
    /// <param name="result">The <see cref="Native.GitMergeFileResult"/> to be filled in</param>
    /// <param name="repository">The repository</param>
    /// <param name="ancestor">The index entry for the ancestor file (stage level 1)</param>
    /// <param name="ours">The index entry for our file (stage level 2)</param>
    /// <param name="theirs">The index entry for their file (stage level 3)</param>
    /// <param name="options">The merge file options or NULL</param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_merge_file_from_index(
        GitMergeFileResult* result,
        Git2.Repository* repository,
        GitIndexEntry* ancestor,
        GitIndexEntry* ours,
        GitIndexEntry* theirs,
        GitMergeFileOptions* options);

    /// <summary>
    /// Frees a <see cref="Native.GitMergeFileResult"/>. (Not not actually, just any memory it refers to.)
    /// </summary>
    /// <param name="result">The result to free or `NULL`</param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_merge_file_result_free(GitMergeFileResult* result);

    /// <summary>
    /// Merge two trees, producing a <see cref="Git2.Index"/> that reflects the result of the merge.
    /// The index may be written as-is to the working directory or checked out. If the index is to
    /// be converted to a tree, the caller should resolve any conflicts that arose as part of the merge.
    /// </summary>
    /// <param name="index_out">Pointer to store the resulting index in.</param>
    /// <param name="repository">The repository that contains the given trees</param>
    /// <param name="ancestor_tree">The common ancestor between the trees (or null if none)</param>
    /// <param name="our_tree">The tree that reflects the destination tree</param>
    /// <param name="their_tree">the tree to merge in to <paramref name="our_tree"/></param>
    /// <param name="options">The merge tree options (or null for defaults)</param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_merge_trees(
        Git2.Index** index_out,
        Git2.Repository* repository,
        Git2.Tree* ancestor_tree,
        Git2.Tree* our_tree,
        Git2.Tree* their_tree,
        GitMergeOptions* options);

    /// <summary>
    /// Native Signature: <c>int git_merge_file_input_init(git_merge_file_input *opts, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_merge_file_input_init(GitMergeFileInput* opts, uint version);

    /// <summary>
    /// Native Signature: <c>int git_merge_file_options_init(git_merge_file_options *opts, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_merge_file_options_init(GitMergeFileOptions* opts, uint version);

    /// <summary>
    /// Native Signature: <c>int git_merge_options_init(git_merge_options *opts, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_merge_options_init(GitMergeOptions* opts, uint version);
}
