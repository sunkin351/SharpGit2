using System.Runtime.CompilerServices;

using SharpGit2.Managed.Attributes;
using SharpGit2.Managed.Config;
using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed;

public partial class GitRepository
{
    internal volatile int AttributeSessionKey;
    private volatile GitAttributeCache? _attributeCache;

    /// <summary>
    /// Gets the attribute cache for this repository, or null if it hasn't been initialized yet.
    /// </summary>
    internal GitAttributeCache? AttributeCacheUnsafe => this._attributeCache;

    /// <summary>
    /// Gets the attribute cache for this repository. Triggers lazy initialization when necessary.
    /// </summary>
    internal GitAttributeCache AttributeCache => this._attributeCache ?? this.InitAttributeCache();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private GitAttributeCache InitAttributeCache()
    {
        var cache = new GitAttributeCache(this);

        var config = this.GetConfigSnapshot();

        cache.ConfigAttributeFile = LookupPath(config, GitAttributeCache.AttributeConfig, GitAttributeFile.FileNameXDG);
        cache.ConfigExcludeFile = LookupPath(config, GitAttributeCache.IgnoreConfig, "ignore");

        var returnedValue = Interlocked.CompareExchange(ref this._attributeCache, cache, null);
        if (returnedValue == null) // Did we win the race to init the field? null means yes
        {
            this.AddAttributeMacro("binary", "-diff -merge -text -crlf");

            returnedValue = cache;
        }

        return returnedValue;

        static string? LookupPath(GitConfig config, string key, string fallback)
        {
            var entry = config.LookupEntry(key, false);

            string? path = null;

            if (entry is not null)
            {
                string? configValue = entry.Value;

                if (configValue is not null)
                {
                    if (configValue.StartsWith("~/"))
                    {
                        path = SystemDirectory.ExpandHomeDirectoryFile(configValue.AsSpan(2)) ?? configValue;
                    }
                    else
                    {
                        path = configValue;
                    }
                }
            }
            else
            {
                path = SystemDirectory.FindXDGFile(fallback, false);
            }

            return path;
        }
    }

    /// <summary>
    /// The value of the attribute <paramref name="name"/> for <paramref name="path"/>.
    /// </summary>
    /// <param name="path">A path relative to the working directory; it doesn't need to exist.</param>
    /// <param name="name">The attribute, like <c>text</c> or <c>diff</c>.</param>
    /// <param name="flags">Where to read the attributes files from.</param>
    public GitAttributeValue GetAttribute(string path, string name, GitAttributeCheckFlags flags = GitAttributeCheckFlags.FileThenIndex)
    {
        var options = new GitAttributeOptions { Flags = flags };

        return this.GetAttribute(in options, path, name);
    }

    /// <summary>
    /// The value of an attribute for a path, with the given options.
    /// </summary>
    public GitAttributeValue GetAttribute(in GitAttributeOptions options, string path, string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        ThrowIfInvalidAttributePath(path);

        var attributePath = new GitAttributePath(path, this.WorkingDirectory, this.IsBare ? false : null);

        foreach (var file in this.CollectAttributeFiles(null, in options, path))
        {
            if (file.TryLookupOne(in attributePath, name, out var value))
            {
                return value;
            }
        }

        return GitAttributeValue.Unspecified;
    }

    /// <summary>
    /// The values of several attributes for <paramref name="path"/>.
    /// </summary>
    /// <param name="values">Receives the value of each name, <see cref="GitAttributeValue.Unspecified"/> when not set.</param>
    /// <param name="path">The path, relative to the working directory.</param>
    /// <param name="names">The names of the attributes.</param>
    /// <param name="flags">Where to read the attributes from.</param>
    public void GetAttributes(
        string path,
        ReadOnlySpan<string> names,
        Span<GitAttributeValue> values,
        GitAttributeCheckFlags flags = GitAttributeCheckFlags.FileThenIndex)
    {
        var options = new GitAttributeOptions { Flags = flags };

        this.GetAttributesWithSession(null, in options, path, names, values);
    }

    /// <summary>
    /// The values of several attributes, with the given options.
    /// </summary>
    public void GetAttributes(
        in GitAttributeOptions options,
        string path,
        ReadOnlySpan<string> names,
        Span<GitAttributeValue> values)
    {
        this.GetAttributesWithSession(null, in options, path, names, values);
    }

