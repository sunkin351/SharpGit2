using System.Buffers;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

using SharpGit2.Managed.Config;
using SharpGit2.Managed.Filter;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Submodule;

namespace SharpGit2.Managed.Diff;

// Generating patches
public sealed partial class GitPatch
{
    // The default limit above which a file is treated as binary
    private const long DiffMaxFileSize = 0x20000000;

    // XDiff can't cope with larger files, so they're treated as binary
    private const long XDiffMaxSize = 1024L * 1024 * 1023;

    private const GitDiffFlags KnownBinary = GitDiffFlags.Binary | GitDiffFlags.NotBinary;

    /// <summary>
    /// The internal flags of one side of a patch, kept on the file content.
    /// </summary>
    [Flags]
    private enum ContentFlags
    {
        None = 0,

        /// <summary>The file has no data to load.</summary>
        NoData = 1 << 10,

        /// <summary>The data has been loaded.</summary>
        Loaded = 1 << 12
    }

    /// <summary>
    /// The state of a generated patch.
    /// </summary>
    [Flags]
    private enum GeneratedFlags
    {
        None = 0,
        Initialized = 1 << 1,
        Loaded = 1 << 2,

        /// <summary>The two sides are different.</summary>
        Diffable = 1 << 3,

        /// <summary>The two sides have been compared.</summary>
        Diffed = 1 << 4
    }

    /// <summary>
    /// Where the data of one side of a patch made from blobs or buffers comes from: a blob, a buffer, or nothing.
    /// </summary>
    private readonly record struct ContentSource(GitBlob? Blob, ReadOnlyMemory<byte>? Buffer, string? AsPath)
    {
        public bool HasData => this.Blob != null || this.Buffer.HasValue;
    }

    /// <summary>
    /// One side of a patch, with its data. The file is a side of the delta, so what is learned while loading (the size,
    /// the id, whether it's binary) is written to the delta.
    /// </summary>
    private sealed class FileContent(GitDiffDelta delta, bool useOld)
    {
        public GitRepository? Repository;
        public GitDiffDriver? Driver;
        public ContentFlags Flags;
        public GitDiffOptionFlags OptionFlags;
        public long OptionMaxSize;
        public GitIteratorType Source;
        public ReadOnlyMemory<byte> Map;

        public ref GitDiffFile File => ref useOld ? ref delta.oldFile : ref delta.newFile;

        public bool BinaryBySize()
        {
            ref var file = ref this.File;

            // With options, check the maximum size against the file size
            if ((file.Flags & KnownBinary) == 0 && this.OptionMaxSize > 0 && file.Size > this.OptionMaxSize)
            {
                file.Flags |= GitDiffFlags.Binary;
            }

            return (file.Flags & GitDiffFlags.Binary) != 0;
        }

        public void BinaryByContent()
        {
            ref var file = ref this.File;

            if ((file.Flags & KnownBinary) != 0)
            {
                return;
            }

            file.Flags |= GitDiffDriver.ContentIsBinary(this.Map.Span) ? GitDiffFlags.Binary : GitDiffFlags.NotBinary;
        }

        /// <summary>
        /// Initializes one side of a patch, common to all sources.
        /// </summary>
        public void InitCommon(GitDiffOptions? options)
        {
            ref var file = ref this.File;

            this.OptionFlags = options?.Flags ?? GitDiffOptionFlags.Normal;

            if (options != null && options.MaxSize >= 0)
            {
                this.OptionMaxSize = options.MaxSize != 0 ? options.MaxSize : DiffMaxFileSize;
            }

            if (this.Source == GitIteratorType.Empty)
            {
                this.Source = GitIteratorType.Tree;
            }

            this.Driver ??= GitDiffDriver.Lookup(this.Repository, file.Path);

            // Give the driver a chance to change the options
            this.OptionFlags = this.Driver.UpdateOptions(this.OptionFlags);

            if ((this.OptionFlags & GitDiffOptionFlags.ForceText) != 0)
            {
                // The user is forcing a text diff of the file
                file.Flags &= ~GitDiffFlags.Binary;
                file.Flags |= GitDiffFlags.NotBinary;
            }
            else if ((this.OptionFlags & GitDiffOptionFlags.ForceBinary) != 0)
            {
                // The user is forcing a binary diff of the file
                file.Flags &= ~GitDiffFlags.NotBinary;
                file.Flags |= GitDiffFlags.Binary;
            }

            this.BinaryBySize();

            if ((this.Flags & ContentFlags.NoData) != 0)
            {
                this.Flags |= ContentFlags.Loaded;
                this.Map = ReadOnlyMemory<byte>.Empty;
            }

            if ((this.Flags & ContentFlags.Loaded) != 0)
            {
                this.BinaryByContent();
            }
        }

