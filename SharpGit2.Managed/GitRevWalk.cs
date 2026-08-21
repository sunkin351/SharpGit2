using SharpGit2.Managed.CommitGraph;
using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed;

/// <summary>
/// An in-progress walk through the commits of a repository.
/// </summary>
public sealed class GitRevWalk
{
    public GitRepository Repository { get; }
    private GitObjectDatabase odb;

    private Dictionary<GitObjectID, GitCommitListNode> commits = [];

    private GitCommitList iteratorTopo;
    private GitCommitList iteratorRand;
    private GitCommitList iteratorReverse;

    private PriorityQueue<long, object>? iteratorTime;

    private bool walking;
    private bool firstParent;
    private bool didHide;
    private bool didPush;
    private bool limited;
    private SortType sorting;

    private GitCommitList userInput;

    private HidePredicate? hideCallback;

    private ISortingMode sortMethods;

    public GitRevWalk(GitRepository repository)
    {
        this.Repository = repository;
        this.odb = repository.ObjectDatabase;
    }

    public void Reset()
    {
        throw new NotImplementedException();
    }

    public void Push(in GitObjectID oid)
    {
        throw new NotImplementedException();
    }

    public void PushGlob(string glob)
    {
        throw new NotImplementedException();
    }

    public void PushHead()
    {
        throw new NotImplementedException();
    }

    public void Hide(in GitObjectID commitId)
    {
        throw new NotImplementedException();
    }

    public void HideGlob(string glob)
    {
        throw new NotImplementedException();
    }

    public void HideHead()
    {
        throw new NotImplementedException();
    }

    public void PushReference(string referenceName)
    {
        throw new NotImplementedException();
    }

    public void HideReference(string referenceName)
    {
        throw new NotImplementedException();
    }

    public bool Next(out GitObjectID oid)
    {
        throw new NotImplementedException();
    }

    public void Sorting(SortType sorting)
    {
        throw new NotImplementedException();
    }

    public void PushRange(string range)
    {
        throw new NotImplementedException();
    }

    public void SimplifyFirstParent()
    {
        throw new NotImplementedException();
    }

    public void SetHideCallback(HidePredicate? hideCallback)
    {
        this.hideCallback = hideCallback;
    }

    internal GitCommitListNode CommitLookup(in GitObjectID oid)
    {
        throw new NotImplementedException();
    }

    internal void PushCommit(in GitObjectID id, bool uninteresting, bool fromGlob, bool insertByDate)
    {
        throw new NotImplementedException();
    }

    internal void PushReference(string referenceName, bool uninteresting, bool fromGlob, bool insertByDate)
    {
        throw new NotImplementedException();
    }

    internal void PushGlob(string glob, bool uninteresting, bool fromGlob, bool insertByDate)
    {
        throw new NotImplementedException();
    }

    [Flags]
    public enum SortType
    {
        None = 0,
        Topological = 1 << 0,
        Time = 1 << 1,
        Reverse = 1 << 2
    }

    private interface ISortingMode
    {
        GitCommitListNode GetNext(GitRevWalk walk);

        void Enqueue(GitRevWalk walk, GitCommitListNode node);
    }

    private sealed class Unsorted : ISortingMode
    {
        public static readonly Unsorted Instance = new();

        public GitCommitListNode GetNext(GitRevWalk walk)
        {
            throw new NotImplementedException();
        }

        public void Enqueue(GitRevWalk walk, GitCommitListNode node)
        {
            throw new NotImplementedException();
        }
    }

    private sealed class SortedByTime : ISortingMode
    {
        public static readonly SortedByTime Instance = new();

        public GitCommitListNode GetNext(GitRevWalk walk)
        {
            throw new NotImplementedException();
        }

        public void Enqueue(GitRevWalk walk, GitCommitListNode node)
        {
            throw new NotImplementedException();
        }
    }

    public delegate bool HidePredicate(in GitObjectID id);
}