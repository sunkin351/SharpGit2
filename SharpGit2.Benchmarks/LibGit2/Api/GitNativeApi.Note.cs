#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// 
    /// </summary>
    /// <param name="note"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitSignature* git_note_author(Git2.Note* note);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="notes_commit_out"></param>
    /// <param name="notes_blob_out"></param>
    /// <param name="repository"></param>
    /// <param name="parent"></param>
    /// <param name="author"></param>
    /// <param name="committer"></param>
    /// <param name="oid"></param>
    /// <param name="note"></param>
    /// <param name="allow_note_overwrite"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_note_commit_create(
        GitObjectID* notes_commit_out,
        GitObjectID* notes_blob_out,
        Git2.Repository* repository,
        Git2.Commit* parent,
        GitSignature* author,
        GitSignature* committer,
        GitObjectID* oid,
        string note,
        int allow_note_overwrite);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="iterator_out"></param>
    /// <param name="notes_commit"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_note_commit_iterator_new(
        Git2.NoteIterator** iterator_out,
        Git2.Commit* notes_commit);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="note_out"></param>
    /// <param name="repository"></param>
    /// <param name="notes_commit"></param>
    /// <param name="oid"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_note_commit_read(
        Git2.Note** note_out,
        Git2.Repository* repository,
        Git2.Commit* notes_commit,
        GitObjectID* oid);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="notes_commit_out"></param>
    /// <param name="repository"></param>
    /// <param name="notes_commit"></param>
    /// <param name="author"></param>
    /// <param name="committer"></param>
    /// <param name="oid"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_note_commit_remove(
        GitObjectID* notes_commit_out,
        Git2.Repository* repository,
        Git2.Commit* notes_commit,
        GitSignature* author,
        GitSignature* committer,
        GitObjectID* oid);
    
    /// <summary>
    /// 
    /// </summary>
    /// <param name="note"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitSignature* git_note_committer(Git2.Note* note);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="notes_commit_out"></param>
    /// <param name="repository"></param>
    /// <param name="notes_ref"></param>
    /// <param name="author"></param>
    /// <param name="committer"></param>
    /// <param name="oid"></param>
    /// <param name="note"></param>
    /// <param name="force"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_note_create(
        GitObjectID* notes_commit_out,
        Git2.Repository* repository,
        string notes_ref,
        GitSignature* author,
        GitSignature* committer,
        GitObjectID* oid,
        string note,
        int force);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="result"></param>
    /// <param name="repository"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_note_default_ref(GitBuffer* result, Git2.Repository* repository);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="repository"></param>
    /// <param name="notes_ref"></param>
    /// <param name="note_cb"></param>
    /// <param name="payload"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_note_foreach(
        Git2.Repository* repository,
        string? notes_ref,
        delegate* unmanaged[Cdecl]<GitObjectID*, GitObjectID*, nint, int> note_cb,
        nint payload);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="note"></param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_note_free(Git2.Note* note);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="note"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitObjectID* git_note_id(Git2.Note* note);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="iterator"></param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_note_iterator_free(Git2.NoteIterator* iterator);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="iterator"></param>
    /// <param name="repository"></param>
    /// <param name="notes_ref"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_note_iterator_new(Git2.NoteIterator** iterator, Git2.Repository* repository, string notes_ref);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="note"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_note_message(Git2.Note* note);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="node_id"></param>
    /// <param name="annotated_id"></param>
    /// <param name="iterator"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_note_next(GitObjectID* node_id, GitObjectID* annotated_id, Git2.NoteIterator* iterator);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="note_out"></param>
    /// <param name="repository"></param>
    /// <param name="notes_ref"></param>
    /// <param name="oid"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_note_read(
        Git2.Note** note_out,
        Git2.Repository* repository,
        string? notes_ref,
        GitObjectID* oid);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="repository"></param>
    /// <param name="notes_ref"></param>
    /// <param name="author"></param>
    /// <param name="committer"></param>
    /// <param name="oid"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_note_remove(
        Git2.Repository* repository,
        string? notes_ref,
        GitSignature* author,
        GitSignature* committer,
        GitObjectID* oid);
}
