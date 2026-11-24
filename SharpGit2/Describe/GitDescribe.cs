using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

using SharpGit2.Managed.CommitGraph;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Status;

namespace SharpGit2.Managed.Describe;

/// <summary>Which references can describe a commit.</summary>
public enum GitDescribeStrategy
{
    /// <summary>Annotated tags only (like <c>git describe</c>).</summary>
    Default,

    /// <summary>Any tag, lightweight ones too (like <c>git describe --tags</c>).</summary>
    Tags,

    /// <summary>Any reference (like <c>git describe --all</c>).</summary>
    All
}

/// <summary>Options for describing a commit.</summary>
public sealed class GitDescribeOptions
{
    /// <summary>
    /// How many candidate tags to consider (at most 27, like git); 0 only describes an exact match.
    /// </summary>
    public int MaxCandidatesTags { get; set; } = GitDescribe.DefaultMaxCandidatesTags;

    /// <summary>Which references can describe a commit.</summary>
    public GitDescribeStrategy Strategy { get; set; }

    /// <summary>
    /// Only use the tags whose name (without "refs/tags/") matches this glob; with <see cref="GitDescribeStrategy.All"/>,
    /// branches and remote-tracking branches (without "refs/heads/" or "refs/remotes/") can match too, like git.
    /// </summary>
    public string? Pattern { get; set; }

    /// <summary>Only follow the first parents when computing the distance to a tag.</summary>
    public bool OnlyFollowFirstParent { get; set; }

    /// <summary>Show the commit's (abbreviated) id when no tag or reference can describe it, instead of failing.</summary>
    public bool ShowCommitOidAsFallback { get; set; }

    internal GitDescribeOptions Copy() => (GitDescribeOptions)this.MemberwiseClone();
}

/// <summary>How to format a description.</summary>
public sealed class GitDescribeFormatOptions
{
    /// <summary>The (minimum) length of the abbreviated commit id; 0 shows only the tag.</summary>
    public int AbbreviatedSize { get; set; } = GitDescribe.DefaultAbbreviatedSize;

    /// <summary>Use the long format ("tag-0-gid") even for an exact match.</summary>
    public bool AlwaysUseLongFormat { get; set; }

    /// <summary>Appended when the working directory is dirty (see <see cref="GitRepository.DescribeWorkDir"/>).</summary>
    public string? DirtySuffix { get; set; }
}

/// <summary>
/// The result of describing a commit, to format with <see cref="Format"/>.
/// </summary>
public sealed class GitDescribeResult
{
    internal GitDescribeResult(GitRepository repository) => this.Repository = repository;

    internal GitRepository Repository { get; }

    internal GitDescribe.CommitName? Name;
    internal bool All;
    internal GitDescribe.PossibleTag? Tag;
    internal GitObjectID CommitIdField;

    /// <summary>Whether a tag or reference points at the commit itself.</summary>
    public bool IsExactMatch { get; internal set; }

    /// <summary>Whether nothing could describe the commit, so it's described by its id.</summary>
    public bool IsFallbackToId { get; internal set; }

    /// <summary>Whether the working directory had changes (only from <see cref="GitRepository.DescribeWorkDir"/>).</summary>
    public bool IsDirty { get; internal set; }

    /// <summary>The described commit.</summary>
    public GitObjectID CommitId => this.CommitIdField;

    /// <summary>
    /// The description, like "v1.0-3-gabc1234".
    /// </summary>
    /// <exception cref="GitDescribeException">
    /// <see cref="GitDescribeFormatOptions.AlwaysUseLongFormat"/> with a zero
    /// <see cref="GitDescribeFormatOptions.AbbreviatedSize"/>.
    /// </exception>
    public string Format(GitDescribeFormatOptions? options = null) => GitDescribe.Format(this, options ?? new GitDescribeFormatOptions());

    /// <summary>Formats the description with the default options (see <see cref="Format"/>).</summary>
    public override string ToString() => this.Format();
}

/// <summary>
/// Describes a commit the way <c>git describe</c> does. The candidate search gives up once it has the most
/// candidates (or every name is one), and stops early only once the best candidates cover the last path. Up to 27
/// candidates are considered, <c>tags/</c> is shown before annotated tags with --all, a misnamed tag gets the
/// suffix, and --all patterns match branches too.
/// </summary>
internal static class GitDescribe
{
    internal const int DefaultMaxCandidatesTags = 10;

