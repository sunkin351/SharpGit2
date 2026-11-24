#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{
    /// <summary>
    /// Native Signature: <c>int git_commit_create_from_callback(git_oid *id, git_repository *repo, const char *update_ref, const git_signature *author, const git_signature *committer, const char *message_encoding, const char *message, const git_oid *tree, git_commit_parent_callback parent_cb, void *parent_payload)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_commit_create_from_callback(GitObjectID* id, Git2.Repository* repo, string update_ref, GitSignature* author, GitSignature* committer, string message_encoding, string message, GitObjectID* tree, delegate* unmanaged[Cdecl]<nuint, nint, GitObjectID*> parent_cb, void* parent_payload);

    /// <summary>
    /// Native Signature: <c>int git_commit_create_from_ids(git_oid *id, git_repository *repo, const char *update_ref, const git_signature *author, const git_signature *committer, const char *message_encoding, const char *message, const git_oid *tree, size_t parent_count, const git_oid *parents[])</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_commit_create_from_ids(GitObjectID* id, Git2.Repository* repo, string update_ref, GitSignature* author, GitSignature* committer, string message_encoding, string message, GitObjectID* tree, nuint parent_count, GitObjectID** parents);
}
