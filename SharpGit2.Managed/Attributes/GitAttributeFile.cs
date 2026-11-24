using System.Runtime.CompilerServices;
using System.Text;

using SharpGit2.Managed.Config;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Attributes;

/// <summary>Where attributes are read from when looking them up.</summary>
[Flags]
public enum GitAttributeCheckFlags : uint
{
    /// <summary>
    /// Which attribute sources to read, and in which order: the working directory, the index, or both.
    /// <br/><br/>
    /// Attribute files can be read from the working directory (if there is one) and from the index (if there is one).
    /// The flags choose where to look and in which order.
    /// <br/><br/>
    /// Git usually checks the working directory first, then the index. During a checkout it checks the index first.
    /// It uses the index alone when creating an archive, or for a bare repository with an index given.
    /// </summary>
    FileThenIndex = 0,

    ///<inheritdoc cref="FileThenIndex"/>
    IndexThenFile = 1,

    ///<inheritdoc cref="FileThenIndex"/>
    IndexOnly = 1 << 1,

    /// <summary>
    /// Extended attribute behavior: which system and commit sources are read.
    ///
    /// By default, attribute lookups also read the `gitattributes` file in the system directory (such as /etc).
    /// Setting <see cref="NoSystem"/> makes them skip that file.
    ///
    /// Setting <see cref="IncludeHead"/> reads attributes from the `.gitattributes` file in the HEAD commit.
    ///
    /// Setting <see cref="IncludeCommit"/> reads attributes from the `.gitattributes` file of a given commit.
    /// </summary>
    NoSystem = 1 << 2,

    ///<inheritdoc cref="NoSystem"/>
    IncludeHead = 1 << 3,

    ///<inheritdoc cref="NoSystem"/>
    IncludeCommit = 1 << 4
}

internal sealed class GitAttributeFile
{
    public readonly Lock Lock = new();
    public Entry? EntryInstance;
    public Source SourceInstance;
    public GitValueList<GitAttributeRule> Rules = new();
    public bool NonExistant;
    public int SessionKey;

    // These two fields are the cache breakers: the id for index, HEAD and commit sources, and the stamp for files.
    public GitObjectID cache_data_oid;
    public GitFileStamp cache_data_stamp;

    public GitAttributeFile(Entry? entry, in Source source)
    {
        this.EntryInstance = entry;
        this.SourceInstance = source;
    }

    public void ClearRules(bool need_lock)
    {
        // Clears the rules of the file

        if (need_lock)
        {
            lock (this.Lock)
            {
                this.Rules.Clear();
            }
        }
        else
        {
            this.Rules.Clear();
        }
    }

    public bool OutOfDate(GitRepository repo, GitAttributeSession? attributeSession, in Source source)
    {
        // Whether the file has changed since it was loaded

        // Never out of date if just created in the same session; otherwise nonexistent files must be invalidated
        if (attributeSession != null && attributeSession.Key == this.SessionKey)
        {
            return false;
        }
        else if (this.NonExistant)
        {
            return true;
        }

        switch (this.SourceInstance.Type)
        {
            case SourceType.Memory:
                return false;

            case SourceType.File:
                try
                {
                    return this.cache_data_stamp.Check(this.EntryInstance!.FullPath);
                }
                catch (FileNotFoundException)
                {
                    // A failure here drops the file from the cache; loading it again does the same.
                    return true;
                }

            case SourceType.Index:
            {
                // A file that left the index can't be loaded anymore, which removes it from the cache.
                return !TryGetAttributeFileOidFromIndex(repo, this.EntryInstance!.Path, out var id)
                    || !GitObjectID.Equals(in this.cache_data_oid, in id);
            }

            case SourceType.Head:
                return !GitObjectID.Equals(in this.cache_data_oid, in repo.GetHeadTree().ObjectID);

            case SourceType.Commit:
                return !GitObjectID.Equals(
                    in this.cache_data_oid,
                    in repo.Objects.LookupCommit(in source.CommitId).GetTree().ObjectID);

            default:
                throw new InvalidOperationException($"Invalid file source {this.SourceInstance.Type}");
        }
    }