        /// <summary>
        /// Initializes one side of a patch from a diff.
        /// </summary>
        public void InitFromDiff(GitDiff diff)
        {
            this.Repository = diff.Repository;
            this.Source = useOld ? diff.OldSource : diff.NewSource;
            this.Driver = GitDiffDriver.Lookup(this.Repository, this.File.Path);

            var flags = diff.Options.Flags;

            bool hasData = delta.Status switch
            {
                GitDeltaType.Added => !useOld,
                GitDeltaType.Deleted => useOld,
                GitDeltaType.Untracked => useOld == ((flags & GitDiffOptionFlags.Reverse) != 0)
                    && (flags & GitDiffOptionFlags.ShowUntrackedContent) != 0,
                GitDeltaType.Unreadable or GitDeltaType.Modified or GitDeltaType.Copied or GitDeltaType.Renamed => true,
                _ => false
            };

            if (!hasData)
            {
                this.Flags |= ContentFlags.NoData;
            }

            this.InitCommon(diff.Options);
        }

        /// <summary>
        /// Initializes one side of a patch from its source (a blob, a buffer, or nothing).
        /// </summary>
        public void InitFromSource(GitRepository? repository, GitDiffOptions options, in ContentSource source)
        {
            ref var file = ref this.File;

            this.Repository = repository;

            if (!source.HasData)
            {
                this.Flags |= ContentFlags.NoData;
                file.Id = new GitObjectID(options.ObjectIdType);
            }
            else
            {
                this.Flags |= ContentFlags.Loaded;
                file.Flags |= GitDiffFlags.ValidID;
                file.Mode = GitFileMode.Blob;

                if (source.Blob is { } blob)
                {
                    this.Map = blob.GetRawContent();
                    file.Size = this.Map.Length;
                    file.Id = blob.ObjectID;
                    file.IdAbbreviation = (ushort)blob.Repository.ObjectIdType.HexSize;
                }
                else
                {
                    this.Map = source.Buffer!.Value;
                    file.Id = GitObjectDatabase.Hash(this.Map.Span, GitObjectType.Blob, options.ObjectIdType);
                    file.Size = this.Map.Length;
                    file.IdAbbreviation = (ushort)options.ObjectIdType.HexSize;
                }
            }

            this.InitCommon(options);
        }

        /// <summary>
        /// The text git diffs for a submodule.
        /// </summary>
        private void CommitToString(bool checkStatus)
        {
            ref var file = ref this.File;
            string status = "";

            if (checkStatus)
            {
                var repository = this.Repository!;
                var error = GitSubmodules.TryLookup(repository, file.Path, repository.SubmoduleCache, out var submodule);

                if (error == GitSubmoduleLookupError.Exists)
                {
                    // Exists means a "submodule" that has not been added to git, so the content stays empty
                    return;
                }

                if (error != GitSubmoduleLookupError.None)
                {
                    throw GitSubmodules.LookupException(error, file.Path);
                }

                var submoduleStatus = GitSubmodules.Status(repository, file.Path, GitSubmoduleIgnoreType.Unspecified);

                // Update the id if we didn't have it previously
                if ((file.Flags & GitDiffFlags.ValidID) == 0
                    && (submodule!.WorkDirId ?? submodule.HeadId) is { } head)
                {
                    file.Id = head;
                    file.Flags |= GitDiffFlags.ValidID;
                }

                if (submoduleStatus.IsWorkDirDirty)
                {
                    status = "-dirty";
                }
            }

            this.Map = Encoding.UTF8.GetBytes($"Subproject commit {file.Id}{status}\n");
        }

        /// <summary>
        /// Loads the data of a blob.
        /// </summary>
        private void LoadBlob(GitDiffOptions options)
        {
            ref var file = ref this.File;

            if (file.Id.IsZero)
            {
                return;
            }

            if (file.Mode == GitFileMode.Commit)
            {
                this.CommitToString(false);
                return;
            }

            // Without a known size, peek at the object header first
            if (file.Size == 0)
            {
                if (!this.Repository!.ObjectDatabase.TryReadHeader(in file.Id, out long size, out _))
                {
                    throw new GitObjectNotFoundException($"object not found - no match for id ({file.Id})");
                }

                file.Size = size;
                file.Flags |= GitDiffFlags.ValidSize;
            }

            if ((options.Flags & GitDiffOptionFlags.ShowBinary) == 0 && this.BinaryBySize())
            {
                return;
            }

            this.Map = this.Repository!.Objects.LookupBlob(in file.Id).GetRawContent();
        }

