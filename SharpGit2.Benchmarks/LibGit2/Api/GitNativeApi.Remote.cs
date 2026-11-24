#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

using SharpGit2.Benchmarks.LibGit2.Marshalling;
using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// 
    /// </summary>
    /// <param name="repository"></param>
    /// <param name="remote"></param>
    /// <param name="refspec"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_add_fetch(
        Git2.Repository* repository,
        string remote,
        string refspec);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="repository"></param>
    /// <param name="remote"></param>
    /// <param name="refspec"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_add_push(
        Git2.Repository* repository,
        string remote,
        string refspec);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitRemoteAutoTagOption git_remote_autotag(Git2.Remote* remote);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote"></param>
    /// <param name="direction"></param>
    /// <param name="callbacks"></param>
    /// <param name="proxy_options"></param>
    /// <param name="custom_headers"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_connect(
        Git2.Remote* remote,
        GitDirection direction,
        GitRemoteCallbacks* callbacks,
        GitProxyOptions* proxy_options,
        [MarshalUsing(typeof(StringArrayMarshaller))] ReadOnlySpan<string> custom_headers);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote"></param>
    /// <param name="direction"></param>
    /// <param name="options"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_connect_ext(
        Git2.Remote* remote,
        GitDirection direction,
        GitRemoteConnectOptions* options);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [return: MarshalAs(UnmanagedType.I4)]
    public static partial bool git_remote_connected(Git2.Remote* remote);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote_out"></param>
    /// <param name="repository"></param>
    /// <param name="name"></param>
    /// <param name="url"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_create(
        Git2.Remote** remote_out,
        Git2.Repository* repository,
        string name,
        string url);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote_out"></param>
    /// <param name="repository"></param>
    /// <param name="url"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_create_anonymous(
        Git2.Remote** remote_out,
        Git2.Repository* repository,
        string url);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote_out"></param>
    /// <param name="url"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_create_detached(
        Git2.Remote** remote_out,
        string url);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote_out"></param>
    /// <param name="repository"></param>
    /// <param name="name"></param>
    /// <param name="url"></param>
    /// <param name="fetch"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_create_with_fetchspec(
        Git2.Remote** remote_out,
        Git2.Repository* repository,
        string name,
        string url,
        string fetch);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote_out"></param>
    /// <param name="url"></param>
    /// <param name="options"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_create_with_opts(
        Git2.Remote** remote_out,
        string url,
        GitRemoteCreateOptions* options);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="branch_out"></param>
    /// <param name="remote"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_default_branch(GitBuffer* branch_out, Git2.Remote* remote);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="repository"></param>
    /// <param name="name"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_delete(Git2.Repository* repository, string name);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_disconnect(Git2.Remote* remote);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote"></param>
    /// <param name="refspecs"></param>
    /// <param name="options"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_download(
        Git2.Remote* remote,
        [MarshalUsing(typeof(StringArrayMarshaller))] ReadOnlySpan<string> refspecs,
        GitFetchOptions* options);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote_out"></param>
    /// <param name="remote"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_dup(
        Git2.Remote** remote_out,
        Git2.Remote* remote);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote"></param>
    /// <param name="refspecs"></param>
    /// <param name="options"></param>
    /// <param name="reflog_message"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_fetch(
        Git2.Remote* remote,
        [MarshalUsing(typeof(StringArrayMarshaller))] ReadOnlySpan<string> refspecs,
        GitFetchOptions* options,
        string? reflog_message);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote"></param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_remote_free(Git2.Remote* remote);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="array"></param>
    /// <param name="remote"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_get_fetch_refspecs(
        GitStringArray* array,
        Git2.Remote* remote);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="array"></param>
    /// <param name="remote"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_get_push_refspecs(
        GitStringArray* array,
        Git2.Remote* remote);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote"></param>
    /// <param name="idx"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial Git2.RefSpec* git_remote_get_refspec(Git2.Remote* remote, nuint idx);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote_name"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [return: MarshalAs(UnmanagedType.I4)]
    public static partial bool git_remote_is_valid_name(string remote_name);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="list_out"></param>
    /// <param name="remote"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_list(GitStringArray* list_out, Git2.Repository* repository);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote_out"></param>
    /// <param name="repository"></param>
    /// <param name="name"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_lookup(Git2.Remote** remote_out, Git2.Repository* repository, string name);
    
    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote_heads_out"></param>
    /// <param name="remote_heads_count"></param>
    /// <param name="remote"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_ls(
        GitRemoteHead*** remote_heads_out,
        nuint* remote_heads_count,
        Git2.Remote* remote);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_remote_name(Git2.Remote* remote);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="is_valid"></param>
    /// <param name="name"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_name_is_valid(int* is_valid, string name);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial Git2.Repository* git_remote_owner(Git2.Remote* remote);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote"></param>
    /// <param name="callbacks"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_prune(Git2.Remote* remote, GitRemoteCallbacks* callbacks);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial int git_remote_prune_refs(Git2.Remote* remote);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote"></param>
    /// <param name="refspecs"></param>
    /// <param name="options"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_push(
        Git2.Remote* remote,
        [MarshalUsing(typeof(StringArrayMarshaller))] ReadOnlySpan<string> refspecs,
        GitPushOptions* options);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_remote_pushurl(Git2.Remote* remote);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial nuint git_remote_refspec_count(Git2.Remote* remote);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="problems"></param>
    /// <param name="repository"></param>
    /// <param name="current_name"></param>
    /// <param name="new_name"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_rename(
        GitStringArray* problems,
        Git2.Repository* repository,
        string current_name,
        string new_name);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="repository"></param>
    /// <param name="remote_name"></param>
    /// <param name="value"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_set_autotag(Git2.Repository* repository, string remote_name, GitRemoteAutoTagOption value);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote"></param>
    /// <param name="url"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_set_instance_pushurl(Git2.Remote* remote, string url);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote"></param>
    /// <param name="url"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_set_instance_url(Git2.Remote* remote, string url);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="repository"></param>
    /// <param name="remote_name"></param>
    /// <param name="url"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_set_pushurl(Git2.Repository* repository, string remote_name, string url);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="repository"></param>
    /// <param name="remote_name"></param>
    /// <param name="url"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_set_url(Git2.Repository* repository, string remote_name, string url);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitIndexerProgress* git_remote_stats(Git2.Remote* remote);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_stop(Git2.Remote* remote);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote"></param>
    /// <param name="callbacks"></param>
    /// <param name="update_flags">the <see cref="GitRemoteUpdateFlags"/> for these tips</param>
    /// <param name="download_tags"></param>
    /// <param name="reflog_message"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_update_tips(
        Git2.Remote* remote,
        GitRemoteCallbacks* callbacks,
        GitRemoteUpdateFlags update_flags,
        GitRemoteAutoTagOption download_tags,
        string? reflog_message);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote"></param>
    /// <param name="refspecs"></param>
    /// <param name="options"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_upload(
        Git2.Remote* remote,
        [MarshalUsing(typeof(StringArrayMarshaller))] ReadOnlySpan<string> refspecs,
        GitPushOptions* options);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="remote"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_remote_url(Git2.Remote* remote);

    /// <summary>
    /// Native Signature: <c>int git_fetch_options_init(git_fetch_options *opts, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_fetch_options_init(GitFetchOptions* opts, uint version);

    /// <summary>
    /// Native Signature: <c>int git_proxy_options_init(git_proxy_options *opts, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_proxy_options_init(GitProxyOptions* opts, uint version);

    /// <summary>
    /// Native Signature: <c>int git_push_options_init(git_push_options *opts, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_push_options_init(GitPushOptions* opts, uint version);

    /// <summary>
    /// Native Signature: <c>int git_remote_connect_options_init(git_remote_connect_options *opts, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_connect_options_init(GitRemoteConnectOptions* opts, uint version);

    /// <summary>
    /// Native Signature: <c>int git_remote_create_options_init(git_remote_create_options *opts, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_create_options_init(GitRemoteCreateOptions* opts, uint version);

    /// <summary>
    /// Native Signature: <c>int git_remote_init_callbacks(git_remote_callbacks *opts, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_remote_init_callbacks(GitRemoteCallbacks* opts, uint version);
}
