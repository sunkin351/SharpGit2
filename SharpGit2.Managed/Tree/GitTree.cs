using System.Buffers;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Unicode;

using CommunityToolkit.HighPerformance.Buffers;

using JetBrains.Annotations;

using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;

using ValueCollections;

using StatMode = Mono.Unix.Native.FilePermissions;

namespace SharpGit2.Managed.Tree;

/// <summary>
/// A tree object: a directory listing, whose entries name blobs (files and symbolic links), trees (subdirectories)
/// and commits (submodules).
/// </summary>
/// <remarks>
/// Entries are in git's order: by the bytes of their names, a tree sorting as if its name ended with <c>/</c>. Use
/// <see cref="Builder"/> to create a tree.
/// </remarks>
[PublicAPI]
public sealed class GitTree : GitObject
{
    internal const StatMode S_IFGITLINK = (StatMode)0xE000;

    // Keyed by the raw name bytes, see GitTreeEntry for why.
    private Dictionary<ImmutableArray<byte>, GitTreeEntry>? _nameLookup;
    private GitValueList<GitTreeEntry> _entryList = new();

    internal GitTree(in GitObjectID oid, GitRepository repository) : base(in oid, repository)
    {
    }

    /// <summary>Finds an entry by its path, looking through the subtrees.</summary>
    /// <param name="path">The path of the entry relative to this tree, with <c>/</c> separators, such as <c>src/main.c</c>.</param>
    /// <returns>The entry.</returns>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty or starts with <c>/</c>.</exception>
    /// <exception cref="GitTreeException">The path doesn't exist, or goes through an entry that isn't a tree.</exception>
    public GitTreeEntry GetEntryByPath(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        if (path.StartsWith('/'))
        {
            throw new ArgumentException("Path may not start with '/'!");
        }

        return this.FindEntryByPath(path, out string? notTreeName)
            ?? throw new GitTreeException(notTreeName != null
                ? $"The path up to '{notTreeName}' exists, but is not a tree!"
                : $"The path '{path}' does not exist in the given tree!");
    }

    /// <summary>
    /// Like <see cref="GetEntryByPath(string)"/>, but a missing path (or one going through something that isn't a tree)
    /// returns <see langword="false"/> instead of throwing.
    /// </summary>
    internal bool TryGetEntryByPath(string path, [NotNullWhen(true)] out GitTreeEntry? entry)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        if (path.StartsWith('/'))
        {
            throw new ArgumentException("Path may not start with '/'!");
        }

