#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// 
    /// </summary>
    /// <param name="id_out"></param>
    /// <param name="repository"></param>
    /// <param name="tag_name"></param>
    /// <param name="target"></param>
    /// <param name="tagger"></param>
    /// <param name="message"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_tag_annotation_create(
        GitObjectID* id_out,
        Git2.Repository* repository,
        string tag_name,
        Git2.Object* target,
        GitSignature* tagger,
        string message);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="id_out"></param>
    /// <param name="repository"></param>
    /// <param name="tag_name"></param>
    /// <param name="target"></param>
    /// <param name="tagger"></param>
    /// <param name="message"></param>
    /// <param name="force"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_tag_create(
        GitObjectID* id_out,
        Git2.Repository* repository,
        string tag_name,
        Git2.Object* target,
        GitSignature* tagger,
        string message,
        int force);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="id_out"></param>
    /// <param name="repository"></param>
    /// <param name="raw_tag_data"></param>
    /// <param name="force"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_tag_create_from_buffer(
        GitObjectID* id_out,
        Git2.Repository* repository,
        string raw_tag_data,
        int force);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="id_out"></param>
    /// <param name="repository"></param>
    /// <param name="buffer"></param>
    /// <param name="force"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_tag_create_from_buffer(
        GitObjectID* id_out,
        Git2.Repository* repository,
        byte* buffer,
        int force);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="id_out"></param>
    /// <param name="repository"></param>
    /// <param name="tag_name"></param>
    /// <param name="target"></param>
    /// <param name="force"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_tag_create_lightweight(
        GitObjectID* id_out,
        Git2.Repository* repository,
        string tag_name,
        Git2.Object* target,
        int force);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="repository"></param>
    /// <param name="tag_name"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_tag_delete(
        Git2.Repository* repository,
        string tag_name);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="tag_out"></param>
    /// <param name="tag"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_tag_dup(
        Git2.Tag** tag_out,
        Git2.Tag* tag);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="repository"></param>
    /// <param name="callback"></param>
    /// <param name="payload"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_tag_foreach(
        Git2.Repository* repository,
        delegate* unmanaged[Cdecl]<byte*, GitObjectID*, nint, int> callback,
        nint payload);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="tag"></param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_tag_free(Git2.Tag* tag);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="tag"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitObjectID* git_tag_id(Git2.Tag* tag);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="tag_names_out"></param>
    /// <param name="repository"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_tag_list(GitStringArray* tag_names_out, Git2.Repository* repository);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="tag_names_out"></param>
    /// <param name="pattern"></param>
    /// <param name="repository"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_tag_list_match(
        GitStringArray* tag_names_out,
        string pattern,
        Git2.Repository* repository);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="tag_out"></param>
    /// <param name="repository"></param>
    /// <param name="id"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_tag_lookup(
        Git2.Tag** tag_out,
        Git2.Repository* repository,
        GitObjectID* id);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="tag_out"></param>
    /// <param name="repository"></param>
    /// <param name="id"></param>
    /// <param name="id_length"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_tag_lookup_prefix(
        Git2.Tag** tag_out,
        Git2.Repository* repository,
        GitObjectID* id,
        nuint id_length);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="tag"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_tag_message(Git2.Tag* tag);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="tag"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_tag_name(Git2.Tag* tag);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="valid"></param>
    /// <param name="name"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_tag_name_is_valid(int* valid, string name);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="tag"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial Git2.Repository* git_tag_owner(Git2.Tag* tag);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="target_out"></param>
    /// <param name="tag"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_tag_peel(Git2.Object** target_out, Git2.Tag* tag);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="tag"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitSignature* git_tag_tagger(Git2.Tag* tag);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="target_out"></param>
    /// <param name="tag"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_tag_target(Git2.Object** target_out, Git2.Tag* tag);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="tag"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitObjectID* git_tag_target_id(Git2.Tag* tag);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="tag"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitObjectType git_tag_target_type(Git2.Tag* tag);
}
