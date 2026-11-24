using SharpGit2.Managed.Config;
using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Attributes;

/// <summary>
/// The result of looking a path up in the ignore rules.
/// </summary>
internal enum GitIgnoreStatus
{
    Unchecked = -2,
    NotFound = -1,
    False = 0,
    True = 1
}

/// <summary>
/// The ignore rules that apply in one directory: the internal rules, the <c>.gitignore</c> files from the directory
/// up to the working directory, and the global ones (<c>.git/info/exclude</c> and <c>core.excludesfile</c>, at a
/// lower priority).
/// </summary>
/// <remarks>
/// Walking a tree of directories, <see cref="PushDirectory"/> and <see cref="PopDirectory"/> keep the list of
/// <c>.gitignore</c> files in step without loading them again.
/// </remarks>
internal sealed class GitIgnores
{
    public const string FileName = ".gitignore";
    public const string FileNameInRepo = "exclude";
    public const string FileNameXDG = "ignore";

    private const string InternalSource = "[internal]exclude";
    private const string DefaultRules = ".\n..\n.git\n";

    private readonly GitRepository repo;
    private readonly List<GitAttributeFile> pathFiles = [];
    private readonly List<GitAttributeFile> globalFiles = [];
    private GitAttributeFile internalRules = null!;

    // The current directory, with a trailing '/', and the offset of the working directory in it.
    private string directory = "";
    private int directoryRoot;
    private int depth;

    private GitIgnores(GitRepository repo)
    {
        this.repo = repo;
    }

    public bool IgnoreCase { get; private set; }

    /// <summary>
    /// The rules for the directory of <paramref name="path"/>.
    /// </summary>
    public static GitIgnores ForPath(GitRepository repo, string path)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(path);

        var ignores = new GitIgnores(repo)
        {
            IgnoreCase = repo.ConfigMapLookup(GitConfigMapItem.IgnoreCase) != 0
        };

        GitAttributeCache.Initialize(repo);

        string? workDir = repo.WorkingDirectory;

        if (workDir != null && !Path.IsPathRooted(path))
        {
            // Resolve an unrooted path in a non-bare repository
            string local = GitPath.ResolveRelative(GitPath.DirectoryName(path));

            ignores.directory = local.Length > 0 ? GitPath.PosixJoin(workDir, local + "/") : workDir;
            GitPath.ValidatePathLength(repo, ignores.directory);
        }
        else
        {
            ignores.directory = path.EndsWith('/') ? path : path + "/";
            GitPath.ValidatePathLength(null, ignores.directory);
        }

        if (workDir != null && ignores.directory.StartsWith(workDir, StringComparison.Ordinal))
        {
            ignores.directoryRoot = workDir.Length;
        }

        // Set up the internal rules
        ignores.internalRules = GetInternalRules(repo);

        // Load the .gitignore files up the path
        if (workDir != null)
        {
            foreach (var directory in GitPath.WalkUp(ignores.directory, workDir))
            {
                ignores.depth++;
                ignores.PushFile(ignores.pathFiles, directory.ToString(), FileName);
            }
        }

        // Load .git/info/exclude if possible
        if (repo.TryGetItemPath(GitRepositoryItemType.Info, out string? infoPath))
        {
            ignores.PushFile(ignores.globalFiles, infoPath, FileNameInRepo);
        }

        // Load core.excludesfile
        string? excludesFile = repo.AttributeCache.ExcludesFile;

        if (excludesFile != null)
        {
            ignores.PushFile(ignores.globalFiles, null, excludesFile);
        }

