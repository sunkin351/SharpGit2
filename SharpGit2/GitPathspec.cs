using System.Text;

using JetBrains.Annotations;

using SharpGit2.Managed.Attributes;
using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed;

/// <summary>
/// Options for matching paths against a <see cref="GitPathspec"/>.
/// </summary>
[Flags, PublicAPI]
public enum GitPathspecFlags : uint
{
    /// <summary>Match with globs, with the case sensitivity of the repository.</summary>
    Default = 0,

    /// <summary>Match case-insensitively (ASCII only, like git).</summary>
    IgnoreCase = 1 << 0,

    /// <summary>Match case-sensitively, even where the repository ignores case.</summary>
    UseCase = 1 << 1,

    /// <summary>Treat the patterns as literal paths, without wildcards.</summary>
    NoGlob = 1 << 2,

    /// <summary>Fail when no path matches (for the match lists).</summary>
    NoMatchError = 1 << 3,

    /// <summary>Record the patterns that matched nothing (for the match lists).</summary>
    FindFailures = 1 << 4,

    /// <summary>Only record the failures (for the match lists).</summary>
    FailuresOnly = 1 << 5
}

/// <summary>
/// A list of path patterns, like the paths given to <c>git add</c>.
/// </summary>
/// <remarks>
/// A pattern matches a path exactly, as a glob (where <c>*</c> also matches <c>/</c>), or as a directory prefix
/// (<c>dir</c> matches <c>dir/file</c>). A pattern starting with <c>!</c> excludes the paths it matches. An empty list
/// matches every path. Git's pathspec magic (<c>:(icase)</c> and so on) isn't supported.
/// </remarks>
[PublicAPI]
public sealed class GitPathspec
{
    private readonly GitAttributeFNMatch[] patterns;

    /// <summary>
    /// Creates a pathspec from a list of patterns.
    /// </summary>
    public GitPathspec(params IEnumerable<string>? paths)
    {
        var list = paths?.ToArray() ?? [];

        this.Prefix = GetPrefix(list);
        this.patterns = Compile(list);
    }

    /// <summary>
    /// The common leading part of the patterns without wildcards, or
    /// <see langword="null"/> if there is none. Only paths starting with it can match.
    /// </summary>
    public string? Prefix { get; }

    /// <summary>Whether the pathspec has no patterns, so it matches every path.</summary>
    public bool IsEmpty => this.patterns.Length == 0;

    internal ReadOnlySpan<GitAttributeFNMatch> Patterns => this.patterns;

    /// <summary>
    /// Whether <paramref name="path"/> matches.
    /// </summary>
    public bool MatchesPath(string path, GitPathspecFlags flags = GitPathspecFlags.Default)
    {
        ArgumentNullException.ThrowIfNull(path);

        return this.Match(
            path,
            (flags & GitPathspecFlags.NoGlob) != 0,
            (flags & GitPathspecFlags.IgnoreCase) != 0,
            out _,
            out _);
    }

    /// <summary>
    /// Matches a path against the patterns, reporting the pattern that decided.
    /// </summary>
    /// <param name="matchedPattern">The pattern that decided, or <see langword="null"/>.</param>
    /// <param name="matchedAt">The position of that pattern, or -1.</param>
    /// <param name="path">The path to match.</param>
    /// <param name="disableFnmatch">Whether the patterns are literal paths rather than globs.</param>
    /// <param name="caseFold">Whether to match without case.</param>
    internal bool Match(string path, bool disableFnmatch, bool caseFold, out string? matchedPattern, out int matchedAt)
    {
        matchedPattern = null;
        matchedAt = -1;

        if (this.patterns.Length == 0)
        {
            return true;
        }

        int result = this.MatchAt(path, disableFnmatch, caseFold, out int position);

        if (result >= 0)
        {
            matchedPattern = this.patterns[position].Pattern;
            matchedAt = position;
        }

        return result > 0;
    }

    /// <summary>
    /// The first pattern that decides about <paramref name="path"/>.
    /// </summary>
    /// <returns>1 for a match, 0 for a match of a negative pattern, -1 when no pattern decides.</returns>
    private int MatchAt(string? path, bool disableFnmatch, bool caseFold, out int position) =>
        this.MatchAt(path, null, disableFnmatch, caseFold, out position);

