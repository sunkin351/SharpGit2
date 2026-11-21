using SharpGit2.Managed.Checkout;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Merge;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed;

// Merge operations (public API).
public sealed partial class GitRepository
{
    /// <summary>
    /// Finds the best common ancestor of two commits.
    /// </summary>
    /// <returns>False when the commits have no common ancestor.</returns>
    public bool TryFindMergeBase(in GitObjectID one, in GitObjectID two, out GitObjectID mergeBase)
    {
        return GitGraph.TryGetMergeBase(this, in one, in two, out mergeBase);
    }

    /// <summary>
    /// Finds all the best common ancestors of two commits, newest first.
    /// </summary>
    /// <returns>The merge bases; empty when the commits have no common ancestor.</returns>
    public GitObjectID[] FindMergeBases(in GitObjectID one, in GitObjectID two)
    {
        return GitGraph.ToArray(GitGraph.MergeBases(new GitRevWalk(this), in one, in two));
    }

    /// <summary>
    /// Finds the best common ancestor of the first commit and all the others, for a merge of the others into the
    /// first one.
    /// </summary>
    /// <returns>False when there is no common ancestor.</returns>
    /// <exception cref="ArgumentException">Fewer than two commits.</exception>
    public bool TryFindMergeBase(ReadOnlySpan<GitObjectID> commits, out GitObjectID mergeBase)
    {
        var result = GitGraph.MergeBasesMany(new GitRevWalk(this), commits);

        if (result == null)
        {
            mergeBase = default;
            return false;
        }

        mergeBase = result.Item.Oid;
        return true;
    }

    /// <summary>
    /// Finds all the best common ancestors of the first commit and all the others, newest first.
    /// </summary>
    /// <returns>The merge bases; empty when there is no common ancestor.</returns>
    /// <exception cref="ArgumentException">Fewer than two commits.</exception>
    public GitObjectID[] FindMergeBases(ReadOnlySpan<GitObjectID> commits)
    {
        return GitGraph.ToArray(GitGraph.MergeBasesMany(new GitRevWalk(this), commits));
    }

    /// <summary>
    /// Finds the common ancestor of all the commits, for an octopus merge: the merge base of the first two, then
    /// of that and the third, and so on.
    /// </summary>
    /// <returns>False when there is no common ancestor.</returns>
    /// <exception cref="ArgumentException">Fewer than two commits.</exception>
    public bool TryFindOctopusMergeBase(ReadOnlySpan<GitObjectID> commits, out GitObjectID mergeBase)
    {
        if (commits.Length < 2)
        {
            throw new ArgumentException("at least two commits are required to find an ancestor", nameof(commits));
        }

        var result = commits[0];

        for (int i = 1; i < commits.Length; i++)
        {
            if (!GitGraph.TryGetMergeBase(this, in result, in commits[i], out result))
            {
                mergeBase = default;
                return false;
            }
        }

        mergeBase = result;
        return true;
    }

    /// <summary>
    /// The message prepared for the next commit by a merge, revert or cherry-pick (the <c>MERGE_MSG</c> file in the
    /// git directory).
    /// </summary>
    /// <returns>
    /// The message as a <see cref="string"/> when it's valid UTF-8, otherwise its raw bytes (see
    /// <see cref="GitCommitMessage"/>); <see langword="null"/> when there is no message.
    /// </returns>
    public GitCommitMessage? GetMessage()
    {
        // An in-memory repository has no git directory, so no message
        if (this.GitDirectory == null)
        {
            return null;
        }

        byte[] file;

        try
        {
            file = File.ReadAllBytes(Path.Join(this.GitDirectory, GitMerge.MergeMessageFile));
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }

        return System.Text.Unicode.Utf8.IsValid(file) ? System.Text.Encoding.UTF8.GetString(file) : file;
    }

