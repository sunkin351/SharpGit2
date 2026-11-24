#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// 
    /// </summary>
    /// <param name="builder"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_treebuilder_clear(Git2.TreeBuilder* builder);

    /// <summary>
    /// Get the number of entries listed in a tree
    /// </summary>
    /// <param name="builder">A previously loaded tree</param>
    /// <returns>The number of entries in the tree</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial nuint git_treebuilder_entrycount(Git2.TreeBuilder* builder);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="builder"></param>
    /// <param name="filter"></param>
    /// <param name="payload"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_treebuilder_filter(
        Git2.TreeBuilder* builder,
        delegate* unmanaged[Cdecl]<Git2.TreeEntry*, nint, int> filter,
        nint payload);
    
    /// <summary>
    /// 
    /// </summary>
    /// <param name="builder"></param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_treebuilder_free(Git2.TreeBuilder* builder);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="builder"></param>
    /// <param name="filename"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial Git2.TreeEntry* git_treebuilder_get(Git2.TreeBuilder* builder, string filename);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="entry_out"></param>
    /// <param name="builder"></param>
    /// <param name="filename"></param>
    /// <param name="id"></param>
    /// <param name="filemode"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_treebuilder_insert(
        Git2.TreeEntry** entry_out,
        Git2.TreeBuilder* builder,
        string filename,
        GitObjectID* id,
        GitFileMode filemode);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="builder_out"></param>
    /// <param name="repository"></param>
    /// <param name="source"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_treebuilder_new(
        Git2.TreeBuilder** builder_out,
        Git2.Repository* repository,
        Git2.Tree* source);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="builder"></param>
    /// <param name="filename"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_treebuilder_remove(
        Git2.TreeBuilder* builder,
        string filename);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="id_out"></param>
    /// <param name="builder"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_treebuilder_write(
        GitObjectID* id_out,
        Git2.TreeBuilder* builder);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="id_out"></param>
    /// <param name="builder"></param>
    /// <param name="tree"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_treebuilder_write_with_buffer(
        GitObjectID* id_out,
        Git2.TreeBuilder* builder,
        GitBuffer* tree);
}