        /// <summary>
        /// Loads the target of a symbolic link in the working directory.
        /// </summary>
        private void LoadWorkDirSymlink(string path)
        {
            // Without symlinks, the "link" is a file with the target in it
            if (this.Repository!.ConfigMapLookup(GitConfigMapItem.Symlinks) == 0)
            {
                this.Map = System.IO.File.ReadAllBytes(path);
                return;
            }

            // The link on disk could be UTF-16, so the buffer leaves room for some UTF-8 expansion
            var buffer = new byte[(this.File.Size * 2) + 1];

            if (!FileSystemHelpers.p_readlink(path, buffer, out int written))
            {
                throw new GitFileSystemException($"failed to read symlink '{this.File.Path}'");
            }

            this.Map = buffer.AsMemory(0, written);
        }

        /// <summary>
        /// Loads the data of a file in the working directory.
        /// </summary>
        private void LoadWorkDirFile(string path, GitDiffOptions options)
        {
            ref var file = ref this.File;

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

            long newFileSize = stream.Length;

            if ((file.Flags & GitDiffFlags.ValidSize) == 0)
            {
                file.Size = newFileSize;
                file.Flags |= GitDiffFlags.ValidSize;
            }
            else if (file.Size != newFileSize)
            {
                throw new GitFileSystemException("file changed before we could read it");
            }

            // An empty file isn't read
            if (file.Size == 0)
            {
                this.Map = ReadOnlyMemory<byte>.Empty;
                return;
            }

            if ((options.Flags & GitDiffOptionFlags.ShowBinary) == 0 && this.BinaryBySize())
            {
                return;
            }

            var filters = GitFilterList.Load(this.Repository!, null, file.Path, GitFilterMode.ToODB, GitFilterFlags.AllowUnsafe);

            var raw = new byte[file.Size];
            stream.ReadExactly(raw);

            if (filters == null)
            {
                this.Map = raw;
                return;
            }

            var converted = new ArrayBufferWriter<byte>();
            filters.ApplyToBuffer(raw, converted);

            this.Map = converted.WrittenMemory;
        }

        /// <summary>
        /// Loads the data from the working directory.
        /// </summary>
        private void LoadWorkDir(GitDiffOptions options)
        {
            ref var file = ref this.File;

            if (file.Mode == GitFileMode.Commit)
            {
                this.CommitToString(true);
                return;
            }

            if (file.Mode == GitFileMode.Tree)
            {
                return;
            }

            string path = this.Repository!.GetWorkingDirectoryPath(file.Path);

            if (GitIndexEntry.IsLinkMode((uint)file.Mode))
            {
                this.LoadWorkDirSymlink(path);
            }
            else
            {
                this.LoadWorkDirFile(path, options);
            }

            // Once the data is loaded, update the id if it wasn't known
            if ((file.Flags & GitDiffFlags.ValidID) == 0)
            {
                file.Id = GitObjectDatabase.Hash(this.Map.Span, GitObjectType.Blob, options.ObjectIdType);
                file.Flags |= GitDiffFlags.ValidID;
            }
        }

        /// <summary>
        /// Loads the blob or the file on disk, as needed.
        /// </summary>
        public void Load(GitDiffOptions options)
        {
            if ((this.Flags & ContentFlags.Loaded) != 0)
            {
                return;
            }

            if ((this.File.Flags & GitDiffFlags.Binary) != 0 && (options.Flags & GitDiffOptionFlags.ShowBinary) == 0)
            {
                return;
            }

            if (this.Source == GitIteratorType.WorkDir)
            {
                this.LoadWorkDir(options);
            }
            else
            {
                this.LoadBlob(options);
            }

            this.Flags |= ContentFlags.Loaded;

            this.BinaryByContent();
        }
    }

    // The generated part of the patch
    private FileContent oldContent = null!;
    private FileContent newContent = null!;
    private GeneratedFlags generatedFlags;

    private GitPatch(GitDiffDelta delta, GitRepository? repository, GitDiffOptions options)
    {
        this.Delta = delta;
        this.Repository = repository;
        this.Options = options;
        this.oldContent = new FileContent(delta, true);
        this.newContent = new FileContent(delta, false);
    }

