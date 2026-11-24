#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

using SharpGit2.Benchmarks.LibGit2.Marshalling;
using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// Create a new branch pointing at a target commit
    /// </summary>
    /// <param name="reference_out">Pointer where to store the underlying reference.</param>
    /// <param name="repository">the repository to create the branch in.</param>
    /// <param name="branch_name">
    /// Name for the branch; this name is validated for consistency.
    /// It should also not conflict with an already existing branch name.
    /// </param>
    /// <param name="target">
    /// Commit to which this branch should point. This object must belong to the given <paramref name="repository"/>.
    /// </param>
    /// <param name="force">Overwrite existing branch.</param>
    /// <returns>
    /// 0 on success, <see cref="GitError.InvalidSpec"/> or an error code. A proper reference is written
    /// in the refs/heads namespace pointing to the provided target commit.
    /// </returns>
    /// <remarks>
    /// A new direct reference will be created pointing to this target commit.
    /// If <paramref name="force"/> is true and a reference already exists with the given name,
    /// it'll be replaced.
    /// <br/><br/>
    /// The returned reference must be freed by the user.
    /// <br/><br/>
    /// The branch name will be checked for validity. See <see cref="git_tag_create"/> for rules about valid names.
    /// </remarks>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_branch_create(
        Git2.Reference** reference_out,
        Git2.Repository* repository,
        string branch_name,
        Git2.Commit* target,
        int force);

    /// <summary>
    /// Create a new branch pointing at a target commit
    /// </summary>
    /// <param name="reference_out">Pointer where to store the underlying reference.</param>
    /// <param name="repository">the repository to create the branch in.</param>
    /// <param name="branch_name">
    /// Name for the branch; this name is validated for consistency.
    /// It should also not conflict with an already existing branch name.
    /// </param>
    /// <param name="commit">Commit to which this branch should point. This object must belong to the given <paramref name="repository"/>.</param>
    /// <param name="force">Overwrite existing branch.</param>
    /// <returns>
    /// 0 on success, <see cref="GitError.InvalidSpec"/> or an error code. A proper reference is written
    /// in the refs/heads namespace pointing to the provided target commit.
    /// </returns>
    /// <remarks>
    /// This behaves like <see cref="git_branch_create"/> but takes an annotated commit,
    /// which lets you specify which extended sha syntax string was specified
    /// by a user, allowing for more exact reflog messages.
    /// See the documentation for <see cref="git_branch_create"/>.
    /// </remarks>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_branch_create_from_annotated(
        Git2.Reference** reference_out,
        Git2.Repository* repository,
        string branch_name,
        Git2.AnnotatedCommit* commit,
        int force);

    /// <summary>
    /// Delete an existing branch reference.
    /// </summary>
    /// <param name="branch">A valid reference representing a branch</param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// Note that if the deletion succeeds, the reference object will not be valid anymore,
    /// and should be freed immediately by the user using <see cref="git_reference_free"/>.
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_branch_delete(Git2.Reference* branch);

    /// <summary>
    /// Determine if any HEAD points to the current branch
    /// </summary>
    /// <param name="branch">A reference to a local branch.</param>
    /// <returns>
    /// 1 if branch is checked out, 0 if it isn't,
    /// an error code otherwise.
    /// </returns>
    /// <remarks>
    /// This will iterate over all known linked repositories (usually in the form of worktrees)
    /// and report whether any HEAD is pointing at the current branch.
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int git_branch_is_checked_out(Git2.Reference* branch);

    /// <summary>
    /// Determine if HEAD points to the given branch
    /// </summary>
    /// <param name="branch">A reference to a local branch.</param>
    /// <returns>
    /// 1 if HEAD points at the branch, 0 if it isn't,
    /// or a negative value as an error code.
    /// </returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int git_branch_is_head(Git2.Reference* branch);

    /// <summary>
    /// Free a branch iterator
    /// </summary>
    /// <param name="iterator">the iterator to free</param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_branch_iterator_free(Git2.BranchIterator* iterator);

    /// <summary>
    /// Create an iterator which loops over the requested branches.
    /// </summary>
    /// <param name="iterator_out">the iterator</param>
    /// <param name="repository">Repository where to find the branches.</param>
    /// <param name="flags">Filtering flags for the branch listing.</param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_branch_iterator_new(Git2.BranchIterator** iterator_out, Git2.Repository* repository, GitBranchType flags);

    /// <summary>
    /// Lookup a branch by its name in a repository.
    /// </summary>
    /// <param name="branch_out">pointer to the looked-up branch reference</param>
    /// <param name="repository">the repository to look up the branch</param>
    /// <param name="branch_name">Name of the branch to be looked-up; this name is validated for consistency.</param>
    /// <param name="branchType">
    /// Type of the considered branch. This should be either
    /// <see cref="GitBranchType.Local"/> or <see cref="GitBranchType.Remote"/>.
    /// </param>
    /// <returns>
    /// 0 on success; <see cref="GitError.NotFound"/> when no matching branch exists,
    /// <see cref="GitError.InvalidSpec"/>, otherwise an error code.
    /// </returns>
    /// <remarks>
    /// The generated reference must be freed by the user.
    /// The branch name will be checked for validity.
    /// </remarks>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_branch_lookup(
        Git2.Reference** branch_out,
        Git2.Repository* repository,
        string branch_name,
        GitBranchType branchType);

    /// <summary>
    /// Move/rename an existing local branch reference.
    /// </summary>
    /// <param name="branch_out">New reference object for the updated name.</param>
    /// <param name="branch">Current underlying reference of the branch.</param>
    /// <param name="new_branch_name">Target name of the branch once the move is performed; this name is validated for consistency.</param>
    /// <param name="force">Overwrite existing branch.</param>
    /// <returns>0 on success, <see cref="GitError.InvalidSpec"/> or an error code.</returns>
    /// <remarks>
    /// The new branch name will be checked for validity.
    /// See <see cref="git_tag_create"/> for rules about valid names.
    /// <br/><br/>
    /// Note that if the move succeeds, the old reference object will
    /// not be valid anymore, and should be freed immediately by the
    /// user using <see cref="git_reference_free"/>.
    /// </remarks>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_branch_move(
        Git2.Reference** branch_out,
        Git2.Reference* branch,
        string new_branch_name,
        int force);

    /// <summary>
    /// Get the branch name
    /// </summary>
    /// <param name="name_out">
    /// Pointer to the abbreviated reference name. Owned by ref,
    /// do not free.
    /// </param>
    /// <param name="branch_reference">
    /// A reference object, ideally pointing to a branch
    /// </param>
    /// <returns>
    /// 0 on success; <see cref="GitError.Invalid"/> if the reference
    /// isn't either a local or remote branch, otherwise an error code.
    /// </returns>
    /// <remarks>
    /// Given a reference object, this will check that it really is a
    /// branch (ie. it lives under "refs/heads/" or "refs/remotes/"),
    /// and return the branch part of it.
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_branch_name(byte** name_out, Git2.Reference* branch_reference);

    /// <summary>
    /// Determine whether a branch name is valid, meaning that (when prefixed with <c>refs/heads/</c>) that it is a valid reference name,
    /// and that any additional branch name restrictions are imposed (eg, it cannot start with a <c>-</c>).
    /// </summary>
    /// <param name="valid">Output pointer to set with validity of given branch name</param>
    /// <param name="name">A branch name to test</param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_branch_name_is_valid(int* valid, byte* name);

    /// <inheritdoc cref="git_branch_name_is_valid(int*, byte*)"/>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_branch_name_is_valid(int* valid, [MarshalUsing(typeof(SpanStringMarshaller))] ReadOnlySpan<char> name);

    /// <summary>
    /// Retrieve the next branch from the iterator
    /// </summary>
    /// <param name="reference_out">The reference</param>
    /// <param name="type_out">The type of branch (local or remote-tracking)</param>
    /// <param name="iterator">The branch iterator</param>
    /// <returns>0 on success, <see cref="GitError.IterationOver"/> if there are no more branches, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_branch_next(Git2.Reference** reference_out, GitBranchType* type_out, Git2.BranchIterator* iterator);

    /// <summary>
    /// Find the remote name of a remote-tracking branch
    /// </summary>
    /// <param name="name_out">The buffer into which the name will be written.</param>
    /// <param name="repository">The repository where the branch lives.</param>
    /// <param name="refname">Complete name of the remote tracking branch.</param>
    /// <returns>
    /// 0 on success, <see cref="GitError.NotFound"/> when no matching remote was found,
    /// <see cref="GitError.Ambiguous"/> when the branch maps to multiple remotes, or an error code
    /// </returns>
    /// <remarks>
    /// This will return the name of the remote whose fetch refspec is matching the given branch.
    /// E.g. given a branch "refs/remotes/test/master", it will extract the "test" part.
    /// If refspecs from multiple remotes match, the function will return GIT_EAMBIGUOUS.
    /// </remarks>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_branch_remote_name(GitBuffer* name_out, Git2.Repository* repository, string refname);

    /// <summary>
    /// Set a branch's upstream branch
    /// </summary>
    /// <param name="branch">The branch to configure</param>
    /// <param name="branch_name">Remote-tracking or local branch to set as upstream.</param>
    /// <returns>
    /// 0 on success, <see cref="GitError.NotFound"/> if there's no branch with the name specified in <paramref name="branch_name"/>, or an error code
    /// </returns>
    /// <remarks>
    /// This will update the configuration to set the branch named branch_name as the upstream of branch. Pass a NULL name to unset the upstream information.
    /// <br/><br/>
    /// NOTE: The actual tracking reference must have been already created for the operation to succeed.
    /// </remarks>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_branch_set_upstream(Git2.Reference* branch, string branch_name);

    /// <summary>
    /// Get the upstream of a branch
    /// </summary>
    /// <param name="branch_out">Pointer where to store the retrieved reference.</param>
    /// <param name="branch">Current underlying reference of the branch.</param>
    /// <returns>0 on success, <see cref="GitError.NotFound"/> when no remote tracking reference exists, or an error code</returns>
    /// <remarks>
    /// Given a reference, this will return a new reference object corresponding to its remote tracking branch. The reference must be a local branch.
    /// <br/><br/>
    /// See <see cref="git_branch_upstream_name(Native.GitBuffer*, Git2.Repository*, string)"/> for details on the resolution.
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_branch_upstream(Git2.Reference** branch_out, Git2.Reference* branch);

    /// <summary>
    /// Retrieve the upstream merge of a local branch
    /// </summary>
    /// <param name="buffer">The buffer into which to write the name</param>
    /// <param name="repository">The repository in which to look</param>
    /// <param name="refname">The full name of the branch</param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// This will return the currently configured "branch.*.merge" for a given branch. This branch must be local.
    /// </remarks>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_branch_upstream_merge(GitBuffer* buffer, Git2.Repository* repository, string refname);

    /// <inheritdoc cref="git_branch_upstream_merge(Native.GitBuffer*, Git2.Repository*, string)"/>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_branch_upstream_merge(GitBuffer* buffer, Git2.Repository* repository, byte* refname);

    /// <summary>
    /// Get the upstream name of a branch
    /// </summary>
    /// <param name="buffer">The buffer into which the name will be written.</param>
    /// <param name="repository">The repository where the branches live.</param>
    /// <param name="refname">Reference name of the local branch.</param>
    /// <returns>0 on success, <see cref="GitError.NotFound"/> when no remote tracking reference exists, or an error code</returns>
    /// <remarks>
    /// Given a local branch, this will return its remote-tracking branch information, as a full reference name,
    /// ie. "feature/nice" would become "refs/remote/origin/feature/nice", depending on that branch's configuration.
    /// </remarks>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_branch_upstream_name(GitBuffer* buffer, Git2.Repository* repository, string refname);

    /// <inheritdoc cref="git_branch_upstream_name(Native.GitBuffer*, Git2.Repository*, string)"/>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_branch_upstream_name(GitBuffer* buffer, Git2.Repository* repository, byte* refname);

    /// <summary>
    /// Retrieve the upstream remote of a local branch
    /// </summary>
    /// <param name="buffer">The buffer into which to write the name</param>
    /// <param name="repository">The repository in which to look</param>
    /// <param name="refname">The full name of the branch</param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// This will return the currently configured "branch.*.remote" for a given branch. This branch must be local.
    /// </remarks>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_branch_upstream_remote(GitBuffer* buffer, Git2.Repository* repository, string refname);

    /// <inheritdoc cref="git_branch_upstream_remote(Native.GitBuffer*, Git2.Repository*, string)"/>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_branch_upstream_remote(GitBuffer* buffer, Git2.Repository* repository, byte* refname);
}
