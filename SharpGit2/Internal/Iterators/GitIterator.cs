using System.Diagnostics;

using SharpGit2.Managed.Config;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Internal;

/// <summary>
/// The kinds of iterator.
/// </summary>
internal enum GitIteratorType
{
    Empty = 0,
    Tree = 1,
    Index = 2,
    WorkDir = 3,
    FileSystem = 4
}

/// <summary>
/// What <see cref="GitIterator.AdvanceOver"/> found in the directory it skipped.
/// </summary>
internal enum GitIteratorStatus
{
    Normal = 0,
    Ignored = 1,
    Empty = 2,
    Filtered = 3
}

/// <summary>
/// The outcome of <see cref="GitIterator.AdvanceInto"/>, which, unlike the other moves, has more than "an entry" and
/// "the end".
/// </summary>
internal enum GitIteratorResult
{
    /// <summary>Moved; the entry is set.</summary>
    Entry,

    /// <summary>The iteration is over.</summary>
    Over,

    /// <summary>The current entry isn't a directory, so the iterator didn't move.</summary>
    NotADirectory,

    /// <summary>The directory couldn't be read (it disappeared, or isn't readable).</summary>
    NotFound
}

/// <summary>
/// Options for an iterator.
/// </summary>
internal struct GitIteratorOptions
{
    /// <summary>Only paths from this one on (a prefix).</summary>
    public string? Start;

    /// <summary>Only paths up to this one (a prefix).</summary>
    public string? End;

    /// <summary>Only these paths (literal); a path ending in <c>/</c> only matches a directory.</summary>
    public IReadOnlyList<string?>? PathList;

    public GitIteratorFlags Flags;

    /// <summary>The object id type, for filesystem iterators without a repository.</summary>
    public GitObjectIDType ObjectIdType;
}

/// <summary>
/// Walks the entries of a tree, an index, the working directory or any directory in index order, as index entries.
/// </summary>
/// <remarks>
/// The moves are <see cref="Advance"/> to the next entry, <see cref="AdvanceInto"/> into the current directory (when
/// not expanding them automatically), and <see cref="AdvanceOver"/> past it. They return <see langword="false"/> when
/// the iteration is over. For a plain walk, use <see cref="Enumerate"/>.
/// </remarks>
internal abstract class GitIterator
{
    private string? start;
    private string? end;
    private bool started;
    private bool ended;

    private readonly List<string> pathList = [];
    private bool pathListSorted;
    private int pathListWalkIndex;

    protected GitIterator(GitIteratorType type)
    {
        this.Type = type;
    }

    public GitIteratorType Type { get; }

    public GitRepository? Repository { get; private set; }

    public GitIndex? Index { get; protected set; }

    public GitIteratorFlags Flags { get; protected set; }

    /// <summary>The number of <c>stat</c> calls (for tests).</summary>
    public int StatCalls { get; protected set; }

    public bool IgnoreCase => (this.Flags & GitIteratorFlags.IgnoreCase) != 0;

    protected bool IncludeTrees => (this.Flags & GitIteratorFlags.IncludeTrees) != 0;

    protected bool AutoExpand => (this.Flags & GitIteratorFlags.DontAutoExpand) == 0;

    protected bool HasBeenAccessed => (this.Flags & GitIteratorFlags.FirstAccess) != 0;

    protected string? Start => this.start;

    protected string? End => this.end;

    protected int PathListCount => this.pathList.Count;

    /// <summary>
    /// Returns the current entry, moving to the first one on the first call.
    /// </summary>
    public abstract bool TryGetCurrent(out GitIndexEntry entry);

    /// <summary>
    /// Moves to the next entry.
    /// </summary>
    public abstract bool Advance(out GitIndexEntry entry);

    /// <summary>
    /// Moves into the current directory, to its first entry.
    /// </summary>
    public abstract GitIteratorResult AdvanceInto(out GitIndexEntry entry);

    /// <summary>
    /// Moves past the current directory, telling whether it was empty, only had ignored entries, or wasn't asked for.
    /// </summary>
    public abstract bool AdvanceOver(out GitIndexEntry entry, out GitIteratorStatus status);

    /// <summary>
    /// Moves back to before the first entry.
    /// </summary>
    public abstract void Reset();

    /// <summary>
    /// Resets the iteration to the paths between <paramref name="start"/> and <paramref name="end"/>.
    /// </summary>
    public void ResetRange(string? start, string? end)
    {
        this.InitRange(start, end);
        this.Reset();
    }

    /// <summary>
    /// Sets whether paths are compared ignoring case. Only allowed before the first access.
    /// </summary>
    public void SetIgnoreCase(bool ignoreCase)
    {
        Debug.Assert(!this.HasBeenAccessed);

        this.SetIgnoreCaseCore(ignoreCase);
    }

