using System.Buffers;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text;

using JetBrains.Annotations;

using SharpGit2.Managed.Config;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Index;

/// <summary>How the index compares its entries with the working directory, from the file system's abilities.</summary>
[Flags, PublicAPI]
public enum GitIndexCapabilities
{
    /// <summary>Read the capabilities from the configuration of the repository that owns the index.</summary>
    FromOwner = -1,

    /// <summary>Paths are case-sensitive, and the file system supports the executable bit and symbolic links.</summary>
    None = 0,
    /// <summary>Paths are compared without case (<c>core.ignorecase</c>).</summary>
    IgnoreCase = 1,
    /// <summary>The executable bit of files can't be trusted (<c>core.filemode</c> is false).</summary>
    NoFileMode = 2,
    /// <summary>The file system doesn't support symbolic links (<c>core.symlinks</c> is false).</summary>
    NoSymlinks = 4
}

/// <summary>
/// The index (staging area) of a repository.
/// </summary>
/// <remarks>
/// <para>
/// An index is not thread-safe. Enumerating it is safe while it changes: the enumerator works on a snapshot of the
/// entries, taken when the enumeration starts (the entries are copied on the next change, not up front).
/// </para>
/// <para>
/// Entries returned by <see langword="ref readonly"/> point into the index's storage, and may be stale or reused
/// after the index changes.
/// </para>
/// </remarks>
[PublicAPI]
public sealed partial class GitIndex : IEnumerable<GitIndexEntry>
{
    internal const int VersionDefault = 2;
    internal const int VersionMin = 2;
    internal const int VersionExtended = 3;
    internal const int VersionCompressed = 4;
    internal const int VersionMax = 4;

    internal GitRepository? Owner;
    internal GitFileStamp Stamp;
    internal GitTreeCache? Tree;

    internal bool IgnoreCase;
    internal bool DistrustFileMode;
    internal bool NoSymlinks;

    private readonly string? indexPath;
    private byte[] checksum = [];

    private List<GitIndexNameEntry> names = [];
    private bool namesSorted = true;

    // Always kept sorted by path.
    private readonly List<GitIndexReucEntry> reuc = [];

    // Unknown extensions, kept so they are written back. Sorted by signature.
    private readonly SortedDictionary<string, byte[]> extensions = new(StringComparer.Ordinal);

    private int version = VersionDefault;

    /// <summary>
    /// Creates an in-memory index, which can't be read or written.
    /// </summary>
    public GitIndex(GitObjectIDType objectIdType = GitObjectIDType.Default)
        : this(null, objectIdType, null)
    {
    }

    internal GitIndex(string? path, GitObjectIDType objectIdType, GitRepository? owner)
    {
        if (!Enum.IsDefined(objectIdType))
        {
            throw new ArgumentOutOfRangeException(nameof(objectIdType));
        }

        this.ObjectIdType = objectIdType;
        this.indexPath = path;
        this.Owner = owner;

        if (path != null)
        {
            this.IsOnDisk = System.IO.Path.Exists(path);
            this.Read(true);
        }
    }