    /// <summary>
    /// A copy of the options, with the object id type and the prefixes filled in.
    /// </summary>
    private static GitDiffOptions NormalizeOptions(GitDiffOptions? options, GitRepository? repository)
    {
        var normalized = options?.Clone() ?? new GitDiffOptions();

        if (repository != null && options != null && options.ObjectIdType != default && repository.ObjectIdType != options.ObjectIdType)
        {
            throw new ArgumentException("specified object ID type does not match repository object ID type");
        }

        if (repository != null)
        {
            normalized.ObjectIdType = repository.ObjectIdType;
        }
        else if (options == null || options.ObjectIdType == default)
        {
            normalized.ObjectIdType = GitObjectIDType.Default;
        }

        normalized.OldPrefix = options?.OldPrefix ?? "a/";
        normalized.NewPrefix = options?.NewPrefix ?? "b/";

        return normalized;
    }

    /// <summary>
    /// Updates whether the delta is binary: it is binary when either side is (or is too large for XDiff), and text
    /// when both sides are.
    /// </summary>
    private void UpdateBinary()
    {
        if ((this.Delta.Flags & KnownBinary) != 0)
        {
            return;
        }

        ref var oldFile = ref this.oldContent.File;
        ref var newFile = ref this.newContent.File;

        if ((oldFile.Flags & GitDiffFlags.Binary) != 0 || (newFile.Flags & GitDiffFlags.Binary) != 0)
        {
            this.Delta.Flags |= GitDiffFlags.Binary;
        }
        else if (oldFile.Size > XDiffMaxSize || newFile.Size > XDiffMaxSize)
        {
            this.Delta.Flags |= GitDiffFlags.Binary;
        }
        else if (IsNotBinary(this.oldContent) && IsNotBinary(this.newContent))
        {
            this.Delta.Flags |= GitDiffFlags.NotBinary;
        }

        // Known text, or no data at all, so not binary
        static bool IsNotBinary(FileContent content) =>
            (content.File.Flags & GitDiffFlags.NotBinary) != 0 || (content.Flags & ContentFlags.NoData) != 0;
    }

    private void InitCommon()
    {
        this.UpdateBinary();
        this.generatedFlags |= GeneratedFlags.Initialized;
    }

    private bool ShouldSkipBinary(in GitDiffFile file)
    {
        if ((this.Options.Flags & GitDiffOptionFlags.ShowBinary) != 0)
        {
            return false;
        }

        return (file.Flags & GitDiffFlags.Binary) != 0;
    }

    /// <summary>
    /// Whether the two sides differ.
    /// </summary>
    private bool IsDiffable()
    {
        if (this.Delta.Status == GitDeltaType.Unmodified)
        {
            return false;
        }

        long oldLength, newLength;

        // A binary delta (without showing binary data) skipped loading the data: use the file sizes
        if ((this.Delta.Flags & GitDiffFlags.Binary) != 0 && (this.Options.Flags & GitDiffOptionFlags.ShowBinary) == 0)
        {
            oldLength = this.oldContent.File.Size;
            newLength = this.newContent.File.Size;
        }
        else
        {
            oldLength = this.oldContent.Map.Length;
            newLength = this.newContent.Map.Length;
        }

        // Both sides are empty: the files are identical
        if (oldLength == 0 && newLength == 0)
        {
            return false;
        }

        return oldLength != newLength || !GitObjectID.Equals(in this.oldContent.File.Id, in this.newContent.File.Id);
    }

    /// <summary>
    /// Loads both sides of the patch.
    /// </summary>
    private void Load()
    {
        if ((this.generatedFlags & GeneratedFlags.Loaded) != 0)
        {
            return;
        }

        // Incomplete data: each side either has no data or a known id
        bool incompleteData =
            ((this.oldContent.Flags & ContentFlags.NoData) != 0 || (this.oldContent.File.Flags & GitDiffFlags.ValidID) != 0)
            && ((this.newContent.Flags & ContentFlags.NoData) != 0 || (this.newContent.File.Flags & GitDiffFlags.ValidID) != 0);

        this.oldContent.Load(this.Options);
        this.newContent.Load(this.Options);

        if (!this.ShouldSkipBinary(in this.newContent.File))
        {
            ref var oldFile = ref this.oldContent.File;
            ref var newFile = ref this.newContent.File;

            // If an id was missing but the two sides now match (and aren't submodules), MODIFIED becomes
            // UNMODIFIED. It doesn't become RENAMED or COPIED.
            if (incompleteData
                && oldFile.Mode == newFile.Mode
                && oldFile.Mode != GitFileMode.Commit
                && GitObjectID.Equals(in oldFile.Id, in newFile.Id)
                && this.Delta.Status == GitDeltaType.Modified)
            {
                this.Delta.Status = GitDeltaType.Unmodified;
            }
        }

        this.UpdateBinary();

        if (this.IsDiffable())
        {
            this.generatedFlags |= GeneratedFlags.Diffable;
        }

        this.generatedFlags |= GeneratedFlags.Loaded;
    }