    private int MatchAt(string? path, string? otherPath, bool disableFnmatch, bool caseFold, out int position)
    {
        for (position = 0; position < this.patterns.Length; position++)
        {
            int result;

            if (path != null && (result = MatchOne(in this.patterns[position], disableFnmatch, caseFold, path)) >= 0)
            {
                return result;
            }

            if (otherPath != null && (result = MatchOne(in this.patterns[position], disableFnmatch, caseFold, otherPath)) >= 0)
            {
                return result;
            }
        }

        return -1;
    }

    /// <summary>
    /// The files of the working directory that match. Ignored files are
    /// only listed when they're in the index.
    /// </summary>
    /// <exception cref="GitInvalidPathspecException">
    /// <see cref="GitPathspecFlags.NoMatchError"/> is set and nothing matched.
    /// </exception>
    public GitPathspecMatchList MatchWorkDir(GitRepository repository, GitPathspecFlags flags = GitPathspecFlags.Default)
    {
        ArgumentNullException.ThrowIfNull(repository);

        var options = new GitIteratorOptions { Flags = IteratorFlags(flags) };

        return this.MatchFromIterator(GitIterator.ForWorkDir(repository, null, null, in options), flags);
    }

    /// <summary>
    /// The entries of <paramref name="index"/> that match.
    /// </summary>
    /// <inheritdoc cref="MatchWorkDir" path="/exception"/>
    public GitPathspecMatchList MatchIndex(GitIndex index, GitPathspecFlags flags = GitPathspecFlags.Default)
    {
        ArgumentNullException.ThrowIfNull(index);

        var options = new GitIteratorOptions { Flags = IteratorFlags(flags) };

        return this.MatchFromIterator(GitIterator.ForIndex(index.Repository, index, in options), flags);
    }

    /// <summary>
    /// The files of <paramref name="tree"/> (and its subtrees) that match.
    /// </summary>
    /// <inheritdoc cref="MatchWorkDir" path="/exception"/>
    public GitPathspecMatchList MatchTree(GitTree tree, GitPathspecFlags flags = GitPathspecFlags.Default)
    {
        ArgumentNullException.ThrowIfNull(tree);

        var options = new GitIteratorOptions { Flags = IteratorFlags(flags) };

        return this.MatchFromIterator(GitIterator.ForTree(tree, in options), flags);
    }

    /// <summary>
    /// The deltas of <paramref name="diff"/> whose old or new path matches.
    /// The matches are in <see cref="GitPathspecMatchList.DiffEntries"/>.
    /// </summary>
    /// <exception cref="GitInvalidPathspecException">
    /// <see cref="GitPathspecFlags.NoMatchError"/> is set and nothing matched.
    /// </exception>
    public GitPathspecMatchList MatchDiff(GitDiff diff, GitPathspecFlags flags = GitPathspecFlags.Default)
    {
        ArgumentNullException.ThrowIfNull(diff);

        bool findFailures = (flags & GitPathspecFlags.FindFailures) != 0;
        bool failuresOnly = (flags & GitPathspecFlags.FailuresOnly) != 0;
        bool disableFnmatch = (flags & GitPathspecFlags.NoGlob) != 0;
        bool caseFold = diff.IsSortedIgnoreCase;

        var used = new bool[this.patterns.Length];
        int usedCount = 0, foundDeltas = 0;
        var matches = new List<GitDiffDelta>();

        foreach (var delta in diff)
        {
            // Search for a match with the delta
            int result = this.MatchAt(delta.OldFile.Path, delta.NewFile.Path, disableFnmatch, caseFold, out int position);

            // No matches for this path
            if (result < 0)
            {
                continue;
            }

            // Mark the matched pattern used
            usedCount += MarkPattern(used, position);

            // A negative pattern matched: don't list the file
            if (result == 0)
            {
                continue;
            }

            foundDeltas++;

            // When finding failures, check whether later patterns also match
            if (findFailures && usedCount < this.patterns.Length)
            {
                usedCount += this.MarkRemaining(used, disableFnmatch, caseFold, position + 1, delta.OldFile.Path, delta.NewFile.Path);
            }

            // Only looking at failures: stop early, or go on
            if (failuresOnly)
            {
                if (usedCount == this.patterns.Length)
                {
                    break;
                }

                continue;
            }

            matches.Add(delta);
        }

        var failures = this.BuildFailures(findFailures, used, usedCount);

        // If every pattern failed to match, this failed
        if ((flags & GitPathspecFlags.NoMatchError) != 0 && foundDeltas == 0)
        {
            throw new GitInvalidPathspecException("no matching deltas were found");
        }

        return new GitPathspecMatchList([], failures, matches);
    }

