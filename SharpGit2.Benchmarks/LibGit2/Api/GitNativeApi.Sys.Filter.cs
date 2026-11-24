#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{
    /// <summary>
    /// Native Signature: <c>int git_filter_init(git_filter *filter, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_filter_init(GitFilter* filter, uint version);

    /// <summary>
    /// Native Signature: <c>size_t git_filter_list_length(const git_filter_list *fl)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial nuint git_filter_list_length(Git2.FilterList* fl);

    /// <summary>
    /// Native Signature: <c>int git_filter_list_new(git_filter_list **out, git_repository *repo, git_filter_mode_t mode, uint32_t options)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_filter_list_new(Git2.FilterList** filter_out, Git2.Repository* repo, GitFilterMode mode, uint options);

    /// <summary>
    /// Native Signature: <c>int git_filter_list_push(git_filter_list *fl, git_filter *filter, void *payload)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_filter_list_push(Git2.FilterList* fl, GitFilter* filter, nint payload);

    /// <summary>
    /// Native Signature: <c>git_filter * git_filter_lookup(const char *name)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitFilter* git_filter_lookup(string name);

    /// <summary>
    /// Native Signature: <c>int git_filter_register(const char *name, git_filter *filter, int priority)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_filter_register(string name, GitFilter* filter, int priority);

    /// <summary>
    /// Native Signature: <c>uint16_t git_filter_source_filemode(const git_filter_source *src)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial ushort git_filter_source_filemode(Git2.FilterSource* src);

    /// <summary>
    /// Native Signature: <c>uint32_t git_filter_source_flags(const git_filter_source *src)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial uint git_filter_source_flags(Git2.FilterSource* src);

    /// <summary>
    /// Native Signature: <c>const git_oid * git_filter_source_id(const git_filter_source *src)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitObjectID* git_filter_source_id(Git2.FilterSource* src);

    /// <summary>
    /// Native Signature: <c>git_filter_mode_t git_filter_source_mode(const git_filter_source *src)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitFilterMode git_filter_source_mode(Git2.FilterSource* src);

    /// <summary>
    /// Native Signature: <c>const char * git_filter_source_path(const git_filter_source *src)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_filter_source_path(Git2.FilterSource* src);

    /// <summary>
    /// Native Signature: <c>git_repository * git_filter_source_repo(const git_filter_source *src)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial Git2.Repository* git_filter_source_repo(Git2.FilterSource* src);

    /// <summary>
    /// Native Signature: <c>int git_filter_unregister(const char *name)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_filter_unregister(string name);
}