    /// <summary>
    /// Loads the data and computes the hunks (or the binary data).
    /// </summary>
    private void Create()
    {
        if ((this.generatedFlags & GeneratedFlags.Diffed) != 0)
        {
            return;
        }

        this.Load();

        if ((this.generatedFlags & GeneratedFlags.Diffable) == 0)
        {
            return;
        }

        if ((this.Delta.Flags & GitDiffFlags.Binary) != 0)
        {
            this.DiffBinary();
        }
        else
        {
            this.DiffText();
        }

        this.generatedFlags |= GeneratedFlags.Diffed;
    }

    /// <summary>
    /// The patch of a delta, generated from its diff.
    /// </summary>
    internal static GitPatch? FromDiff(GitDiff diff, int index)
    {
        ArgumentNullException.ThrowIfNull(diff);

        // Without the check of the options
        if (diff.Origin == GitDiffOrigin.Parsed)
        {
            return diff.GetParsedPatch(index);
        }

        var delta = diff[index];

        if (GitDiff.ShouldSkip(diff.Options, delta))
        {
            return null;
        }

        var patch = new GitPatch(delta, diff.Repository, NormalizeOptions(diff.Options, diff.Repository));

        patch.oldContent.InitFromDiff(diff);
        patch.newContent.InitFromDiff(diff);

        patch.InitCommon();
        patch.Create();

        return patch;
    }

    /// <summary>
    /// The patch made from the sources of its two sides.
    /// </summary>
    private static GitPatch FromSources(ContentSource oldSource, ContentSource newSource, GitDiffOptions? givenOptions)
    {
        var repository = oldSource.Blob?.Repository ?? newSource.Blob?.Repository;
        var options = NormalizeOptions(givenOptions, repository);

        // A missing path is the other one, or "file"
        string oldPath = oldSource.AsPath ?? newSource.AsPath ?? "file";
        string newPath = newSource.AsPath ?? oldPath;

        var delta = new GitDiffDelta
        {
            oldFile = { Path = oldPath },
            newFile = { Path = newPath }
        };

        var patch = new GitPatch(delta, repository, options);

        // Reversed, the old source fills the new side (and takes its path)
        bool reverse = (options.Flags & GitDiffOptionFlags.Reverse) != 0;

        if (reverse)
        {
            (delta.oldFile.Path, delta.newFile.Path) = (newPath, oldPath);
        }

        (reverse ? patch.newContent : patch.oldContent).InitFromSource(repository, options, in oldSource);
        (reverse ? patch.oldContent : patch.newContent).InitFromSource(repository, options, in newSource);

        bool hasOld = (patch.oldContent.Flags & ContentFlags.NoData) == 0;
        bool hasNew = (patch.newContent.Flags & ContentFlags.NoData) == 0;

        delta.Status = hasNew
            ? (hasOld ? GitDeltaType.Modified : GitDeltaType.Added)
            : (hasOld ? GitDeltaType.Deleted : GitDeltaType.Untracked);

        if (GitObjectID.Equals(in delta.newFile.Id, in delta.oldFile.Id))
        {
            delta.Status = GitDeltaType.Unmodified;
        }

        patch.InitCommon();

        if (delta.Status == GitDeltaType.Unmodified
            && (patch.oldContent.OptionFlags & GitDiffOptionFlags.IncludeUnmodified) == 0)
        {
            // Even empty patches are flagged as binary: the data is known to be empty, not wholly unknown
            if ((options.Flags & GitDiffOptionFlags.ShowBinary) != 0)
            {
                patch.Binary.ContainsData = true;
            }

            return patch;
        }

        patch.Create();

        return patch;
    }

    /// <summary>
    /// The patch between two blobs. A <see langword="null"/> blob is an empty side, so the patch adds or deletes the
    /// whole file.
    /// </summary>
    /// <param name="oldPath">The path to use for the old side (it picks the diff driver), or <see langword="null"/>.</param>
    /// <param name="newPath">The path to use for the new side, or <see langword="null"/>.</param>
    /// <remarks>
    /// When the blobs are the same, the patch has no hunks and its delta is <see cref="GitDeltaType.Unmodified"/>.
    /// </remarks>
    /// <param name="oldBlob">The old blob, or <see langword="null"/> for an empty old side.</param>
    /// <param name="newBlob">The new blob, or <see langword="null"/> for an empty new side.</param>
    /// <param name="options">Options for the diff, or <see langword="null"/> for the defaults.</param>
    public static GitPatch FromBlobs(
        GitBlob? oldBlob,
        string? oldPath,
        GitBlob? newBlob,
        string? newPath,
        GitDiffOptions? options = null)
    {
        return FromSources(new ContentSource(oldBlob, null, oldPath), new ContentSource(newBlob, null, newPath), options);
    }