    /// <summary>
    /// The entries from the current one on.
    /// </summary>
    public IEnumerable<GitIndexEntry> Enumerate()
    {
        if (!this.TryGetCurrent(out var entry))
        {
            yield break;
        }

        yield return entry;

        while (this.Advance(out entry))
        {
            yield return entry;
        }
    }

    /// <summary>
    /// Walks several iterators side by side. Each step has an entry for each iterator that has the next path (and stage),
    /// and <see langword="null"/> for the others.
    /// </summary>
    public static IEnumerable<GitIndexEntry?[]> Walk(IReadOnlyList<GitIterator> iterators)
    {
        var next = new GitIndexEntry?[iterators.Count];

        for (int i = 0; i < iterators.Count; i++)
        {
            next[i] = iterators[i].TryGetCurrent(out var entry) ? entry : null;
        }

        while (true)
        {
            var current = new GitIndexEntry?[iterators.Count];
            GitIndexEntry? firstMatch = null;

            // For each iterator, take its next entry when it matches the smallest path found so far.
            for (int i = 0; i < iterators.Count; i++)
            {
                if (next[i] is not { } item)
                {
                    continue;
                }

                if (firstMatch is not { } first)
                {
                    firstMatch = item;
                    current[i] = item;
                    continue;
                }

                int diff = GitIndexEntryComparer.Compare(in item, in first, false);

                if (diff < 0)
                {
                    // This one sorts first: forget the others
                    Array.Clear(current, 0, i);

                    firstMatch = item;
                    current[i] = item;
                }
                else if (diff == 0)
                {
                    current[i] = item;
                }
            }

            if (firstMatch == null)
            {
                yield break;
            }

            yield return current;

            // Advance each iterator that took part
            for (int i = 0; i < iterators.Count; i++)
            {
                if (current[i] != null)
                {
                    next[i] = iterators[i].Advance(out var entry) ? entry : null;
                }
            }
        }
    }

    /// <summary>
    /// An iterator over nothing.
    /// </summary>
    public static GitIterator ForNothing(in GitIteratorOptions options) => new GitEmptyIterator(options.Flags);

    /// <summary>
    /// An iterator over the entries of <paramref name="tree"/>, or nothing.
    /// </summary>
    public static GitIterator ForTree(GitTree? tree, in GitIteratorOptions options)
    {
        return tree == null ? ForNothing(in options) : new GitTreeIterator(tree, in options);
    }

    /// <summary>
    /// A snapshot of the entries of <paramref name="index"/>, or nothing.
    /// </summary>
    public static GitIterator ForIndex(GitRepository? repository, GitIndex? index, in GitIteratorOptions options)
    {
        return index == null ? ForNothing(in options) : new GitIndexIterator(repository, index, in options);
    }

    /// <summary>
    /// The working directory, honoring the ignore rules and skipping <c>.git</c>. The index and tree tell which directories
    /// are submodules.
    /// </summary>
    public static GitIterator ForWorkDir(
        GitRepository repository,
        GitIndex? index,
        GitTree? tree,
        in GitIteratorOptions options,
        string? workDir = null)
    {
        ArgumentNullException.ThrowIfNull(repository);

        if (workDir == null)
        {
            workDir = repository.WorkingDirectory ?? throw new GitBareRepositoryException(
                "cannot scan working directory. This operation is not allowed against bare repositories.");
        }

        // Upgrade to a workdir iterator, adding the internal flags
        var workDirOptions = options;
        workDirOptions.Flags |= GitIteratorFlags.HonorIgnores | GitIteratorFlags.IgnoreDotGit;

        if (workDirOptions.ObjectIdType == default)
        {
            workDirOptions.ObjectIdType = repository.ObjectIdType;
        }

        return new GitFileSystemIterator(GitIteratorType.WorkDir, repository, workDir, index, tree, in workDirOptions);
    }

    /// <summary>
    /// Any directory, without ignore rules.
    /// </summary>
    public static GitIterator ForFileSystem(string root, in GitIteratorOptions options)
    {
        ArgumentNullException.ThrowIfNull(root);

        return new GitFileSystemIterator(GitIteratorType.FileSystem, null, root, null, null, in options);
    }