    // Collects the patterns that had no matches
    private List<string> BuildFailures(bool findFailures, bool[] used, int usedCount)
    {
        var failures = new List<string>();

        if (findFailures && usedCount < this.patterns.Length)
        {
            for (int i = 0; i < this.patterns.Length; i++)
            {
                if (!used[i])
                {
                    failures.Add(this.patterns[i].Pattern);
                }
            }
        }

        return failures;
    }

    // Iterator flags for the given pathspec flags
    private static GitIteratorFlags IteratorFlags(GitPathspecFlags flags)
    {
        if ((flags & GitPathspecFlags.IgnoreCase) != 0)
        {
            return GitIteratorFlags.IgnoreCase;
        }

        return (flags & GitPathspecFlags.UseCase) != 0 ? GitIteratorFlags.DontIgnoreCase : 0;
    }

    /// <summary>
    /// Matches the entries of an iterator against the pathspec.
    /// </summary>
    private GitPathspecMatchList MatchFromIterator(GitIterator iterator, GitPathspecFlags flags)
    {
        bool findFailures = (flags & GitPathspecFlags.FindFailures) != 0;
        bool failuresOnly = (flags & GitPathspecFlags.FailuresOnly) != 0;
        bool disableFnmatch = (flags & GitPathspecFlags.NoGlob) != 0;

        var used = new bool[this.patterns.Length];
        int usedCount = 0, foundFiles = 0;
        var matches = new List<string>();

        iterator.ResetRange(this.Prefix, this.Prefix);

        var index = iterator.Type == GitIteratorType.WorkDir ? iterator.Repository!.Index : null;
        bool caseFold = iterator.IgnoreCase;

        while (iterator.Advance(out var entry))
        {
            // Search for a match with the path
            int result = this.MatchAt(entry.Path, disableFnmatch, caseFold, out int position);

            // No matches for this path
            if (result < 0)
            {
                continue;
            }

            // A negative pattern matched: don't list the file
            if (result == 0)
            {
                usedCount += MarkPattern(used, position);
                continue;
            }

            // Skip it if it's ignored and untracked
            if (index != null
                && ((GitFileSystemIterator)iterator).CurrentIsIgnored
                && !index.TryFindPosition(entry.Path, (int)GitIndexStage.Any, out _))
            {
                continue;
            }

            // Mark the pattern used
            usedCount += MarkPattern(used, position);
            foundFiles++;

            // When finding failures, check whether later patterns also match
            if (findFailures && usedCount < this.patterns.Length)
            {
                usedCount += this.MarkRemaining(used, disableFnmatch, caseFold, position + 1, entry.Path, null);
            }

            // Only looking at failures: stop early, or go on
            if (failuresOnly)
            {
                if (usedCount == this.patterns.Length)
                {
                    break;
                }

                continue;
            }

            matches.Add(entry.Path);
        }

        var failures = this.BuildFailures(findFailures, used, usedCount);

        // If every pattern failed to match, this failed
        if ((flags & GitPathspecFlags.NoMatchError) != 0 && foundFiles == 0)
        {
            throw new GitInvalidPathspecException("no matching files were found");
        }

        return new GitPathspecMatchList(matches, failures);
    }

    // Marks a pattern as used
    private static int MarkPattern(bool[] used, int position)
    {
        if (used[position])
        {
            return 0;
        }

        used[position] = true;
        return 1;
    }

    // Marks the patterns from start on that match the path as used
    private int MarkRemaining(bool[] used, bool disableFnmatch, bool caseFold, int start, string? path, string? otherPath)
    {
        int count = 0;

        for (int i = start; i < this.patterns.Length; i++)
        {
            if (used[i])
            {
                continue;
            }

            if ((path != null && MatchOne(in this.patterns[i], disableFnmatch, caseFold, path) > 0)
                || (otherPath != null && MatchOne(in this.patterns[i], disableFnmatch, caseFold, otherPath) > 0))
            {
                count += MarkPattern(used, i);
            }
        }

        return count;
    }

    /// <summary>
    /// Whether the paths have no non-empty pattern.
    /// </summary>
    public static bool IsEmptyPathspec(IEnumerable<string>? paths)
    {
        return paths == null || paths.All(string.IsNullOrEmpty);
    }

