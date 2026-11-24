#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// Resolve the setup of a new git submodule.
    /// </summary>
    /// <param name="submodule">The submodule to finish adding</param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// This should be called on a submodule once you have called add setup and done the clone of the submodule.
    /// This adds the .gitmodules file and the newly cloned submodule to the index to be ready to be committed
    /// (but doesn't actually do the commit).
    /// <br/><br/>
    /// Native Signature:
    /// <code>
    /// int git_submodule_add_finalize(git_submodule *submodule);
    /// </code>
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_submodule_add_finalize(Git2.Submodule* submodule);

    /// <summary>
    /// Set up a new git submodule for checkout.
    /// </summary>
    /// <param name="submodule_out">The newly created submodule ready to open for clone</param>
    /// <param name="repository">The repository in which you want to create the submodule</param>
    /// <param name="url">URL for the submodule's remote</param>
    /// <param name="path">Path at which the submodule should be created</param>
    /// <param name="use_gitlink">Should workdir contain a gitlink to the repo in .git/modules vs. repo directly in workdir.</param>
    /// <returns>0 on success, <see cref="GitError.Exists"/> if the submodule already exists, or an error code</returns>
    /// <remarks>
    /// This does <c>git submodule add</c> up to the fetch and checkout of the submodule contents.
    /// It preps a new submodule, creates an entry in .gitmodules and creates an empty initialized
    /// repository either at the given path in the working directory or in .git/modules with a gitlink
    /// from the working directory to the new repo.
    /// <br/><br/>
    /// To fully emulate <c>git submodule add</c> call this function, then open the submodule repo
    /// and perform the clone step as needed (if you don't need anything custom see
    /// <see cref="git_submodule_clone(Git2.Repository**, Git2.Submodule*, Native.GitSubmoduleUpdateOptions*)"/>)
    /// Lastly, call <see cref="git_submodule_add_finalize(Git2.Submodule*)"/> to wrap up adding the new submodule
    /// and .gitmodules to the index to be ready to commit.
    /// <br/><br/>
    /// You must call <see cref="git_submodule_free(Git2.Submodule*)"/> on the submodule object when done.
    /// </remarks>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_submodule_add_setup(
        Git2.Submodule** submodule_out,
        Git2.Repository* repository,
        string url,
        string path,
        int use_gitlink);

    /// <summary>
    /// Add current submodule HEAD commit to index of superproject.
    /// </summary>
    /// <param name="submodule">The submodule to add to the index</param>
    /// <param name="write_index">
    /// Boolean if this should immediately write the index file. If you pass this as false,
    /// you will have to get the git_index and explicitly call <see cref="git_index_write(Git2.Index*)"/>
    /// on it to save the change.
    /// </param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_submodule_add_to_index(
        Git2.Submodule* submodule,
        int write_index);

    /// <summary>
    /// Get the branch for the submodule.
    /// </summary>
    /// <param name="submodule">Pointer to submodule object</param>
    /// <returns>Pointer to the submodule branch name</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_submodule_branch(Git2.Submodule* submodule);

    /// <summary>
    /// Perform the clone step for a newly created submodule.
    /// </summary>
    /// <param name="repository_out">The newly created repository object. Optional.</param>
    /// <param name="submodule">The submodule currently waiting for its clone.</param>
    /// <param name="options">The options to use.</param>
    /// <returns>0 on success, or an error code</returns>
    /// <remarks>
    /// This performs the necessary <see cref="git_clone(Git2.Repository**, string, string, Native.GitCloneOptions*)"/>
    /// to setup a newly-created submodule.
    /// </remarks>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_submodule_clone(
        Git2.Repository** repository_out,
        Git2.Submodule* submodule,
        int init,
        GitSubmoduleUpdateOptions* options);

    /// <summary>
    /// Create an in-memory copy of a submodule. The copy must be explicitly free'd or it will leak.
    /// </summary>
    /// <param name="submodule_out">Pointer to store the copy of the submodule.</param>
    /// <param name="submodule">Original submodule to copy.</param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_submodule_dup(
        Git2.Submodule** submodule_out,
        Git2.Submodule* submodule);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="submodule"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitSubmoduleRecurseType git_submodule_fetch_recurse_submodules(Git2.Submodule* submodule);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="repository"></param>
    /// <param name="callback"></param>
    /// <param name="payload"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_submodule_foreach(
        Git2.Repository* repository,
        delegate* unmanaged[Cdecl]<Git2.Submodule*, byte*, nint, int> callback,
        nint payload);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="submodule"></param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_submodule_free(Git2.Submodule* submodule);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="submodule"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitObjectID* git_submodule_head_id(Git2.Submodule* submodule);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="submodule"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitSubmoduleIgnoreType git_submodule_ignore(Git2.Submodule* submodule);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="submodule"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitObjectID* git_submodule_index_id(Git2.Submodule* submodule);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="submodule"></param>
    /// <param name="overwrite"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_submodule_init(
        Git2.Submodule* submodule,
        int overwrite);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="location_status"></param>
    /// <param name="submodule"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_submodule_location(
        uint* location_status,
        Git2.Submodule* submodule);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="submodule_out"></param>
    /// <param name="repository"></param>
    /// <param name="name"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_submodule_lookup(
        Git2.Submodule** submodule_out,
        Git2.Repository* repository,
        string name);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="submodule"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_submodule_name(Git2.Submodule* submodule);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="repository_out"></param>
    /// <param name="submodule"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_submodule_open(
        Git2.Repository** repository_out,
        Git2.Submodule* submodule);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="submodule"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial Git2.Repository* git_submodule_owner(Git2.Submodule* submodule);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="submodule"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_submodule_path(Git2.Submodule* submodule);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="submodule"></param>
    /// <param name="force"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_submodule_reload(
        Git2.Submodule* submodule,
        int force);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="repository_out"></param>
    /// <param name="submodule"></param>
    /// <param name="use_gitlink"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_submodule_repo_init(
        Git2.Repository** repository_out,
        Git2.Submodule* submodule,
        int use_gitlink);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="buffer"></param>
    /// <param name="repository"></param>
    /// <param name="url"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_submodule_resolve_url(
        GitBuffer* buffer,
        Git2.Repository* repository,
        string url);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="repository"></param>
    /// <param name="name"></param>
    /// <param name="branch"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_submodule_set_branch(
        Git2.Repository* repository,
        string name,
        string branch);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="repository"></param>
    /// <param name="name"></param>
    /// <param name="fetch_recurse_submodules"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_submodule_set_fetch_recurse_submodules(
        Git2.Repository* repository,
        string name,
        GitSubmoduleRecurseType fetch_recurse_submodules);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="repository"></param>
    /// <param name="name"></param>
    /// <param name="ignore"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_submodule_set_ignore(
        Git2.Repository* repository,
        string name,
        GitSubmoduleIgnoreType ignore);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="repository"></param>
    /// <param name="name"></param>
    /// <param name="update"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_submodule_set_update(
        Git2.Repository* repository,
        string name,
        GitSubmoduleUpdateType update);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="repository"></param>
    /// <param name="name"></param>
    /// <param name="url"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_submodule_set_url(
        Git2.Repository* repository,
        string name,
        string url);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="status"></param>
    /// <param name="repository"></param>
    /// <param name="name"></param>
    /// <param name="ignore"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_submodule_status(
        uint* status,
        Git2.Repository* repository,
        string name,
        GitSubmoduleIgnoreType ignore);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="submodule"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_submodule_sync(Git2.Submodule* submodule);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="submodule"></param>
    /// <param name="options"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_submodule_update(
        Git2.Submodule* submodule,
        GitSubmoduleUpdateOptions* options);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="submodule"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitSubmoduleUpdateType git_submodule_update_strategy(Git2.Submodule* submodule);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="submodule"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_submodule_url(Git2.Submodule* submodule);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="submodule"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitObjectID* git_submodule_wd_id(Git2.Submodule* submodule);

    /// <summary>
    /// Native Signature: <c>int git_submodule_update_options_init(git_submodule_update_options *opts, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_submodule_update_options_init(GitSubmoduleUpdateOptions* opts, uint version);
}