        entry = this.FindEntryByPath(path, out _);
        return entry != null;
    }

    /// <param name="notTreeName">On failure, the name that exists but isn't a tree, if that's why.</param>
    /// <param name="path">The path of the entry relative to this tree.</param>
    private GitTreeEntry? FindEntryByPath(ReadOnlySpan<char> path, out string? notTreeName)
    {
        notTreeName = null;

        int idx = path.IndexOf('/');
        var name = idx < 0 ? path : path.Slice(0, idx);

        if (!GitTreeEntryNames.TryGet(this._nameLookup, name, out var entry))
        {
            return null;
        }

        if (idx < 0) // Nothing left in the path
        {
            return entry;
        }

        if (!entry.IsTree)
        {
            notTreeName = name.ToString();
            return null;
        }

        var nextPath = path[(idx + 1)..];

        if (nextPath.IsEmpty)
        {
            return entry;
        }

        return this.Repository.Objects.LookupTree(in entry.Oid).FindEntryByPath(nextPath, out notTreeName);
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
    /// <remarks>
    /// The path is text for display: a directory whose name is not valid UTF-8 (see
    /// <see cref="GitTreeEntry.IsFileNameValidUtf8"/>) appears with U+FFFD in its place. Use the entry's
    /// <see cref="GitTreeEntry.FileNameBytes"/> when the exact name matters.
    /// </remarks>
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

    /// <summary>The number of entries of the tree.</summary>
    public int EntryCount => this._entryList.Count;

    /// <summary>Gets an entry by its position, in git's order.</summary>
    /// <param name="index">The position of the entry, from 0 to <see cref="EntryCount"/> - 1.</param>
    public GitTreeEntry this[int index] => this._entryList[index];

    /// <summary>Gets an entry of this tree by its name.</summary>
    /// <param name="name">The name of the entry; not a path.</param>
    /// <exception cref="KeyNotFoundException">There is no entry named <paramref name="name"/>.</exception>
    public GitTreeEntry this[string name]
    {
        get
        {
            ArgumentException.ThrowIfNullOrEmpty(name);

            return this.GetByName(name) ?? throw new KeyNotFoundException();
        }
    }

    /// <summary>Finds the first entry of this tree pointing to an object.</summary>
    /// <param name="id">The id of the object.</param>
    /// <returns>The entry, or <see langword="null"/> if no entry points to <paramref name="id"/>.</returns>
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

    /// <summary>Finds an entry of this tree by its name.</summary>
    /// <param name="name">The name of the entry; not a path.</param>
    /// <returns>The entry, or <see langword="null"/> if there is no entry named <paramref name="name"/>.</returns>
    public GitTreeEntry? GetByName(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        return this.GetByName(name.AsSpan());
    }

    /// <summary>
    /// Finds an entry by its name as text. The name is compared as UTF-8 bytes, so it can only match an entry whose
    /// name is valid UTF-8; use <see cref="GetByName(ReadOnlySpan{byte})"/> for the others.
    /// </summary>
    public GitTreeEntry? GetByName(ReadOnlySpan<char> name)
    {
        return GitTreeEntryNames.TryGet(this._nameLookup, name, out var entry) ? entry : null;
    }

    /// <summary>
    /// Finds an entry by the exact bytes of its name, which may not be valid UTF-8.
    /// </summary>
    public GitTreeEntry? GetByName(ReadOnlySpan<byte> name)
    {
        return GitTreeEntryNames.TryGet(this._nameLookup, name, out var entry) ? entry : null;
    }

    /// <inheritdoc/>
    protected override bool TryPeelInternal([NotNullWhen(true)] out GitObject? peeledObject)
    {
        peeledObject = null;
        return false;
    }

    /// <summary>
    /// Builds a tree from a set of entries, to write it to the object database.
    /// </summary>
    /// <remarks>
    /// Entries are kept by name; inserting a name again replaces its entry.
    /// </remarks>
    [PublicAPI]
    public sealed class Builder
    {
        /// <summary>The repository the tree is written to.</summary>
        public GitRepository Repository { get; }
        /// <summary>The number of entries.</summary>
        public int Count => this.Map.Count;

        private Dictionary<ImmutableArray<byte>, GitTreeEntry> Map;

        /// <summary>Creates a builder, empty or with the entries of an existing tree.</summary>
        /// <param name="repo">The repository the tree is written to.</param>
        /// <param name="source">A tree whose entries the builder starts with, or <see langword="null"/> to start empty.</param>
        public Builder(GitRepository repo, GitTree? source = null)
        {
            ArgumentNullException.ThrowIfNull(repo);

            this.Repository = repo;
            this.Map = new Dictionary<ImmutableArray<byte>, GitTreeEntry>(8, GitTreeEntryNames.Comparer);

            // Entries already in a stored tree are not re-validated (no ODB reads, and legacy modes are preserved
            // as-is). Entries are immutable, so they can be shared with the source tree.
            if (source is { _nameLookup.Count: > 0 })
            {
                foreach (var entry in source._nameLookup.Values)
                {
                    this.Map[entry.FileNameBytes] = entry;
                }
            }
        }

        /// <summary>Adds an entry, or replaces the entry with the same name.</summary>
        /// <param name="filename">The name of the entry; it can't be empty, contain <c>/</c> or NUL, or be <c>.</c>, <c>..</c> or <c>.git</c>.</param>
        /// <param name="id">The id of the object the entry points to.</param>
        /// <param name="mode">
        /// The mode of the entry, which must match the type of the object: a blob for files and links, a tree, or a commit
        /// for a submodule (which doesn't have to exist).
        /// </param>
        /// <returns>The entry.</returns>
        /// <exception cref="GitObjectDatabaseException">
        /// The name or mode is invalid, the id is zero, or the object doesn't exist or doesn't match the mode.
        /// </exception>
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
            this.Map[entry.FileNameBytes] = entry;

            return entry;
        }

        internal GitTreeEntry Append(GitTreeEntryName name, in GitObjectID id, GitFileMode mode, bool validate)
        {
            if (name.Bytes.IsDefault)
            {
                return this.Append(name.Text, in id, mode, validate);
            }

            if (validate)
            {
                CheckEntry(this.Repository, name.Text, in id, mode);
            }

            var entry = new GitTreeEntry(name.Bytes, in id, (StatMode)mode);
            this.Map[entry.FileNameBytes] = entry;

            return entry;
        }

        internal GitTreeEntry? Get(ReadOnlySpan<char> filename)
        {
            return GitTreeEntryNames.TryGet(this.Map, filename, out var value) ? value : null;
        }

        internal bool Remove(ReadOnlySpan<char> filename)
        {
            return GitTreeEntryNames.Remove(this.Map, filename);
        }

        /// <summary>Writes the tree to the object database.</summary>
        /// <returns>The id of the tree.</returns>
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

        /// <summary>Removes the entries matching a predicate.</summary>
        /// <param name="shouldRemovePredicate">Returns <see langword="true"/> for the entries to remove.</param>
        public void RemoveAll(Func<GitTreeEntry, bool> shouldRemovePredicate)
        {
            // Dictionary enumeration will throw if the collection is modified during enumeration.
            // Save the keys we want removed and remove them after we're done finding everything.
            List<ImmutableArray<byte>> toRemove = [];

            foreach (var pair in this.Map)
            {
                if (shouldRemovePredicate(pair.Value))
                {
                    toRemove.Add(pair.Key);
                }
            }

            foreach (var key in toRemove)
            {
                this.Map.Remove(key);
            }
        }

        /// <summary>Removes all the entries.</summary>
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

                buffer.Advance(length);

                // The name is written exactly as stored, whether or not it is valid UTF-8.
                var name = entry.FileNameBytes.AsSpan();
                var oidSpan = ((ReadOnlySpan<byte>)entry.Oid.Id).Slice(0, oidSize);

                span = buffer.GetSpan(name.Length + 1 + oidSpan.Length);

                name.CopyTo(span);
                span[name.Length] = 0;
                oidSpan.CopyTo(span.Slice(name.Length + 1));

                buffer.Advance(name.Length + 1 + oidSpan.Length);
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

    /// <summary>
    /// Writes the entries of <paramref name="index"/> as trees to the object
    /// database of <paramref name="repository"/>, and fills the index's tree cache.
    /// </summary>
    internal static GitObjectID WriteIndex(GitIndex index, GitRepository repository)
    {
        if (index.HasConflicts())
        {
            throw new GitUnmergedException("cannot create a tree from a not fully merged index.");
        }

        if (index.Tree is { EntryCount: >= 0 } cache)
        {
            return cache.Oid;
        }

        // Trees are sorted case-sensitively, whatever the index does.
        var entries = index.GetCaseSensitiveView();

        GitObjectID oid;

        try
        {
            using var buffer = new ArrayPoolBufferWriter<byte>();

            WriteTree(repository, index.Tree, entries, "", 0, buffer, out oid);
        }
        finally
        {
            index.Tree = null;
        }

        var tree = repository.Objects.LookupTree(in oid);

        // Read the tree cache into the index
        index.Tree = GitTreeCache.ReadTree(tree, index.ObjectIdType);

        return oid;
    }

    /// <summary>
    /// Writes the tree of <paramref name="directoryName"/>, whose entries start at
    /// <paramref name="start"/>.
    /// </summary>
    /// <returns>The position after the entries of the directory.</returns>
    private static int WriteTree(
        GitRepository repository,
        GitTreeCache? treeCache,
        GitIndexSnapshot entries,
        ReadOnlySpan<char> directoryName,
        int start,
        IBuffer<byte> sharedBuffer,
        out GitObjectID oid)
    {
        int entryCount = entries.Count;

        var cache = treeCache?.Get(directoryName);
        if (cache is { EntryCount: >= 0 })
        {
            oid = cache.Oid;
            return FindNextDirectory(entries, directoryName, start);
        }

        var builder = new Builder(repository);
        int i;

        // The index doesn't have directories, so they're found from the paths, keeping track of the position.
        for (i = start; i < entryCount; ++i)
        {
            ref readonly var entry = ref entries[i];

            // Stop when leaving the directory. The separator check keeps a file such as "dirty.txt" from counting as being
            // inside a directory "dir", since its name only starts with the directory's name.
            if (!IsInDirectory(entry.Path, directoryName))
            {
                break;
            }

            int fileNameStart = directoryName.Length;
            if (fileNameStart < entry.Path.Length && entry.Path[fileNameStart] == '/')
            {
                fileNameStart++;
            }

            int nextSlash = entry.Path.IndexOf('/', fileNameStart);

            if (nextSlash >= 0)
            {
                // Write out the subtree
                var subDirectory = entry.Path.AsSpan(0, nextSlash);

                i = WriteTree(repository, treeCache, entries, subDirectory, i, sharedBuffer, out var subOid) - 1;

                builder.Append(GetName(in entry, fileNameStart, nextSlash), in subOid, GitFileMode.Tree, true);
            }
            else
            {
                builder.Append(GetName(in entry, fileNameStart, entry.Path.Length), in entry.Id, (GitFileMode)entry.Mode, true);
            }
        }

        oid = builder.WriteWithBuffer(sharedBuffer);
        return i;

        static int FindNextDirectory(GitIndexSnapshot entries, ReadOnlySpan<char> directoryName, int start)
        {
            int i = start;

            while (i < entries.Count && IsInDirectory(entries[i].Path, directoryName))
            {
                i++;
            }

            return i;
        }

        static bool IsInDirectory(string path, ReadOnlySpan<char> directoryName)
        {
            return path.AsSpan().StartsWith(directoryName, StringComparison.Ordinal)
                && (directoryName.IsEmpty || (path.Length > directoryName.Length && path[directoryName.Length] == '/'));
        }
    }

    /// <summary>
    /// The name between <paramref name="start"/> and <paramref name="end"/> in the path of an index entry, as the
    /// exact bytes for a path that isn't valid UTF-8.
    /// </summary>
    private static GitTreeEntryName GetName(in GitIndexEntry entry, int start, int end)
    {
        string name = entry.Path[start..end];

        if (entry.RawPath is not byte[] raw)
        {
            return new GitTreeEntryName(name, default);
        }

        // The separators are the same in the string and the bytes: find the same component in the bytes.
        int component = entry.Path.AsSpan(0, start).Count('/');
        var rest = raw.AsSpan();

        for (int c = 0; c < component; c++)
        {
            rest = rest[(rest.IndexOf((byte)'/') + 1)..];
        }

        int slash = rest.IndexOf((byte)'/');

        return new GitTreeEntryName(name, [.. slash < 0 ? rest : rest[..slash]]);
    }

    /// <summary>
    /// A tree entry name from an index path: the text, and the bytes when the text can't represent them.
    /// </summary>
    internal readonly record struct GitTreeEntryName(string Text, ImmutableArray<byte> Bytes);

    internal override void Parse(ReadOnlySpan<byte> data, GitObjectIDType oidType)
    {
        if (!TryParse(data, oidType, this, out string? error))
        {
            throw GetTreeParseException(error);
        }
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
    /// <param name="data">The content of the tree object.</param>
    /// <param name="oidType">The object ID type of the entries.</param>
    /// <param name="error">Why the data isn't a valid tree.</param>
    private static bool TryParse(
        ReadOnlySpan<byte> data,
        GitObjectIDType oidType,
        GitTree? target,
        [NotNullWhen(false)] out string? error)
    {
        int oidSize = oidType.HashSize;

        Dictionary<ImmutableArray<byte>, GitTreeEntry>? entries = null;

        if (target != null)
        {
            entries = target._nameLookup;

            if (entries is null)
            {
                // Tree entry names are case-sensitive (byte-wise) in git, regardless of platform or core.ignorecase.
                entries = new Dictionary<ImmutableArray<byte>, GitTreeEntry>(GitTreeEntryNames.Comparer);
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
                    ImmutableArray.Create(fileName),
                    new GitObjectID(oidType, data[..oidSize]),
                    (StatMode)mode);

                // A corrupt tree may contain duplicate names; keep the first for name lookups (the entry list retains all).
                entries!.TryAdd(entry.FileNameBytes, entry);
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

                var entry = last.Tree?.GetByName(component) ?? last.Builder.Get(component);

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

/// <summary>The order in which <see cref="GitTree.Walk"/> visits a tree and its contents.</summary>
public enum GitTreeWalkMode
{
    /// <summary>A tree is visited before its contents, which can be skipped.</summary>
    Pre = 0,
    /// <summary>A tree is visited after its contents.</summary>
    Post
}

/// <summary>
/// An entry of a <see cref="GitTree"/>.
/// </summary>
/// <remarks>
/// <para>
/// In git, an entry's name is a sequence of bytes, not text: it does not have to be valid UTF-8 (trees from before
/// UTF-8 became the norm, or made on systems using another encoding, contain names such as Latin-1 "café").
/// So an entry keeps the exact bytes of its name in <see cref="FileNameBytes"/>, and <see cref="FileName"/> is only
/// a decoded copy for display and for the common case of valid UTF-8. Names are compared, looked up, sorted and
/// written using the bytes, which avoids three problems that going through a string would cause:
/// </para>
/// <list type="number">
/// <item>
/// <description>
/// <b>Rewriting changes history.</b> Decoding replaces invalid bytes with U+FFFD, which encodes back to different
/// bytes. A tree read and written again, or updated with <see cref="GitTree.CreateUpdated"/>, would get a different
/// hash, with nothing to say why.
/// </description>
/// </item>
/// <item>
/// <description>
/// <b>Distinct names collapse.</b> Two names that differ only in invalid bytes decode to the same string, so a
/// string-keyed lookup would hide one of them and a builder would drop it.
/// </description>
/// </item>
/// <item>
/// <description>
/// <b>Wrong order.</b> Git sorts entries by their bytes. Comparing UTF-16 strings orders some characters differently
/// (for example U+FF5E before an emoji in UTF-8, but after it in UTF-16), which produces a tree git considers
/// unsorted.
/// </description>
/// </item>
/// </list>
/// </remarks>
[PublicAPI]
public sealed class GitTreeEntry : IComparable<GitTreeEntry>
{
    /// <summary>
    /// The name decoded as UTF-8, for display. If <see cref="IsFileNameValidUtf8"/> is <see langword="false"/>, invalid
    /// bytes have been replaced by U+FFFD, so this is not enough to identify the entry: use
    /// <see cref="FileNameBytes"/>.
    /// </summary>
    public string FileName { get; }

    /// <summary>
    /// The exact bytes of the entry's name, as stored in the tree.
    /// </summary>
    public ImmutableArray<byte> FileNameBytes { get; }

    /// <summary>
    /// Whether <see cref="FileNameBytes"/> is valid UTF-8, that is, whether <see cref="FileName"/> is exactly the name.
    /// </summary>
    public bool IsFileNameValidUtf8 { get; }

    /// <summary>The mode exactly as stored in the tree, which may be a legacy mode such as <c>100664</c>; see <see cref="FileMode"/>.</summary>
    public StatMode FileModeRaw { get; }

    internal readonly GitObjectID Oid;

    /// <summary>
    /// Creates an entry from a name given as text.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="filename"/> contains an unpaired surrogate, which has no UTF-8 encoding.</exception>
    internal GitTreeEntry(string filename, in GitObjectID id, StatMode fileMode)
    {
        this.FileName = filename;
        this.FileNameBytes = GitTreeEntryNames.Encode(filename, nameof(filename));
        this.IsFileNameValidUtf8 = true;
        this.Oid = id;
        this.FileModeRaw = fileMode;
    }

    /// <summary>
    /// Creates an entry from the bytes of its name, as read from a stored tree.
    /// </summary>
    internal GitTreeEntry(ImmutableArray<byte> filenameBytes, in GitObjectID id, StatMode fileMode)
    {
        var bytes = filenameBytes.AsSpan();

        this.FileNameBytes = filenameBytes;
        this.IsFileNameValidUtf8 = Utf8.IsValid(bytes);
        this.FileName = Encoding.UTF8.GetString(bytes);
        this.Oid = id;
        this.FileModeRaw = fileMode;
    }

    /// <summary>Whether the entry is a submodule (a gitlink pointing to a commit).</summary>
    public bool IsSubmodule => (this.FileModeRaw & (StatMode)0xF000) == GitTree.S_IFGITLINK;

    /// <summary>Whether the entry is a tree (a subdirectory).</summary>
    public bool IsTree => this.FileModeRaw.IsDirectory;

    /// <summary>The id of the object the entry points to.</summary>
    public ref readonly GitObjectID ObjectId => ref this.Oid;

    /// <summary>The type of the object the entry points to, from its mode: commit, tree or blob.</summary>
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

    /// <summary>The mode of the entry, normalized to one of the <see cref="GitFileMode"/> values.</summary>
    public GitFileMode FileMode => NormalizeFileMode((ushort)this.FileModeRaw);

    /// <summary>Compares entries in git's tree order: by the bytes of their names, with trees sorting as if their name ended with <c>/</c>.</summary>
    /// <param name="other">The entry to compare with.</param>
    /// <returns>A negative number, zero or a positive number as this entry sorts before, with or after <paramref name="other"/>.</returns>
    public int CompareTo(GitTreeEntry? other)
    {
        if (other is null)
        {
            return 1;
        }

        return GitTreeEntryNames.Compare(this.FileNameBytes.AsSpan(), this.IsTree, other.FileNameBytes.AsSpan(), other.IsTree);
    }

    /// <summary>Looks up the object the entry points to.</summary>
    /// <param name="repo">The repository holding the object.</param>
    /// <returns>The object.</returns>
    /// <exception cref="GitObjectNotFoundException">The object doesn't exist (as for a submodule commit).</exception>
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

/// <summary>
/// Handling of tree entry names, which are bytes (see <see cref="GitTreeEntry"/>).
/// </summary>
internal static class GitTreeEntryNames
{
    private const int StackLimit = 256;

    public static readonly NameComparer Comparer = new();

    /// <summary>
    /// Encodes a name as UTF-8, refusing a string that has no encoding (an unpaired surrogate) instead of silently
    /// replacing it with U+FFFD, which would write a different name than the one asked for.
    /// </summary>
    public static ImmutableArray<byte> Encode(string name, string paramName)
    {
        byte[]? rented = null;
        int max = Encoding.UTF8.GetMaxByteCount(name.Length);

        Span<byte> buffer = max <= StackLimit
            ? stackalloc byte[StackLimit]
            : (rented = ArrayPool<byte>.Shared.Rent(max));

        try
        {
            if (!TryEncode(name, buffer, out int written))
            {
                throw new ArgumentException(
                    "The name contains an unpaired surrogate and can not be encoded as UTF-8.",
                    paramName);
            }

            return ImmutableArray.Create<byte>(buffer.Slice(0, written));
        }
        finally
        {
            if (rented != null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    public static bool TryEncode(ReadOnlySpan<char> name, Span<byte> destination, out int written)
    {
        return Utf8.FromUtf16(name, destination, out _, out written, replaceInvalidSequences: false)
               == OperationStatus.Done;
    }

    /// <summary>
    /// Finds an entry by a name given as text. A name that has no UTF-8 encoding can not match anything.
    /// </summary>
    public static bool TryGet(
        Dictionary<ImmutableArray<byte>, GitTreeEntry>? entries,
        ReadOnlySpan<char> name,
        [NotNullWhen(true)] out GitTreeEntry? entry)
    {
        entry = null;

        if (entries is null or { Count: 0 } || name.IsEmpty)
        {
            return false;
        }

        byte[]? rented = null;
        int max = Encoding.UTF8.GetMaxByteCount(name.Length);

        Span<byte> buffer = max <= StackLimit
            ? stackalloc byte[StackLimit]
            : (rented = ArrayPool<byte>.Shared.Rent(max));

        try
        {
            return TryEncode(name, buffer, out int written)
                   && TryGet(entries, buffer.Slice(0, written), out entry);
        }
        finally
        {
            if (rented != null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    public static bool TryGet(
        Dictionary<ImmutableArray<byte>, GitTreeEntry>? entries,
        ReadOnlySpan<byte> name,
        [NotNullWhen(true)] out GitTreeEntry? entry)
    {
        entry = null;

        return entries is not (null or { Count: 0 })
               && !name.IsEmpty
               && entries.GetAlternateLookup<ReadOnlySpan<byte>>().TryGetValue(name, out entry);
    }

    public static bool Remove(Dictionary<ImmutableArray<byte>, GitTreeEntry> entries, ReadOnlySpan<char> name)
    {
        if (entries.Count == 0 || name.IsEmpty)
        {
            return false;
        }

        byte[]? rented = null;
        int max = Encoding.UTF8.GetMaxByteCount(name.Length);

        Span<byte> buffer = max <= StackLimit
            ? stackalloc byte[StackLimit]
            : (rented = ArrayPool<byte>.Shared.Rent(max));

        try
        {
            return TryEncode(name, buffer, out int written)
                   && entries.GetAlternateLookup<ReadOnlySpan<byte>>().Remove(buffer.Slice(0, written));
        }
        finally
        {
            if (rented != null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    /// <summary>
    /// Git's tree order: names are compared byte by byte, and where one is a prefix of the other, a directory
    /// continues as if its name were followed by <c>/</c> and anything else as if followed by a NUL.
    /// </summary>
    public static int Compare(ReadOnlySpan<byte> name1, bool isDirectory1, ReadOnlySpan<byte> name2, bool isDirectory2)
    {
        int length = Math.Min(name1.Length, name2.Length);
        int result = name1.Slice(0, length).SequenceCompareTo(name2.Slice(0, length));

        if (result != 0)
        {
            return result;
        }

        int next1 = length < name1.Length ? name1[length] : isDirectory1 ? '/' : 0;
        int next2 = length < name2.Length ? name2[length] : isDirectory2 ? '/' : 0;

        return next1.CompareTo(next2);
    }

    /// <summary>
    /// Compares names as raw bytes, also accepting a span as the key to avoid allocating one to look an entry up.
    /// </summary>
    public sealed class NameComparer :
        IEqualityComparer<ImmutableArray<byte>>,
        IAlternateEqualityComparer<ReadOnlySpan<byte>, ImmutableArray<byte>>
    {
        public bool Equals(ImmutableArray<byte> x, ImmutableArray<byte> y)
        {
            return x.AsSpan().SequenceEqual(y.AsSpan());
        }

        public int GetHashCode(ImmutableArray<byte> obj)
        {
            return GetHashCode(obj.AsSpan());
        }

        public bool Equals(ReadOnlySpan<byte> alternate, ImmutableArray<byte> other)
        {
            return alternate.SequenceEqual(other.AsSpan());
        }

        public int GetHashCode(ReadOnlySpan<byte> alternate)
        {
            var hash = new HashCode();
            hash.AddBytes(alternate);

            return hash.ToHashCode();
        }

        public ImmutableArray<byte> Create(ReadOnlySpan<byte> alternate)
        {
            return ImmutableArray.Create(alternate);
        }
    }
}