    /// <summary>
    /// Looks up one attribute's value in the rules of the file.
    /// </summary>
    public bool TryLookupOne(in GitAttributePath path, string attribute, out GitAttributeValue value)
    {
        uint hash = GitAttributeAssignment.HashName(attribute);

        // Visits the matching rules in reverse order
        for (int i = this.Rules.Count - 1; i >= 0; --i)
        {
            ref var rule = ref this.Rules[i];

            if (rule.IsMatch(in path) && GitAttributeRule.FindAssignment(rule.Assigns!, hash, attribute, out int position))
            {
                value = rule.Assigns![position].ToValue();
                return true;
            }
        }

        value = default;
        return false;
    }

    private static bool TryGetAttributeFileOidFromIndex(GitRepository repo, string path, out GitObjectID id)
    {
        // The object id of the attribute file in the index
        var index = repo.GetIndexIfAvailable();

        if (index == null || !index.TryFindPosition(path, 0, out int pos))
        {
            id = default;
            return false;
        }

        id = index[pos].Id;
        return true;
    }

    internal static GitAttributeFile? Load(
        GitRepository repo,
        GitAttributeSession? attributeSession,
        Entry entry,
        in Source source,
        Parser? parser,
        bool allow_macros)
    {
        // Loads the file from its source

        GitObjectID id = default;
        GitFileStamp stamp = default;
        bool nonexistent = false;
        byte[]? content = null;

        switch (source.Type)
        {
            case SourceType.Memory:
                // An in-memory attribute file has no data to read
                break;

            case SourceType.Index:
            {
                if (!TryGetAttributeFileOidFromIndex(repo, entry.Path, out id))
                {
                    return null;
                }

                var blob = repo.Objects.LookupBlob(in id);

                if (blob.RawSize > Constants.MaxAttributeFileSize)
                {
                    return null;
                }

                content = ReadBlob(blob);
                break;
            }

            case SourceType.File:
            {
                // For open or read errors (and a directory), pretend that the file doesn't exist.
                try
                {
                    if (Directory.Exists(entry.FullPath)
                        || new FileInfo(entry.FullPath).Length > Constants.MaxAttributeFileSize)
                    {
                        nonexistent = true;
                        break;
                    }

                    stamp.Check(entry.FullPath);
                    content = File.ReadAllBytes(entry.FullPath);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    nonexistent = true;
                }

                break;
            }

            case SourceType.Head:
            case SourceType.Commit:
            {
                var tree = source.Type == SourceType.Commit
                    ? repo.Objects.LookupCommit(in source.CommitId).GetTree()
                    : repo.GetHeadTree();

                id = tree.ObjectID;

                // A missing attributes file is cached as an empty file for the tree, to save looking again.
                if (TryGetTreeEntry(tree, entry.Path) is { } treeEntry)
                {
                    var blob = repo.Objects.LookupBlob(in treeEntry.ObjectId);

                    if (blob.RawSize > Constants.MaxAttributeFileSize)
                    {
                        return null;
                    }

                    content = ReadBlob(blob);
                }

                break;
            }

            default:
                throw new ArgumentException($"Unknown file source '{source.Type}'!");
        }

        var file = new GitAttributeFile(entry, in source);

        // Within one attribute session the cache isn't invalidated again
        if (attributeSession is not null)
        {
            file.SessionKey = attributeSession.Key;
        }

        parser?.Invoke(repo, file, Decode(content), allow_macros);

        // The cache breakers
        if (nonexistent)
        {
            file.NonExistant = true;
        }
        else if (source.Type is SourceType.Index or SourceType.Head or SourceType.Commit)
        {
            file.cache_data_oid = id;
        }
        else if (source.Type == SourceType.File)
        {
            file.cache_data_stamp = stamp;
        }

        return file;
    }

    private static GitTreeEntry? TryGetTreeEntry(GitTree tree, string path)
    {
        try
        {
            return tree.GetEntryByPath(path);
        }
        catch (GitTreeException)
        {
            return null;
        }
    }

