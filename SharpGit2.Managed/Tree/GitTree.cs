using System.Buffers;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text;

using CommunityToolkit.HighPerformance.Buffers;

using JetBrains.Annotations;

using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.ObjectDB;

using ValueCollections;

using StatMode = Mono.Unix.Native.FilePermissions;

namespace SharpGit2.Managed.Tree;

[PublicAPI]
public sealed class GitTree : GitObject
{
    internal const StatMode S_IFGITLINK = (StatMode)0xE000;

    private Dictionary<string, GitTreeEntry>? _nameLookup;
    private GitValueList<GitTreeEntry> _entryList = new();

    internal override GitObjectType ObjectType => GitObjectType.Tree;

    internal GitTree(in GitObjectID oid, GitRepository repository) : base(in oid, repository)
    {
    }

    public GitTreeEntry GetEntryByPath(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        if (path.StartsWith('/'))
        {
            throw new ArgumentException("Path may not start with '/'!");
        }

        return this.GetEntryByPath(path, path);
    }

    private GitTreeEntry GetEntryByPath(ReadOnlySpan<char> path, string originalPath)
    {
        if (this._nameLookup is null or { Count: 0 })
        {
            goto EntryDoesNotExist;
        }

        var lookup = this._nameLookup.GetAlternateLookup<ReadOnlySpan<char>>();

        int idx = path.IndexOf('/');
        var name = idx < 0 ? path : path.Slice(0, idx);

        if (!lookup.TryGetValue(name, out var entry))
        {
            goto EntryDoesNotExist;
        }

        if (idx < 0) // Nothing left in the path
        {
            return entry;
        }

        if (!entry.IsTree)
        {
            throw new GitTreeException($"The path up to '{name}' exists, but is not a tree!");
        }

        var nextPath = path[(idx + 1)..];

        if (nextPath.IsEmpty)
        {
            return entry;
        }

        return this.Repository.Objects.LookupTree(in entry.Oid).GetEntryByPath(nextPath, originalPath);

    EntryDoesNotExist:
        throw new GitTreeException($"The path '{originalPath}' does not exist in the given tree!");
    }

    /// <summary>
    /// Walks the tree and all of its subtrees, invoking <paramref name="callback"/> for every entry.
    /// </summary>
    /// <param name="mode">Whether the callback sees a tree before (<see cref="GitTreeWalkMode.Pre"/>) or after
    /// (<see cref="GitTreeWalkMode.Post"/>) its contents.</param>
    /// <param name="callback">
    /// Receives the path of the directory containing the entry (empty for the root, otherwise ending in <c>/</c>,
    /// e.g. <c>"src/"</c>) and the entry itself. Return a negative value to stop the entire walk, a positive value
    /// to skip the entry (and, for a tree, its contents) in <see cref="GitTreeWalkMode.Pre"/> mode, or zero to
    /// continue. Positive values are ignored in <see cref="GitTreeWalkMode.Post"/> mode.
    /// </param>
    public void Walk(GitTreeWalkMode mode, Func<string, GitTreeEntry, int> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);

        if (mode is not GitTreeWalkMode.Pre and not GitTreeWalkMode.Post)
        {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }

        _ = TreeWalk(this, "", mode == GitTreeWalkMode.Pre, callback);