    /// <summary>
    /// Opens the index file at <paramref name="path"/>. The file doesn't need to exist yet.
    /// </summary>
    /// <remarks>
    /// The index isn't attached to a repository, so operations that need one (like <see cref="WriteTree()"/>) fail.
    /// </remarks>
    public static GitIndex Open(string path, GitObjectIDType objectIdType = GitObjectIDType.Default)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        return new GitIndex(path, objectIdType, null);
    }

    /// <summary>The object ID type of the entries.</summary>
    public GitObjectIDType ObjectIdType { get; }

    /// <summary>The path of the index file, or <see langword="null"/> for an in-memory index.</summary>
    public string? Path => this.indexPath;

    /// <summary>The repository the index belongs to, if any.</summary>
    public GitRepository? Repository => this.Owner;

    /// <summary>Whether the index file existed when it was last read or written.</summary>
    public bool IsOnDisk { get; private set; }

    /// <summary>Whether the index has changes that weren't written yet.</summary>
    public bool IsDirty { get; private set; }

    internal ReadOnlySpan<byte> Checksum => this.checksum;

    /// <summary>
    /// The version of the index file format to write. Versions 2 and 3 are picked automatically (3 is only used when
    /// an entry needs extended flags); version 4 compresses paths.
    /// </summary>
    public int Version
    {
        get => this.version;
        set
        {
            if (value is < VersionMin or > VersionMax)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "invalid version number");
            }

            this.version = value;
        }
    }

    /// <summary>
    /// How the index compares its entries with the working directory; set <see cref="GitIndexCapabilities.FromOwner"/> to
    /// read them from the configuration of the repository.
    /// </summary>
    public GitIndexCapabilities Capabilities
    {
        get => (this.IgnoreCase ? GitIndexCapabilities.IgnoreCase : 0)
            | (this.DistrustFileMode ? GitIndexCapabilities.NoFileMode : 0)
            | (this.NoSymlinks ? GitIndexCapabilities.NoSymlinks : 0);
        set
        {
            // Applies the capabilities: when they come from the owner, the ignore case setting is read from its config.
            bool oldIgnoreCase = this.IgnoreCase;

            if (value == GitIndexCapabilities.FromOwner)
            {
                var repo = this.Owner ?? throw new GitIndexException("cannot access repository to set index caps");

                this.IgnoreCase = repo.ConfigMapLookup(GitConfigMapItem.IgnoreCase) != 0;
                this.DistrustFileMode = repo.ConfigMapLookup(GitConfigMapItem.FileMode) == 0;
                this.NoSymlinks = repo.ConfigMapLookup(GitConfigMapItem.Symlinks) == 0;
            }
            else
            {
                this.IgnoreCase = (value & GitIndexCapabilities.IgnoreCase) != 0;
                this.DistrustFileMode = (value & GitIndexCapabilities.NoFileMode) != 0;
                this.NoSymlinks = (value & GitIndexCapabilities.NoSymlinks) != 0;
            }

            if (oldIgnoreCase != this.IgnoreCase)
            {
                this.SetIgnoreCase(this.IgnoreCase);
            }
        }
    }

    #region Reading and writing

    /// <summary>
    /// Reads the index file again.
    /// </summary>
    /// <param name="force">
    /// Reload even if the file didn't change since it was read, which discards unsaved changes.
    /// Without it, the index is only reloaded when the file changed (unsaved changes are lost in that case too).
    /// </param>
    public void Read(bool force = false)
    {
        string path = this.indexPath ?? throw new GitIndexException("failed to read index: The index is in-memory only");

        this.IsOnDisk = System.IO.Path.Exists(path);

        if (!this.IsOnDisk)
        {
            if (force)
            {
                this.Clear();
            }

            this.IsDirty = false;
            return;
        }

        var stamp = this.Stamp;
        bool updated;

        try
        {
            // Only the checksum decides whether the index changed. The stamp is refreshed, but its result is not used.
            stamp.Check(path);
            updated = this.ChecksumChanged(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or GitIndexException)
        {
            throw new GitIndexException($"failed to read index: '{path}' no longer exists", e);
        }

        if (!updated && !force)
        {
            return;
        }

        byte[] buffer = File.ReadAllBytes(path);

        this.Tree = null;
        this.Clear();

        this.Parse(buffer);

        this.Stamp = stamp;
        this.IsDirty = false;
    }

    /// <summary>
    /// Reads the index file again. Refuses to drop unsaved changes when
    /// <see cref="GitOptions.UnsavedIndexSafety"/> is enabled.
    /// </summary>
    internal void ReadSafely()
    {
        if (GitOptions.UnsavedIndexSafety && this.IsDirty)
        {
            throw new GitIndexDirtyException("the index has unsaved changes that would be overwritten by this operation");
        }

        this.Read(false);
    }

    /// <summary>
    /// Writes the index to its file, through a lock file.
    /// </summary>
    /// <exception cref="GitIndexLockedException">Another writer holds the lock.</exception>
    public void Write()
    {
        this.TruncateRacilyClean();

        using var writer = new GitIndexWriter(this);

        writer.Commit();

        this.IsDirty = false;
    }

    /// <summary>
    /// Whether the checksum at the end of the index file differs from the checksum stored in the index.
    /// </summary>
    private bool ChecksumChanged(string path)
    {
        int checksumSize = this.ObjectIdType.HashSize;

        Span<byte> fileChecksum = stackalloc byte[GitObjectID.MaxByteSizeConst];
        fileChecksum = fileChecksum[..checksumSize];

        using var handle = File.OpenHandle(path);

        long length = RandomAccess.GetLength(handle);

        if (length < checksumSize || RandomAccess.Read(handle, fileChecksum, length - checksumSize) < checksumSize)
        {
            throw new GitIndexException("failed to read the index checksum");
        }

        return !fileChecksum.SequenceEqual(this.checksum);
    }

    /// <summary>
    /// Called by <see cref="GitIndexWriter"/> once the file is in place.
    /// </summary>
    internal void OnWritten(byte[] newChecksum)
    {
        try
        {
            this.Stamp.Check(this.indexPath!);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new GitOSException("could not read index timestamp", e);
        }

        this.IsDirty = false;
        this.IsOnDisk = true;
        this.checksum = newChecksum;
    }

    #endregion

    #region Trees

    /// <summary>
    /// Writes the index as a tree to the object database of its repository.
    /// </summary>
    public GitObjectID WriteTree()
    {
        var repo = this.Owner ?? throw new GitIndexException(
            "Failed to write tree. the index file is not backed up by an existing repository");

        return GitTree.WriteIndex(this, repo);
    }

    /// <summary>
    /// Writes the index as a tree to the object database of <paramref name="repository"/>.
    /// </summary>
    public GitObjectID WriteTree(GitRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);

        return GitTree.WriteIndex(this, repository);
    }

    /// <summary>
    /// Replaces the entries with the files of <paramref name="tree"/>, like <c>git read-tree</c>.
    /// The tree cache is filled from the tree.
    /// </summary>
    /// <remarks>
    /// An entry whose path, mode and id didn't change keeps its stat data (times, size, ...), so it isn't seen as
    /// modified. Everything else is reset, including the resolve-undo and conflict name data. The file isn't written.
    /// </remarks>
    /// <exception cref="GitIndexException">The tree has a path that is invalid in an index.</exception>
    public void ReadTree(GitTree tree)
    {
        ArgumentNullException.ThrowIfNull(tree);

        this.Tree = null;

        var newEntries = new List<GitIndexEntry>(this.count);

        this.ReadTreeEntries(tree, [], new ArrayBufferWriter<byte>(256), newEntries);

        this.Clear();

        this.ReserveEntries(newEntries.Count);

        foreach (var entry in newEntries)
        {
            this.InsertUnchecked(in entry);
        }

        this.EnsureSorted();
        this.IsDirty = true;

        this.Tree = GitTreeCache.ReadTree(tree, this.ObjectIdType);
    }

    /// <summary>
    /// The recursive walk that reads a tree into the index. The paths are built as bytes, so names that
    /// aren't valid UTF-8 are kept exactly.
    /// </summary>
    /// <param name="prefix">The path of the tree, with a trailing <c>/</c> (empty for the root).</param>
    /// <param name="path">A scratch buffer for the paths of the files.</param>
    /// <param name="tree">The tree to read.</param>
    /// <param name="entries">Receives the entries.</param>
    private void ReadTreeEntries(GitTree tree, byte[] prefix, ArrayBufferWriter<byte> path, List<GitIndexEntry> entries)
    {
        for (int i = 0; i < tree.EntryCount; i++)
        {
            var treeEntry = tree[i];
            var name = treeEntry.FileNameBytes.AsSpan();

            if (treeEntry.IsTree)
            {
                byte[] subPrefix = [.. prefix, .. name, (byte)'/'];
                var subtree = tree.Repository.Objects.LookupTree(in treeEntry.ObjectId);

                this.ReadTreeEntries(subtree, subPrefix, path, entries);
                continue;
            }

            path.ResetWrittenCount();
            path.Write(prefix);
            path.Write(name);

            string entryPath = GitIndexPath.Decode(path.WrittenSpan, out byte[]? rawPath);

            this.ValidatePath(entryPath, 0, fromWorkingDirectory: false);

            var entry = new GitIndexEntry
            {
                Path = entryPath,
                Mode = (uint)treeEntry.FileModeRaw,
                Id = treeEntry.ObjectId
            };

            entry.RawPath = rawPath;

            // Look for the old entry, and keep its data when it didn't change
            if (this.map.TryGetValue(GitIndexEntryKey.For(in entry), out int oldSlot)
                && this.slots[oldSlot].Mode == entry.Mode
                && GitObjectID.Equals(in this.slots[oldSlot].Id, in entry.Id))
            {
                var old = this.slots[oldSlot];

                old.Path = entryPath;
                old.RawPath = rawPath;
                old.ExtendedFlags = 0;

                entry = old;
            }

            AdjustNameMask(ref entry);
            entries.Add(entry);
        }
    }

    #endregion

    #region Conflict names (NAME extension)

    /// <summary>The number of rename-conflict name entries (the NAME extension).</summary>
    public int NameEntryCount => this.names.Count;

    /// <summary>
    /// Gets a rename-conflict name entry by its position.
    /// </summary>
    public GitIndexNameEntry GetNameEntry(int position)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(position);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(position, this.names.Count);

        if (!this.namesSorted)
        {
            // The sort must be stable: the conflict name comparison isn't a total order.
            this.names = this.names.OrderBy(static x => x, ConflictNameComparer.Instance).ToList();
            this.namesSorted = true;
        }

        return this.names[position];
    }

    /// <summary>
    /// Records the original paths of a rename conflict. At least two of the paths must be given.
    /// </summary>
    public void AddName(string? ancestor, string? ours, string? theirs)
    {
        if (!((ancestor != null && ours != null) || (ancestor != null && theirs != null) || (ours != null && theirs != null)))
        {
            throw new ArgumentException("At least two of the conflict paths must be given.");
        }

        this.names.Add(new GitIndexNameEntry(ancestor, null, ours, null, theirs, null));
        this.namesSorted = false;
        this.IsDirty = true;
    }

    /// <summary>
    /// Removes all rename-conflict name entries.
    /// </summary>
    public void ClearNames()
    {
        this.names.Clear();
        this.namesSorted = true;
        this.IsDirty = true;
    }

    // Orders conflict name entries by their paths.
    private sealed class ConflictNameComparer : IComparer<GitIndexNameEntry>
    {
        public static readonly ConflictNameComparer Instance = new();

        public int Compare(GitIndexNameEntry? a, GitIndexNameEntry? b)
        {
            Debug.Assert(a != null && b != null);

            if (a.Ancestor != null && b.Ancestor == null)
            {
                return 1;
            }

            if (a.Ancestor == null && b.Ancestor != null)
            {
                return -1;
            }

            if (a.Ancestor != null)
            {
                return GitIndexPath.Compare(a.Ancestor, a.RawAncestor, b.Ancestor!, b.RawAncestor, false);
            }

            if (a.Ours == null || b.Ours == null)
            {
                return 0;
            }

            return GitIndexPath.Compare(a.Ours, a.RawOurs, b.Ours, b.RawOurs, false);
        }
    }

    #endregion

    #region Resolve undo (REUC extension)

    /// <summary>The number of resolve-undo entries (the REUC extension).</summary>
    public int ReucEntryCount => this.reuc.Count;

    /// <summary>
    /// Gets a resolve-undo entry by its position.
    /// </summary>
    public GitIndexReucEntry GetReucEntry(int position)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(position);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(position, this.reuc.Count);

        return this.reuc[position];
    }

    /// <summary>
    /// Gets the resolve-undo entry of a path.
    /// </summary>
    public GitIndexReucEntry? GetReucEntry(string path)
    {
        return this.TryFindReuc(path, out int position) ? this.reuc[position] : null;
    }

    /// <summary>
    /// Finds the position of the resolve-undo entry of a path, or where it would be inserted.
    /// </summary>
    public bool TryFindReuc(string path, out int position)
    {
        ArgumentNullException.ThrowIfNull(path);

        int low = 0, high = this.reuc.Count;

        while (low < high)
        {
            int mid = (int)((uint)(low + high) >> 1);
            var entry = this.reuc[mid];

            if (GitIndexPath.Compare(path, entry.Path, entry.RawPath, this.IgnoreCase) > 0)
            {
                low = mid + 1;
            }
            else
            {
                high = mid;
            }
        }

        position = low;

        return low < this.reuc.Count
            && GitIndexPath.Compare(path, this.reuc[low].Path, this.reuc[low].RawPath, this.IgnoreCase) == 0;
    }

    /// <summary>
    /// Adds or replaces the resolve-undo entry of <paramref name="path"/>.
    /// A mode of 0 means that side didn't exist, its id is ignored.
    /// </summary>
    public void AddReuc(
        string path,
        uint ancestorMode, in GitObjectID ancestorId,
        uint ourMode, in GitObjectID ourId,
        uint theirMode, in GitObjectID theirId)
    {
        ArgumentNullException.ThrowIfNull(path);

        this.InsertReuc(new GitIndexReucEntry(path, null, ancestorMode, ancestorId, ourMode, ourId, theirMode, theirId));
    }

    // Inserts or replaces a resolve-undo entry, keeping the list sorted by path.
    private void InsertReuc(GitIndexReucEntry entry)
    {
        if (this.TryFindReuc(entry.Path, out int position))
        {
            this.reuc[position] = entry;
        }
        else
        {
            this.reuc.Insert(position, entry);
        }

        this.IsDirty = true;
    }

    /// <summary>
    /// Removes the resolve-undo entry at <paramref name="position"/>.
    /// </summary>
    public void RemoveReuc(int position)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(position);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(position, this.reuc.Count);

        this.reuc.RemoveAt(position);
        this.IsDirty = true;
    }

    /// <summary>
    /// Removes all resolve-undo entries.
    /// </summary>
    public void ClearReuc()
    {
        this.reuc.Clear();
        this.IsDirty = true;
    }

    // Orders resolve-undo entries by path, ignoring case when the index does.
    private int CompareReuc(GitIndexReucEntry a, GitIndexReucEntry b)
    {
        return GitIndexPath.Compare(a.Path, a.RawPath, b.Path, b.RawPath, this.IgnoreCase);
    }

    #endregion

    #region Unknown extensions

    /// <summary>
    /// Gets a copy of the data of an extension that the index doesn't handle itself.
    /// </summary>
    public bool TryGetExtension(string signature, [NotNullWhen(true)] out byte[]? data)
    {
        ValidateExtensionSignature(signature);

        if (this.extensions.TryGetValue(signature, out var stored))
        {
            data = stored.ToArray();
            return true;
        }

        data = null;
        return false;
    }

    /// <summary>
    /// Adds or replaces an extension, which is written with the index.
    /// </summary>
    /// <remarks>
    /// Git ignores optional extensions it doesn't know, those have a signature starting with an uppercase letter.
    /// Any other signature makes the index unreadable for git (and for this library).
    /// </remarks>
    public void SetExtension(string signature, ReadOnlySpan<byte> data)
    {
        ValidateExtensionSignature(signature);

        this.extensions[signature] = data.ToArray();
    }

    /// <summary>
    /// Removes an extension.
    /// </summary>
    public bool RemoveExtension(string signature)
    {
        ValidateExtensionSignature(signature);

        return this.extensions.Remove(signature);
    }

    private static void ValidateExtensionSignature(string signature)
    {
        ArgumentNullException.ThrowIfNull(signature);

        if (signature.Length != 4 || !Ascii.IsValid(signature))
        {
            throw new ArgumentException("An index extension signature is exactly 4 ASCII characters.", nameof(signature));
        }
    }

    #endregion
}
