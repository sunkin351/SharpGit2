using System.Buffers;
using System.Collections;
using System.Collections.Frozen;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.Internal;
using SharpGit2.Managed.ReferenceDB;
using SharpGit2.Managed.ReferenceDB.RefTable;

// ReSharper disable InconsistentlySynchronizedField

namespace SharpGit2.Managed.Config.Backend;

internal sealed class GitConfigFileBackend : IGitConfigBackend
{
    private const int MaxIncludeDepth = 10;

    private readonly Lock _valuesLock = new();

    private readonly Dictionary<string, ConfigMapEntryHead<ConfigListEntry>> _nameLookup = new();
    private readonly LinkedList<ConfigListEntry> _entries = new();

    private GitRepository? _repository;
    private GitConfigLevel _level;

    private ConfigFile _file;
    private volatile bool _locked;
    private volatile bool _disposed = false;

    public bool IsReadOnly { get; private set; }

    public GitConfig Config { get; set; } = null!;

    private GitFileBuffer? _lockedBuffer;
    private char[]? _lockedContent;
    private int _lockedContentLength;

    public GitConfigFileBackend(string path)
    {
        this._file = new ConfigFile(path);
    }

    public void Dispose()
    {
        // If the original value was already true, return.
        // Dispose() is allowed to be called multiple times without error.
        if (Interlocked.Exchange(ref this._disposed, true))
        {
            return;
        }

        lock (this._valuesLock) // synchronize with any threads still using this object
        {
            this._nameLookup.Clear();
            this._entries.Clear();
            this._repository = null;
            this._file = null!;
        }
    }

    public bool Delete(string name)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        string key = GitConfig.NormalizeName(name);

