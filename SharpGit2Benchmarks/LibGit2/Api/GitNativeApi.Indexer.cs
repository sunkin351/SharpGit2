using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2Benchmarks.LibGit2.Native;

#pragma warning disable IDE1006, CA1401

namespace SharpGit2Benchmarks.LibGit2;

public static unsafe partial class GitNativeApi
{    /// <summary>
    /// Add data to the indexer
    /// </summary>
    /// <param name="indexer">the indexer</param>
    /// <param name="data">the data to add</param>
    /// <param name="size">the size of the data in bytes</param>
    /// <param name="stats">stat storage</param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_indexer_append(Git2.Indexer* indexer, void* data, nuint size, GitIndexerProgress* stats);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="indexer"></param>
    /// <param name="stats"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_indexer_commit(Git2.Indexer* indexer, GitIndexerProgress* stats);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="indexer"></param>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_indexer_free(Git2.Indexer* indexer);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="indexer"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitObjectID* git_indexer_hash(Git2.Indexer* indexer);

    /// <summary>
    /// 
    /// </summary>
    /// <param name="indexer"></param>
    /// <param name="stats"></param>
    /// <returns></returns>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte* git_indexer_name(Git2.Indexer* indexer);

#if !GIT_EXPERIMENTAL_SHA256
    /// <summary>
    /// 
    /// </summary>
    /// <param name="indexer_out"></param>
    /// <param name="path"></param>
    /// <param name="mode"></param>
    /// <param name="odb"></param>
    /// <param name="options"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_indexer_new(Git2.Indexer** indexer_out, string path, uint mode, Git2.ObjectDatabase* odb, GitIndexerOptions* options);
#else
    /// <summary>
    /// Create a new indexer instance
    /// </summary>
    /// <param name="indexer_out">where to store the indexer instance</param>
    /// <param name="path">to the directory where the packfile should be stored</param>
    /// <param name="oid_type">the oid type to use for objects</param>
    /// <param name="options"></param>
    /// <returns>0 on success, or an error code</returns>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_indexer_new(Git2.Indexer** indexer_out, string path, GitObjectIDType oid_type, Native.GitIndexerOptions* options);
#endif

    /// <summary>
    /// Native Signature: <c>int git_indexer_options_init(git_indexer_options *opts, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_indexer_options_init(GitIndexerOptions* opts, uint version);
}
