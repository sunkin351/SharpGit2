using SharpGit2.Managed.Index;
using SharpGit2.Managed.Merge;

namespace SharpGit2.Managed;

public sealed partial class GitRepository
{
    /// <summary>
    /// Merges the blobs of the sides of a conflict, like <see cref="GitMergeFile.Merge"/>. A missing side is like an
    /// empty file without a path or mode.
    /// </summary>
    /// <exception cref="ArgumentException">Every side is missing.</exception>
    public GitMergeFileResult MergeFileFromIndex(
        GitIndexEntry? ancestor,
        GitIndexEntry? ours,
        GitIndexEntry? theirs,
        GitMergeFileOptions? options = null)
    {
        return GitMergeFile.FromIndex(this, in ancestor, in ours, in theirs, options);
    }
}