        lock (this._valuesLock)
        {
            ObjectDisposedException.ThrowIf(this._disposed, this);

            var entry = this.GetUnique(key);

            if (entry == null)
            {
                return false;
            }

            this.ConfigFileWrite(name, key, null, null);
            return true;
        }
    }

    /// <summary>
    /// Removes every value of <paramref name="key"/> that matches <paramref name="regex"/>.
    /// </summary>
    /// <returns>False when the key does not exist.</returns>
    public bool DeleteMultiVar(string key, Regex regex)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(regex);

        string normalized = GitConfig.NormalizeName(key);

        lock (this._valuesLock)
        {
            ObjectDisposedException.ThrowIf(this._disposed, this);

            this.RefreshNoLock();

            if (!this._nameLookup.ContainsKey(normalized))
            {
                return false;
            }

            // A null value removes the matching entries instead of replacing them
            this.ConfigFileWrite(key, normalized, regex, null);
            return true;
        }
    }

    public GitConfigEntry? Get(string name)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);
        string key = GitConfig.NormalizeName(name);

        return this.GetInternal(key);
    }

    private GitConfigEntry? GetInternal(string key)
    {
        if (!this.IsReadOnly)
        {
            lock (this._valuesLock)
            {
                this.RefreshNoLock();

                _ = this._nameLookup.TryGetValue(key, out var value);

                return value.Entry; // may be null if not found
            }
        }
        else
        {
            _ = this._nameLookup.TryGetValue(key, out var value);

            return value.Entry;
        }
    }

    public void Lock()
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        if (this._locked)
        {
            throw new InvalidOperationException();
        }

        this._lockedBuffer = new GitFileBuffer(this._file.Path, default, GitConfig.FileMode);

        char[]? content = null;
        try
        {
            FileStream stream;
            try
            {
                stream = File.OpenRead(this._file.Path); // open/readonly
            }
            catch (IOException e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                // A missing file is locked with empty content and created on commit
                this._lockedContent = ArrayPool<char>.Shared.Rent(0);
                this._lockedContentLength = 0;
                this._locked = true;
                return;
            }

            using (stream)
            {
                int length = Encoding.UTF8.GetMaxCharCount(checked((int)stream.Length));

                using var reader = new StreamReader(stream);

                content = ArrayPool<char>.Shared.Rent(length);

                this._lockedContentLength = reader.Read(content, 0, length);
                Debug.Assert(reader.EndOfStream);

                this._lockedContent = content;
            }
        }
        catch
        {
            // Ensure a consistent state
            this._lockedBuffer.Dispose();
            this._lockedBuffer = null;

            if (content != null)
            {
                ArrayPool<char>.Shared.Return(content);
            }

            this._lockedContent = null;
            this._locked = false;

            throw;
        }

        this._locked = true;
    }

    public void Unlock(bool success)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);
        if (!this._locked)
        {
            throw new InvalidOperationException();
        }

        Debug.Assert(this._lockedBuffer != null && this._lockedContent != null);

        if (success)
        {
            byte[] buffer = ArrayPool<byte>.Shared.Rent(Encoding.UTF8.GetMaxByteCount(this._lockedContentLength));

            try
            {
                int written = Encoding.UTF8.GetBytes(this._lockedContent.AsSpan(0, this._lockedContentLength), buffer);

                this._lockedBuffer.Write(buffer.AsSpan(0, written));
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }

            this._lockedBuffer.Commit();
        }

        this._lockedBuffer.Dispose();
        this._lockedBuffer = null;

        char[]? tmp = this._lockedContent;
        this._lockedContent = null;
        ArrayPool<char>.Shared.Return(tmp);
        this._lockedContentLength = 0;

        this._locked = false;
    }

    public void Open(GitConfigLevel level, GitRepository? repo)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        this._level = level;
        this._repository = repo;

        string path = this._file.Path;

        // A directory counts as not found, so the backend isn't added
        if (Directory.Exists(path))
        {
            throw new GitConfigNotFoundException($"Config file '{path}' is a directory");
        }

        // A missing file is an empty config that is created when written to
        if (!File.Exists(path))
        {
            return;
        }

        // Like git, a config file that can't be read is ignored rather than failing. This matters for sandboxed apps on
        // macOS, where the config files may not be readable.
        // An unreadable file throws GitConfigNotFoundException, which callers loading a repository's config skip
        if (!IsReadable(path))
        {
            throw new GitConfigNotFoundException($"Config file '{path}' is not readable");
        }

        try
        {
            // This object is not expected to be accessed from multiple threads during this phase.
            // Forego the lock.
            this.ConfigFileRead(repo, this._file, level, 0);
        }
        catch
        {
            // Ensure consistent state if an exception is thrown
            this._nameLookup.Clear();
            this._entries.Clear();
            this._file.Clear();
            throw;
        }
    }

    public void Set(string name, string? value)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        this.ThrowIfReadOnly();

        string key = GitConfig.NormalizeName(name);

        if (value != null)
        {
            value = EscapeValue(value);
        }

        lock (this._valuesLock)
        {
            var existing = this.GetUnique(key);

            if (existing != null && existing.Value == value)
            {
                return;
            }

            this.ConfigFileWrite(name, key, null, value);
        }
    }

    public void SetMultiVar(string key, Regex regex, string? value)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(regex);

        lock (this._valuesLock)
        {
            this.ConfigFileWrite(key, GitConfig.NormalizeName(key), regex, value);
        }
    }

    public IGitConfigBackend Snapshot()
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        return new GitConfigSnapshotBackend(this);
    }

    public IEnumerator<GitConfigEntry> GetEnumerator()
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        List<ConfigListEntry> entries;

        lock (this._valuesLock)
        {
            this.RefreshNoLock();

            entries = [.. this._entries]; // make a copy of all current entries
        }

        return entries.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return this.GetEnumerator();
    }

    private void RefreshFromReader(TextReader reader)
    {
        this.ThrowIfReadOnly();

        lock (this._valuesLock)
        {
            this._nameLookup.Clear();
            this._entries.Clear();

            this.ConfigFileRead(this._repository, this._file, this._level, 0, reader);
        }
    }

    private void RefreshNoLock()
    {
        if (this.IsReadOnly)
        {
            return;
        }

        if (!this._file.IsModified())
        {
            return;
        }

        // A file deleted after the check above leaves the current entries untouched.
        _ = this.ConfigFileRead(this._repository, this._file, this._level, 0);
    }

    private void Refresh()
    {
        lock (this._valuesLock)
        {
            this.RefreshNoLock();
        }
    }

    /// <summary>
    /// Opens a config file for reading, or returns null when it does not exist. A path that is a directory counts
    /// as not found.
    /// </summary>
    /// <summary>
    /// Whether the file can be read.
    /// </summary>
    private static bool IsReadable(string path)
    {
        try
        {
            // Share everything so another process holding the file open doesn't look like a permission problem
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static FileStream? TryOpenRead(string path)
    {
        try
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (IOException e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (UnauthorizedAccessException) when (Directory.Exists(path))
        {
            return null;
        }
    }

    /// <returns>False when the file does not exist, in which case nothing is changed.</returns>
    private bool ConfigFileRead(GitRepository? repo, ConfigFile file, GitConfigLevel level, int depth)
    {
        using var stream = TryOpenRead(file.Path);

        if (stream == null)
        {
            return false;
        }

        Debug.Assert(((ReadOnlySpan<byte>)file.Checksum).Length == SHA256.HashSizeInBytes);
        int written = SHA256.HashData(stream, file.Checksum);
        Debug.Assert(written == SHA256.HashSizeInBytes);

        stream.Position = 0; // reset stream position to the beginning

        using var reader = new StreamReader(stream);

        this.ConfigFileRead(repo, file, level, depth, reader);
        return true;
    }

    private void ConfigFileRead(
        GitRepository? repo,
        ConfigFile file,
        GitConfigLevel level,
        int depth,
        TextReader reader)
    {
        Debug.Assert(depth >= 0);

        if (depth >= MaxIncludeDepth)
        {
            throw new GitConfigException("Maximum config include depth reached!");
        }

        var parser = new GitConfigParser(reader, file.Path);

        var callbacks = new ConfigFileParseCallbacks()
        {
            Config = this,
            ConfigFile = file,
            Depth = (uint)depth,
            Level = level,
            Repo = repo
        };

        // Included files add to the entries of the file including them; only a top-level read starts over
        if (depth == 0)
        {
            this._nameLookup.Clear();
            this._entries.Clear();
        }

        // The includes are re-discovered while parsing
        file.Includes.Clear();

        parser.Parse(callbacks);
    }

    private void ConfigFileWrite(string originalKey, string key, Regex? preparedRegex, string? value)
    {
        using var content = new ArrayPoolBufferWriter<char>(1024);
        GitFileBuffer? file = null;

        try
        {
            if (this._locked)
            {
                if (this._lockedContent != null)
                {
                    content.Write(this._lockedContent.AsSpan(0, this._lockedContentLength));
                }
            }
            else
            {
                file = new GitFileBuffer(this._file.Path, GitFileBuffer.Flags.HashSHA256, GitConfig.FileMode);

                StreamReader? stream = null;
                try
                {
                    stream = new StreamReader(this._file.Path);
                }
                catch (IOException e) when (e is FileNotFoundException or DirectoryNotFoundException)
                {
                    // Writing to a file that doesn't exist yet starts from empty content
                }

                if (stream != null)
                {
                    using (stream)
                    {
                        int read;
                        while ((read = stream.Read(content.GetSpan())) > 0)
                        {
                            content.Advance(read);
                        }
                    }
                }
            }

            var parser = new GitConfigParser(new MemoryTextReader(content.WrittenMemory), this._file.Path);

            int dot = key.LastIndexOf('.');
            Debug.Assert(dot >= 0);

            string name = key[(dot + 1)..], section = key[..dot];

            dot = originalKey.LastIndexOf('.');
            Debug.Assert(dot >= 0);

            string originalName = originalKey[(dot + 1)..], originalSection = originalKey[..dot];

            var callbacks = new ConfigFileModifyParseCallbacks()
            {
                OriginalSection = originalSection,
                OriginalName = originalName,
                Section = section,
                Name = name,
                PreparedRegex = preparedRegex,
                Value = value
            };

            parser.Parse(callbacks);

            if (this._locked)
            {
                var builder = callbacks.TextBuilder;
                int length = builder.Length;

                if (length > this._lockedContent!.Length)
                {
                    ArrayPool<char>.Shared.Return(this._lockedContent);
                    this._lockedContent = ArrayPool<char>.Shared.Rent(length);
                }

                Debug.Assert((uint)length <= (uint)this._lockedContent.Length);

                builder.CopyTo(0, this._lockedContent, 0, length);
                this._lockedContentLength = length;
            }
            else
            {
                using (var writer = new StreamWriter(file!.GetWriteStream(), leaveOpen: true))
                {
                    writer.Write(callbacks.TextBuilder);
                }

                file.Commit(this._file.Checksum);
                this._file.TimeStamp = DateTime.UtcNow;

                // Refresh from written data
                this.ConfigFileRead(
                    this._repository,
                    this._file,
                    this._level,
                    0,
                    new SequenceTextReader(callbacks.TextBuilder.ToReadOnlySequence()));
            }
        }
        finally
        {
            file?.Dispose();
        }
    }

    private ConfigListEntry? GetUnique(string key)
    {
        if (this._nameLookup.TryGetValue(key, out var value))
        {
            if (value.Multivar)
            {
                throw new GitConfigException("Entry is not unique due to being a multivar!");
            }

            if (value.Entry.IncludeDepth > 0)
            {
                throw new GitConfigException("Entry is not unique due to being included!");
            }

            return value.Entry;
        }

        return null;
    }

    private static readonly FrozenDictionary<char, char> _escapeCharLookup = InitEscapeChars();
    private static readonly SearchValues<char> _escapeSearch = SearchValues.Create(GitConfigParser.ConfigEscaped);

    private static FrozenDictionary<char, char> InitEscapeChars()
    {
        var dict = new Dictionary<char, char>();

        for (int i = 0; i < GitConfigParser.ConfigEscaped.Length; ++i)
        {
            dict.Add(GitConfigParser.ConfigEscaped[i], GitConfigParser.ConfigEscapes[i]);
        }

        return dict.ToFrozenDictionary();
    }

    internal static void EscapeValue(ReadOnlySpan<char> value, StringBuilder builder)
    {
        var searchValues = _escapeSearch;

        int idx = value.IndexOfAny(searchValues);
        if (idx < 0)
        {
            builder.Append(value);
            return;
        }

        int position = 0;

        do
        {
            if (idx > 0)
            {
                builder.Append(value[position..(position + idx)]);
                position += idx;
            }

            builder.Append('\\').Append(_escapeCharLookup[value[position]]);
            position += 1;

            idx = value.Slice(position).IndexOfAny(searchValues);
        }
        while (idx >= 0);

        if (position < value.Length)
        {
            builder.Append(value.Slice(position));
        }
    }

    internal static string EscapeValue(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "";
        }

        ReadOnlySpan<char> input = value;

        int idx = input.IndexOfAny(_escapeSearch);

        if (idx < 0)
        {
            return value;
        }

        var builder = new StringBuilder();
        int position = 0;

        do
        {
            if (idx > 0)
            {
                builder.Append(input[position..(position + idx)]);
                position += idx;
            }

            builder.Append('\\').Append(_escapeCharLookup[input[position]]);
            position += 1;

            idx = input.Slice(position).IndexOfAny(_escapeSearch);
        }
        while (idx >= 0);

        if (position < input.Length)
        {
            builder.Append(input.Slice(position));
        }

        return builder.ToString();
    }

    private void ThrowIfReadOnly()
    {
        if (this.IsReadOnly)
        {
            Throw();
        }

        static void Throw()
        {
            throw new InvalidOperationException("This backend is Read-Only!");
        }
    }

    private void AppendInternal(ConfigListEntry entry)
    {
        ref var map_head = ref CollectionsMarshal.GetValueRefOrAddDefault(_nameLookup, entry.Name, out bool exists);

        map_head.Entry = entry;
        map_head.Multivar = exists;

        this._entries.AddLast(entry);
    }

    /// <summary>
    /// A config file and the files it includes, with what is needed to tell whether any of them changed on disk.
    /// </summary>
    private sealed class ConfigFile(string path)
    {
        public readonly string Path = path;
        public DateTime TimeStamp;
        public Utilities.SHA256HashField Checksum;
        public readonly List<ConfigFile> Includes = [];

        public void Clear()
        {
            this.TimeStamp = default;
            this.Checksum = default;
            this.Includes.Clear();
        }

        public bool IsModified()
        {
            if (File.GetLastWriteTimeUtc(this.Path) != this.TimeStamp)
            {
                Span<byte> checksum = stackalloc byte[SHA256.HashSizeInBytes];

                using (var stream = TryOpenRead(this.Path))
                {
                    if (stream == null)
                    {
                        // A missing file is not a modification: the current entries are kept
                        return false;
                    }

                    int result = SHA256.HashData(stream, checksum);
                    Debug.Assert(result == SHA256.HashSizeInBytes);
                }

                if (!checksum.SequenceEqual(this.Checksum))
                {
                    return true;
                }
            }

            foreach (var include in this.Includes)
            {
                if (include.IsModified())
                {
                    return true;
                }
            }

            return false;
        }

        public ConfigFile AddInclude(string path)
        {
            var include = new ConfigFile(path);
            this.Includes.Add(include);
            return include;
        }
    }

    private sealed class ConfigFileParseCallbacks : GitConfigParser.ICallbacks
    {
        public GitRepository? Repo;
        public required ConfigFile ConfigFile;
        public required GitConfigFileBackend Config;
        public GitConfigLevel Level;
        public uint Depth;

        public void OnComment(GitConfigParser parser, ReadOnlySpan<char> line)
        {
        }

        public void OnEndOfFile(GitConfigParser parser, string? currentSection)
        {
        }

        public void OnSection(GitConfigParser parser, string currentSection, ReadOnlySpan<char> line)
        {
        }

        public void OnVariable(
            GitConfigParser parser,
            string? currentSection,
            string variableName,
            string? variableValue,
            ReadOnlySpan<char> line)
        {
            string name = currentSection == null ? variableName : string.Create(currentSection.Length + 1 + variableName.Length, (currentSection, variableName), (output, args) =>
            {
                var (section, varName) = args;

                section.CopyTo(output);
                output[section.Length] = '.';
                varName.ToLowerInvariant(output.Slice(section.Length + 1));
            });

            var entry = new ConfigListEntry(name, variableValue, "file", this.ConfigFile.Path, this.Depth, this.Level)
            {
                Backend = this.Config
            };

            this.Config.AppendInternal(entry);

            if (name == "include.path")
            {
                this.ParseInclude(variableValue);
            }
            else if (name.Length > IncludeIfText.Length + DotPathText.Length
                && name.StartsWith(IncludeIfText, StringComparison.Ordinal)
                && name.EndsWith(DotPathText, StringComparison.Ordinal))
            {
                this.ParseConditionalInclude(name, variableValue);
            }
        }

        private void ParseInclude(string? file)
        {
            // A valueless include.path includes nothing
            if (file == null)
            {
                return;
            }

            string directory = Path.GetDirectoryName(this.ConfigFile.Path)!;
            string path = IncludedPath(directory, file);

            // Recorded even when the file doesn't exist, so creating it later counts as a modification.
            // A missing file is otherwise ignored.
            var include = this.ConfigFile.AddInclude(path);

            _ = this.Config.ConfigFileRead(this.Repo, include, this.Level, (int)this.Depth + 1);
        }


        private static string IncludedPath(string dir, string path)
        {
            if (path.StartsWith("~/"))
            {
                // User's home directory
                return SystemDirectory.ExpandHomeDirectoryFile(path.AsSpan(2))
                    ?? throw new GitConfigException($"Cannot expand '{path}': the home directory could not be found!");
            }
            else
            {
                return PathUtilities.JoinUnrooted(path, dir, out _);
            }
        }

        internal static bool DoMatchGitdir(
            GitRepository repo,
            string configFile,
            string condition,
            bool caseInsensitive)
        {
            string pattern;

            if (condition.Length >= 2 && condition[0] is '.' or '~' && GitPath.IsDirectorySeparator(condition[1]))
            {
                if (condition[0] == '.')
                {
                    pattern = GitPath.PosixJoin(Path.GetDirectoryName(configFile), condition.AsSpan(2));
                }
                else
                {
                    pattern = SystemDirectory.ExpandHomeDirectoryFile(condition.AsSpan(2))!;
                }
            }
            else if (!Path.IsPathRooted(condition))
            {
                pattern = GitPath.PosixJoin("**", condition);
            }
            else
            {
                pattern = condition;
            }

            if (condition.Length > 0 && GitPath.IsDirectorySeparator(condition[^1]))
            {
                pattern = GitPath.PosixJoin(pattern, "**");
            }

            ReadOnlySpan<char> gitdir = repo.GetItemPath(GitRepositoryItemType.GitDir);

            if (gitdir.Length > 0 && GitPath.IsDirectorySeparator(gitdir[^1]))
            {
                gitdir = gitdir[..^1];
            }

            return WildMatch.Match(
                pattern,
                gitdir,
                WildMatch.Flags.PathName | (caseInsensitive ? WildMatch.Flags.CaseFold : 0)) == WildMatch.Result.Match;
        }

        private static bool ConditionalMatchOnBranch(GitRepository repo, string configFile, string condition)
        {
            // Don't use GitRepository.GetHead() here: looking up HEAD creates the ODB, which reads the repo's config (for keys
            // like core.precomposeUnicode). Parsing the config right now would then recurse endlessly.
            ReadOnlySpan<char> reference;
            string expectedPrefix;

            if (repo.ReferenceDatabaseType == GitReferenceDatabaseType.Reftable)
            {
                // Ask the reference database: a reftable's HEAD file is only a stub. The reftable backend
                // reads no config, unlike the files backend's constructor, so this doesn't recurse.
                using var backend = new GitReferenceDatabaseReftableBackend(repo);
                var head = backend.Lookup(Constants.GitHeadFile);

                if (head?.ReferenceType != GitReferenceType.Symbolic)
                {
                    return false;
                }

                reference = head.SymbolicTarget;
                expectedPrefix = Constants.RefsHeadsDir;
            }
            else
            {
                string headPath = Path.Join(repo.RepositoryPath, Constants.GitHeadFile);
                reference = File.ReadAllText(headPath).AsSpan().TrimEnd();
                expectedPrefix = Constants.GitSymRef + Constants.RefsHeadsDir;
            }

            if (!reference.StartsWith(expectedPrefix))
            {
                return false;
            }

            reference = reference.Slice(expectedPrefix.Length);

            if (condition.Length > 0 && GitPath.IsDirectorySeparator(condition[^1]))
            {
                condition = GitPath.PosixJoin(condition, "**");
            }

            return WildMatch.Match(condition, reference, WildMatch.Flags.PathName) == WildMatch.Result.Match;
        }

        private static readonly (string, Func<GitRepository, string, string, bool>)[] Conditions = [
            ("gitdir:", (repo, config, value) => DoMatchGitdir(repo, config, value, false)),
            ("gitdir/i:", (repo, config, value) => DoMatchGitdir(repo, config, value, true)),
            ("onbranch:", ConditionalMatchOnBranch)
        ];

        // Section names are lowercased by the parser
        private const string IncludeIfText = "includeif.";
        private const string DotPathText = ".path";

        private void ParseConditionalInclude(string section, string? file)
        {
            if (this.Repo == null || file == null)
            {
                return;
            }

            Debug.Assert(
                section.Length > IncludeIfText.Length + DotPathText.Length
                && section.StartsWith(IncludeIfText, StringComparison.Ordinal)
                && section.EndsWith(DotPathText, StringComparison.Ordinal));

            var condition = section.AsSpan()[IncludeIfText.Length..^DotPathText.Length];

            foreach ((string prefix, var match) in Conditions)
            {
                if (condition.StartsWith(prefix))
                {
                    if (match(this.Repo, this.ConfigFile.Path, condition.Slice(prefix.Length).ToString()))
                    {
                        this.ParseInclude(file);
                    }

                    break;
                }
            }
        }
    }

    private sealed class ConfigFileModifyParseCallbacks : GitConfigParser.ICallbacks
    {
        public required string OriginalSection, Section, OriginalName, Name;

        public required Regex? PreparedRegex;
        public required string? Value;

        public readonly StringBuilder TextBuilder;
        private readonly StringBuilder bufferedComments;

        private bool preparedRegexReplaced;
        private bool inSection;
        private bool valueWritten;

        public ConfigFileModifyParseCallbacks(int builderCapacity = 1024)
        {
            this.TextBuilder = new StringBuilder(builderCapacity);
            this.bufferedComments = new StringBuilder();
        }

        public void OnComment(GitConfigParser parser, ReadOnlySpan<char> line)
        {
            this.bufferedComments.Append(line);
            if (!line.EndsWith('\n'))
            {
                this.bufferedComments.Append('\n');
            }
        }

        public void OnEndOfFile(GitConfigParser parser, string? currentSection)
        {
            this.AppendAndClearComments();

            if ((this.PreparedRegex == null || !this.preparedRegexReplaced) && this.Value != null && !this.valueWritten)
            {
                if (currentSection == null || currentSection != this.Section)
                {
                    this.WriteSection(this.OriginalSection);
                }

                this.WriteValue();
            }
        }

        public void OnSection(GitConfigParser parser, string currentSection, ReadOnlySpan<char> line)
        {
            if (this.inSection && this.PreparedRegex == null && this.Value != null && !this.valueWritten)
            {
                this.WriteValue();
            }

            this.inSection = this.Section == currentSection;

            this.AppendAndClearComments();

            this.TextBuilder.Append(line);
            if (!line.EndsWith('\n'))
            {
                this.TextBuilder.Append('\n');
            }
        }

        public void OnVariable(
            GitConfigParser parser,
            string? currentSection,
            string variableName,
            string? variableValue,
            ReadOnlySpan<char> line)
        {
            this.AppendAndClearComments();

            // Variable names are ASCII, so they're compared ignoring case
            bool has_matched = this.inSection && string.Equals(this.Name, variableName, StringComparison.OrdinalIgnoreCase);

            if (has_matched && this.PreparedRegex != null)
            {
                has_matched = this.PreparedRegex.IsMatch(variableValue ?? "");
            }

            if (!has_matched)
            {
                this.TextBuilder.Append(line);

                if (!line.EndsWith('\n'))
                {
                    this.TextBuilder.Append('\n');
                }

                return;
            }

            if (this.valueWritten && this.PreparedRegex == null)
            {
                return;
            }

            this.preparedRegexReplaced = true;

            if (this.Value == null)
            {
                this.valueWritten = true;
                return;
            }

            this.WriteValue();
        }

        private void WriteSection(string section)
        {
            var builder = this.TextBuilder;
            int dot = section.IndexOf('.');

            builder.Append('[');

            if (dot < 0)
            {
                builder.Append(section);
            }
            else
            {
                builder.Append(section.AsSpan(0, dot));
                builder.Append(" \"");

                EscapeValue(section.AsSpan(dot + 1), builder);

                builder.Append('"');
            }

            builder.Append("]\n");
        }

        private void WriteValue()
        {
            string? value = this.Value;
            bool shouldQuote = ShouldQuoteValue(value);

            var builder = this.TextBuilder;
            builder.Append($"\t{this.OriginalName} = ");

            if (shouldQuote)
            {
                builder.Append('"').Append(value).Append('"');
            }
            else
            {
                builder.Append(value);
            }

            builder.Append('\n');
            this.valueWritten = true;
        }

        private static bool ShouldQuoteValue(string? value)
        {
            if (string.IsNullOrEmpty(value)
                || char.IsWhiteSpace(value[0])
                || char.IsWhiteSpace(value[^1]))
            {
                return true;
            }

            return value.ContainsAny(';', '#');
        }

        private void AppendAndClearComments()
        {
            var comments = this.bufferedComments;

            this.TextBuilder.Append(comments);
            comments.Clear();
        }
    }
}