    /// <summary>
    /// Removes the message <see cref="GetMessage"/> reads.
    /// </summary>
    /// <returns><see langword="false"/> when there was no message.</returns>
    public bool RemoveMessage()
    {
        if (this.GitDirectory == null)
        {
            return false;
        }

        string path = Path.Join(this.GitDirectory, GitMerge.MergeMessageFile);

        if (!File.Exists(path))
        {
            return false;
        }

        File.Delete(path);
        return true;
    }

    /// <summary>
    /// The commits being merged, from the MERGE_HEAD file of the repository (of this worktree).
    /// </summary>
    /// <returns>The ids in the file, in order; empty when there is no MERGE_HEAD.</returns>
    /// <exception cref="GitMergeException">A line isn't an object id, or the last line has no line feed (thrown when
    /// enumeration reaches it, after the ids before it).</exception>
    public IEnumerable<GitObjectID> EnumerateMergeHeads()
    {
        byte[] file;

        try
        {
            file = File.ReadAllBytes(Path.Join(this.GitDirectory, MergeHeadFile));
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            // A missing message file means there is no message
            yield break;
        }

        int hexSize = this.ObjectIdType.HexSize;
        int position = 0;
        int lineNumber = 1;

        while (true)
        {
            // A line without a line feed isn't returned
            int end = Array.IndexOf(file, (byte)'\n', position);

            if (end < 0)
            {
                break;
            }

            var line = file.AsSpan(position, end - position);

            if (line.Length != hexSize)
            {
                throw new GitMergeException("unable to parse OID - invalid length");
            }

            if (!GitObjectID.TryParse(line, out var oid, this.ObjectIdType))
            {
                throw new GitMergeException("unable to parse OID - contains invalid characters");
            }

            yield return oid;

            position = end + 1;
            ++lineNumber;
        }

        if (position < file.Length)
        {
            throw new GitMergeException($"no EOL at line {lineNumber}");
        }
    }

    /// <summary>
    /// Merges the changes from <paramref name="ancestorTree"/> to <paramref name="ourTree"/> and to
    /// <paramref name="theirTree"/> into a new in-memory index, which the caller owns. Paths that changed on both
    /// sides in ways that can't be merged are left as conflicts (stages 1 to 3), with conflict name entries for
    /// renames; the files that were merged are recorded in the resolve-undo data (unless
    /// <see cref="GitMergeFlags.SkipReuc"/>).
    /// </summary>
    /// <param name="ancestorTree">The common ancestor, or <see langword="null"/> for none.</param>
    /// <param name="ourTree">The tree that reflects the destination tree, or <see langword="null"/> for none.</param>
    /// <param name="theirTree">The tree to merge in, or <see langword="null"/> for none.</param>
    /// <param name="options">The merge options; <see langword="null"/> for the defaults.</param>
    /// <exception cref="GitMergeConflictException">
    /// There are conflicts, with <see cref="GitMergeFlags.FailOnConflict"/>.
    /// </exception>
    public GitIndex MergeTrees(GitTree? ancestorTree, GitTree? ourTree, GitTree? theirTree, GitMergeOptions? options = null)
    {
        return GitMerge.MergeTrees(this, ancestorTree, ourTree, theirTree, options);
    }

    /// <summary>
    /// Merges two commits into a new in-memory index, like <see cref="MergeTrees"/>, from their merge base. When the
    /// commits have several merge bases, the base is a virtual commit made by merging them (recursively, up to
    /// <see cref="GitMergeOptions.RecursionLimit"/>), unless <see cref="GitMergeFlags.NoRecursive"/>; without a merge
    /// base, both sides count as added.
    /// </summary>
    /// <param name="ourCommit">The commit that reflects the destination tree.</param>
    /// <param name="theirCommit">The commit to merge in.</param>
    /// <param name="options">The merge options; <see langword="null"/> for the defaults.</param>
    /// <exception cref="GitMergeConflictException">
    /// There are conflicts, with <see cref="GitMergeFlags.FailOnConflict"/>.
    /// </exception>
    public GitIndex MergeCommits(GitCommit ourCommit, GitCommit theirCommit, GitMergeOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(ourCommit);
        ArgumentNullException.ThrowIfNull(theirCommit);

        return GitMerge.MergeCommits(this, ourCommit, theirCommit, options);
    }

