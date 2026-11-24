using JetBrains.Annotations;

using SharpGit2.Managed.Attributes;
using SharpGit2.Managed.CommitGraph;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed;

/// <summary>
/// An in-progress walk through the commits of a repository.
/// </summary>
/// <remarks>
/// Push the commits to start from (and hide the ones to stop at), choose a sorting, then call <see cref="Next"/>
/// until it returns false. Reaching the end resets the walker, so it can be set up again.<br/>
/// Instances are not thread-safe.
/// </remarks>
[PublicAPI]
public sealed class GitRevWalk
{
    /// <summary>
    /// How many uninteresting commits are looked at after running out of interesting ones.
    /// </summary>
    private const int Slop = 5;

    /// <summary>The repository the commits are walked in.</summary>
    public GitRepository Repository { get; }

    private readonly Dictionary<GitObjectID, GitCommitListNode> commits = [];

    private GitCommitList? iteratorTopo;
    private GitCommitList? iteratorRand;
    private GitCommitList? iteratorReverse;
    private readonly GitPriorityQueue<GitCommitListNode> iteratorTime = new(GitCommitListNode.TimeCompare);

    // How the next commit is picked, and how commits are queued
    private NextMode getNext = NextMode.Unsorted;
    private EnqueueMode enqueue = EnqueueMode.Unsorted;

    private bool walking;
    private bool firstParent;
    private bool didPush;
    private bool limited;
    private SortType sorting;

    /// <summary>
    /// The pushes and hides
    /// </summary>
    private GitCommitList? userInput;

    private HidePredicate? hideCallback;

    private GitPathspec? pathspec;

    /// <summary>
    /// Whether every pattern of <see cref="pathspec"/> is a plain path, so a commit can be compared with its parents
    /// by looking those paths up instead of comparing the trees.
    /// </summary>
    private bool pathspecExact;

    /// <summary>Creates a revision walker, with nothing pushed and no sorting.</summary>
    /// <param name="repository">The repository the commits are walked in.</param>
    public GitRevWalk(GitRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);