    /// <summary>
    /// The patch between a blob and a buffer. A <see langword="null"/> blob or buffer is an empty side.
    /// </summary>
    /// <inheritdoc cref="FromBlobs" path="/remarks"/>
    public static GitPatch FromBlobAndBuffer(
        GitBlob? oldBlob,
        string? oldPath,
        ReadOnlyMemory<byte>? buffer,
        string? bufferPath,
        GitDiffOptions? options = null)
    {
        return FromSources(new ContentSource(oldBlob, null, oldPath), new ContentSource(null, buffer, bufferPath), options);
    }

    /// <summary>
    /// The patch between two buffers. A <see langword="null"/> buffer is an empty side (an empty buffer isn't: it's an
    /// empty file).
    /// </summary>
    /// <inheritdoc cref="FromBlobs" path="/remarks"/>
    public static GitPatch FromBuffers(
        ReadOnlyMemory<byte>? oldBuffer,
        string? oldPath,
        ReadOnlyMemory<byte>? newBuffer,
        string? newPath,
        GitDiffOptions? options = null)
    {
        return FromSources(new ContentSource(null, oldBuffer, oldPath), new ContentSource(null, newBuffer, newPath), options);
    }

    /// <summary>
    /// Deflates a buffer.
    /// </summary>
    private static byte[] Deflate(ReadOnlySpan<byte> data)
    {
        using var compressed = new MemoryStream();

        using (var zstream = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            zstream.Write(data);
        }

        // ZLibStream writes nothing at all for no data, but zlib still makes a stream
        return compressed.Length > 0 ? compressed.ToArray() : [0x78, 0x9C, 0x03, 0x00, 0x00, 0x00, 0x00, 0x01];
    }

    /// <summary>
    /// The data to get <paramref name="target"/> from <paramref name="source"/>, as a delta or the whole (deflated)
    /// contents, whichever is smaller.
    /// </summary>
    private static GitDiffBinaryFile CreateBinary(ReadOnlyMemory<byte> source, ReadOnlyMemory<byte> target)
    {
        var deflated = Deflate(target.Span);
        byte[]? deflatedDelta = null;
        long deltaLength = 0;

        if (source.Length > 0 && target.Length > 0)
        {
            // A delta larger than the deflated data isn't worth it
            var delta = GitDeltaIndex.Create(source.ToArray(), target.Span, deflated.Length);

            if (delta != null)
            {
                deltaLength = delta.Length;
                deflatedDelta = Deflate(delta);
            }
        }

        if (deflatedDelta != null && deflatedDelta.Length > 0 && deflatedDelta.Length < deflated.Length)
        {
            return new GitDiffBinaryFile(GitDiffBinaryType.Delta, deflatedDelta, deltaLength);
        }

        return new GitDiffBinaryFile(GitDiffBinaryType.Literal, deflated, target.Length);
    }

    /// <summary>
    /// The binary data, only with <see cref="GitDiffOptionFlags.ShowBinary"/>.
    /// </summary>
    private void DiffBinary()
    {
        if ((this.Options.Flags & GitDiffOptionFlags.ShowBinary) == 0)
        {
            return;
        }

        this.Binary.ContainsData = true;

        // The old-to-new delta is the patch's new side, and the new-to-old delta its old side
        this.Binary.OldFile = CreateBinary(this.newContent.Map, this.oldContent.Map);
        this.Binary.NewFile = CreateBinary(this.oldContent.Map, this.newContent.Map);
    }