    /// <summary>
    /// Merges <paramref name="theirHeads"/> into HEAD, writing the results into the working directory and the index,
    /// like <c>git merge --no-commit</c>. Changes are staged for the commit, and conflicts are written to the index
    /// (with conflict markers in the working directory files); the caller inspects the index, resolves conflicts and
    /// commits. The merge is recorded in ORIG_HEAD, MERGE_HEAD, MERGE_MODE and MERGE_MSG (which lists the conflicted
    /// files).
    /// </summary>
    /// <remarks>
    /// With more than one head, this is an octopus merge (like git's <c>octopus</c> strategy): the heads are merged
    /// one by one, and only the last one may have conflicts. A head with several merge bases is merged from a virtual
    /// base of them, and heads are fast-forwarded to (like git) until the first real merge.
    /// <para>If the merge fails, the merge files are removed again.</para>
    /// </remarks>
    /// <param name="theirHeads">The commits to merge; at least one.</param>
    /// <param name="mergeOptions">The merge options; <see langword="null"/> for the defaults.</param>
    /// <param name="checkoutOptions">How to check out the result; <see langword="null"/> for a safe checkout. The
    /// conflict labels default to the commits' names.</param>
    /// <returns><see langword="false"/> when <see cref="GitCheckoutOptions.Notify"/> canceled the checkout.</returns>
    /// <exception cref="GitBareRepositoryException">The repository is bare.</exception>
    /// <exception cref="GitCheckoutConflictException">Uncommitted changes would be overwritten.</exception>
    /// <exception cref="GitMergeConflictException">There are conflicts, with <see cref="GitMergeFlags.FailOnConflict"/>,
    /// or a head before the last one of an octopus merge has conflicts.</exception>
    /// <exception cref="GitMergeException">A head of an octopus merge has no merge base.</exception>
    public bool Merge(
        ReadOnlySpan<GitAnnotatedCommit> theirHeads,
        GitMergeOptions? mergeOptions = null,
        GitCheckoutOptions? checkoutOptions = null)
    {
        return GitMerge.Merge(this, theirHeads, mergeOptions, checkoutOptions);
    }

    /// <summary>
    /// Analyzes how <paramref name="theirHeads"/> can be merged into HEAD: whether it's already up to date, can be
    /// fast-forwarded, or needs a real merge.
    /// </summary>
    /// <param name="theirHeads">The commit to merge; only one is supported.</param>
    /// <param name="preference">The <c>merge.ff</c> preference of the configuration.</param>
    /// <exception cref="GitMergeException">There isn't exactly one head, or HEAD can't be looked up.</exception>
    public GitMergeAnalysis AnalyzeMerge(ReadOnlySpan<GitAnnotatedCommit> theirHeads, out GitMergePreference preference)
    {
        if (!this.References.TryLookup(Constants.GitHeadFile, out var head))
        {
            throw new GitMergeException("failed to lookup HEAD reference");
        }

        return GitMerge.Analyze(this, head, theirHeads, out preference);
    }

    /// <summary>
    /// Analyzes how <paramref name="theirHeads"/> can be merged into <paramref name="ourReference"/>, like
    /// <see cref="AnalyzeMerge(ReadOnlySpan{GitAnnotatedCommit}, out GitMergePreference)"/>.
    /// </summary>
    /// <exception cref="GitMergeException">There isn't exactly one head.</exception>
    public GitMergeAnalysis AnalyzeMerge(
        GitReference ourReference,
        ReadOnlySpan<GitAnnotatedCommit> theirHeads,
        out GitMergePreference preference)
    {
        return GitMerge.Analyze(this, ourReference, theirHeads, out preference);
    }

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