        this.Repository = repository;
    }

    /// <summary>
    /// Clears the pushed and hidden commits, the sorting and the walk state.
    /// </summary>
    /// <remarks>The hide callback and the pathspec stay set.</remarks>
    public void Reset()
    {
        foreach (var commit in this.commits.Values)
        {
            commit.Seen = false;
            commit.InDegree = 0;
            commit.TopoDelay = false;
            commit.Uninteresting = false;
            commit.Added = false;
            commit.Flags = 0;
            commit.Bottom = false;
            commit.TreeSame = false;
            commit.SimplifiedParent = null;
        }

        this.iteratorTime.Clear();
        this.iteratorTopo = null;
        this.iteratorRand = null;
        this.iteratorReverse = null;
        this.userInput = null;
        this.firstParent = false;
        this.walking = false;
        this.limited = false;
        this.didPush = false;
        this.sorting = SortType.None;
    }

    /// <summary>
    /// Adds a commit (or an object that peels to one, like an annotated tag) to start the walk from.
    /// </summary>
    /// <exception cref="GitObjectNotFoundException">The object does not exist.</exception>
    /// <exception cref="GitInvalidObjectException">The object is not a committish.</exception>
    public void Push(in GitObjectID oid)
    {
        this.PushCommit(in oid, false, false, false);
    }

    /// <summary>
    /// Marks a commit (and its ancestors) as uninteresting: the walk stops there.
    /// </summary>
    /// <exception cref="GitObjectNotFoundException">The object does not exist.</exception>
    /// <exception cref="GitInvalidObjectException">The object is not a committish.</exception>
    public void Hide(in GitObjectID commitId)
    {
        this.PushCommit(in commitId, true, false, false);
    }

    /// <summary>
    /// Pushes every reference matching <paramref name="glob"/> ("refs/" is implied; a glob without wildcards
    /// matches everything under it, so "heads" means "refs/heads/*").
    /// </summary>
    /// <remarks>References that don't point to a committish are skipped.</remarks>
    public void PushGlob(string glob)
    {
        this.PushGlob(glob, false, false, false);
    }

    /// <summary>
    /// Hides every reference matching <paramref name="glob"/>.
    /// </summary>
    /// <inheritdoc cref="PushGlob(string)" path="/remarks"/>
    public void HideGlob(string glob)
    {
        this.PushGlob(glob, true, false, false);
    }

    /// <summary>
    /// Pushes the commit HEAD points to.
    /// </summary>
    public void PushHead()
    {
        this.PushReference(Constants.GitHeadFile, false, false, false);
    }

    /// <summary>
    /// Hides the commit HEAD points to.
    /// </summary>
    public void HideHead()
    {
        this.PushReference(Constants.GitHeadFile, true, false, false);
    }

    /// <summary>
    /// Pushes the commit a reference points to.
    /// </summary>
    /// <exception cref="GitReferenceException">The reference does not exist or cannot be resolved.</exception>
    public void PushReference(string referenceName)
    {
        this.PushReference(referenceName, false, false, false);
    }

    /// <summary>
    /// Hides the commit a reference points to.
    /// </summary>
    /// <exception cref="GitReferenceException">The reference does not exist or cannot be resolved.</exception>
    public void HideReference(string referenceName)
    {
        this.PushReference(referenceName, true, false, false);
    }

    /// <summary>
    /// Pushes and hides the ends of a range: "a..b" shows what is in b but not in a, and the symmetric difference
    /// "a...b" shows what is in either a or b but not in both. An empty side means HEAD.
    /// </summary>
    /// <remarks>
    /// A symmetric range ("a...b") follows git: every merge base of a and b is hidden, then both are pushed. Without a
    /// common ancestor, everything reachable from either side is shown. Which side a commit came from (git's
    /// <c>--left-right</c>) isn't recorded.
    /// </remarks>
    /// <exception cref="GitInvalidRevSpecException"><paramref name="range"/> is not a range.</exception>
    /// <exception cref="GitInvalidObjectException">An end of the range is not a committish.</exception>
    public void PushRange(string range)
    {
        ArgumentNullException.ThrowIfNull(range);

        var revSpec = GitRevParse.Parse(this.Repository, range);

        if (revSpec.To == null)
        {
            throw new GitInvalidRevSpecException("Invalid revspec: range not provided");
        }

        if ((revSpec.Flags & GitRevSpecFlags.MergeBase) == 0)
        {
            this.PushCommit(in revSpec.From.Oid, true, false, false);
            this.PushCommit(in revSpec.To.Oid, false, false, false);
            return;
        }

        var from = PeelToCommit(revSpec.From);
        var to = PeelToCommit(revSpec.To);

        foreach (var mergeBase in this.Repository.FindMergeBases(in from, in to))
        {
            this.PushCommit(in mergeBase, true, false, false);
        }

        this.PushCommit(in from, false, false, false);
        this.PushCommit(in to, false, false, false);

        static GitObjectID PeelToCommit(GitObject obj) => obj.TryPeel(GitObjectType.Commit, out var commit)
            ? commit.Oid
            : throw new GitInvalidObjectException($"Object '{obj.Oid}' is not a committish!");
    }

    /// <summary>
    /// Sets the order in which commits come out. Changing the sorting during a walk resets it.
    /// </summary>
    public void Sorting(SortType sorting)
    {
        if (this.walking)
        {
            this.Reset();
        }

        this.sorting = sorting;

        if ((sorting & SortType.Time) != 0)
        {
            this.getNext = NextMode.TimeSort;
            this.enqueue = EnqueueMode.TimeSort;
        }
        else
        {
            this.getNext = NextMode.Unsorted;
            this.enqueue = EnqueueMode.Unsorted;
        }

        if (sorting != SortType.None)
        {
            this.limited = true;
        }
    }

    /// <summary>
    /// Only follows the first parent of each commit.
    /// </summary>
    public void SimplifyFirstParent()
    {
        this.firstParent = true;
    }

    /// <summary>
    /// Sets a callback that hides a commit (and stops the walk through it) when it returns true, or removes it
    /// when null. Changing it during a walk resets the walk.
    /// </summary>
    public void SetHideCallback(HidePredicate? hideCallback)
    {
        if (this.walking)
        {
            this.Reset();
        }

        this.hideCallback = hideCallback;

        if (hideCallback != null)
        {
            this.limited = true;
        }
    }

    /// <summary>
    /// Only returns the commits that change a path matching <paramref name="pathspec"/>, simplifying history like
    /// <c>git log -- &lt;paths&gt;</c>, or removes the filter when null (or empty). Changing it during a walk resets
    /// the walk.
    /// </summary>
    /// <remarks>
    /// Follows git's default history simplification: a commit is shown when it differs from its parent in the matching
    /// paths (a root commit, when it has any of them). When a merge has the same content for those paths as one of its
    /// parents, it is hidden and only that parent is followed, so side branches whose changes didn't make it into the
    /// merge are not shown. A merge that differs from all of its parents is shown. Renames are not followed.<br/>
    /// The pathspec is matched like <see cref="GitPathspec.MatchesPath"/> with the default flags, and stays set when
    /// the walk is reset.
    /// </remarks>
    public void SetPathspec(GitPathspec? pathspec)
    {
        if (this.walking)
        {
            this.Reset();
        }

        if (pathspec == null || pathspec.IsEmpty)
        {
            this.pathspec = null;
            return;
        }

        this.pathspec = pathspec;
        this.pathspecExact = IsExactPathspec(pathspec);
        this.limited = true;
    }

    /// <summary>
    /// Gets the next commit of the walk.
    /// </summary>
    /// <returns>False when the walk is over; the walker is then reset.</returns>
    public bool Next(out GitObjectID oid)
    {
        if (!this.walking && !this.PrepareWalk())
        {
            oid = default;
            return false;
        }

        var next = this.GetNext();

        if (next == null)
        {
            this.Reset();
            oid = default;
            return false;
        }

        oid = next.Oid;
        return true;
    }

    /// <summary>
    /// The pushed and hidden commits, most recent push first (used by the pack builder).
    /// </summary>
    internal GitCommitList? UserInput => this.userInput;

    /// <summary>
    /// Gets (or creates) the walk state of a commit.
    /// </summary>
    internal GitCommitListNode CommitLookup(in GitObjectID oid)
    {
        if (!this.commits.TryGetValue(oid, out var commit))
        {
            commit = new GitCommitListNode(in oid);
            this.commits.Add(oid, commit);
        }

        return commit;
    }

    /// <summary>
    /// Pushes (or hides) an object: a commit, or an object that peels to one.
    /// </summary>
    internal void PushCommit(in GitObjectID id, bool uninteresting, bool fromGlob, bool insertByDate)
    {
        GitObjectID commitId;

        if (!this.Repository.Objects.TryLookup(in id, out var obj))
        {
            // If this comes from e.g. PushGlob("tags"), ignore this
            if (fromGlob)
            {
                return;
            }

            throw new GitObjectNotFoundException($"Object '{id}' could not be found!");
        }

        if (!obj.TryPeel(GitObjectType.Commit, out var peeled))
        {
            if (fromGlob)
            {
                return;
            }

            throw new GitInvalidObjectException($"Object '{id}' is not a committish!");
        }

        commitId = peeled.Oid;

        var commit = this.CommitLookup(in commitId);

        // An earlier hide already marked this commit as unwanted
        if (commit.Uninteresting)
        {
            return;
        }

        if (uninteresting)
        {
            this.limited = true;
            commit.Bottom = true;
        }
        else
        {
            this.didPush = true;
        }

        commit.Uninteresting = uninteresting;

        // Inserting by date requires parsing the commit, to know its date
        if (insertByDate)
        {
            GitCommitList.Parse(this, commit);
            GitCommitList.InsertByDate(commit, ref this.userInput);
        }
        else
        {
            GitCommitList.Insert(commit, ref this.userInput);
        }
    }

    /// <summary>
    /// Pushes (or hides) the commit a reference points to.
    /// </summary>
    internal void PushReference(string referenceName, bool uninteresting, bool fromGlob, bool insertByDate)
    {
        ArgumentNullException.ThrowIfNull(referenceName);

        GitObjectID id;

        try
        {
            if (!this.Repository.References.TryNameToId(referenceName, out id))
            {
                if (fromGlob)
                {
                    return;
                }

                throw new GitReferenceNotFoundException($"Reference '{referenceName}' could not be found!");
            }
        }
        catch (GitException) when (fromGlob)
        {
            // Broken or invalid references found by a glob are skipped
            return;
        }

        this.PushCommit(in id, uninteresting, fromGlob, insertByDate);
    }

    /// <summary>
    /// Pushes (or hides) every reference matching a glob.
    /// </summary>
    internal void PushGlob(string glob, bool uninteresting, bool fromGlob, bool insertByDate)
    {
        ArgumentNullException.ThrowIfNull(glob);

        // A glob without the leading "refs/" gets it added
        string fullGlob = glob.StartsWith(Constants.RefsDir, StringComparison.Ordinal)
            ? glob
            : Constants.RefsDir + glob.TrimStart('/');

        // A glob without wildcards ('?', '*' or '[') gets "/*" appended, so it matches everything under it
        if (glob.AsSpan().IndexOfAny("?*[") < 0)
        {
            fullGlob += "/*";
        }

        var names = this.Repository.References.EnumerateReferenceNames(fullGlob).ToList();

        foreach (string name in names)
        {
            this.PushReference(name, uninteresting, true, insertByDate);
        }
    }

    private void Enqueue(GitCommitListNode commit)
    {
        if (this.enqueue == EnqueueMode.TimeSort)
        {
            this.iteratorTime.Insert(commit);
        }
        else
        {
            GitCommitList.Insert(commit, ref this.iteratorRand);
        }
    }

    private GitCommitListNode? GetNext()
    {
        switch (this.getNext)
        {
            case NextMode.TimeSort:
            {
                // Pops commits in time order
                while (this.iteratorTime.Pop() is { } next)
                {
                    // A queued commit may be hidden after it was added to the list
                    if (!next.Uninteresting && !next.TreeSame)
                    {
                        return next;
                    }
                }

                return null;
            }
            case NextMode.Unsorted:
                return this.NextInteresting(ref this.iteratorRand);
            case NextMode.TopoSort:
                return this.NextInteresting(ref this.iteratorTopo);
            case NextMode.Reverse:
                return GitCommitList.Pop(ref this.iteratorReverse);
            default:
                throw new InvalidOperationException("Invalid walk state!");
        }
    }

    /// <summary>
    /// Gets the next interesting commit of a list, skipping the others.
    /// </summary>
    private GitCommitListNode? NextInteresting(ref GitCommitList? list)
    {
        while (this.GetRevision(ref list) is { } next)
        {
            // A queued commit may turn uninteresting later. TREESAME commits stay in the limited list (for the topological sort)
            // but are not shown, like git.
            if (!next.Uninteresting && !next.TreeSame)
            {
                return next;
            }
        }

        return null;
    }

    /// <summary>
    /// Takes the next commit of a list. Its parents are queued here unless the list was limited first.
    /// </summary>
    private GitCommitListNode? GetRevision(ref GitCommitList? list)
    {
        var commit = GitCommitList.Pop(ref list);

        if (commit == null)
        {
            return null;
        }

        // Without a LimitList pass, the parents of a commit have to be queued here
        if (!this.limited)
        {
            this.AddParentsToList(commit, ref list);
        }

        return commit;
    }

    /// <summary>
    /// Marks the parents of an uninteresting commit as uninteresting, recursively for those already parsed.
    /// </summary>
    private static void MarkParentsUninteresting(GitCommitListNode commit)
    {
        GitCommitList? parents = null;

        for (int i = 0; i < commit.OutDegree; i++)
        {
            GitCommitList.Insert(commit.Parents![i], ref parents);
        }

        while (GitCommitList.Pop(ref parents) is { } popped)
        {
            GitCommitListNode? current = popped;

            while (current != null)
            {
                if (current.Uninteresting)
                {
                    break;
                }

                current.Uninteresting = true;

                // The commit was reached another way already, so its parents must be marked uninteresting as well
                if (current.Parents == null)
                {
                    break;
                }

                for (int i = 0; i < current.OutDegree; i++)
                {
                    GitCommitList.Insert(current.Parents[i], ref parents);
                }

                current = current.OutDegree > 0 ? current.Parents[0] : null;
            }
        }
    }

    /// <summary>
    /// Adds the parents of a commit to a list, unless the commit was already added.
    /// </summary>
    private void AddParentsToList(GitCommitListNode commit, ref GitCommitList? list)
    {
        if (commit.Added)
        {
            return;
        }

        commit.Added = true;

        // For uninteresting commits, go as far as possible, since as many of them as possible should be included.
        //
        // Usually the parent of a parent hasn't been parsed. If it has, it was reached another way, so its parents are
        // marked too, recursively.
        if (commit.Uninteresting)
        {
            for (int i = 0; i < commit.OutDegree; i++)
            {
                var p = commit.Parents![i];
                p.Uninteresting = true;

                // Missing objects are an error here, while git tolerates them at this point
                GitCommitList.Parse(this, p);

                if (p.Parents != null)
                {
                    MarkParentsUninteresting(p);
                }

                p.Seen = true;
                GitCommitList.InsertByDate(p, ref list);
            }

            return;
        }

        // An interesting commit: first simplify the history, finding the parent with no pathspec differences if there is one
        if (this.pathspec != null)
        {
            this.TryToSimplifyCommit(commit);
        }

        // First-parent and similar options apply here, since these are the commits that get shown
        int parentCount = WalkedParentCount(commit);

        for (int i = 0; i < parentCount; i++)
        {
            var p = WalkedParent(commit, i);

            GitCommitList.Parse(this, p);

            if (this.hideCallback != null && this.hideCallback(in p.Oid))
            {
                continue;
            }

            if (!p.Seen)
            {
                p.Seen = true;
                GitCommitList.InsertByDate(p, ref list);
            }

            if (this.firstParent)
            {
                break;
            }
        }
    }

    /// <summary>
    /// The number of parents the walk follows: just the simplified one, if pathspec simplification chose one.
    /// </summary>
    private static int WalkedParentCount(GitCommitListNode commit) =>
        commit.SimplifiedParent != null ? 1 : commit.OutDegree;

    private static GitCommitListNode WalkedParent(GitCommitListNode commit, int index) =>
        commit.SimplifiedParent ?? commit.Parents![index];

    /// <summary>
    /// Whether a commit is relevant to the walk: an interesting commit, or a commit the caller hid.
    /// </summary>
    private static bool IsRelevant(GitCommitListNode commit) => !commit.Uninteresting || commit.Bottom;

    /// <summary>
    /// Marks the commit TREESAME when it doesn't change the pathspec, and follows only a relevant parent it is TREESAME to.
    /// This is git's default history simplification: dense history, without <c>--show-pulls</c> or <c>--remove-empty</c>.
    /// </summary>
    /// <remarks>
    /// Git rewrites the parents of the commit to the chosen parent; here that is kept in
    /// <see cref="GitCommitListNode.SimplifiedParent"/> instead, so the cached commits keep their real parents after a
    /// reset.
    /// </remarks>
    private void TryToSimplifyCommit(GitCommitListNode commit)
    {
        var tree = this.CommitTree(commit);

        if (commit.OutDegree == 0)
        {
            // A root commit is compared with an empty tree, as if its missing first parent were the empty tree
            if (!this.TreesDiffer(null, tree))
            {
                commit.TreeSame = true;
            }

            return;
        }

        bool relevantChange = false, irrelevantChange = false;
        int relevantParents = 0;

        for (int i = 0; i < commit.OutDegree; i++)
        {
            var p = commit.Parents![i];

            if (IsRelevant(p))
            {
                relevantParents++;
            }

            // With first-parent only, don't compare with later parents: a side branch that brought in all the pathspec changes
            // must not pull the traversal off the first-parent chain.
            if (i == 1 && this.firstParent)
            {
                break;
            }

            GitCommitList.Parse(this, p);

            if (!this.TreesDiffer(this.CommitTree(p), tree))
            {
                if (!IsRelevant(p))
                {
                    // Even if an uninteresting side branch of a merge brought in all the changes in the pathspec, the merge's other
                    // parents still matter, so keep going.
                    continue;
                }

                commit.SimplifiedParent = p;
                commit.TreeSame = true;
                return;
            }

            if (IsRelevant(p))
            {
                relevantChange = true;
            }
            else
            {
                irrelevantChange = true;
            }
        }

        // For merges, irrelevant parents can't make a commit not TREESAME. If there are relevant parents, only they decide it;
        // only when every parent is irrelevant do they decide it.
        if (relevantParents != 0 ? !relevantChange : !irrelevantChange)
        {
            commit.TreeSame = true;
        }
    }

    private GitTree CommitTree(GitCommitListNode commit) =>
        this.Repository.Objects.LookupTree(in this.Repository.Objects.LookupCommit(in commit.Oid).TreeId);

    /// <summary>
    /// Whether a path matching the pathspec differs between <paramref name="oldTree"/> (null for the empty tree) and
    /// <paramref name="newTree"/>. Adding, removing or changing a matching file (content or mode) is a difference, as in git.
    /// </summary>
    private bool TreesDiffer(GitTree? oldTree, GitTree newTree)
    {
        if (oldTree != null && oldTree.Oid == newTree.Oid)
        {
            return false;
        }

        if (!this.pathspecExact)
        {
            return this.SubtreesDiffer(oldTree, newTree, "");
        }

        // Plain paths are looked up in the trees instead of comparing whole trees. A path matches itself and everything
        // below it, so the entries at the path decide.
        foreach (ref readonly var match in this.pathspec!.Patterns)
        {
            GitTreeEntry? oldEntry = null;

            if (oldTree != null && !oldTree.TryGetEntryByPath(match.Pattern, out oldEntry))
            {
                oldEntry = null;
            }

            if (!newTree.TryGetEntryByPath(match.Pattern, out var newEntry))
            {
                newEntry = null;
            }

            if (oldEntry == null || newEntry == null)
            {
                var entry = oldEntry ?? newEntry;

                // A tree with no files in it adds or removes nothing
                if (entry != null
                    && (!entry.IsTree
                        || this.SubtreesDiffer(null, this.Repository.Objects.LookupTree(in entry.Oid), match.Pattern + "/")))
                {
                    return true;
                }

                continue;
            }

            if (oldEntry.Oid != newEntry.Oid || oldEntry.FileModeRaw != newEntry.FileModeRaw)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Compares two (sub)trees, stopping at the first difference in a file matching the pathspec, like git's quick
    /// pathspec-limited tree diff. Unchanged subtrees, and subtrees outside the pathspec's prefix, are skipped.
    /// </summary>
    /// <param name="basePath">The path of the trees, empty or ending in '/'.</param>
    /// <param name="oldTree">The old tree, or <see langword="null"/> for an empty one.</param>
    /// <param name="newTree">The new tree, or <see langword="null"/> for an empty one.</param>
    private bool SubtreesDiffer(GitTree? oldTree, GitTree? newTree, string basePath)
    {
        if (newTree != null)
        {
            for (int i = 0; i < newTree.EntryCount; i++)
            {
                var entry = newTree[i];
                var oldEntry = oldTree?.GetByName(entry.FileNameBytes.AsSpan());
                string path = basePath + entry.FileName;

                if (oldEntry != null && oldEntry.IsTree == entry.IsTree)
                {
                    if (oldEntry.Oid == entry.Oid && oldEntry.FileModeRaw == entry.FileModeRaw)
                    {
                        continue;
                    }

                    if (entry.IsTree)
                    {
                        if (this.CouldMatchBelow(path)
                            && this.SubtreesDiffer(
                                this.Repository.Objects.LookupTree(in oldEntry.Oid),
                                this.Repository.Objects.LookupTree(in entry.Oid),
                                path + "/"))
                        {
                            return true;
                        }

                        continue;
                    }

                    if (this.pathspec!.Match(path, false, false, out _, out _))
                    {
                        return true;
                    }

                    continue;
                }

                // Added, or replaced by something of another kind (file <-> directory)
                if (this.EntryMatches(entry, path))
                {
                    return true;
                }
            }
        }

        if (oldTree != null)
        {
            for (int i = 0; i < oldTree.EntryCount; i++)
            {
                var entry = oldTree[i];
                var newEntry = newTree?.GetByName(entry.FileNameBytes.AsSpan());

                // Entries in both trees were compared above
                if (newEntry != null && newEntry.IsTree == entry.IsTree)
                {
                    continue;
                }

                if (this.EntryMatches(entry, basePath + entry.FileName))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Whether an added or removed entry has a file matching the pathspec (itself, or one below it for a tree).
    /// </summary>
    private bool EntryMatches(GitTreeEntry entry, string path)
    {
        if (!entry.IsTree)
        {
            return this.pathspec!.Match(path, false, false, out _, out _);
        }

        return this.CouldMatchBelow(path)
            && this.SubtreesDiffer(null, this.Repository.Objects.LookupTree(in entry.Oid), path + "/");
    }

    /// <summary>
    /// Whether a path below the directory <paramref name="directory"/> can match: every match starts with the
    /// pathspec's prefix.
    /// </summary>
    private bool CouldMatchBelow(string directory)
    {
        string? prefix = this.pathspec!.Prefix;

        if (prefix == null)
        {
            return true;
        }

        // Either the directory is inside the prefix, or the prefix goes on inside the directory
        return directory.Length + 1 <= prefix.Length
            ? prefix.StartsWith(directory, StringComparison.Ordinal) && prefix[directory.Length] == '/'
            : directory.StartsWith(prefix, StringComparison.Ordinal);
    }

    /// <summary>
    /// Whether every pattern is a plain path (no wildcards, negation, escapes or directory-only marker), which
    /// matches exactly the path and everything below it.
    /// </summary>
    private static bool IsExactPathspec(GitPathspec pathspec)
    {
        const GitAttributeFNMatchFlags notExact = GitAttributeFNMatchFlags.HasWild | GitAttributeFNMatchFlags.Negate
            | GitAttributeFNMatchFlags.Directory | GitAttributeFNMatchFlags.MatchAll;

        foreach (ref readonly var match in pathspec.Patterns)
        {
            if ((match.Flags & notExact) != 0
                || match.Pattern.Length == 0
                || match.Pattern[0] == '/'
                || match.Pattern.Contains('\\'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Returns the slop count the walk continues with: it is reduced when everything left in the list is uninteresting.
    /// </summary>
    private static int StillInteresting(GitCommitList? list, long time, int slop)
    {
        // The empty list is pretty boring
        if (list == null)
        {
            return 0;
        }

        // A commit in the list dated at or after the source's time means the walk isn't done yet
        if (time <= list.Item.Time)
        {
            return Slop;
        }

        for (; list != null; list = list.Next)
        {
            // An interesting commit still in the list, or one dated after the source, means the walk continues
            if (!list.Item.Uninteresting || list.Item.Time > time)
            {
                return Slop;
            }
        }

        // Everything's uninteresting, reduce the count
        return slop - 1;
    }

    /// <summary>
    /// Walks the whole history up front, dropping uninteresting and hidden commits.
    /// </summary>
    private GitCommitList? LimitList(GitCommitList? commits)
    {
        int slop = Slop;
        long time = long.MaxValue;
        var list = commits;
        GitCommitList? newList = null, tail = null;

        while (GitCommitList.Pop(ref list) is { } commit)
        {
            this.AddParentsToList(commit, ref list);

            if (commit.Uninteresting)
            {
                MarkParentsUninteresting(commit);

                slop = StillInteresting(list, time, slop);
                if (slop != 0)
                {
                    continue;
                }

                break;
            }

            if (this.hideCallback != null && this.hideCallback(in commit.Oid))
            {
                continue;
            }

            time = commit.Time;

            var entry = new GitCommitList(commit, null);

            if (tail == null)
            {
                newList = entry;
            }
            else
            {
                tail.Next = entry;
            }

            tail = entry;
        }

        return newList;
    }

    /// <summary>
    /// Sorts the commits of a list topologically: children come before their parents.
    /// </summary>
    private GitCommitList? SortInTopologicalOrder(GitCommitList? list)
    {
        var queue = new GitPriorityQueue<GitCommitListNode>(
            (this.sorting & SortType.Time) != 0 ? GitCommitListNode.TimeCompare : null);

        // Start by setting the in-degree of each commit in the list to 1.
        for (var ll = list; ll != null; ll = ll.Next)
        {
            ll.Item.InDegree = 1;
        }

        // Count how many children each commit has, within the list only (in-degree of 1). A hidden parent is left alone.
        for (var ll = list; ll != null; ll = ll.Next)
        {
            int parentCount = WalkedParentCount(ll.Item);

            for (int i = 0; i < parentCount; ++i)
            {
                var parent = WalkedParent(ll.Item, i);
                if (parent.InDegree != 0)
                {
                    parent.InDegree++;
                }
            }
        }

        // Now find the tips: the commits not reachable from any other commit of the list, which still have an in-degree of 1.
        for (var ll = list; ll != null; ll = ll.Next)
        {
            if (ll.Item.InDegree == 1)
            {
                queue.Insert(ll.Item);
            }
        }

        // The tips must come out in the order the traversal produced them. Without time sorting, the queue is reversed so they
        // come out in the order they were inserted.
        if ((this.sorting & SortType.Time) == 0)
        {
            queue.Reverse();
        }

        GitCommitList? newList = null, tail = null;

        while (queue.Pop() is { } next)
        {
            int parentCount = WalkedParentCount(next);

            for (int i = 0; i < parentCount; ++i)
            {
                var parent = WalkedParent(next, i);
                if (parent.InDegree == 0)
                {
                    continue;
                }

                if (--parent.InDegree == 1)
                {
                    queue.Insert(parent);
                }
            }

            // All children of this commit have been emitted: it was reached through the priority queue.
            next.InDegree = 0;

            var entry = new GitCommitList(next, null);

            if (tail == null)
            {
                newList = entry;
            }
            else
            {
                tail.Next = entry;
            }

            tail = entry;
        }

        return newList;
    }

    /// <summary>
    /// Prepares the walk from the pushed commits: limits the history when needed, and sorts it.
    /// </summary>
    /// <returns>False when there is nothing to walk.</returns>
    private bool PrepareWalk()
    {
        // Without any pushes, the walk is already over
        if (!this.didPush)
        {
            return false;
        }

        // The walk is limited whenever a pathspec is set, including after a reset, which keeps the pathspec
        if (this.pathspec != null)
        {
            this.limited = true;
        }

        // This is convoluted, but it keeps the order of the commits. That order matters most when PushGlob is used with
        // insertByDate, which fetch negotiation depends on.
        GitCommitList? commits = null, commitsLast = null;

        for (var list = this.userInput; list != null; list = list.Next)
        {
            var commit = list.Item;

            GitCommitList.Parse(this, commit);

            if (commit.Uninteresting)
            {
                MarkParentsUninteresting(commit);
            }

            if (!commit.Seen)
            {
                var newList = new GitCommitList(commit, null);

                commit.Seen = true;

                if (commitsLast == null)
                {
                    commits = newList;
                }
                else
                {
                    commitsLast.Next = newList;
                }

                commitsLast = newList;
            }
        }

        if (this.limited)
        {
            commits = this.LimitList(commits);
        }

        if ((this.sorting & SortType.Topological) != 0)
        {
            this.iteratorTopo = this.SortInTopologicalOrder(commits);
            this.getNext = NextMode.TopoSort;
        }
        else if ((this.sorting & SortType.Time) != 0)
        {
            for (var list = commits; list != null; list = list.Next)
            {
                this.Enqueue(list.Item);
            }
        }
        else
        {
            this.iteratorRand = commits;
            this.getNext = NextMode.Unsorted;
        }

        if ((this.sorting & SortType.Reverse) != 0)
        {
            while (this.GetNext() is { } next)
            {
                GitCommitList.Insert(next, ref this.iteratorReverse);
            }

            this.getNext = NextMode.Reverse;
        }

        this.walking = true;
        return true;
    }

    /// <summary>
    /// The order in which a walk returns commits.
    /// </summary>
    [Flags]
    public enum SortType
    {
        /// <summary>
        /// The default, unspecified order (reverse chronological for a simple history).
        /// </summary>
        None = 0,

        /// <summary>
        /// Parents are shown only after all of their children.
        /// </summary>
        Topological = 1 << 0,

        /// <summary>
        /// By commit time, newest first. Can be combined with <see cref="Topological"/>.
        /// </summary>
        Time = 1 << 1,

        /// <summary>
        /// Reverses the order of the other modes.
        /// </summary>
        Reverse = 1 << 2
    }

    private enum NextMode
    {
        Unsorted,
        TimeSort,
        TopoSort,
        Reverse
    }

    private enum EnqueueMode
    {
        Unsorted,
        TimeSort
    }

    /// <summary>
    /// Decides whether a commit is hidden.
    /// </summary>
    /// <returns>True to hide the commit and stop walking through it.</returns>
    public delegate bool HidePredicate(in GitObjectID id);
}
