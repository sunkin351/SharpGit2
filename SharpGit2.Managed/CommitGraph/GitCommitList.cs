using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed.CommitGraph;

/// <summary>
/// A singly linked list of commit nodes, used as a stack or as a list ordered by commit time (newest first).
/// </summary>
internal sealed class GitCommitList(GitCommitListNode item, GitCommitList? next)
{
    public GitCommitListNode Item = item;
    public GitCommitList? Next = next;

    /// <summary>
    /// Pushes <paramref name="item"/> at the front of <paramref name="list"/>.
    /// </summary>
    public static GitCommitList Insert(GitCommitListNode item, ref GitCommitList? list)
    {
        var node = new GitCommitList(item, list);
        list = node;
        return node;
    }

    /// <summary>
    /// Inserts <paramref name="item"/> before the first entry that is older than it, so entries with the same time
    /// keep their insertion order.
    /// </summary>
    public static GitCommitList InsertByDate(GitCommitListNode item, ref GitCommitList? list)
    {
        if (list == null || GitCommitListNode.TimeCompare(list.Item, item) > 0)
        {
            return Insert(item, ref list);
        }

        var previous = list;

        while (previous.Next != null && GitCommitListNode.TimeCompare(previous.Next.Item, item) <= 0)
        {
            previous = previous.Next;
        }

        return Insert(item, ref previous.Next);
    }

    /// <summary>
    /// Removes and returns the first node of the list.
    /// </summary>
    public static GitCommitListNode? Pop(ref GitCommitList? stack)
    {
        var top = stack;

        if (top == null)
        {
            return null;
        }

        stack = top.Next;
        return top.Item;
    }

    /// <summary>
    /// Loads a commit's time and parents: from the commit-graph when possible, otherwise from the object database,
    /// with grafts applied.
    /// </summary>
    /// <exception cref="GitObjectNotFoundException">The commit does not exist.</exception>
    /// <exception cref="GitInvalidObjectException">The object is not a commit, or has too many parents.</exception>
    public static void Parse(GitRevWalk walk, GitCommitListNode commit)
    {
        if (commit.Parsed)
        {
            return;
        }

        var repository = walk.Repository;

        // Try the commit graph first. Held for the parse: a refresh meanwhile would close it.
        if (repository.ObjectDatabase.AcquireCommitGraphFile() is { } graphFile)
        {
            try
            {
                if (graphFile.TryFindPrefixEntry(in commit.Oid, (ushort)repository.ObjectIdType.HexSize, out var entry) == GitOdbPrefixResult.Found
                    && entry != null
                    && (uint)entry.ParentCount <= ushort.MaxValue)
                {
                    var parents = new GitCommitListNode[entry.ParentCount];

                    for (uint i = 0; i < parents.Length; ++i)
                    {
                        var parent = graphFile.EntryParent(entry, i);
                        parents[i] = walk.CommitLookup(in parent.CommitOid);
                    }

                    commit.Generation = (uint)entry.Generation;
                    commit.Time = entry.CommitTime;
                    commit.Parents = parents;
                    commit.Parsed = true;
                    return;
                }
            }
            finally
            {
                graphFile.Release();
            }
        }

        // The raw commit is quick-parsed; the regular commit lookup is cached and applies grafts the same way.
        if (!repository.Objects.TryLookup(in commit.Oid, out var obj))
        {
            throw new GitObjectNotFoundException($"Commit '{commit.Oid}' could not be found!");
        }

        if (obj is not GitCommit gitCommit)
        {
            throw new GitInvalidObjectException($"Object '{commit.Oid}' is not a commit!");
        }

        var parentIds = gitCommit.Parents;

        if ((uint)parentIds.Length > ushort.MaxValue)
        {
            throw new GitInvalidObjectException("Commit has more than 2^16 parents!");
        }

        var parentNodes = new GitCommitListNode[parentIds.Length];

        for (int i = 0; i < parentNodes.Length; ++i)
        {
            parentNodes[i] = walk.CommitLookup(in parentIds.ItemRef(i));
        }

        commit.Generation = 0;
        commit.Time = gitCommit.Committer.When.ToUnixTimeSeconds();
        commit.Parents = parentNodes;
        commit.Parsed = true;
    }
}

/// <summary>
/// The per-commit state of a revision walk.
/// </summary>
internal sealed class GitCommitListNode(in GitObjectID oid)
{
    public readonly GitObjectID Oid = oid;
    public long Time;
    public uint Generation;
    public bool Seen;
    public bool Uninteresting;
    public bool TopoDelay;
    public bool Parsed;
    public bool Added;
    public FlagsEnum Flags;
    public ushort InDegree;

    /// <summary>
    /// Git's <c>BOTTOM</c>: a commit hidden by the caller (not one only reached from such a commit). Only used by
    /// pathspec simplification, where those count as "relevant" parents.
    /// </summary>
    public bool Bottom;

    /// <summary>
    /// Git's <c>TREESAME</c>: the commit doesn't change the walk's pathspec, so it isn't returned.
    /// </summary>
    public bool TreeSame;

    /// <summary>
    /// The single parent the walk follows after pathspec simplification (git rewrites <c>commit->parents</c>
    /// instead), or null to follow <see cref="Parents"/>.
    /// </summary>
    public GitCommitListNode? SimplifiedParent;

    /// <summary>
    /// The parents, or null while the commit is not parsed.
    /// </summary>
    public GitCommitListNode[]? Parents;

    public int OutDegree => this.Parents?.Length ?? 0;

    /// <summary>
    /// Compares by time: newer commits sort first.
    /// </summary>
    public static int TimeCompare(GitCommitListNode a, GitCommitListNode b)
    {
        return b.Time.CompareTo(a.Time);
    }

    /// <summary>
    /// Compares by generation: higher generations sort first, falling back to time when either commit has no
    /// generation number.
    /// </summary>
    public static int GenerationCompare(GitCommitListNode a, GitCommitListNode b)
    {
        if (a.Generation == 0 || b.Generation == 0)
        {
            return TimeCompare(a, b);
        }

        return b.Generation.CompareTo(a.Generation);
    }

    public override string ToString() => this.Oid.ToString();

    [Flags]
    public enum FlagsEnum
    {
        Parent1 = 1 << 0,
        Parent2 = 1 << 1,
        Result = 1 << 2,
        Stale = 1 << 3
    }
}
