using System.Buffers;
using System.Collections;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.ObjectDB.Backends.Pack;

internal sealed class GitOdbPackBackend : IGitObjectDatabaseBackend
{
    private const int FreshenFrequency = 2;

    private GitObjectDatabasePackBackendOptions options;
    private GitMultiPackIndexFile? midxFile;
    private readonly List<GitPackFile> midxPacks = [], packs = [];
    private GitPackFile? lastFound;
    private readonly string? packFolder;
    private volatile bool disposed;

    public GitOdbPackBackend(int initialCapacity, in GitObjectDatabasePackBackendOptions options)
    {
        this.options = options.ObjectIdType == default ? options with { ObjectIdType = GitObjectIDType.Default } : options;
        this.packs.EnsureCapacity(initialCapacity);
    }

    public GitOdbPackBackend(string objectsDirectory, in GitObjectDatabasePackBackendOptions options)
        : this(8, in options)
    {
        string packDir = GitPath.PosixJoin(objectsDirectory, "pack");

        if (Directory.Exists(packDir))
        {
            this.packFolder = packDir;
            this.Refresh();
        }
    }

    public static GitOdbPackBackend OpenOnePack(string indexFile, in GitObjectDatabasePackBackendOptions options)
    {
        var pack = GitMWindow.GetPack(indexFile, options.ObjectIdType)
            ?? throw new GitObjectDatabaseException("Invalid pack file!");
        
        var backend = new GitOdbPackBackend(1, in options);

        backend.packs.Add(pack);

        return backend;
    }
    
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this.disposed, true))
        {
            return;
        }
        
        this.midxFile?.Dispose();
        this.midxFile = null;
        
        foreach (var pack in this.packs)
        {
            pack.Dispose();
        }
        
        this.packs.Clear();
        
        foreach (var pack in this.midxPacks)
        {
            pack.Dispose();
        }
        
        this.midxPacks.Clear();
    }

    public GitObjectDatabase Database { get; set; }

    public GitOdbBackendSupportedOperations SupportedOperations
    {
        get
        {
            const GitOdbBackendSupportedOperations baseCapabilities
                = GitOdbBackendSupportedOperations.Freshen
                  | GitOdbBackendSupportedOperations.Exists
                  | GitOdbBackendSupportedOperations.ExistsPrefix
                  | GitOdbBackendSupportedOperations.ReadPrefix
                  | GitOdbBackendSupportedOperations.ReadHeader;

            return this.packFolder == null
                ? baseCapabilities
                : baseCapabilities | GitOdbBackendSupportedOperations.Refresh
                                   | GitOdbBackendSupportedOperations.WritePack
                                   | GitOdbBackendSupportedOperations.WriteMultiPackIndex;
        }
    }

    public IEnumerator<GitObjectID> GetEnumerator()
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        
        this.Refresh();

        if (this.midxFile != null)
        {
            foreach (var id in this.midxFile.EnumerateEntries())
            {
                yield return id;
            }
        }

        foreach (var pack in this.packs)
        {
            foreach (var id in pack)
            {
                yield return id;
            }
        }
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return this.GetEnumerator();
    }

    public bool TryRead(in GitObjectID id, IBufferWriter<byte> destination, out GitObjectType type)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        GitObjectDatabase.ThrowIfWrongIdType(in id, this.options.ObjectIdType);
        
        if (!this.TryFindPackEntry(in id, out var entry))
        {
            type = default;
            return false;
        }
        
        type = entry.PackFile.Unpack(entry.Offset, destination);
        return true;
    }

    public GitOdbPrefixResult TryReadPrefix(
        in GitObjectID prefixId,
        ushort prefixLength,
        out GitObjectID foundId,
        IBufferWriter<byte> destination,
        out GitObjectType type)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        GitObjectDatabase.ThrowIfWrongIdType(in prefixId, this.options.ObjectIdType);

        int maxLength = this.options.ObjectIdType.HexSize;
        ArgumentOutOfRangeException.ThrowIfGreaterThan(prefixLength, maxLength);

        if (prefixLength < Constants.MinimumObjectIDPrefixLength)
        {
            foundId = default;
            type = default;
            return GitOdbPrefixResult.Ambiguous;
        }

        if (prefixLength == maxLength)
        {
            foundId = prefixId;
            foundId.IdType = this.options.ObjectIdType;
            if (this.TryRead(in foundId, destination, out type))
            {
                return GitOdbPrefixResult.Found;
            }

            foundId = default;
            return GitOdbPrefixResult.NotFound;
        }

        var result = this.TryFindPackEntry(in prefixId, prefixLength, out var entry);

        if (result != GitOdbPrefixResult.Found)
        {
            type = default;
            foundId = default;
            return result;
        }

        type = entry.PackFile.Unpack(entry.Offset, destination);
        foundId = entry.Id;
        return GitOdbPrefixResult.Found;
    }

    public bool TryReadHeader(in GitObjectID id, out long size, out GitObjectType type)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        GitObjectDatabase.ThrowIfWrongIdType(in id, this.options.ObjectIdType);

        if (this.TryFindPackEntry(in id, out var entry))
        {
            (size, type) = entry.PackFile.ResolveHeader(entry.Offset);
            return true;
        }

        size = 0;
        type = default;
        return false;
    }

    public GitOdbPrefixResult TryReadHeaderPrefix(
        in GitObjectID prefixId,
        ushort prefixLength,
        out GitObjectID foundId,
        out long size,
        out GitObjectType type)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        GitObjectDatabase.ThrowIfWrongIdType(in prefixId, this.options.ObjectIdType);

        int maxLength = this.options.ObjectIdType.HexSize;
        ArgumentOutOfRangeException.ThrowIfGreaterThan(prefixLength, maxLength);

        if (prefixLength < Constants.MinimumObjectIDPrefixLength)
        {
            foundId = default;
            size = 0;
            type = default;
            return GitOdbPrefixResult.Ambiguous;
        }

        if (prefixLength == maxLength)
        {
            foundId = prefixId;
            foundId.IdType = this.options.ObjectIdType;

            if (this.TryReadHeader(in foundId, out size, out type))
            {
                return GitOdbPrefixResult.Found;
            }

            foundId = default;
            return GitOdbPrefixResult.NotFound;
        }

        var result = this.TryFindPackEntry(in prefixId, prefixLength, out var entry);

        if (result == GitOdbPrefixResult.Found)
        {
            (size, type) = entry!.PackFile.ResolveHeader(entry.Offset);
            foundId = entry.Id;
        }
        else
        {
            foundId = default;
            size = 0;
            type = default;
        }

        return result;
    }

    public bool TryReadStream(in GitObjectID id, out GitObjectType type, [NotNullWhen(true)] out Stream? stream)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        GitObjectDatabase.ThrowIfWrongIdType(in id, this.options.ObjectIdType);

        // Only the loose backend can stream objects. This is not advertised in SupportedOperations, so the database never asks.
        throw new NotSupportedException();
    }

    public void Write(in GitObjectID id, ReadOnlySpan<byte> objectData, GitObjectType type)
    {
        throw new NotSupportedException();
    }

    public GitOdbStream WriteStream(long sizeHint, GitObjectType type)
    {
        throw new NotSupportedException();
    }

    public bool Exists(in GitObjectID id)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        GitObjectDatabase.ThrowIfWrongIdType(in id, this.options.ObjectIdType);

        return this.TryFindPackEntry(in id, out _);
    }

    public GitOdbPrefixResult ExistsPrefix(in GitObjectID prefixId, ushort prefixLength, out GitObjectID foundId)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        GitObjectDatabase.ThrowIfWrongIdType(in prefixId, this.options.ObjectIdType);

        var result = this.TryFindPackEntry(in prefixId, prefixLength, out var entry);
        
        if (result == GitOdbPrefixResult.Found)
        {
            foundId = entry.Id;
            return GitOdbPrefixResult.Found;
        }

        foundId = default;
        return result;
    }

    public void Refresh()
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        if (this.packFolder == null)
            return;
        
        if (!FileSystemHelpers.p_stat(this.packFolder, out var stat) || !stat.st_mode.IsDirectory)
            throw new GitObjectDatabaseException("Failed to refresh pack files!");

        foreach (string indexFile in Directory.EnumerateFiles(this.packFolder, "*.idx"))
        {
            var prefix = indexFile.AsSpan(0, indexFile.Length - dotIdxExtension.Length);

            if (this.midxPacks.FindIndex(
                    static (packFile, prefix) => packFile.PackName.StartsWith(prefix),
                    prefix) >= 0
                || this.packs.FindIndex(
                    static (packFile, prefix) => packFile.PackName.StartsWith(prefix),
                    prefix) >= 0)
            {
                continue;
            }

            var pack = GitPackFile.GetPack(indexFile, this.options.ObjectIdType);

            if (pack == null)
                continue;
            
            this.packs.Add(pack);
        }
        
        try
        {
            this.RefreshMultiPackIndex();
        }
        catch
        {
            // Failing here is fine: the multi-pack-index just isn't used.
        }
    }

    public IGitObjectDatabaseWritePack WritePack(GitObjectDatabase objectDatabase, GitIndexerProgressCallback? progressCallback)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        ArgumentNullException.ThrowIfNull(objectDatabase);
        
        var indexer = new GitIndexer(this.packFolder, 0, objectDatabase, progressCallback);

        return new WritePackObject(this, indexer);
    }

    public void WriteMultiPackIndex()
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        using var writer = new GitMultiPackIndexFile.Writer(this.packFolder, this.options.ObjectIdType);

        foreach (var pack in this.midxPacks)
        {
            writer.Add(this.GetIndexPath(pack));
        }

        foreach (var pack in this.packs)
        {
            writer.Add(this.GetIndexPath(pack));
        }
        
        this.RemoveMultiPackIndex();
        
        writer.Commit();
        
        this.RefreshMultiPackIndex();
    }

    public bool Freshen(in GitObjectID id)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        GitObjectDatabase.ThrowIfWrongIdType(in id, this.options.ObjectIdType);

        if (!this.TryFindPackEntry(in id, out GitPackEntry entry))
        {
            return false;
        }

        var now = DateTime.UtcNow;

        if (entry.PackFile.LastFreshen > now - new TimeSpan(0, 0, FreshenFrequency))
        {
            return true;
        }

        try
        {
            File.SetLastAccessTimeUtc(entry.PackFile.PackName, now);
            entry.PackFile.LastFreshen = now;
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private static int PackFileCompare(GitPackFile file1, GitPackFile file2)
    {
        // Local packs tend to contain objects more specific or relevant than remote packs. Remote packs may also be on a
        // network mounted filesystem. Local packs are favored for these reasons.
        int cmp = file1.PackLocal.CompareTo(file2.PackLocal);
        if (cmp != 0)
        {
            return -cmp;
        }

        // Newer packs usually hold recent objects, and those are the ones read most.
        return file1.ModifiedTime.CompareTo(file2.ModifiedTime);
    }

    private static int ByNameSearchCompare(string path, GitPackFile pack)
    {
        return pack.PackName.CompareTo(path, StringComparison.InvariantCulture);
    }

    private bool TryFindPackEntry(in GitObjectID id, out GitPackEntry entry)
    {
        int hexSize = this.options.ObjectIdType.HexSize;
        GitOdbPrefixResult result;

        if (this.midxFile != null)
        {
            result = this.midxFile.FindEntry(in id, (ushort)hexSize, out var multiPackEntry);

            Debug.Assert(result is GitOdbPrefixResult.Found or GitOdbPrefixResult.NotFound);

            if (result == GitOdbPrefixResult.Found && (uint)multiPackEntry!.PackIndex < (uint)this.midxPacks.Count)
            {
                entry = new GitPackEntry()
                {
                    Id = multiPackEntry.Id,
                    Offset = multiPackEntry.Offset,
                    PackFile = this.midxPacks[multiPackEntry.PackIndex]
                };
                return true;
            }
        }

        entry = default;
        result = this.lastFound?.FindEntry(in id, (ushort)hexSize, out entry) ?? GitOdbPrefixResult.NotFound;
        if (result == GitOdbPrefixResult.Found)
        {
            return true;
        }

        foreach (var pack in this.packs)
        {
            if (pack == this.lastFound)
            {
                continue;
            }

            result = pack.FindEntry(in id, (ushort)hexSize, out entry);

            Debug.Assert(result is GitOdbPrefixResult.Found or GitOdbPrefixResult.NotFound);

            if (result == GitOdbPrefixResult.Found)
            {
                this.lastFound = pack;
                return true;
            }
        }

        return false;
    }

    private GitOdbPrefixResult TryFindPackEntry(in GitObjectID id, ushort prefixLength, out GitPackEntry entry)
    {
        GitPackEntry foundEntry = default;
        bool found = false;
        
        var lastFound = this.lastFound;
        GitOdbPrefixResult result;

        if (this.midxFile is not null)
        {
            result = this.midxFile.FindEntry(in id, prefixLength, out var multiPackEntry);
            Debug.Assert(Enum.IsDefined(result) && (result != GitOdbPrefixResult.Found || multiPackEntry != null));

            if (result == GitOdbPrefixResult.Ambiguous)
            {
                entry = default;
                return GitOdbPrefixResult.Ambiguous;
            }

            if (result == GitOdbPrefixResult.Found && (uint)multiPackEntry!.PackIndex < (uint)this.midxPacks.Count)
            {
                foundEntry = new GitPackEntry
                {
                    Id = multiPackEntry.Id,
                    Offset = multiPackEntry.Offset,
                    PackFile = this.midxPacks[multiPackEntry.PackIndex]
                };
                found = true;
            }
        }

        if (lastFound != null)
        {
            result = lastFound.FindEntry(in id, prefixLength, out var tmpEntry);
            Debug.Assert(Enum.IsDefined(result));

            if (result == GitOdbPrefixResult.Ambiguous)
            {
                entry = default;
                return GitOdbPrefixResult.Ambiguous;
            }

            if (result == GitOdbPrefixResult.Found)
            {
                if (found && !GitObjectID.Equals(in foundEntry.Id, in tmpEntry.Id))
                {
                    entry = default;
                    return GitOdbPrefixResult.Ambiguous;
                }

                if (!found)
                {
                    foundEntry = tmpEntry;
                    found = true;
                }
            }
        }

        foreach (var pack in this.packs)
        {
            result = pack.FindEntry(in id, prefixLength, out var tmpEntry);
            Debug.Assert(Enum.IsDefined(result));

            if (result == GitOdbPrefixResult.Ambiguous)
            {
                entry = default;
                return GitOdbPrefixResult.Ambiguous;
            }

            if (result == GitOdbPrefixResult.Found)
            {
                if (found && !GitObjectID.Equals(in foundEntry.Id, in tmpEntry.Id))
                {
                    entry = default;
                    return GitOdbPrefixResult.Ambiguous;
                }

                if (!found)
                {
                    foundEntry = tmpEntry;
                    found = true;
                    this.lastFound = pack;
                }
            }
        }

        if (found)
        {
            entry = foundEntry;
            return GitOdbPrefixResult.Found;
        }

        entry = default;
        return GitOdbPrefixResult.NotFound;
    }

    private void RemoveMultiPackIndex()
    {
        this.packs.AddRange(this.midxPacks);
        this.midxPacks.Clear();
        this.midxFile?.Dispose();
        this.midxFile = null;
    }

    private const string dotIdxExtension = ".idx";

    private void ProcessMultiPackIndexPack(string packFileName)
    {
        string packPath = GitPath.PosixJoin(this.packFolder, packFileName);

        if (packPath.Length <= dotIdxExtension.Length || !packPath.EndsWith(dotIdxExtension))
        {
            throw new GitObjectDatabaseException("Multi-pack index file contained a non-index!");
        }

        int foundPosition = this.packs.FindIndex(
            (packFile, indexPrefix) =>
            {
                Debug.Assert(packFile.PackName.EndsWith(".pack"));
                return packFile.PackName.AsSpan()[..^5].Equals(indexPrefix, StringComparison.InvariantCulture);
            },
            packPath.AsSpan(0, packPath.Length - dotIdxExtension.Length));

        if (foundPosition >= 0)
        {
            this.midxPacks.Add(this.packs[foundPosition]);
            this.packs.RemoveAt(foundPosition);
            return;
        }

        this.midxPacks.Add(GitPackFile.GetPack(packPath, this.options.ObjectIdType));
    }

    private void RefreshMultiPackIndex()
    {
        string midxPath = GitPath.PosixJoin(this.packFolder, Constants.MultiPackIndexFileName);

        if (this.midxFile != null)
        {
            if (!this.midxFile.NeedsRefresh(midxPath))
            {
                return;
            }

            this.RemoveMultiPackIndex();
        }

        this.midxFile = new GitMultiPackIndexFile(midxPath, this.options.ObjectIdType);

        this.midxPacks.EnsureCapacity(this.midxFile.PackFileNames.Count);

        try
        {
            foreach (var packName in this.midxFile.PackFileNames)
            {
                this.ProcessMultiPackIndexPack(packName);
            }
        }
        catch
        {
            this.RemoveMultiPackIndex();
            throw;
        }
    }

    private string GetIndexPath(GitPackFile packFile)
    {
        if (!packFile.PackName.EndsWith(".pack"))
            throw new GitObjectDatabaseException("Pack file name does not end in '.pack'!");
        
        string idxPath = GitRepository.PrettifyPath(packFile.PackName, this.packFolder);

        return Path.ChangeExtension(idxPath, ".idx");
    }
    
    private sealed class WritePackObject : IGitObjectDatabaseWritePack
    {
        private GitOdbPackBackend _backend;
        public GitIndexer Indexer;

        public WritePackObject(GitOdbPackBackend backend, GitIndexer indexer)
        {
            this._backend = backend;
            this.Indexer = indexer;
        }

        public IGitObjectDatabaseBackend Backend => this._backend;

        public void Dispose()
        {
            this.Indexer.Dispose();
        }

        public void Append(ReadOnlySpan<byte> data, GitIndexerProgress stats, CancellationToken cancellationToken = default)
        {
            this.Indexer.Append(data, stats, cancellationToken);
        }

        public void Commit(GitIndexerProgress stats, CancellationToken cancellationToken = default)
        {
            this.Indexer.Commit(stats, cancellationToken);
        }
    }
}