    // At most 27 candidates: the candidates' flags take bits 1 to 27, and the Seen flag bit 0
    internal const int MaxTags = 27;
    internal const int DefaultAbbreviatedSize = 7;

    private const uint Seen = 1u << 0;

    /// <summary>A reference that can name a commit.</summary>
    internal sealed class CommitName
    {
        public GitTag? Tag;

        /// <summary>annotated tag = 2, tag = 1, head = 0</summary>
        public int Prio;

        public bool NameChecked;

        /// <summary>The annotated tag's embedded name isn't its reference's name (git's <c>misnamed</c>).</summary>
        public bool Misnamed;

        /// <summary>The reference's target (the tag object of an annotated tag).</summary>
        public GitObjectID Sha1;

        public string Path = "";

        /// <summary>The commit (or other object) the reference peels to.</summary>
        public GitObjectID Peeled;

        public CommitName Clone() => (CommitName)this.MemberwiseClone();
    }

    /// <summary>A candidate tag and its distance.</summary>
    internal sealed class PossibleTag
    {
        public CommitName Name = null!;
        public int Depth;
        public int FoundOrder;
        public uint FlagWithin;
    }

    private static uint GetFlags(GitCommitListNode node) => (uint)node.Flags;

    private static void SetFlags(GitCommitListNode node, uint flags) => node.Flags = (GitCommitListNode.FlagsEnum)flags;