    private static byte[] ReadBlob(GitBlob blob)
    {
        if (blob.TryGetSpan(out var span))
        {
            return span.ToArray();
        }

        using var stream = blob.GetContentStream();
        using var buffer = new MemoryStream();

        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    /// <summary>
    /// The content as text: UTF-8, skipping a UTF-8 BOM (no other BOMs are looked for).
    /// </summary>
    private static string Decode(byte[]? content)
    {
        if (content is null)
        {
            return "";
        }

        var span = content.AsSpan();

        if (span.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            span = span[3..];
        }

        int nul = span.IndexOf((byte)0);

        if (nul >= 0)
        {
            span = span[..nul];
        }

        return Encoding.UTF8.GetString(span);
    }

    /// <summary>
    /// Parses a file outside of any repository.
    /// </summary>
    public static GitAttributeFile LoadStandalone(string path)
    {
        path = Path.GetFullPath(path);

        var file = new GitAttributeFile(null, new Source(SourceType.File, path));

        ParseBuffer(null, file, Decode(File.ReadAllBytes(path)), true);

        file.EntryInstance = GitAttributeCache.CreateFileEntry(null, null, path);

        return file;
    }

    /// <summary>
    /// Parses the contents of an attribute file.
    /// </summary>
    public static void ParseBuffer(
        GitRepository? repo,
        GitAttributeFile attributes,
        ReadOnlySpan<char> data,
        bool allow_macros)
    {
        string? context = null;

        // A file in a subdirectory: its rules only apply there
        if (attributes.EntryInstance is not null
            && !Path.IsPathRooted(attributes.EntryInstance.Path)
            && attributes.EntryInstance.Path.EndsWith("/" + FileName, StringComparison.Ordinal))
        {
            context = attributes.EntryInstance.Path;
        }

        lock (attributes.Lock)
        {
            while (!data.IsEmpty)
            {
                // Parse the next line: a pattern followed by its attributes
                if (!GitAttributeFNMatch.TryParse(
                        ref data,
                        GitAttributeFNMatchFlags.AllowNegation | GitAttributeFNMatchFlags.AllowMacro,
                        context,
                        out var match))
                {
                    continue;
                }

                var assigns = new List<GitAttributeAssignment>();

                if (!GitAttributeRule.TryParseAssignments(ref data, repo, assigns))
                {
                    continue;
                }

                if (repo != null && repo.ConfigMapLookup(GitConfigMapItem.IgnoreCase) != 0)
                {
                    match.Flags |= GitAttributeFNMatchFlags.IgnoreCase;
                }

                var rule = new GitAttributeRule { Match = match, Assigns = assigns };

                if ((match.Flags & GitAttributeFNMatchFlags.Macro) != 0)
                {
                    // [Inherited] TODO: warning if a macro is found in a file below the repository root
                    if (!allow_macros)
                    {
                        continue;
                    }

                    repo?.AttributeCache.InsertMacro(in rule);
                }
                else
                {
                    attributes.Rules.Add(rule);
                }
            }
        }
    }

    public const string FileName = ".gitattributes";
    public const string FileNameInRepo = "attributes";
    public const string FileNameSystem = "gitattributes";
    public const string FileNameXDG = "attributes";

    public const int MaxFileSize = 100 * 1024 * 1024;

    public enum SourceType
    {
        Memory = 0,
        File = 1,
        Index = 2,
        Head = 3,
        Commit = 4
    }

    public struct Source(SourceType type, string filename, string? @base = null, GitObjectID commitId = default)
    {
        public SourceType Type = type;
        public string? Base = @base;
        public string? FileName = filename;
        public GitObjectID CommitId = commitId;
    }

    public sealed class Entry
    {
        public FileEntries File;
        public required string Path;
        public required string FullPath;

        [InlineArray(5)]
        public struct FileEntries
        {
            public GitAttributeFile? _element;
        }
    }

    public delegate void Parser(GitRepository repo, GitAttributeFile file, ReadOnlySpan<char> data, bool allow_macros);
}