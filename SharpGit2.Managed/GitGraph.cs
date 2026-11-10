using JetBrains.Annotations;

using SharpGit2.Managed.CommitGraph;
using SharpGit2.Managed.Internal;

using static SharpGit2.Managed.CommitGraph.GitCommitListNode;

namespace SharpGit2.Managed;

/// <summary>
/// Commit graph queries, with the merge-base search they rely on.
/// </summary>
[PublicAPI]
public static class GitGraph
{
    private const FlagsEnum AllFlags = FlagsEnum.Parent1 | FlagsEnum.Parent2 | FlagsEnum.Stale | FlagsEnum.Result;

    /// <summary>
    /// Whether <paramref name="commit"/> is a descendant of <paramref name="ancestor"/>. A commit is not its own
    /// descendant.
    /// </summary>
    public static bool IsDescendantOf(GitRepository repository, in GitObjectID commit, in GitObjectID ancestor)
    {
        ArgumentNullException.ThrowIfNull(repository);

        if (commit == ancestor)
        {
            return false;
        }

        return IsReachableFromAny(repository, in ancestor, [commit]);
    }

    /// <summary>
    /// Whether <paramref name="commit"/> is reachable from (an ancestor of, or one of) any of
    /// <paramref name="descendants"/>.
    /// </summary>
    public static bool IsReachableFromAny(GitRepository repository, in GitObjectID commit, ReadOnlySpan<GitObjectID> descendants)
    {
        ArgumentNullException.ThrowIfNull(repository);

        if (descendants.IsEmpty)
        {
            return false;
        }

        foreach (ref readonly var descendant in descendants)
        {
            if (commit == descendant)
            {
                return true;
            }
        }

        var walk = new GitRevWalk(repository);
        var list = new List<GitCommitListNode>(descendants.Length + 1);
        uint minimumGeneration = uint.MaxValue;

        foreach (ref readonly var descendant in descendants)
        {
            var node = walk.CommitLookup(in descendant);
            list.Add(node);

            if (minimumGeneration > node.Generation)
            {
                minimumGeneration = node.Generation;
            }
        }

        var one = walk.CommitLookup(in commit);

        if (minimumGeneration > one.Generation)
        {
            minimumGeneration = one.Generation;
        }

        var result = MergeBasesMany(walk, one, list, minimumGeneration);

        // No merge-base found means it's not a descendant
        return result != null && result.Item.Oid == commit;
    }

    /// <summary>
    /// The best common ancestor of two commits.
    /// </summary>
    /// <returns>False when the commits have no common ancestor.</returns>
    public static bool TryGetMergeBase(GitRepository repository, in GitObjectID one, in GitObjectID two, out GitObjectID mergeBase)
    {
        ArgumentNullException.ThrowIfNull(repository);

        var walk = new GitRevWalk(repository);

        var twoNode = walk.CommitLookup(in two);
        var oneNode = walk.CommitLookup(in one);

        var result = MergeBasesMany(walk, oneNode, [twoNode], 0);

        if (result == null)
        {
            mergeBase = default;
            return false;
        }

        mergeBase = result.Item.Oid;
        return true;
    }

