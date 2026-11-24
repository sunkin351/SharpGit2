#pragma warning disable IDE1006, CA1401

namespace SharpGit2.Benchmarks.LibGit2;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using SharpGit2.Benchmarks.LibGit2.Native;

public static unsafe partial class GitNativeApi
{
    /// <summary>
    /// Native Signature: <c>void git_commit_graph_free(git_commit_graph *cgraph)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_commit_graph_free(Git2.CommitGraph* cgraph);

    /// <summary>
    /// Native Signature: <c>int git_commit_graph_open(git_commit_graph **cgraph_out, const char *objects_dir)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_commit_graph_open(Git2.CommitGraph** cgraph_out, string objects_dir);

    /// <summary>
    /// Native Signature: <c>int git_commit_graph_writer_add_index_file(git_commit_graph_writer *w, git_repository *repo, const char *idx_path)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_commit_graph_writer_add_index_file(Git2.CommitGraphWriter* w, Git2.Repository* repo, string idx_path);

    /// <summary>
    /// Native Signature: <c>int git_commit_graph_writer_add_revwalk(git_commit_graph_writer *w, git_revwalk *walk)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_commit_graph_writer_add_revwalk(Git2.CommitGraphWriter* w, Git2.RevWalk* walk);

    /// <summary>
    /// Native Signature: <c>int git_commit_graph_writer_commit(git_commit_graph_writer *w, git_commit_graph_writer_options *opts)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_commit_graph_writer_commit(Git2.CommitGraphWriter* w, GitCommitGraphWriterOptions* opts);

    /// <summary>
    /// Native Signature: <c>int git_commit_graph_writer_dump(git_buf *buffer, git_commit_graph_writer *w, git_commit_graph_writer_options *opts)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_commit_graph_writer_dump(GitBuffer* buffer, Git2.CommitGraphWriter* w, GitCommitGraphWriterOptions* opts);

    /// <summary>
    /// Native Signature: <c>void git_commit_graph_writer_free(git_commit_graph_writer *w)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void git_commit_graph_writer_free(Git2.CommitGraphWriter* w);

    /// <summary>
    /// Native Signature: <c>int git_commit_graph_writer_new(git_commit_graph_writer **out, const char *objects_info_dir)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_commit_graph_writer_new(Git2.CommitGraphWriter** commit_out, string objects_info_dir);

    /// <summary>
    /// Native Signature: <c>int git_commit_graph_writer_options_init(git_commit_graph_writer_options *opts, unsigned int version)</c>
    /// </summary>
    [LibraryImport(Git2.LibraryName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial GitError git_commit_graph_writer_options_init(GitCommitGraphWriterOptions* opts, uint version);
}