        return ignores;
    }

    /// <summary>
    /// Goes into the subdirectory <paramref name="name"/> (with a trailing <c>/</c>), loading its <c>.gitignore</c>.
    /// </summary>
    public void PushDirectory(string name)
    {
        this.directory = GitPath.PosixJoin(this.directory, name);
        this.depth++;

        this.PushFile(this.pathFiles, this.directory, FileName);
    }

    /// <summary>
    /// Goes back to the parent directory.
    /// </summary>
    public void PopDirectory()
    {
        if (this.pathFiles.Count > 0)
        {
            var file = this.pathFiles[^1];
            string start = file.EntryInstance!.Path;
            int end = start.LastIndexOf('/');

            // The directory being left is "a/b/" (relative to the working directory) and the file key is
            // "a/b/.gitignore": drop the file when its directory is the one being left.
            if (end >= 0)
            {
                var relative = this.directory.AsSpan(this.directoryRoot);

                if (relative.SequenceEqual(start.AsSpan(0, end + 1)))
                {
                    this.pathFiles.RemoveAt(this.pathFiles.Count - 1);
                }
            }
        }

        if (--this.depth > 0)
        {
            // Cut the path back to its directory, and add the trailing slash
            var trimmed = this.directory.AsSpan().TrimEnd('/');
            int slash = trimmed.LastIndexOf('/');

            this.directory = slash >= 0 ? string.Concat(trimmed[..slash], "/") : "";
        }
    }

    /// <summary>
    /// Looks up the ignore status of a path.
    /// </summary>
    /// <param name="isDirectory">Whether the path is a directory, or <see langword="null"/> to check the disk.</param>
    /// <param name="path">The path, relative to the working directory.</param>
    public GitIgnoreStatus Lookup(string path, bool? isDirectory)
    {
        var attributePath = new GitAttributePath(path, this.repo.WorkingDirectory, isDirectory);

        // First the built-in rules
        if (LookupInRules(this.internalRules, in attributePath, out var status))
        {
            return status;
        }

        // Then the files in the path, in reverse order so the right rules take priority
        for (int i = this.pathFiles.Count - 1; i >= 0; i--)
        {
            if (LookupInRules(this.pathFiles[i], in attributePath, out status))
            {
                return status;
            }
        }

        // Last the global ignores
        foreach (var file in this.globalFiles)
        {
            if (LookupInRules(file, in attributePath, out status))
            {
                return status;
            }
        }

        return GitIgnoreStatus.NotFound;
    }

    /// <summary>
    /// Whether <paramref name="pathName"/> (relative to the working directory) is ignored, by its own rules or because a
    /// parent directory is.
    /// </summary>
    public static bool IsPathIgnored(GitRepository repo, string pathName)
    {
        ArgumentNullException.ThrowIfNull(repo);
        ArgumentNullException.ThrowIfNull(pathName);

        bool? isDirectory = null;

        if (pathName.EndsWith('/'))
        {
            isDirectory = true;
        }
        else if (repo.IsBare)
        {
            isDirectory = false;
        }

        var path = new GitAttributePath(pathName, repo.WorkingDirectory, isDirectory);
        var ignores = ForPath(repo, path.RelativePath.ToString());

        while (true)
        {
            // First the built-in rules
            if (LookupInRules(ignores.internalRules, in path, out var status))
            {
                return status == GitIgnoreStatus.True;
            }

            // Then the files in the path
            foreach (var file in ignores.pathFiles)
            {
                if (LookupInRules(file, in path, out status))
                {
                    return status == GitIgnoreStatus.True;
                }
            }

            // Last the global ignores
            foreach (var file in ignores.globalFiles)
            {
                if (LookupInRules(file, in path, out status))
                {
                    return status == GitIgnoreStatus.True;
                }
            }

            // Move up one directory
            if (path.Basename == path.RelativePath)
            {
                break;
            }

            path.RelativePath = path.RelativePath[..(path.RelativePath.Length - path.Basename.Length - 1)];

            int slash = path.RelativePath.LastIndexOf('/');
            path.Basename = slash >= 0 ? path.RelativePath[(slash + 1)..] : path.RelativePath;
            path.IsDirectory = true;

            ignores.PopDirectory();
        }

        return false;
    }

    /// <summary>
    /// Adds rules (in .gitignore syntax) to the internal rules of the repository.
    /// </summary>
    public static void AddRules(GitRepository repo, string rules)
    {
        ArgumentNullException.ThrowIfNull(rules);

        Parse(repo, GetInternalRules(repo), rules, false);
    }

    /// <summary>
    /// Goes back to the default internal rules.
    /// </summary>
    public static void ClearInternalRules(GitRepository repo)
    {
        var rules = GetInternalRules(repo);

        rules.ClearRules(true);
        Parse(repo, rules, DefaultRules, false);
    }

    /// <summary>
    /// Refuses a pathspec that names an ignored file (not in the index) exactly, like <c>git add</c> without <c>--force</c>.
    /// </summary>
    public static void CheckPathspecForExactIgnores(GitRepository repo, GitPathspec pathspec, bool noFnmatch)
    {
        if (repo.IsBare)
        {
            throw new GitBareRepositoryException(
                "cannot validate pathspec. This operation is not allowed against bare repositories.");
        }

        var index = repo.Index;

        foreach (ref readonly var match in pathspec.Patterns)
        {
            // Wildcard matches are skipped, if they are used
            if ((match.Flags & GitAttributeFNMatchFlags.HasWild) != 0 && !noFnmatch)
            {
                continue;
            }

            string fileName = match.Pattern;

            // A file already in the index is fine
            if (index.TryGetByPath(fileName, 0, out _))
            {
                continue;
            }

            // Does a file on disk match this path exactly, and is it ignored?
            string fullPath = repo.GetWorkingDirectoryPath(fileName);

            if (File.Exists(fullPath) && IsPathIgnored(repo, fileName))
            {
                throw new GitInvalidPathspecException($"pathspec contains ignored file '{fileName}'");
            }
        }
    }

    /// <summary>
    /// Parses an ignore file.
    /// </summary>
    internal static void Parse(GitRepository? repo, GitAttributeFile file, ReadOnlySpan<char> data, bool allowMacros)
    {
        bool ignoreCase = repo != null && repo.ConfigMapLookup(GitConfigMapItem.IgnoreCase) != 0;
        string? context = null;

        // If it's a file in a subdirectory, its rules only apply there
        if (file.EntryInstance is { } entry
            && !Path.IsPathRooted(entry.Path)
            && entry.Path.EndsWith("/" + FileName, StringComparison.Ordinal))
        {
            context = entry.Path;
        }

        lock (file.Lock)
        {
            while (!data.IsEmpty)
            {
                if (!GitAttributeFNMatch.TryParse(
                        ref data,
                        GitAttributeFNMatchFlags.AllowSpace | GitAttributeFNMatchFlags.AllowNegation,
                        context,
                        out var match))
                {
                    continue;
                }

                match.Flags |= GitAttributeFNMatchFlags.Ignore;

                if (ignoreCase)
                {
                    match.Flags |= GitAttributeFNMatchFlags.IgnoreCase;
                }

                data = GitAttributeFNMatch.NextLine(data);

                // A negative pattern that doesn't do anything is thrown away. Whether a pattern with wildcards negates
                // another can't always be told, so those are kept.
                if ((match.Flags & GitAttributeFNMatchFlags.Negate) != 0
                    && (match.Flags & GitAttributeFNMatchFlags.HasWild) == 0
                    && !DoesNegateRule(file, in match))
                {
                    continue;
                }

                file.Rules.Add(new GitAttributeRule { Match = match, Assigns = new() });
            }
        }
    }

    private static GitAttributeFile GetInternalRules(GitRepository repo)
    {
        var source = new GitAttributeFile.Source(GitAttributeFile.SourceType.Memory, InternalSource);
        var rules = repo.AttributeCache.Get(null, in source, null!, false)!;

        // An empty list of internal rules gets the default rules
        lock (rules.Lock)
        {
            if (rules.Rules.Count == 0)
            {
                Parse(repo, rules, DefaultRules, false);
            }
        }

        return rules;
    }

    // Pushes the rules of an ignore file onto the list
    private void PushFile(List<GitAttributeFile> list, string? @base, string fileName)
    {
        var source = new GitAttributeFile.Source(GitAttributeFile.SourceType.File, fileName, @base);
        var file = this.repo.AttributeCache.Get(null, in source, Parse, false);

        if (file != null)
        {
            list.Add(file);
        }
    }

    // Looks up a path in the rules
    private static bool LookupInRules(GitAttributeFile file, in GitAttributePath path, out GitIgnoreStatus status)
    {
        for (int i = file.Rules.Count - 1; i >= 0; i--)
        {
            ref readonly var match = ref file.Rules[i].Match;

            if ((match.Flags & GitAttributeFNMatchFlags.Directory) != 0 && !path.IsDirectory)
            {
                continue;
            }

            if (match.IsMatch(in path))
            {
                status = (match.Flags & GitAttributeFNMatchFlags.Negate) == 0 ? GitIgnoreStatus.True : GitIgnoreStatus.False;
                return true;
            }
        }

        status = GitIgnoreStatus.NotFound;
        return false;
    }

    /// <summary>
    /// A negative rule only un-ignores a file that an earlier rule ignores (<c>foo/*</c> then <c>!foo/bar</c>), not one
    /// that isn't in the list (<c>foo</c> then <c>!foo/bar</c>).
    /// </summary>
    private static bool DoesNegateRule(GitAttributeFile file, in GitAttributeFNMatch match)
    {
        var flags = WildMatch.Flags.PathName;

        if ((match.Flags & GitAttributeFNMatchFlags.IgnoreCase) != 0)
        {
            flags |= WildMatch.Flags.CaseFold;
        }

        // The path of the file relative to the working directory, to match the rules of subdirectories
        string path = string.Concat(match.ContainingDir, match.Pattern);

        for (int i = 0; i < file.Rules.Count; i++)
        {
            ref readonly var rule = ref file.Rules[i].Match;

            if ((rule.Flags & GitAttributeFNMatchFlags.HasWild) == 0)
            {
                if (DoesNegatePattern(in rule, in match))
                {
                    return true;
                }

                continue;
            }

            string rulePath = string.Concat(rule.ContainingDir, rule.Pattern);

            // A rule that isn't for a full path is matched without PATHNAME, so "*.txt" matches "dir/test.txt".
            var effectiveFlags = flags;

            if ((rule.Flags & GitAttributeFNMatchFlags.FullPath) == 0)
            {
                effectiveFlags &= ~WildMatch.Flags.PathName;
            }

            if (WildMatch.Match(rulePath, path, effectiveFlags) == WildMatch.Result.Match)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// A basename-only pattern negates (or is negated by) a pattern with the same last component: <c>foo/bar</c> and
    /// <c>!bar</c>, or <c>bar</c> and <c>!foo/bar</c>.
    /// </summary>
    private static bool DoesNegatePattern(in GitAttributeFNMatch rule, in GitAttributeFNMatch negation)
    {
        if ((rule.Flags & GitAttributeFNMatchFlags.Negate) != 0 || (negation.Flags & GitAttributeFNMatchFlags.Negate) == 0)
        {
            return false;
        }

        bool ignoreCase = (negation.Flags & GitAttributeFNMatchFlags.IgnoreCase) != 0;
        string rulePattern = rule.Pattern, negationPattern = negation.Pattern;

        // If the lengths match, it must be an exact match
        if (rulePattern.Length == negationPattern.Length)
        {
            return Utilities.StartsWithGit(rulePattern, negationPattern, ignoreCase);
        }

        string shorter = rulePattern.Length < negationPattern.Length ? rulePattern : negationPattern;
        string longer = ReferenceEquals(shorter, rulePattern) ? negationPattern : rulePattern;

        // The shorter one must be a basename (no separator) matching the tail of the longer one
        int tail = longer.Length - shorter.Length;

        if (longer[tail - 1] != '/' || shorter.Contains('/'))
        {
            return false;
        }

        return Utilities.StartsWithGit(longer.AsSpan(tail), shorter, ignoreCase);
    }
}