        // Returns false if the callback asked for the whole walk to stop.
        static bool TreeWalk(GitTree tree, string path, bool preorder, Func<string, GitTreeEntry, int> callback)
        {
            foreach (var entry in tree._entryList.GetSpan())
            {
                if (preorder)
                {
                    int result = callback(path, entry);
                    if (result > 0) // skip this entry
                    {
                        continue;
                    }

                    if (result < 0) // stop iteration
                    {
                        return false;
                    }
                }

                if (entry.IsTree)
                {
                    var subtree = (GitTree)tree.Repository.ObjectLookup(in entry.Oid, GitObjectType.Tree);

                    if (!TreeWalk(subtree, string.Concat(path, entry.FileName, "/"), preorder, callback))
                    {
                        return false;
                    }
                }

                if (!preorder && callback(path, entry) < 0) // stop iteration
                {
                    return false;
                }
            }

            return true;
        }
    }

    public int EntryCount => this._entryList.Count;

    public GitTreeEntry this[int index] => this._entryList[index];

    public GitTreeEntry this[string name]
    {
        get
        {
            ArgumentException.ThrowIfNullOrEmpty(name);

            return this._nameLookup?[name] ?? throw new KeyNotFoundException();
        }
    }

    public GitTreeEntry? GetById(in GitObjectID id)
    {
        for (int i = 0; i < this._entryList.Count; ++i)
        {
            var entry = this._entryList[i];

            if (GitObjectID.Equals(in entry.Oid, in id))
            {
                return entry;
            }
        }

        return null;
    }

    public GitTreeEntry? GetByName(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        GitTreeEntry? entry = null;
        this._nameLookup?.TryGetValue(name, out entry); // Failing here just means we return null anyway
        return entry;
    }

    public GitTreeEntry? GetByName(ReadOnlySpan<char> name)
    {
        if (name.IsEmpty)
        {
            return null;
        }

        GitTreeEntry? value = null;
        _ = this._nameLookup?.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(name, out value);

        return value;
    }

    protected override bool TryPeelInternal([NotNullWhen(true)] out GitObject? peeledObject)
    {
        peeledObject = null;
        return false;
    }

    [PublicAPI]
    public sealed class Builder
    {
        public GitRepository Repository { get; }
        public int Count => this.Map.Count;

        private Dictionary<string, GitTreeEntry> Map;

        public Builder(GitRepository repo, GitTree? source = null)
        {
            ArgumentNullException.ThrowIfNull(repo);

            this.Repository = repo;
            this.Map = new Dictionary<string, GitTreeEntry>(8);

            // Entries already in a stored tree are not re-validated (no ODB reads, and legacy modes are preserved
            // as-is). Entries are immutable, so they can be shared with the source tree.
            if (source is { _nameLookup.Count: > 0 })
            {
                foreach (var entry in source._nameLookup.Values)
                {
                    this.Map[entry.FileName] = entry;
                }
            }
        }

        public GitTreeEntry Insert(string filename, in GitObjectID id, GitFileMode mode)
        {
            return this.Append(filename, in id, mode, true);
        }

        internal GitTreeEntry Append(string filename, in GitObjectID id, GitFileMode mode, bool validate)
        {
            if (validate)
            {
                CheckEntry(this.Repository, filename, in id, mode);
            }

            var entry = new GitTreeEntry(filename, in id, (StatMode)mode);
            this.Map[filename] = entry;

            return entry;
        }

        internal GitTreeEntry? Get(string filename)
        {
            return this.Map.TryGetValue(filename, out var value) ? value : null;
        }

        internal bool Remove(string filename)
        {
            return this.Map.Remove(filename);
        }

        public GitObjectID Write()
        {
            using var buffer = new ArrayPoolBufferWriter<byte>();

            return this.WriteWithBuffer(buffer);
        }

        internal GitObjectID WriteWithBuffer(IBuffer<byte> sharedBuffer)
        {
            try
            {
                this.WriteToBuffer(sharedBuffer);

                return this.Repository.ObjectDatabase.Write(sharedBuffer.WrittenSpan, GitObjectType.Tree);
            }
            finally
            {
                sharedBuffer.Clear();
            }
        }

        public void RemoveAll(Func<GitTreeEntry, bool> shouldRemovePredicate)
        {
            // Dictionary enumeration will throw if the collection is modified during enumeration.
            // Save the keys we want removed and remove them after we're done finding everything.
            List<string> toRemove = [];

            foreach (var pair in this.Map)
            {
                if (shouldRemovePredicate(pair.Value))
                {
                    toRemove.Add(pair.Key);
                }
            }

            foreach (string key in toRemove)
            {
                this.Map.Remove(key);
            }
        }

        public void Clear()
        {
            this.Map.Clear();
        }

        private void WriteToBuffer(IBufferWriter<byte> buffer)
        {
            int oidSize = this.Repository.ObjectIdType.HashSize;

            foreach (var entry in this.Map.Values.Order())
            {
                // Write the raw file mode in octal format
                uint value = (uint)entry.FileModeRaw;

                var span = buffer.GetSpan(12);

                int length = 0;
                do
                {
                    span[length++] = (byte)(48UL /*0x30*/ + (value & 7UL));
                    value >>= 3;
                }
                while (value != 0UL);

                span.Slice(0, length).Reverse();
                span[length++] = (byte)' ';

                int maxNameLen = Encoding.UTF8.GetMaxByteCount(entry.FileName.Length);

                if (span.Length - length < maxNameLen + 1)
                {
                    buffer.Advance(length);
                    length = 0;
                    span = buffer.GetSpan(maxNameLen + 1);
                }

                length += Encoding.UTF8.GetBytes(entry.FileName, span.Slice(length));

                span[length++] = 0;

                var oidSpan = ((ReadOnlySpan<byte>)entry.Oid.Id).Slice(0, oidSize);
                if (oidSpan.TryCopyTo(span.Slice(length)))
                {
                    buffer.Advance(length + oidSize);
                }
                else
                {
                    buffer.Advance(length);

                    span = buffer.GetSpan(oidSpan.Length);

                    oidSpan.CopyTo(span);

                    buffer.Advance(oidSpan.Length);
                }
            }
        }
    }

    internal static void AppendEntry(
        Builder builder,
        string filename,
        in GitObjectID oid,
        GitFileMode filemode,
        bool validate)
    {
        builder.Append(filename, in oid, filemode, validate);
    }

    internal static int WriteTree(
        GitRepository repository,
        GitIndex index,
        ReadOnlySpan<char> directoryName,
        int start,
        IBuffer<byte> sharedBuffer,
        out GitObjectID oid)
    {
        var cache = index.Tree?.Get(directoryName);
        if (cache is { EntryCount: >= 0 })
        {
            oid = cache.Oid;
            return FindNextDir(directoryName, index, start);
        }

        var builder = new Builder(repository);
        int entryCount = index.EntryCount;

        // The index has no directory entries, so directories are found from the entry paths here,
        // and the loop keeps track of the current position.
        for (int i = start; i < entryCount; ++i)
        {
            var entry = index[i];

            string entryPath = entry.Path;
            if (!entryPath.StartsWith(directoryName, StringComparison.Ordinal)
                || (directoryName.Length > 0
                    && ((uint)directoryName.Length >= (uint)entryPath.Length
                        || entryPath[directoryName.Length] != '/')))
            {
                start = i;
                break;
            }

            int fileNameStart = directoryName.Length;
            if ((uint)fileNameStart < (uint)entryPath.Length && entryPath[fileNameStart] == '/')
            {
                fileNameStart += 1;
            }

            int nextSlash = entryPath.AsSpan(fileNameStart).IndexOf('/');
            if (nextSlash >= 0)
            {
                nextSlash += fileNameStart;
                var subDir = entryPath.AsSpan(0, nextSlash);

                int result = WriteTree(repository, index, subDir, i, sharedBuffer, out var subOid);

                i = result - 1;

                var fileName = Path.GetFileName(subDir);

                AppendEntry(builder, fileName.ToString(), in subOid, GitFileMode.Tree, true);
            }
            else
            {
                AppendEntry(builder, Path.GetFileName(entryPath), in entry.Id, (GitFileMode)entry.Mode, true);
            }
        }

        oid = builder.WriteWithBuffer(sharedBuffer);
        return start;

        static int FindNextDir(ReadOnlySpan<char> directoryName, GitIndex index, int start)
        {
            int entryCount = index.EntryCount, i = start;
            for (; i < entryCount; ++i)
            {
                var entry = index[i];
                string entryPath = entry.Path;

                if (!entryPath.StartsWith(directoryName, StringComparison.Ordinal)
                    || (directoryName.Length > 0
                        && ((uint)directoryName.Length >= (uint)entryPath.Length
                            || entryPath[directoryName.Length] != '/')))
                {
                    break;
                }
            }

            return i;
        }
    }

    internal static GitObjectID WriteIndex(GitIndex index, GitRepository repository)
    {
        if (index.HasConflicts())
        {
            throw new GitIndexException("Cannot create a tree from a not-fully-merged index!");
        }

        if (index.Tree is { EntryCount: >= 0 } cache)
        {
            return cache.Oid;
        }

        bool old_ignore_case = index.IgnoreCase;
        if (old_ignore_case)
        {
            index.SetIgnoreCase(false);
        }

        int ret;
        GitObjectID oid;

        using (var buffer = new ArrayPoolBufferWriter<byte>())
        {
            ret = WriteTree(repository, index, "", 0, buffer, out oid);
        }

        if (old_ignore_case)
        {
            index.SetIgnoreCase(true);
        }

        index.Tree = null;

        var tree = repository.Objects.LookupTree(in oid);

        index.Tree = GitTreeCache.ReadTree(tree, index.OidType);

        return oid;
    }

    internal override void Parse(ReadOnlySpan<byte> data, GitObjectIDType oidType)
    {
        if (!TryParse(data, oidType, this, out string? error))
        {
            throw GetTreeParseException(error);
        }
    }

    internal override void Parse(GitOdbObject obj, GitObjectIDType oidType)
    {
        Debug.Assert(GitObjectID.Equals(in this.Oid, in obj.Oid));

        this.Parse(obj.RawObject.Data.AsSpan(), oidType);
    }

    /// <summary>
    /// Checks that <paramref name="data"/> is a well-formed tree, without creating any objects.
    /// </summary>
    internal static bool IsValid(ReadOnlySpan<byte> data, GitObjectIDType oidType)
    {
        return TryParse(data, oidType, null, out _);
    }

    /// <summary>
    /// The tree grammar, shared by parsing and validation so the two cannot disagree.
    /// </summary>
    /// <param name="target">
    /// The tree to fill in, or <see langword="null"/> to only check the syntax. Nothing is allocated in that case.
    /// </param>
    private static bool TryParse(
        ReadOnlySpan<byte> data,
        GitObjectIDType oidType,
        GitTree? target,
        [NotNullWhen(false)] out string? error)
    {
        int oidSize = oidType.HashSize;

        Dictionary<string, GitTreeEntry>? entries = null;

        if (target != null)
        {
            entries = target._nameLookup;

            if (entries is null)
            {
                // Tree entry names are case-sensitive (byte-wise) in git, regardless of platform or core.ignorecase.
                entries = new Dictionary<string, GitTreeEntry>(StringComparer.Ordinal);
                target._nameLookup = entries;
            }
            else
            {
                entries.Clear();
            }

            target._entryList.Clear();
        }

        while (!data.IsEmpty)
        {
            if (!TryParseMode(ref data, out ushort mode))
            {
                error = "Can't parse file mode!";
                return false;
            }

            if (data.IsEmpty || data[0] != ' ')
            {
                error = "Missing space after file mode!";
                return false;
            }

            data = data.Slice(1);

            int nullIdx = data.IndexOf((byte)0);

            if (nullIdx < 0)
            {
                error = "Object is corrupted!";
                return false;
            }

            if (nullIdx is 0 or > ushort.MaxValue)
            {
                error = "Can't parse filename!";
                return false;
            }

            var fileName = data[..nullIdx];

            data = data.Slice(nullIdx + 1);

            if (data.Length < oidSize)
            {
                error = "Can't parse OID!";
                return false;
            }

            if (target != null)
            {
                var entry = new GitTreeEntry(
                    Encoding.UTF8.GetString(fileName),
                    new GitObjectID(oidType, data[..oidSize]),
                    (StatMode)mode);

                // A corrupt tree may contain duplicate names; keep the first for name lookups (the entry list retains all).
                entries!.TryAdd(entry.FileName, entry);
                target._entryList.Add(entry);
            }

            data = data.Slice(oidSize);
        }

        if (target != null)
        {
            target._entryList.TrimExcess();
            entries!.TrimExcess();
        }

        error = null;
        return true;
    }

    private static bool TryParseMode(ref ReadOnlySpan<byte> buffer, out ushort mode)
    {
        var span = buffer;
        mode = 0;

        if (span.IsEmpty
            || Utilities.IsSpace(span[0])
            || !Utilities.TryParseInt32(span, out int value, out int consumed, 8)
            || unchecked((uint)value) > ushort.MaxValue)
        {
            return false;
        }

        buffer = span.Slice(consumed);
        mode = (ushort)value;
        return true;
    }

    private static bool IsValidFileMode(GitFileMode mode)
    {
        return mode is GitFileMode.Tree or GitFileMode.Blob or GitFileMode.BlobExecutable or GitFileMode.Link
            or GitFileMode.Commit;
    }

    private static bool IsValidEntryName(GitRepository repo, string filename)
    {
        const GitPath.ValidationFlags flags =
            GitPath.ValidationFlags.RejectTraversal | GitPath.ValidationFlags.RejectDotGit | GitPath.ValidationFlags.RejectSlash;

        return !string.IsNullOrEmpty(filename)
            && GitPath.PathStringIsValid(repo, filename, 0, flags);
    }

    private static void CheckEntry(GitRepository repo, string filename, in GitObjectID id, GitFileMode filemode)
    {
        if (!IsValidFileMode(filemode))
        {
            throw GetTreeInsertException("Invalid file mode for file!");
        }

        if (!IsValidEntryName(repo, filename))
        {
            throw GetTreeInsertException("Invalid entry name for a tree entry!");
        }

        if (id.IsZero)
        {
            throw GetTreeInsertException("Invalid Null OID!");
        }

        if (filemode != GitFileMode.Commit
            && !repo.IsValidObjectId(in id, filemode switch {
                GitFileMode.Tree => GitObjectType.Tree,
                _ => GitObjectType.Blob
            }))
        {
            throw GetTreeInsertException("Invalid Object Specified!");
        }
    }

    private struct TreeStackEntry
    {
        public Builder Builder;
        public GitTree? Tree;
        public string Name;
    }

    /// <summary>
    /// Creates a new tree by applying <paramref name="updates"/> to <paramref name="baseline"/>, and returns its ID.
    /// </summary>
    /// <param name="repository">The repository the trees are written to.</param>
    /// <param name="baseline">The tree to start from, or <see langword="null"/> to start from an empty tree.</param>
    /// <param name="updates">
    /// The changes to make. Paths use <c>/</c> as the separator, may be given in any order, and must be unique.
    /// Missing intermediate directories are created by an insert, and directories left empty by a removal are pruned.
    /// </param>
    /// <exception cref="GitTreeException">
    /// A path conflicts with an existing entry (file where a directory is needed, or the reverse), a removed entry
    /// does not exist, or a path is given more than once.
    /// </exception>
    public static GitObjectID CreateUpdated(
        GitRepository repository,
        GitTree? baseline,
        params ReadOnlySpan<GitTreeUpdate> updates)
    {
        ArgumentNullException.ThrowIfNull(repository);

        var sortedUpdates = updates.ToArray();

        foreach (var update in sortedUpdates)
        {
            ArgumentException.ThrowIfNullOrEmpty(update.Path, nameof(updates));
        }

        Array.Sort(sortedUpdates, static (x, y) => string.CompareOrdinal(x.Path, y.Path));

        for (int i = 1; i < sortedUpdates.Length; ++i)
        {
            if (string.Equals(sortedUpdates[i - 1].Path, sortedUpdates[i].Path, StringComparison.Ordinal))
            {
                throw new GitTreeException("Duplicate entries given for update!");
            }
        }

        InlineArray8<TreeStackEntry> initialStackBuffer = default;

        using var stack = ValueStack<TreeStackEntry>.FromBuffer(initialStackBuffer);

        stack.Push(new TreeStackEntry()
        {
            Builder = new Builder(repository, baseline),
            Tree = baseline,
            Name = ""
        });

        for (int i = 0; i < sortedUpdates.Length; ++i)
        {
            var update = sortedUpdates[i];
            int commonPrefix = 0, stepsUp = 0;

            if (i > 0)
            {
                ReadOnlySpan<char> lastPath = sortedUpdates[i - 1].Path;
                commonPrefix = GitPath.CommonDirectoryLength(update.Path, lastPath);

                stepsUp = lastPath.Slice(commonPrefix).Count('/');
            }

            // Leave the directories the previous update was in that this one is not, writing them out as we go.
            for (int j = 0; j < stepsUp; ++j)
            {
                var popped = stack.Pop();
                CreatePoppedTree(stack.Peek(), popped);
            }

            // Descend into every directory component (but not the final name, which is what is being updated).
            var path = update.Path.AsSpan(commonPrefix);
            int slash;
            while ((slash = path.IndexOf('/')) >= 0)
            {
                var component = path.Slice(0, slash);
                var last = stack.Peek();

                var entry = last.Tree?.GetByName(component) ?? last.Builder.Get(component.ToString());

                if (entry != null && entry.Type != GitObjectType.Tree)
                {
                    throw new GitTreeException("D/F conflict when updating tree!");
                }

                // A directory that does not exist yet starts out empty.
                var nextTree = entry != null
                    ? (GitTree)repository.ObjectLookup(in entry.Oid, GitObjectType.Tree)
                    : null;

                stack.Push(new TreeStackEntry()
                {
                    Tree = nextTree,
                    Builder = new Builder(repository, nextTree),
                    Name = component.ToString()
                });

                path = path.Slice(slash + 1);
            }

            // Now at the directory that holds the entry to update; `path` is the entry's name.
            string baseName = path.ToString();
            var current = stack.Peek();

            switch (update.Action)
            {
                case GitTreeUpdateAction.InsertOrUpdate:
                {
                    var existing = current.Builder.Get(baseName);
                    var newType = ObjectTypeFromFilemode(update.FileMode);

                    if (existing != null && existing.Type != newType)
                    {
                        throw new GitTreeException(
                            $"Cannot replace '{existing.Type}' with '{newType}' at '{update.Path}'");
                    }

                    current.Builder.Insert(baseName, in update.Id, update.FileMode);
                    break;
                }
                case GitTreeUpdateAction.Remove:
                {
                    if (!current.Builder.Remove(baseName))
                    {
                        throw new GitTreeException($"Failed to remove '{update.Path}': it is not in the tree!");
                    }

                    break;
                }
                default:
                    throw new ArgumentException("Unknown action for update!", nameof(updates));
            }
        }

        // Write everything that is still on the stack, innermost first, and then the root.
        var final = stack.Pop();
        while (stack.TryPop(out var parent))
        {
            CreatePoppedTree(parent, final);
            final = parent;
        }

        return final.Builder.Write();

        static void CreatePoppedTree(TreeStackEntry current, TreeStackEntry popped)
        {
            // A directory that ended up empty is removed from its parent instead of being written.
            if (popped.Builder.Count == 0)
            {
                current.Builder.Remove(popped.Name);
                return;
            }

            // Reject replacing a non-directory in the baseline with a directory.
            var toReplace = current.Tree?.GetByName(popped.Name);
            if (toReplace != null && toReplace.Type != GitObjectType.Tree)
            {
                throw new GitTreeException("D/F conflict when updating tree!");
            }

            var newTree = popped.Builder.Write();
            current.Builder.Insert(popped.Name, in newTree, GitFileMode.Tree);
        }
    }

    private static Exception GetTreeParseException(string reason)
    {
        return new GitObjectDatabaseException("Failed to parse tree: " + reason);
    }

    private static Exception GetTreeInsertException(string reason)
    {
        return new GitObjectDatabaseException("Failed to insert entry: " + reason);
    }
}