    /// <summary>
    /// The XDiff flags for the options.
    /// </summary>
    private static XDiffFlags GetXDiffFlags(GitDiffOptionFlags flags)
    {
        var xdiffFlags = XDiffFlags.None;

        if ((flags & GitDiffOptionFlags.IgnoreWhitespace) != 0)
        {
            xdiffFlags |= XDiffFlags.IgnoreWhitespace
                | XDiffFlags.IgnoreWhitespaceChange
                | XDiffFlags.IgnoreWhitespaceAtEOL
                | XDiffFlags.IgnoreCRAtEOL;
        }

        if ((flags & GitDiffOptionFlags.IgnoreWhitespaceChange) != 0)
        {
            xdiffFlags |= XDiffFlags.IgnoreWhitespaceChange;
        }

        if ((flags & GitDiffOptionFlags.IgnoreWhitespaceEOL) != 0)
        {
            xdiffFlags |= XDiffFlags.IgnoreWhitespaceAtEOL;
        }

        if ((flags & GitDiffOptionFlags.IndentHeuristic) != 0)
        {
            xdiffFlags |= XDiffFlags.IndentHeuristic;
        }

        if ((flags & GitDiffOptionFlags.Patience) != 0)
        {
            xdiffFlags |= XDiffFlags.PatienceDiff;
        }

        if ((flags & GitDiffOptionFlags.Minimal) != 0)
        {
            xdiffFlags |= XDiffFlags.NeedMinimal;
        }

        if ((flags & GitDiffOptionFlags.IgnoreBlankLines) != 0)
        {
            xdiffFlags |= XDiffFlags.IgnoreBlankLines;
        }

        return xdiffFlags;
    }

    /// <summary>
    /// Runs XDiff on the two sides, collecting the hunks and lines.
    /// </summary>
    private void DiffText()
    {
        var oldData = this.oldContent.Map;
        var newData = this.newContent.Map;

        // Only the length of the old side is checked
        if (oldData.Length > XDiffMaxSize)
        {
            throw new GitException("files too large for diff");
        }

        // The driver of the old side is representative for the whole patch
        var driver = this.oldContent.Driver ?? GitDiffDriver.Auto;

        var config = new XDiff.EmitConfiguration<byte>
        {
            ContextLength = this.Options.ContextLines,
            InterHunkContextLength = this.Options.InterhunkLines,

            // There's always a driver, so there's always a function finder
            Flags = XDiff.EmitConfigFlags.EmitFuncNames,
            FindFunc = driver.FindFunction
        };

        var output = new XDiffOutput(this, oldData, newData);

        XDiff.RunDiff(oldData.Span, newData.Span, GetXDiffFlags(this.Options.Flags), config, output);
    }

    // The bookkeeping for the size of the patch
    private void AddLine(GitDiffHunk hunk, in GitDiffLine line)
    {
        hunk.AddLine(in line);

        this.ContentSize += line.Content.Length;

        switch (line.Origin)
        {
            case GitDiffLineType.Addition:
            case GitDiffLineType.Deletion:
                this.ContentSize += 1;
                break;
            case GitDiffLineType.Context:
                this.ContentSize += 1;
                this.ContextSize += line.Content.Length + 1;
                break;
            case GitDiffLineType.ContextEOFNL:
                this.ContextSize += line.Content.Length;
                break;
        }
    }

    private void AddHunk(GitDiffHunk hunk)
    {
        this.hunks.Add(hunk);
        this.HeaderSize += hunk.HeaderBytes.Length;
    }