    /// <summary>
    /// Sets up the state that all iterators share.
    /// </summary>
    protected void InitCommon(GitRepository? repository, GitIndex? index, in GitIteratorOptions options)
    {
        this.Repository = repository;
        this.Index = index;
        this.Flags = options.Flags;

        bool ignoreCase;

        if ((this.Flags & GitIteratorFlags.IgnoreCase) != 0)
        {
            ignoreCase = true;
        }
        else if ((this.Flags & GitIteratorFlags.DontIgnoreCase) != 0)
        {
            ignoreCase = false;
        }
        else if (repository != null)
        {
            // The case setting of the repository's index
            ignoreCase = repository.GetIndexIfAvailable()?.IgnoreCase ?? false;

            this.Flags |= ignoreCase ? GitIteratorFlags.IgnoreCase : GitIteratorFlags.DontIgnoreCase;
        }
        else
        {
            ignoreCase = false;
        }

        // Look up precompose, and set the flag if appropriate
        if (repository != null
            && (this.Flags & (GitIteratorFlags.PrecomposeUnicode | GitIteratorFlags.DontPrecomposeUnicode)) == 0
            && repository.ConfigMapLookup(GitConfigMapItem.Precompose) != 0)
        {
            this.Flags |= GitIteratorFlags.PrecomposeUnicode;
        }

        if ((this.Flags & GitIteratorFlags.DontAutoExpand) != 0)
        {
            this.Flags |= GitIteratorFlags.IncludeTrees;
        }

        this.InitRange(options.Start, options.End);

        this.pathList.Clear();

        if (options.PathList != null)
        {
            foreach (string? path in options.PathList)
            {
                if (path != null)
                {
                    this.pathList.Add(path);
                }
            }
        }

        this.SetIgnoreCaseCore(ignoreCase);
    }

    private void SetIgnoreCaseCore(bool ignoreCase)
    {
        if (ignoreCase)
        {
            this.Flags |= GitIteratorFlags.IgnoreCase;
        }
        else
        {
            this.Flags &= ~GitIteratorFlags.IgnoreCase;
        }

        this.pathListSorted = false;
    }

    // Sets the range of paths to iterate.
    private void InitRange(string? start, string? end)
    {
        this.start = string.IsNullOrEmpty(start) ? null : start;
        this.end = string.IsNullOrEmpty(end) ? null : end;

        this.started = this.start == null;
        this.ended = false;
    }

    /// <summary>
    /// Clears the state that all iterators share.
    /// </summary>
    protected void ClearCommon()
    {
        this.started = false;
        this.ended = false;
        this.StatCalls = 0;
        this.pathListWalkIndex = 0;
        this.Flags &= ~GitIteratorFlags.FirstAccess;
    }

    /// <summary>
    /// Compares two paths, ignoring ASCII case when the iterator's case setting says so.
    /// </summary>
    protected int StrCompare(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        return Math.Sign(GitIndexPath.Compare(a, b, this.IgnoreCase));
    }

    /// <summary>
    /// Compares at most <paramref name="length"/> characters, ignoring ASCII case when the iterator's case setting says so.
    /// </summary>
    protected int StrNCompare(ReadOnlySpan<char> a, ReadOnlySpan<char> b, int length)
    {
        return StrNCompare(a, b, length, this.IgnoreCase);
    }

    protected static int StrNCompare(ReadOnlySpan<char> a, ReadOnlySpan<char> b, int length, bool ignoreCase)
    {
        return Math.Sign(GitIndexPath.Compare(a[..Math.Min(length, a.Length)], b[..Math.Min(length, b.Length)], ignoreCase));
    }

    /// <summary>
    /// 0 when <paramref name="text"/> starts with <paramref name="prefix"/>.
    /// </summary>
    protected int PrefixCompare(ReadOnlySpan<char> text, ReadOnlySpan<char> prefix)
    {
        return this.StrNCompare(text, prefix, prefix.Length);
    }

    /// <summary>
    /// Whether iteration has reached <paramref name="path"/>, given the start of the range.
    /// </summary>
    protected bool HasStarted(string path, bool isSubmodule)
    {
        if (this.start == null || this.started)
        {
            return true;
        }

        // The starting path is generally a prefix: started once prefixed by it
        this.started = this.PrefixCompare(path, this.start) >= 0;

        if (this.started)
        {
            return true;
        }

        // A submodule matches a start with a trailing '/', for legacy reasons ("submod" and "submod/")
        if (isSubmodule && path.Length == this.start.Length - 1 && this.start[^1] == '/')
        {
            return true;
        }

        // A directory that the start is beneath is walked into, even though it hasn't started yet
        return path.Length > 0 && path[^1] == '/' && this.StrNCompare(path, this.start, path.Length) == 0;
    }

    /// <summary>
    /// Whether <paramref name="path"/> is past the end of the range.
    /// </summary>
    protected bool HasEnded(string path)
    {
        if (this.end == null)
        {
            return false;
        }

        if (this.ended)
        {
            return true;
        }

        this.ended = this.PrefixCompare(path, this.end) > 0;
        return this.ended;
    }