public enum GitTreeWalkMode
{
    Pre = 0,
    Post
}

[PublicAPI]
public sealed class GitTreeEntry : IComparable<GitTreeEntry>
{
    public string FileName { get; }
    public StatMode FileModeRaw { get; }

    internal readonly GitObjectID Oid;

    internal GitTreeEntry(string filename, in GitObjectID id, StatMode fileMode)
    {
        this.FileName = filename;
        this.Oid = id;
        this.FileModeRaw = fileMode;
    }

    public bool IsSubmodule => (this.FileModeRaw & (StatMode)0xF000) == GitTree.S_IFGITLINK;

    public bool IsTree => this.FileModeRaw.IsDirectory;

    public ref readonly GitObjectID ObjectId => ref this.Oid;

    public GitObjectType Type
    {
        get
        {
            var fileMode = this.FileModeRaw;
            return (fileMode & (StatMode)0xF000) == GitTree.S_IFGITLINK
                ? GitObjectType.Commit
                : fileMode.IsDirectory
                    ? GitObjectType.Tree
                    : GitObjectType.Blob;
        }
    }

    public GitFileMode FileMode => NormalizeFileMode((ushort)this.FileModeRaw);

    public int CompareTo(GitTreeEntry? other)
    {
        return GitPath.ComparePaths(this.FileName, this.IsTree, other!.FileName, other.IsTree, true);
    }

    public GitObject ToObject(GitRepository repo)
    {
        return repo.Objects.Lookup(in this.Oid, GitObjectType.Any);
    }

    private static GitFileMode NormalizeFileMode(ushort mode)
    {
        int modeType = mode & 0xf000;

        if (modeType == (int)GitFileMode.Tree)
        {
            return GitFileMode.Tree;
        }

        const UnixFileMode executePerms =
            UnixFileMode.GroupExecute | UnixFileMode.OtherExecute | UnixFileMode.UserExecute;

        if (((UnixFileMode)mode & executePerms) != 0)
        {
            return GitFileMode.BlobExecutable;
        }

        if (modeType == (int)GitFileMode.Commit)
        {
            return GitFileMode.Commit;
        }

        if (modeType == (int)GitFileMode.Link)
        {
            return GitFileMode.Link;
        }

        return GitFileMode.Blob;
    }
}