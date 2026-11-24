#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// 
    /// </summary>
    /// <param name="odb"></param>
    /// <param name="backend"></param>
    /// <param name="priority"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_odb_add_alternate(Git2.ObjectDatabase* odb, Git2.ObjectDatabaseBackend* backend, int priority);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="odb"></param>
    /// <param name="backend"></param>
    /// <param name="priority"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_odb_add_backend(Git2.ObjectDatabase* odb, Git2.ObjectDatabaseBackend* backend, int priority);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="odb"></param>
    /// <param name="path"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_odb_add_disk_alternate(Git2.ObjectDatabase* odb, string path);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="odb"></param>
    /// <param name="id"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_odb_exists(Git2.ObjectDatabase* odb, GitObjectID* id);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="odb"></param>
    /// <param name="id"></param>
    /// <param name="flags"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_odb_exists_ext(Git2.ObjectDatabase* odb, GitObjectID* id, GitObjectDatabaseLookupFlags flags);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="id_out"></param>
    /// <param name="odb"></param>
    /// <param name="short_id"></param>
    /// <param name="length"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_odb_exists_prefix(GitObjectID* id_out, Git2.ObjectDatabase* odb, GitObjectID* short_id, nuint length);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="odb"></param>
    /// <param name="ids"></param>
    /// <param name="count"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_odb_expand_ids(Git2.ObjectDatabase* odb, GitObjectDatabaseExpandID* ids, nuint count);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="odb"></param>
    /// <param name="cb"></param>
    /// <param name="payload"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_odb_foreach(
        Git2.ObjectDatabase* odb,
        delegate* unmanaged[Cdecl]<GitObjectID*, nint, int> cb,
        nint payload);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="odb"></param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_odb_free(Git2.ObjectDatabase* odb);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="backend_out"></param>
    /// <param name="odb"></param>
    /// <param name="position"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_odb_get_backend(Git2.ObjectDatabaseBackend** backend_out, Git2.ObjectDatabase* odb, nuint position);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="odb"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial nuint git_odb_num_backends(Git2.ObjectDatabase* odb);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="object"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void* git_odb_object_data(Git2.ObjectDatabaseObject* @object);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="object_out"></param>
    /// <param name="object"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_odb_object_dup(Git2.ObjectDatabaseObject** object_out, Git2.ObjectDatabaseObject* @object);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="object"></param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_odb_object_free(Git2.ObjectDatabaseObject* @object);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="object"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitObjectID* git_odb_object_id(Git2.ObjectDatabaseObject* @object);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="object"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial nuint git_odb_object_size(Git2.ObjectDatabaseObject* @object);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="object"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitObjectType git_odb_object_type(Git2.ObjectDatabaseObject* @object);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="object_out"></param>
    /// <param name="odb"></param>
    /// <param name="id"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_odb_read(Git2.ObjectDatabaseObject** object_out, Git2.ObjectDatabase* odb, GitObjectID* id);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="length_out"></param>
    /// <param name="type_out"></param>
    /// <param name="odb"></param>
    /// <param name="id"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_odb_read_header(nuint* length_out, GitObjectType* type_out, Git2.ObjectDatabase* odb, GitObjectID* id);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="object_out"></param>
    /// <param name="odb"></param>
    /// <param name="short_id"></param>
    /// <param name="length"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_odb_read_prefix(Git2.ObjectDatabaseObject** object_out, Git2.ObjectDatabase* odb, GitObjectID* short_id, nuint length);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="odb"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_odb_refresh(Git2.ObjectDatabase* odb);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="odb"></param>
    /// <param name="commit_graph"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_odb_set_commit_graph(Git2.ObjectDatabase* odb, Git2.CommitGraph* commit_graph);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="id_out"></param>
    /// <param name="stream"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_odb_stream_finalize_write(GitObjectID* id_out, GitObjectDatabaseStream* stream);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="stream"></param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_odb_stream_free(GitObjectDatabaseStream* stream);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="stream"></param>
    /// <param name="buffer"></param>
    /// <param name="buffer_length"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_odb_stream_read(GitObjectDatabaseStream* stream, byte* buffer, nuint buffer_length);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="stream"></param>
    /// <param name="buffer"></param>
    /// <param name="buffer_length"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_odb_stream_write(GitObjectDatabaseStream* stream, byte* buffer, nuint buffer_length);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="id_out"></param>
    /// <param name="odb"></param>
    /// <param name="buffer"></param>
    /// <param name="buffer_length"></param>
    /// <param name="type"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_odb_write(
        GitObjectID* id_out,
        Git2.ObjectDatabase* odb,
        byte* buffer,
        nuint buffer_length,
        GitObjectType type);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="odb"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_odb_write_multi_pack_index(Git2.ObjectDatabase* odb);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="writepack_out"></param>
    /// <param name="odb"></param>
    /// <param name="progress_cb"></param>
    /// <param name="progress_payload"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_odb_write_pack(
        GitObjectDatabaseWritePack** writepack_out,
        Git2.ObjectDatabase* odb,
        delegate* unmanaged[Cdecl]<GitIndexerProgress*, nint, int> progress_cb,
        nint progress_payload);

    /// <summary>
    /// Native Signature: <c>int git_odb_backend_loose(git_odb_backend **out, const char *objects_dir, int compression_level, int do_fsync, unsigned int dir_mode, unsigned int file_mode)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_odb_backend_loose(Git2.ObjectDatabaseBackend** odb_out, string objects_dir, int compression_level, int do_fsync, uint dir_mode, uint file_mode);

    /// <summary>
    /// Native Signature: <c>int git_odb_backend_one_pack(git_odb_backend **out, const char *index_file)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_odb_backend_one_pack(Git2.ObjectDatabaseBackend** odb_out, string index_file);

    /// <summary>
    /// Native Signature: <c>int git_odb_backend_pack(git_odb_backend **out, const char *objects_dir)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_odb_backend_pack(Git2.ObjectDatabaseBackend** odb_out, string objects_dir);

    /// <summary>
    /// Native Signature: <c>int git_odb_hash(git_oid *out, const void *data, size_t len, git_object_t type)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_odb_hash(GitObjectID* odb_out, void* data, nuint len, GitObjectType type);

    /// <summary>
    /// Native Signature: <c>int git_odb_hashfile(git_oid *out, const char *path, git_object_t type)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_odb_hashfile(GitObjectID* odb_out, string path, GitObjectType type);

    /// <summary>
    /// Native Signature: <c>int git_odb_new(git_odb **out)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_odb_new(Git2.ObjectDatabase** odb_out);

    /// <summary>
    /// Native Signature: <c>int git_odb_open(git_odb **out, const char *objects_dir)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_odb_open(Git2.ObjectDatabase** odb_out, string objects_dir);

    /// <summary>
    /// Native Signature: <c>int git_odb_open_rstream(git_odb_stream **out, size_t *len, git_object_t *type, git_odb *db, const git_oid *oid)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_odb_open_rstream(GitObjectDatabaseStream** odb_out, nuint* len, GitObjectType* type, Git2.ObjectDatabase* db, GitObjectID* oid);

    /// <summary>
    /// Native Signature: <c>int git_odb_open_wstream(git_odb_stream **out, git_odb *db, git_object_size_t size, git_object_t type)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_odb_open_wstream(GitObjectDatabaseStream** odb_out, Git2.ObjectDatabase* db, ulong size, GitObjectType type);
}