    // Whether a new name of the given priority replaces the existing one
    private static bool ReplaceName(out GitTag? tag, GitRepository repo, CommitName? e, int prio, in GitObjectID sha1)
    {
        tag = null;

        if (e == null || e.Prio < prio)
        {
            return true;
        }

        if (e.Prio == 2 && prio == 2)
        {
            // Several annotated tags can point to the same commit; keep the one chosen by tagger date
            if (e.Tag == null)
            {
                if (!TryLookupTag(repo, in e.Sha1, out var existing))
                {
                    return true;
                }

                e.Tag = existing;
            }

            if (!TryLookupTag(repo, in sha1, out var t))
            {
                return false;
            }

            tag = t;

            long eTime = e.Tag.Tagger?.When.ToUnixTimeSeconds() ?? 0;
            long tTime = t.Tagger?.When.ToUnixTimeSeconds() ?? 0;

            if (eTime < tTime)
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryLookupTag(GitRepository repo, in GitObjectID id, [NotNullWhen(true)] out GitTag? tag)
    {
        try
        {
            tag = repo.Objects.LookupTag(in id);
            return true;
        }
        catch (GitException)
        {
            tag = null;
            return false;
        }
    }

    private static void AddToKnownNames(GitRepository repo, Dictionary<GitObjectID, CommitName> names, string path, in GitObjectID peeled, int prio, in GitObjectID sha1)
    {
        names.TryGetValue(peeled, out var e);

        if (!ReplaceName(out var tag, repo, e, prio, in sha1))
        {
            return;
        }

        bool found = e != null;
        e ??= new CommitName();

        e.Tag = tag;
        e.Prio = prio;
        e.NameChecked = false;
        e.Misnamed = false;
        e.Sha1 = sha1;
        e.Path = path;
        e.Peeled = peeled;

        if (!found)
        {
            names.Add(peeled, e);
        }
    }

    // The references that can describe commits
    private static void GetName(string referenceName, GitDescribeOptions options, GitRepository repo, Dictionary<GitObjectID, CommitName> names)
    {
        const string TagsDir = "refs/tags/";
        const string HeadsDir = "refs/heads/";
        const string RemotesDir = "refs/remotes/";
        const string RefsDir = "refs/";

        bool all = options.Strategy == GitDescribeStrategy.All;
        ReadOnlySpan<char> pathToMatch = default;
        bool isTag = false;

        if (referenceName.StartsWith(TagsDir, StringComparison.Ordinal))
        {
            isTag = true;
            pathToMatch = referenceName.AsSpan(TagsDir.Length);
        }
        else if (all)
        {
            // With --all, a branch is only accepted when there is a pattern to match it against.
            if (options.Pattern != null)
            {
                if (referenceName.StartsWith(HeadsDir, StringComparison.Ordinal))
                {
                    pathToMatch = referenceName.AsSpan(HeadsDir.Length);
                }
                else if (referenceName.StartsWith(RemotesDir, StringComparison.Ordinal))
                {
                    pathToMatch = referenceName.AsSpan(RemotesDir.Length);
                }
                else
                {
                    return;
                }
            }
        }
        else
        {
            // Reject anything outside refs/tags/ unless --all
            return;
        }

        // If we're given a pattern, accept only references which match it
        if (options.Pattern != null && WildMatch.Match(options.Pattern, pathToMatch, 0) != WildMatch.Result.Match)
        {
            return;
        }

        // Is it annotated?
        var reference = repo.References.Lookup(referenceName).Resolve();
        var sha1 = reference.DirectTarget;
        var peeled = reference.Peel(GitObjectType.Any).Oid;
        bool isAnnotated = !sha1.Equals(peeled);

        // By default only annotated tags are used, but with --tags lightweight ones too (and even without --tags they
        // are remembered, for the error message); --all allows any refs
        int prio = isAnnotated ? 2 : isTag ? 1 : 0;

        AddToKnownNames(repo, names, all ? referenceName[RefsDir.Length..] : referenceName[TagsDir.Length..], in peeled, prio, in sha1);
    }

    private static int ComparePossibleTags(PossibleTag a, PossibleTag b) =>
        a.Depth != b.Depth ? a.Depth.CompareTo(b.Depth) : a.FoundOrder.CompareTo(b.FoundOrder);

    // Walk on until every queued commit is within the best tag, counting the commits that aren't.
    private static long FinishDepthComputation(GitPriorityQueue<GitCommitListNode> queue, GitRevWalk walk, PossibleTag best)
    {
        long seenCommits = 0;
        var unflagged = new HashSet<GitCommitListNode>(ReferenceEqualityComparer.Instance);

        for (int i = 0; i < queue.Count; i++)
        {
            if ((GetFlags(queue[i]) & best.FlagWithin) == 0)
            {
                unflagged.Add(queue[i]);
            }
        }

        while (queue.Count > 0)
        {
            var c = queue.Pop()!;
            seenCommits++;

            if ((GetFlags(c) & best.FlagWithin) != 0)
            {
                if (unflagged.Count == 0)
                {
                    break;
                }
            }
            else
            {
                unflagged.Remove(c);
                best.Depth++;
            }

            foreach (var p in c.Parents ?? [])
            {
                GitCommitList.Parse(walk, p);

                bool seen = (GetFlags(p) & Seen) != 0;

                if (!seen)
                {
                    queue.Insert(p);
                }

                bool flagBefore = (GetFlags(p) & best.FlagWithin) != 0;
                SetFlags(p, GetFlags(p) | GetFlags(c));
                bool flagAfter = (GetFlags(p) & best.FlagWithin) != 0;

                if (!seen && !flagAfter)
                {
                    unflagged.Add(p);
                }

                if (seen && !flagBefore && flagAfter)
                {
                    unflagged.Remove(p);
                }
            }
        }

        return seenCommits;
    }

    private static GitDescribeNotFoundException NotFound(in GitObjectID id, string format) =>
        new(string.Format(CultureInfo.InvariantCulture, format, id.ToString()));

    // describe
    private static void Describe(GitDescribeOptions options, GitRepository repo, Dictionary<GitObjectID, CommitName> names, GitDescribeResult result, GitCommit commit)
    {
        bool all = options.Strategy == GitDescribeStrategy.All;
        bool tags = options.Strategy == GitDescribeStrategy.Tags;

        result.CommitIdField = commit.Oid;

        if (names.TryGetValue(commit.Oid, out var n) && (tags || all || n.Prio == 2))
        {
            // Exact match to an existing ref
            result.IsExactMatch = true;
            result.Name = n.Clone();
            return;
        }

        if (options.MaxCandidatesTags == 0)
        {
            throw NotFound(commit.Oid, "cannot describe - no tag exactly matches '{0}'");
        }

        var list = new GitPriorityQueue<GitCommitListNode>(GitCommitListNode.TimeCompare);
        var allMatches = new List<PossibleTag>(options.MaxCandidatesTags);
        int matchCount = 0, annotatedCount = 0, unannotatedCount = 0;
        long seenCommits = 0;
        GitCommitListNode? gaveUpOn = null;

        var walk = new GitRevWalk(repo);
        var cmit = walk.CommitLookup(commit.Oid);
        GitCommitList.Parse(walk, cmit);

        SetFlags(cmit, Seen);
        list.Insert(cmit);

        while (list.Count > 0)
        {
            var c = list.Pop()!;
            seenCommits++;

            // Like git: give up as soon as there are enough candidates, or every name is one
            if (matchCount == options.MaxCandidatesTags || matchCount == names.Count)
            {
                gaveUpOn = c;
                break;
            }

            if (names.TryGetValue(c.Oid, out n))
            {
                if (!tags && !all && n.Prio < 2)
                {
                    unannotatedCount++;
                }
                else if (matchCount < options.MaxCandidatesTags)
                {
                    matchCount++;

                    var t = new PossibleTag
                    {
                        Name = n,
                        Depth = (int)(seenCommits - 1),
                        FlagWithin = 1u << matchCount,
                        FoundOrder = matchCount
                    };

                    allMatches.Add(t);
                    SetFlags(c, GetFlags(c) | t.FlagWithin);

                    if (n.Prio == 2)
                    {
                        annotatedCount++;
                    }
                }
            }

            foreach (var t in allMatches)
            {
                if ((GetFlags(c) & t.FlagWithin) == 0)
                {
                    t.Depth++;
                }
            }

            // Stop if the last remaining path is already covered by the best candidate(s)
            if (annotatedCount > 0 && list.Count == 0)
            {
                int bestDepth = int.MaxValue;
                uint bestWithin = 0;

                foreach (var t in allMatches)
                {
                    if (t.Depth < bestDepth)
                    {
                        bestDepth = t.Depth;
                        bestWithin = t.FlagWithin;
                    }
                    else if (t.Depth == bestDepth)
                    {
                        bestWithin |= t.FlagWithin;
                    }
                }

                if ((GetFlags(c) & bestWithin) == bestWithin)
                {
                    break;
                }
            }

            foreach (var p in c.Parents ?? [])
            {
                GitCommitList.Parse(walk, p);

                if ((GetFlags(p) & Seen) == 0)
                {
                    list.Insert(p);
                }

                SetFlags(p, GetFlags(p) | GetFlags(c));

                if (options.OnlyFollowFirstParent)
                {
                    break;
                }
            }
        }

        if (matchCount == 0)
        {
            if (options.ShowCommitOidAsFallback)
            {
                result.IsFallbackToId = true;
                result.CommitIdField = cmit.Oid;
                return;
            }

            throw unannotatedCount > 0
                ? NotFound(commit.Oid, "cannot describe - no annotated tags can describe '{0}'; however, there were unannotated tags.")
                : NotFound(commit.Oid, "cannot describe - no tags can describe '{0}'.");
        }

        // The best candidate is the closest, then the first found
        var best = allMatches.Order(Comparer<PossibleTag>.Create(ComparePossibleTags)).First();

        if (gaveUpOn != null)
        {
            list.Insert(gaveUpOn);
        }

        FinishDepthComputation(list, walk, best);

        result.Tag = new PossibleTag { Name = best.Name.Clone(), Depth = best.Depth, FoundOrder = best.FoundOrder, FlagWithin = best.FlagWithin };
        result.CommitIdField = cmit.Oid;
    }

    /// <summary>Describes a commit.</summary>
    internal static GitDescribeResult DescribeCommit(GitObject committish, GitDescribeOptions? options)
    {
        ArgumentNullException.ThrowIfNull(committish);

        var repo = committish.Repository;
        // The candidates are capped at MaxTags, which is git's limit.
        var normalized = options?.Copy() ?? new GitDescribeOptions();
        ArgumentOutOfRangeException.ThrowIfNegative(normalized.MaxCandidatesTags);

        if (normalized.MaxCandidatesTags > MaxTags)
        {
            normalized.MaxCandidatesTags = MaxTags;
        }

        var result = new GitDescribeResult(repo) { All = normalized.Strategy == GitDescribeStrategy.All };

        var commit = (GitCommit)committish.Peel(GitObjectType.Commit);

        var names = new Dictionary<GitObjectID, CommitName>();

        foreach (string referenceName in repo.References.EnumerateReferenceNames())
        {
            GetName(referenceName, normalized, repo, names);
        }

        if (names.Count == 0 && !normalized.ShowCommitOidAsFallback)
        {
            throw new GitDescribeException("cannot describe - no reference found, cannot describe anything.");
        }

        Describe(normalized, repo, names, result, commit);

        return result;
    }

    /// <summary>Describes HEAD, and marks the result dirty when the working directory has changes.</summary>
    internal static GitDescribeResult DescribeWorkDir(GitRepository repo, GitDescribeOptions? options)
    {
        var currentId = repo.References.NameToId("HEAD");
        var commit = repo.Objects.Lookup(in currentId, GitObjectType.Commit);

        // Describe HEAD first; the result is then marked dirty if the working directory has changes.
        var result = DescribeCommit(commit, options);

        if (repo.GetStatus(new GitStatusOptions()).Count > 0)
        {
            result.IsDirty = true;
        }

        return result;
    }

    // With --all, an annotated tag shows as "tags/<name>". A tag whose embedded name isn't its reference's name is
    // misnamed: git warns, and shows the suffix.
    private static void DisplayName(StringBuilder output, GitRepository repo, CommitName n, bool all)
    {
        if (n.Prio == 2 && n.Tag == null)
        {
            if (!TryLookupTag(repo, in n.Sha1, out n.Tag))
            {
                throw new GitException($"annotated tag '{n.Path}' not available");
            }
        }

        if (n.Tag != null && !n.NameChecked)
        {
            if (string.IsNullOrEmpty(n.Tag.Name))
            {
                throw new GitException($"annotated tag '{n.Path}' has no embedded name");
            }

            var path = all ? n.Path.AsSpan(Math.Min(5, n.Path.Length)) : n.Path.AsSpan();
            n.Misnamed = !path.SequenceEqual(n.Tag.Name);
            n.NameChecked = true;
        }

        if (n.Tag != null)
        {
            if (all)
            {
                output.Append("tags/");
            }

            output.Append(n.Tag.Name);
        }
        else
        {
            output.Append(n.Path);
        }
    }

    // The shortest unique prefix of at least the given size
    private static int FindUniqueAbbrevSize(GitRepository repo, in GitObjectID id, int abbreviatedSize)
    {
        int hexSize = repo.ObjectIdType.HexSize;

        // With no size, the whole id is used (a misnamed tag's suffix is not abbreviated).
        if (abbreviatedSize == 0)
        {
            return hexSize;
        }

        for (int size = abbreviatedSize; size < hexSize; size++)
        {
            switch (repo.ObjectDatabase.ExistsPrefix(in id, (ushort)size))
            {
                case GitOdbPrefixResult.Found:
                    return size;
                case GitOdbPrefixResult.Ambiguous:
                    // Try again with a larger size
                    continue;
                default:
                    throw new GitObjectNotFoundException($"the object {id} doesn't exist");
            }
        }

        // Without a shorter unique prefix, the whole id is needed.
        return hexSize;
    }

    private static void ShowSuffix(StringBuilder output, int depth, GitRepository repo, in GitObjectID id, int abbreviatedSize)
    {
        int size = FindUniqueAbbrevSize(repo, in id, abbreviatedSize);

        output.Append('-').Append(depth).Append("-g").Append(id.ToString().AsSpan(0, size));
    }

    internal static string Format(GitDescribeResult result, GitDescribeFormatOptions options)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(options.AbbreviatedSize);

        if (options.AlwaysUseLongFormat && options.AbbreviatedSize == 0)
        {
            throw new GitDescribeException("cannot describe - 'always_use_long_format' is incompatible with a zero 'abbreviated_size'");
        }

        var output = new StringBuilder();
        var repo = result.Repository;

        // An exact match takes the simpler path.
        if (result.IsExactMatch)
        {
            var name = result.Name!;
            DisplayName(output, repo, name, result.All);

            if (name.Misnamed || options.AlwaysUseLongFormat)
            {
                var id = name.Tag != null ? name.Tag.TargetId : result.CommitIdField;
                ShowSuffix(output, 0, repo, in id, options.AbbreviatedSize);
            }
        }
        else if (result.IsFallbackToId)
        {
            // Without any tags, the commit's id is used.
            int size = FindUniqueAbbrevSize(repo, in result.CommitIdField, options.AbbreviatedSize);
            output.Append(result.CommitIdField.ToString().AsSpan(0, size));
        }
        else
        {
            // Otherwise, a matching tag is shown.
            DisplayName(output, repo, result.Tag!.Name, result.All);

            if (result.Tag.Name.Misnamed || options.AbbreviatedSize > 0)
            {
                ShowSuffix(output, result.Tag.Depth, repo, in result.CommitIdField, options.AbbreviatedSize);
            }
        }

        if (result.IsDirty && options.DirtySuffix != null)
        {
            output.Append(options.DirtySuffix);
        }

        return output.ToString();
    }
}
