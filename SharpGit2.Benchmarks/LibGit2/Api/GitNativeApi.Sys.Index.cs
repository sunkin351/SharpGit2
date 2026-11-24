#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{
    /// <summary>
    /// Native Signature: <c>int git_index_name_add(git_index *index, const char *ancestor, const char *ours, const char *theirs)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_index_name_add(Git2.Index* index, string ancestor, string ours, string theirs);

    /// <summary>
    /// Native Signature: <c>int git_index_name_clear(git_index *index)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_index_name_clear(Git2.Index* index);

    /// <summary>
    /// Native Signature: <c>size_t git_index_name_entrycount(git_index *index)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial nuint git_index_name_entrycount(Git2.Index* index);

    /// <summary>
    /// Native Signature: <c>const git_index_name_entry * git_index_name_get_byindex(git_index *index, size_t n)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitIndexNameEntry* git_index_name_get_byindex(Git2.Index* index, nuint n);

    /// <summary>
    /// Native Signature: <c>int git_index_reuc_add(git_index *index, const char *path, int ancestor_mode, const git_oid *ancestor_id, int our_mode, const git_oid *our_id, int their_mode, const git_oid *their_id)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_index_reuc_add(Git2.Index* index, string path, int ancestor_mode, GitObjectID* ancestor_id, int our_mode, GitObjectID* our_id, int their_mode, GitObjectID* their_id);

    /// <summary>
    /// Native Signature: <c>int git_index_reuc_clear(git_index *index)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_index_reuc_clear(Git2.Index* index);

    /// <summary>
    /// Native Signature: <c>size_t git_index_reuc_entrycount(git_index *index)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial nuint git_index_reuc_entrycount(Git2.Index* index);

    /// <summary>
    /// Native Signature: <c>int git_index_reuc_find(size_t *at_pos, git_index *index, const char *path)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_index_reuc_find(nuint* at_pos, Git2.Index* index, string path);

    /// <summary>
    /// Native Signature: <c>const git_index_reuc_entry * git_index_reuc_get_byindex(git_index *index, size_t n)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitIndexReucEntry* git_index_reuc_get_byindex(Git2.Index* index, nuint n);

    /// <summary>
    /// Native Signature: <c>const git_index_reuc_entry * git_index_reuc_get_bypath(git_index *index, const char *path)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitIndexReucEntry* git_index_reuc_get_bypath(Git2.Index* index, string path);

    /// <summary>
    /// Native Signature: <c>int git_index_reuc_remove(git_index *index, size_t n)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_index_reuc_remove(Git2.Index* index, nuint n);
}
