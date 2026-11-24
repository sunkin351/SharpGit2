#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{
    /// <summary>
    /// Native Signature: <c>git_merge_driver * git_merge_driver_lookup(const char *name)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial Git2.MergeDriver* git_merge_driver_lookup(string name);

    /// <summary>
    /// Native Signature: <c>int git_merge_driver_register(const char *name, git_merge_driver *driver)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_merge_driver_register(string name, Git2.MergeDriver* driver);

    /// <summary>
    /// Native Signature: <c>const git_index_entry * git_merge_driver_source_ancestor(const git_merge_driver_source *src)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitIndexEntry* git_merge_driver_source_ancestor(Git2.MergeDriverSource* src);

    /// <summary>
    /// Native Signature: <c>const git_merge_file_options * git_merge_driver_source_file_options(const git_merge_driver_source *src)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitMergeFileOptions* git_merge_driver_source_file_options(Git2.MergeDriverSource* src);

    /// <summary>
    /// Native Signature: <c>const git_index_entry * git_merge_driver_source_ours(const git_merge_driver_source *src)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitIndexEntry* git_merge_driver_source_ours(Git2.MergeDriverSource* src);

    /// <summary>
    /// Native Signature: <c>git_repository * git_merge_driver_source_repo(const git_merge_driver_source *src)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial Git2.Repository* git_merge_driver_source_repo(Git2.MergeDriverSource* src);

    /// <summary>
    /// Native Signature: <c>const git_index_entry * git_merge_driver_source_theirs(const git_merge_driver_source *src)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitIndexEntry* git_merge_driver_source_theirs(Git2.MergeDriverSource* src);

    /// <summary>
    /// Native Signature: <c>int git_merge_driver_unregister(const char *name)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_merge_driver_unregister(string name);
}
