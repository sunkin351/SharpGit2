namespace SharpGit2.Managed.CommitGraph;

internal sealed class GitCommitList(GitCommitListNode item, GitCommitList? next)
{
    public GitCommitListNode Item = item;
    public GitCommitList? Next = next;

    public GitCommitList Insert(GitCommitListNode item)
    {
        throw new NotImplementedException();
    }

    public GitCommitList InsertByDate(GitCommitListNode item)
    {
        throw new NotImplementedException();
    }

    public static void Parse(GitRevWalk walk, GitCommitListNode commit)
    {
        throw new NotImplementedException();
    }

    public static GitCommitListNode Pop(GitCommitList[] stack)
    {
        throw new NotImplementedException();
    }
}

internal sealed class GitCommitListNode
{
    public GitObjectID Oid;
    public long Time;
    public uint Generation;
    public bool Seen;
    public bool Uninteresting;
    public bool TopoDelay;
    public bool Parsed;
    public bool Added;
    public FlagsEnum Flags;
    public ushort InDegree, OutDegree;
    public GitCommitListNode[] Parents;

    public static GitCommitListNode AllocateNode(GitRevWalk walk)
    {
        throw new NotImplementedException();
    }

    private static readonly IComparer<GitCommitListNode> CompareByGeneration = Comparer<GitCommitListNode>.Create(
        (x, y) => x.Generation.CompareTo(y.Generation));

    private static readonly IComparer<GitCommitListNode> CompareByTime = Comparer<GitCommitListNode>.Create((x, y) => x.Time.CompareTo(y.Time));

    public enum FlagsEnum
    {
        Parent1 = 1 << 0,
        Parent2 = 1 << 1,
        Result = 1 << 2,
        Stale = 1 << 3
    }
}