    /// <summary>
    /// Matches one pattern against a path.
    /// </summary>
    /// <returns>1 for a match, 0 for a match of a negative pattern, -1 for no match.</returns>
    private static int MatchOne(in GitAttributeFNMatch match, bool disableFnmatch, bool caseFold, string path)
    {
        string pattern = match.Pattern;
        bool matched = (match.Flags & GitAttributeFNMatchFlags.MatchAll) != 0;

        if (!matched)
        {
            matched = Equals(pattern, path, caseFold);
        }

        if (!disableFnmatch && !matched)
        {
            matched = WildMatch.Match(pattern, path, caseFold ? WildMatch.Flags.CaseFold : 0) == WildMatch.Result.Match;
        }

        // If it didn't match, look for an exact directory prefix match
        if (!matched
            && (match.Flags & GitAttributeFNMatchFlags.HasWild) == 0
            && path.Length > pattern.Length
            && Utilities.StartsWithGit(path, pattern, caseFold)
            && path[pattern.Length] == '/')
        {
            matched = true;
        }

        // A negative pattern that didn't match may still match the name literally, including its leading '!'
        if (!matched
            && (match.Flags & GitAttributeFNMatchFlags.Negate) != 0
            && path.Length > pattern.Length
            && path[0] == '!'
            && Utilities.StartsWithGit(path.AsSpan(1), pattern, caseFold)
            && (path.Length == pattern.Length + 1 || path[pattern.Length + 1] == '/'))
        {
            return 1;
        }

        if (matched)
        {
            return (match.Flags & GitAttributeFNMatchFlags.Negate) != 0 ? 0 : 1;
        }

        return -1;
    }

    private static bool Equals(string a, string b, bool caseFold)
    {
        return a.Length == b.Length && Utilities.StartsWithGit(a, b, caseFold);
    }

    /// <summary>
    /// Compiles the patterns into matchers.
    /// </summary>
    private static GitAttributeFNMatch[] Compile(string[] paths)
    {
        if (IsEmptyPathspec(paths))
        {
            return [];
        }

        var patterns = new List<GitAttributeFNMatch>(paths.Length);

        foreach (string path in paths)
        {
            ReadOnlySpan<char> pattern = path ?? "";

            if (GitAttributeFNMatch.TryParse(
                    ref pattern,
                    GitAttributeFNMatchFlags.AllowSpace | GitAttributeFNMatchFlags.AllowNegation,
                    null,
                    out var match))
            {
                patterns.Add(match);
            }
        }

        return patterns.ToArray();
    }

    /// <summary>
    /// The common leading part of the patterns, or null if there is none.
    /// </summary>
    internal static string? GetPrefix(IReadOnlyList<string?>? paths)
    {
        if (paths == null || paths.Count == 0)
        {
            return null;
        }

        // Start from the first path, then shorten the prefix to what all the paths share
        ReadOnlySpan<char> prefix = paths[0] ?? "";

        for (int i = 1; i < paths.Count && !prefix.IsEmpty; i++)
        {
            prefix = prefix[..prefix.CommonPrefixLength(paths[i] ?? "")];
        }

        // Only the leading non-wildcards
        int end = 0;

        for (; end < prefix.Length; end++)
        {
            if (Utilities.IsWildcard(prefix[end]) && (end == 0 || prefix[end - 1] != '\\'))
            {
                break;
            }
        }

        if (end == 0)
        {
            return null;
        }

        // Copies the prefix, dropping the backslash of each escaped character
        var result = new StringBuilder(end);

        for (int i = 0; i < end; i++)
        {
            if (prefix[i] == '\\' && i + 1 < end)
            {
                i++;
            }

            result.Append(prefix[i]);
        }

        return result.ToString();
    }
}

/// <summary>
/// The result of matching a <see cref="GitPathspec"/> against a working directory, index or tree.
/// </summary>
[PublicAPI]
public sealed class GitPathspecMatchList
{
    internal GitPathspecMatchList(IReadOnlyList<string> entries, IReadOnlyList<string> failures, IReadOnlyList<GitDiffDelta>? diffEntries = null)
    {
        this.Entries = entries;
        this.Failures = failures;
        this.DiffEntries = diffEntries ?? [];
    }

    /// <summary>
    /// The matching paths, in index order (empty with <see cref="GitPathspecFlags.FailuresOnly"/>, or for a match
    /// against a diff).
    /// </summary>
    public IReadOnlyList<string> Entries { get; }

    /// <summary>
    /// For <see cref="GitPathspec.MatchDiff"/>, the matching deltas.
    /// </summary>
    public IReadOnlyList<GitDiffDelta> DiffEntries { get; }

    /// <summary>The patterns that matched nothing (with <see cref="GitPathspecFlags.FindFailures"/>).</summary>
    public IReadOnlyList<string> Failures { get; }
}