    /// <summary>
    /// The values of several attributes, using a session that caches the attribute files it reads.
    /// </summary>
    internal void GetAttributesWithSession(
        GitAttributeSession? session,
        in GitAttributeOptions options,
        string path,
        ReadOnlySpan<string> names,
        Span<GitAttributeValue> values)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(values.Length, names.Length);
        ThrowIfInvalidAttributePath(path);

        if (names.IsEmpty)
        {
            return;
        }

        values.Clear();

        var attributePath = new GitAttributePath(path, this.WorkingDirectory, this.IsBare ? false : null);
        var files = this.CollectAttributeFiles(session, in options, path);

        Span<bool> found = names.Length <= 64 ? stackalloc bool[names.Length] : new bool[names.Length];
        Span<uint> hashes = names.Length <= 64 ? stackalloc uint[names.Length] : new uint[names.Length];

        for (int k = 0; k < names.Length; k++)
        {
            ArgumentNullException.ThrowIfNull(names[k], nameof(names));
            hashes[k] = GitAttributeAssignment.HashName(names[k]);
        }

        int foundCount = 0;

        foreach (var file in files)
        {
            // Visits the rules of each file that match the path, last rule first
            for (int i = file.Rules.Count - 1; i >= 0; i--)
            {
                ref var rule = ref file.Rules[i];

                if (!rule.IsMatch(in attributePath))
                {
                    continue;
                }

                for (int k = 0; k < names.Length; k++)
                {
                    if (found[k] || !GitAttributeRule.FindAssignment(rule.Assigns!, hashes[k], names[k], out int position))
                    {
                        continue;
                    }

                    found[k] = true;
                    values[k] = rule.Assigns![position].ToValue();

                    if (++foundCount == names.Length)
                    {
                        return;
                    }
                }
            }
        }
    }

    /// <summary>
    /// The attributes set for <paramref name="path"/>, once per name, with the value that applies.
    /// The files are read when the enumeration starts.
    /// </summary>
    public IEnumerable<KeyValuePair<string, GitAttributeValue>> EnumerateAttributes(
        string path,
        GitAttributeCheckFlags flags = GitAttributeCheckFlags.FileThenIndex)
    {
        return this.EnumerateAttributes(new GitAttributeOptions { Flags = flags }, path);
    }

    /// <summary>
    /// The attributes set for a path, with the given options.
    /// </summary>
    public IEnumerable<KeyValuePair<string, GitAttributeValue>> EnumerateAttributes(GitAttributeOptions options, string path)
    {
        ThrowIfInvalidAttributePath(path);

        return Enumerate(this, options, path);

        static IEnumerable<KeyValuePair<string, GitAttributeValue>> Enumerate(GitRepository repo, GitAttributeOptions options, string path)
        {
            var files = repo.CollectAttributeFiles(null, in options, path);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var matching = new List<List<GitAttributeAssignment>>();

            // GitAttributePath is a ref struct, so the matching rules are found before anything is yielded.
            var attributePath = new GitAttributePath(path, repo.WorkingDirectory, repo.IsBare ? false : null);

            foreach (var file in files)
            {
                for (int i = file.Rules.Count - 1; i >= 0; i--)
                {
                    if (file.Rules[i].IsMatch(in attributePath))
                    {
                        matching.Add(file.Rules[i].Assigns!);
                    }
                }
            }

            foreach (var assigns in matching)
            {
                foreach (var assign in assigns)
                {
                    // Skip if a higher priority assignment was already seen
                    if (seen.Add(assign.Name))
                    {
                        yield return new KeyValuePair<string, GitAttributeValue>(assign.Name, assign.ToValue());
                    }
                }
            }
        }
    }

    /// <summary>
    /// Defines the macro <paramref name="name"/>, which sets <paramref name="values"/> (attributes in
    /// <c>.gitattributes</c> syntax, like <c>-diff -merge -text</c>). It replaces a
    /// macro of the same name, and lasts until the attribute cache is flushed.
    /// </summary>
    public void AddAttributeMacro(string name, string values)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(values);

        var cache = this.AttributeCache;
        var assigns = new List<GitAttributeAssignment>();
        ReadOnlySpan<char> input = values;

        if (!GitAttributeRule.TryParseAssignments(ref input, this, assigns))
        {
            throw new ArgumentException("A macro needs at least one attribute.", nameof(values));
        }

        var macro = new GitAttributeRule
        {
            Match = new GitAttributeFNMatch { Pattern = name, Flags = GitAttributeFNMatchFlags.Macro },
            Assigns = assigns
        };

        cache.InsertMacro(in macro);
    }

    private static void ThrowIfInvalidAttributePath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (Path.IsPathRooted(path))
        {
            throw new ArgumentException("The path must be relative to the working directory.", nameof(path));
        }
    }

    /// <summary>
    /// The attribute files that apply to <paramref name="path"/>, highest priority
    /// first.
    /// </summary>
    private List<GitAttributeFile> CollectAttributeFiles(
        GitAttributeSession? session,
        in GitAttributeOptions options,
        string path)
    {
        this.AttributeSetup(session, in options);

        string? workDir = this.WorkingDirectory;
        string directory;

        // Resolve the path in a non-bare repository. Symbolic links in the path are not resolved, so the
        // directory is taken as written.
        if (workDir != null)
        {
            directory = GitPath.DirectoryName(this.GetWorkingDirectoryPath(path)) + "/";
        }
        else
        {
            directory = GitPath.DirectoryName(path);
        }

        // Sources, highest precedence first:
        // - $GIT_DIR/info/attributes
        // - .gitattributes in each directory on the path
        // - config core.attributesfile
        // - $GIT_PREFIX/etc/gitattributes
        List<GitAttributeFile> files = [];

        if (this.TryGetItemPath(GitRepositoryItemType.Info, out string? infoPath))
        {
            this.PushAttributeFile(session, files, infoPath, GitAttributeFile.FileNameInRepo);
        }

        var hasIndex = this.GetIndexIfAvailable() != null;

        if (directory == ".")
        {
            this.PushOneAttribute(session, in options, files, hasIndex, "");
        }
        else
        {
            foreach (var current in GitPath.WalkUp(directory, workDir))
            {
                this.PushOneAttribute(session, in options, files, hasIndex, current.ToString());
            }
        }

        if (this.AttributeCache.AttributesFile is { } attributesFile)
        {
            this.PushAttributeFile(session, files, null, attributesFile);
        }

        if ((options.Flags & GitAttributeCheckFlags.NoSystem) == 0 && SystemAttributeFile(session) is { } systemFile)
        {
            this.PushAttributeFile(session, files, null, systemFile);
        }

        return files;
    }

    /// <summary>
    /// Preloads the files that can define macros, so the definitions exist before other
    /// files are parsed.
    /// </summary>
    private void AttributeSetup(GitAttributeSession? session, in GitAttributeOptions options)
    {
        if (session is { InitSetup: true })
        {
            return;
        }

        var cache = this.AttributeCache;

        this.PreloadAttributeFile(session, null, SystemAttributeFile(session));
        this.PreloadAttributeFile(session, null, cache.AttributesFile);

        if (this.TryGetItemPath(GitRepositoryItemType.Info, out string? infoPath))
        {
            this.PreloadAttributeFile(session, infoPath, GitAttributeFile.FileNameInRepo);
        }

        if (this.WorkingDirectory is { } workDir)
        {
            this.PreloadAttributeFile(session, workDir, GitAttributeFile.FileName);
        }

        if (this.GetIndexIfAvailable() != null)
        {
            this.PreloadAttributeSource(session, new GitAttributeFile.Source(GitAttributeFile.SourceType.Index, GitAttributeFile.FileName));
        }

        if ((options.Flags & GitAttributeCheckFlags.IncludeHead) != 0)
        {
            this.PreloadAttributeSource(session, new GitAttributeFile.Source(GitAttributeFile.SourceType.Head, GitAttributeFile.FileName));
        }

        if ((options.Flags & GitAttributeCheckFlags.IncludeCommit) != 0)
        {
            this.PreloadAttributeSource(session, new GitAttributeFile.Source(
                GitAttributeFile.SourceType.Commit,
                GitAttributeFile.FileName,
                commitId: options.AttributeCommitId));
        }

        session?.InitSetup = true;
    }

    internal static string? SystemAttributeFile(GitAttributeSession? session)
    {
        if (session is null)
        {
            return SystemDirectory.FindSystemFile(GitAttributeFile.FileNameSystem, false);
        }

        if (!session.InitSysDir)
        {
            session.SysDir = SystemDirectory.FindSystemFile(GitAttributeFile.FileNameSystem, false);
            session.InitSysDir = true;
        }

        return session.SysDir;
    }

    private void PreloadAttributeFile(GitAttributeSession? session, string? @base, string? filename)
    {
        if (filename is null)
        {
            return;
        }

        this.PreloadAttributeSource(session, new GitAttributeFile.Source(GitAttributeFile.SourceType.File, filename, @base));
    }

    private void PreloadAttributeSource(GitAttributeSession? session, in GitAttributeFile.Source source)
    {
        this.AttributeCache.Get(session, in source, GitAttributeFile.ParseBuffer, true);
    }

    private void PushAttributeFile(GitAttributeSession? session, List<GitAttributeFile> list, string? @base, string filename)
    {
        var source = new GitAttributeFile.Source(GitAttributeFile.SourceType.File, filename, @base);

        this.PushAttributeSource(session, list, in source, true);
    }

    private void PushAttributeSource(
        GitAttributeSession? session,
        List<GitAttributeFile> list,
        in GitAttributeFile.Source source,
        bool allowMacros)
    {
        var file = this.AttributeCache.Get(session, in source, GitAttributeFile.ParseBuffer, allowMacros);

        if (file != null)
        {
            list.Add(file);
        }
    }

    /// <summary>
    /// The <c>.gitattributes</c> of the directory <paramref name="path"/>, from each
    /// source the flags ask for. Only the one at the root of the working directory can define macros.
    /// </summary>
    private void PushOneAttribute(
        GitAttributeSession? session,
        in GitAttributeOptions options,
        List<GitAttributeFile> files,
        bool hasIndex,
        string path)
    {
        Span<GitAttributeFile.SourceType> sources = stackalloc GitAttributeFile.SourceType[5];
        int count = DecideSources(options.Flags, this.WorkingDirectory != null, hasIndex, sources);

        bool allowMacros = this.WorkingDirectory != null && this.WorkingDirectory == path;

        for (int i = 0; i < count; i++)
        {
            var source = new GitAttributeFile.Source(sources[i], GitAttributeFile.FileName, path);

            if (sources[i] == GitAttributeFile.SourceType.Commit)
            {
                source.CommitId = options.AttributeCommitId;
            }

            this.PushAttributeSource(session, files, in source, allowMacros);
        }
    }

    // Decides which sources the attribute check reads, and in what order
    private static int DecideSources(GitAttributeCheckFlags flags, bool hasWorkDir, bool hasIndex, Span<GitAttributeFile.SourceType> sources)
    {
        int count = 0;

        switch (flags & (GitAttributeCheckFlags.IndexThenFile | GitAttributeCheckFlags.IndexOnly))
        {
            case GitAttributeCheckFlags.FileThenIndex:
                if (hasWorkDir)
                {
                    sources[count++] = GitAttributeFile.SourceType.File;
                }

                if (hasIndex)
                {
                    sources[count++] = GitAttributeFile.SourceType.Index;
                }

                break;

            case GitAttributeCheckFlags.IndexThenFile:
                if (hasIndex)
                {
                    sources[count++] = GitAttributeFile.SourceType.Index;
                }

                if (hasWorkDir)
                {
                    sources[count++] = GitAttributeFile.SourceType.File;
                }

                break;

            case GitAttributeCheckFlags.IndexOnly:
                if (hasIndex)
                {
                    sources[count++] = GitAttributeFile.SourceType.Index;
                }

                break;
        }

        if ((flags & GitAttributeCheckFlags.IncludeHead) != 0)
        {
            sources[count++] = GitAttributeFile.SourceType.Head;
        }

        if ((flags & GitAttributeCheckFlags.IncludeCommit) != 0)
        {
            sources[count++] = GitAttributeFile.SourceType.Commit;
        }

        return count;
    }
}