    private void SortPathList()
    {
        if (!this.pathListSorted)
        {
            bool ignoreCase = this.IgnoreCase;
            this.pathList.Sort((a, b) => GitIndexPath.Compare(a, b, ignoreCase));
            this.pathListSorted = true;
        }
    }

    /// <summary>
    /// Walks the sorted path list along with the (sorted) entries of an index or tree iterator.
    /// </summary>
    protected bool PathListNextIs(string path)
    {
        if (this.pathList.Count == 0)
        {
            return true;
        }

        this.SortPathList();

        // For comparison, drop the trailing slash of a directory
        var current = path.AsSpan();

        if (current.Length > 0 && current[^1] == '/')
        {
            current = current[..^1];
        }

        for (int i = this.pathListWalkIndex; i < this.pathList.Count; i++)
        {
            string p = this.pathList[i];
            var item = p.AsSpan();

            if (item.Length > 0 && item[^1] == '/')
            {
                item = item[..^1];
            }

            int length = Math.Min(current.Length, item.Length);

            // Is the path list entry a prefix of this path?
            int cmp = this.StrNCompare(item, current, length);

            if (cmp == 0)
            {
                char pathNext = length < path.Length ? path[length] : '\0';
                char itemNext = length < p.Length ? p[length] : '\0';

                // An entry without a trailing '/' matches a file or a directory ("foo" matches "foo", "foo/" and
                // "foo/something")
                if (itemNext == '\0' && pathNext is '\0' or '/')
                {
                    return true;
                }

                // An entry with a trailing '/' only matches directories ("foo/" matches "foo/" and "foo/something")
                if (itemNext == '/' && pathNext == '/')
                {
                    return true;
                }
            }
            else if (cmp < 0)
            {
                // This entry sorts before the path, try the next
                this.pathListWalkIndex++;
                continue;
            }
            else
            {
                // This entry sorts after the path, no match
                break;
            }
        }

        return false;
    }

    /// <summary>
    /// How a path relates to the path list.
    /// </summary>
    protected enum PathListMatch
    {
        None = 0,
        IsFile = 1,
        IsDirectory = 2,
        IsParent = 3,
        Full = 4
    }

    /// <summary>
    /// How a path of the filesystem (not stat'ed yet) relates to the path list.
    /// </summary>
    protected PathListMatch PathListSearch(string path)
    {
        if (this.pathList.Count == 0)
        {
            return PathListMatch.Full;
        }

        this.SortPathList();

        // The position of the path in the sorted path list, or where it would be.
        int low = 0, high = this.pathList.Count;

        while (low < high)
        {
            int mid = (int)((uint)(low + high) >> 1);
            int cmp = this.StrCompare(this.pathList[mid], path);

            if (cmp < 0)
            {
                low = mid + 1;
            }
            else
            {
                high = mid;
            }
        }

        // Found: since the list only matches directories with a trailing '/', the path itself tells
        if (low < this.pathList.Count && this.StrCompare(this.pathList[low], path) == 0)
        {
            return path.Length > 0 && path[^1] == '/' ? PathListMatch.IsDirectory : PathListMatch.IsFile;
        }

        // The path may be a directory (it isn't stat'ed yet): look for it with a '/' after it
        for (int i = low; i < this.pathList.Count; i++)
        {
            string p = this.pathList[i];

            if (this.PrefixCompare(p, path) != 0)
            {
                break;
            }

            // An exact match would have been found by the search above
            Debug.Assert(p.Length > path.Length);

            // A literal directory entry ("foo/") or a file beneath it
            if (p[path.Length] == '/')
            {
                return p.Length == path.Length + 1 ? PathListMatch.IsDirectory : PathListMatch.IsParent;
            }

            if (p[path.Length] > '/')
            {
                break;
            }
        }

        return PathListMatch.None;
    }
}

/// <summary>
/// The empty iterator.
/// </summary>
internal sealed class GitEmptyIterator : GitIterator
{
    public GitEmptyIterator(GitIteratorFlags flags)
        : base(GitIteratorType.Empty)
    {
        this.Flags = flags;
    }

    public override bool TryGetCurrent(out GitIndexEntry entry)
    {
        entry = default;
        return false;
    }

    public override bool Advance(out GitIndexEntry entry)
    {
        entry = default;
        return false;
    }

    public override GitIteratorResult AdvanceInto(out GitIndexEntry entry)
    {
        entry = default;
        return GitIteratorResult.Over;
    }

    public override bool AdvanceOver(out GitIndexEntry entry, out GitIteratorStatus status)
    {
        entry = default;
        status = GitIteratorStatus.Empty;
        return false;
    }

    public override void Reset()
    {
    }
}