    /// <summary>
    /// Turns the output of XDiff into hunks and lines.
    /// </summary>
    private sealed class XDiffOutput(GitPatch patch, ReadOnlyMemory<byte> oldData, ReadOnlyMemory<byte> newData)
        : XDiff.IEmitCallbacks<byte>
    {
        // The room for a hunk header, in bytes
        private const int HunkHeaderSize = 128;

        // What XDiff appends after a line without a newline
        private static readonly byte[] NoNewlineMessage = "\n\\ No newline at end of file\n"u8.ToArray();

        private GitDiffHunk? hunk;
        private int oldLineNumber;
        private int newLineNumber;

        public void EmitLine(XDiff.EmitLineType lineType, ReadOnlySpan<byte> line)
        {
            if (lineType == XDiff.EmitLineType.HunkDescription)
            {
                this.EmitHunkHeader(line);
                return;
            }

            // Expect " ", "-" or "+", then the data
            var origin = lineType switch
            {
                XDiff.EmitLineType.Added => GitDiffLineType.Addition,
                XDiff.EmitLineType.Removed => GitDiffLineType.Deletion,
                _ => GitDiffLineType.Context
            };

            // Removed lines come from the old data, the others from the new data
            var source = origin == GitDiffLineType.Deletion ? oldData : newData;
            int offset = OffsetIn(source.Span, line);
            var content = source.Slice(offset, line.Length);

            long contentOffset = origin == GitDiffLineType.Context ? -1 : offset;

            this.AddLine(origin, contentOffset, content);

            // A line without a newline (an added line when the old file had one, or the other way around)
            if (line.Length > 0 && line[^1] != (byte)'\n')
            {
                var eofOrigin = origin switch
                {
                    GitDiffLineType.Addition => GitDiffLineType.DeleteEOFNL,
                    GitDiffLineType.Deletion => GitDiffLineType.AddEOFNL,
                    _ => GitDiffLineType.ContextEOFNL
                };

                this.AddLine(eofOrigin, -1, NoNewlineMessage);
            }
        }

        // The offset of a line in the data it was sliced from
        private static int OffsetIn(ReadOnlySpan<byte> data, ReadOnlySpan<byte> line)
        {
            if (line.IsEmpty)
            {
                return 0;
            }

            return (int)Unsafe.ByteOffset(ref MemoryMarshal.GetReference(data), ref MemoryMarshal.GetReference(line));
        }

        private void AddLine(GitDiffLineType origin, long contentOffset, ReadOnlyMemory<byte> content)
        {
            int lineCount = content.Span.Count((byte)'\n');
            int oldNumber, newNumber;

            switch (origin)
            {
                case GitDiffLineType.Addition:
                case GitDiffLineType.DeleteEOFNL:
                    oldNumber = -1;
                    newNumber = this.newLineNumber;
                    this.newLineNumber += lineCount;
                    break;
                case GitDiffLineType.Deletion:
                case GitDiffLineType.AddEOFNL:
                    oldNumber = this.oldLineNumber;
                    newNumber = -1;
                    this.oldLineNumber += lineCount;
                    break;
                default:
                    oldNumber = this.oldLineNumber;
                    newNumber = this.newLineNumber;
                    this.oldLineNumber += lineCount;
                    this.newLineNumber += lineCount;
                    break;
            }

            var line = new GitDiffLine(origin, oldNumber, newNumber, lineCount, contentOffset, content);

            patch.AddLine(this.hunk!, in line);
        }

        private void EmitHunkHeader(ReadOnlySpan<byte> header)
        {
            if (!TryParseHunk(header, out int oldStart, out int oldLines, out int newStart, out int newLines))
            {
                throw new GitException("malformed hunk header from xdiff");
            }

            int length = Math.Min(header.Length, HunkHeaderSize - 1);

            // Sanitize the header in case it has invalid Unicode; that may cut the newline, so add it back
            int valid = ValidUtf8Length(header[..length]);
            byte[] bytes;

            if (valid < length)
            {
                bytes = new byte[valid + 1];
                header[..valid].CopyTo(bytes);
                bytes[valid] = (byte)'\n';
            }
            else
            {
                bytes = header[..length].ToArray();
            }

            this.hunk = new GitDiffHunk(oldStart, oldLines, newStart, newLines, bytes);
            patch.AddHunk(this.hunk);

            this.oldLineNumber = oldStart;
            this.newLineNumber = newStart;
        }

        private static int ValidUtf8Length(ReadOnlySpan<byte> data)
        {
            int offset = 0;

            while (offset < data.Length)
            {
                if (Rune.DecodeFromUtf8(data[offset..], out _, out int consumed) != OperationStatus.Done)
                {
                    break;
                }

                offset += consumed;
            }

            return offset;
        }

        // The next number
        private static bool ScanInt(ReadOnlySpan<byte> text, ref int position, out int value)
        {
            value = 0;

            while (position < text.Length && !char.IsAsciiDigit((char)text[position]))
            {
                position++;
            }

            int digits = 0;

            for (; position < text.Length && char.IsAsciiDigit((char)text[position]); position++, digits++)
            {
                value = (value * 10) + (text[position] - '0');
            }

            return digits > 0;
        }

        /// <summary>
        /// Parses a hunk header, like <c>@@ -1,2 +3,4 @@</c>.
        /// </summary>
        private static bool TryParseHunk(ReadOnlySpan<byte> header, out int oldStart, out int oldLines, out int newStart, out int newLines)
        {
            oldLines = newLines = newStart = 0;

            int position = 0;

            if (header.IsEmpty || header[0] != (byte)'@' || !ScanInt(header, ref position, out oldStart))
            {
                oldStart = 0;
                return false;
            }

            if (position < header.Length && header[position] == (byte)',')
            {
                if (!ScanInt(header, ref position, out oldLines))
                {
                    return false;
                }
            }
            else
            {
                oldLines = 1;
            }

            if (!ScanInt(header, ref position, out newStart))
            {
                return false;
            }

            if (position < header.Length && header[position] == (byte)',')
            {
                if (!ScanInt(header, ref position, out newLines))
                {
                    return false;
                }
            }
            else
            {
                newLines = 1;
            }

            return oldStart >= 0 && newStart >= 0;
        }
    }
}