    /// <summary>
    /// The merge bases of <paramref name="one"/> and <paramref name="twos"/>, newest first.
    /// </summary>
    internal static GitCommitList? MergeBasesMany(GitRevWalk walk, GitCommitListNode one, List<GitCommitListNode> twos, uint minimumGeneration)
    {
        // With no other commit to compare against, there are no merge bases
        if (twos.Count == 0)
        {
            return null;
        }

        // If the commit is repeated, we have our merge base already
        foreach (var two in twos)
        {
            if (one == two)
            {
                return new GitCommitList(one, null);
            }
        }

        GitCommitList.Parse(walk, one);

        var result = PaintDownToCommon(walk, one, twos, minimumGeneration);

        // Drop the stale commits from the results
        var tmp = result;
        result = null;

        while (GitCommitList.Pop(ref tmp) is { } c)
        {
            if ((c.Flags & FlagsEnum.Stale) == 0)
            {
                GitCommitList.InsertByDate(c, ref result);
            }
        }

        // With more than one merge base, drop the ones that are ancestors of another
        if (result?.Next != null)
        {
            var redundant = new List<GitCommitListNode?>();

            while (GitCommitList.Pop(ref result) is { } c)
            {
                redundant.Add(c);
            }

            ClearCommitMarks(one, AllFlags);
            ClearCommitMarksMany(twos, AllFlags);
            RemoveRedundant(walk, redundant, minimumGeneration);

            foreach (var two in redundant)
            {
                if (two != null)
                {
                    GitCommitList.InsertByDate(two, ref result);
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Whether the queue still holds a commit that is not stale.
    /// </summary>
    private static bool Interesting(GitPriorityQueue<GitCommitListNode> list)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if ((list[i].Flags & FlagsEnum.Stale) == 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Paints the history of both commits down to their common ancestors.
    /// </summary>
    private static GitCommitList? PaintDownToCommon(GitRevWalk walk, GitCommitListNode one, List<GitCommitListNode> twos, uint minimumGeneration)
    {
        var list = new GitPriorityQueue<GitCommitListNode>(GenerationCompare, twos.Count * 2);
        GitCommitList? result = null;

        one.Flags |= FlagsEnum.Parent1;
        list.Insert(one);

        foreach (var two in twos)
        {
            GitCommitList.Parse(walk, two);

            two.Flags |= FlagsEnum.Parent2;
            list.Insert(two);
        }

        // Continue while there are commits that are not stale
        while (Interesting(list))
        {
            var commit = list.Pop();

            if (commit == null)
            {
                break;
            }

            var flags = commit.Flags & (FlagsEnum.Parent1 | FlagsEnum.Parent2 | FlagsEnum.Stale);

            if (flags == (FlagsEnum.Parent1 | FlagsEnum.Parent2))
            {
                if ((commit.Flags & FlagsEnum.Result) == 0)
                {
                    commit.Flags |= FlagsEnum.Result;
                    GitCommitList.Insert(commit, ref result);
                }

                // The parents of a merge are marked stale too
                flags |= FlagsEnum.Stale;
            }

            for (int i = 0; i < commit.OutDegree; i++)
            {
                var p = commit.Parents![i];

                if ((p.Flags & flags) == flags)
                {
                    continue;
                }

                if (p.Generation < minimumGeneration)
                {
                    continue;
                }

                GitCommitList.Parse(walk, p);

                p.Flags |= flags;
                list.Insert(p);
            }
        }

        return result;
    }

    /// <summary>
    /// Sets to null the commits that are ancestors of another one in the list.
    /// </summary>
    private static void RemoveRedundant(GitRevWalk walk, List<GitCommitListNode?> commits, uint minimumGeneration)
    {
        var redundant = new bool[commits.Count];
        var filledIndex = new int[Math.Max(commits.Count - 1, 0)];
        var work = new List<GitCommitListNode>(commits.Count);

        foreach (var commit in commits)
        {
            GitCommitList.Parse(walk, commit!);
        }

        for (int i = 0; i < commits.Count; ++i)
        {
            var commit = commits[i]!;

            if (redundant[i])
            {
                continue;
            }

            work.Clear();

            for (int j = 0; j < commits.Count; j++)
            {
                if (i == j || redundant[j])
                {
                    continue;
                }

                filledIndex[work.Count] = j;
                work.Add(commits[j]!);
            }

            PaintDownToCommon(walk, commit, work, minimumGeneration);

            if ((commit.Flags & FlagsEnum.Parent2) != 0)
            {
                redundant[i] = true;
            }

            for (int j = 0; j < work.Count; j++)
            {
                if ((work[j].Flags & FlagsEnum.Parent1) != 0)
                {
                    redundant[filledIndex[j]] = true;
                }
            }

            ClearCommitMarks(commit, AllFlags);
            ClearCommitMarksMany(work, AllFlags);
        }

        for (int i = 0; i < commits.Count; ++i)
        {
            if (redundant[i])
            {
                commits[i] = null;
            }
        }
    }

    /// <summary>
    /// Clears a mark from a commit and from the commits reachable from it.
    /// </summary>
    private static void ClearCommitMarks1(ref GitCommitList? list, GitCommitListNode? commit, FlagsEnum mark)
    {
        while (commit != null)
        {
            if ((mark & commit.Flags) == 0)
            {
                return;
            }

            commit.Flags &= ~mark;

            for (int i = 1; i < commit.OutDegree; i++)
            {
                GitCommitList.Insert(commit.Parents![i], ref list);
            }

            commit = commit.OutDegree > 0 ? commit.Parents![0] : null;
        }
    }

    private static void ClearCommitMarksMany(List<GitCommitListNode> commits, FlagsEnum mark)
    {
        GitCommitList? list = null;

        foreach (var c in commits)
        {
            GitCommitList.Insert(c, ref list);
        }

        while (list != null)
        {
            var next = GitCommitList.Pop(ref list);
            ClearCommitMarks1(ref list, next, mark);
        }
    }

    private static void ClearCommitMarks(GitCommitListNode commit, FlagsEnum mark)
    {
        GitCommitList? list = new GitCommitList(commit, null);

        while (list != null)
        {
            var next = GitCommitList.Pop(ref list);
            ClearCommitMarks1(ref list, next, mark);
        }
    }
}
