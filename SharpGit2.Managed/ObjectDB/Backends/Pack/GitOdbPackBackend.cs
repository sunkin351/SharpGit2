using System.Buffers;
using System.Collections;
using System.Diagnostics;

using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.ObjectDB.Backends.Pack;

internal sealed class GitOdbPackBackend : IGitObjectDatabaseBackend
{
    private const int FreshenFrequency = 2;

    private GitObjectDatabasePackBackendOptions _options;
    private GitMultiPackIndexFile? _midxFile;
    private List<GitPackFile> _midxPacks = [], _packs = [];
    private GitPackFile? _lastFound;
    private string _packFolder;

    public IEnumerator<GitObjectID> GetEnumerator()
    {
        throw new NotImplementedException();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return this.GetEnumerator();
    }

    public void Dispose()
    {
        throw new NotImplementedException();
    }

    public GitObjectDatabase Database { get; set; }
    public GitOdbBackendSupportedOperations SupportedOperations { get; }

    public bool TryRead(in GitObjectID id, IBufferWriter<byte> destination, out GitObjectType type)
    {
        throw new NotImplementedException();
    }

    public GitOdbPrefixResult TryReadPrefix(
        in GitObjectID prefix,
        ushort prefixLen,
        out GitObjectID id,
        IBufferWriter<byte> destination,
        out GitObjectType type)
    {
        throw new NotImplementedException();
    }

    public bool TryReadHeader(in GitObjectID id, out long size, out GitObjectType type)
    {
        throw new NotImplementedException();
    }

    public GitOdbPrefixResult TryReadHeaderPrefix(
        in GitObjectID id,
        ushort prefixLength,
        out GitObjectID foundId,
        out int size,
        out GitObjectType type)
    {
        throw new NotImplementedException();
    }

    public bool TryReadStream(in GitObjectID id, out GitObjectType type, out Stream stream)
    {
        throw new NotImplementedException();
    }

    public void Write(in GitObjectID id, ReadOnlySpan<byte> objectData, GitObjectType type)
    {
        throw new NotImplementedException();
    }

    public GitOdbStream WriteStream(long sizeHint, GitObjectType type)
    {
        throw new NotImplementedException();
    }

    public bool Exists(in GitObjectID id)
    {
        throw new NotImplementedException();
    }

    public GitOdbPrefixResult ExistsPrefix(in GitObjectID prefix, ushort prefixLen, out GitObjectID id)
    {
        throw new NotImplementedException();
    }

    public void Refresh()
    {
        throw new NotImplementedException();
    }

    public IGitObjectDatabaseWritePack WritePack(GitObjectDatabase objectDB, GitIndexerProgressCallback progressCB)
    {
        throw new NotImplementedException();
    }

    public void WriteMultiPackIndex()
    {
        throw new NotImplementedException();
    }

    public bool Freshen(in GitObjectID id)
    {
        throw new NotImplementedException();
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

    private GitPackEntry? FindPackEntry(in GitObjectID id)
    {
        var lastFound = this._lastFound;

        int hexSize = this._options.ObjectIdType.HexSize;
        GitOdbPrefixResult result;

        if (this._midxFile != null)
        {
            result = this._midxFile.FindEntry(in id, (ushort)hexSize, out var multiPackEntry);

            Debug.Assert(result is GitOdbPrefixResult.Found or GitOdbPrefixResult.NotFound);

            if (result == GitOdbPrefixResult.Found && (uint)multiPackEntry!.PackIndex < (uint)this._midxPacks.Count)
            {
                return new GitPackEntry
                {
                    Id = multiPackEntry.Id,
                    Offset = multiPackEntry.Offset,
                    PackFile = this._midxPacks[multiPackEntry.PackIndex]
                };
            }
        }

        GitPackEntry? entry = null;
        result = lastFound?.FindEntry(in id, (ushort)hexSize, out entry) ?? GitOdbPrefixResult.NotFound;
        if (result == GitOdbPrefixResult.Found)
        {
            return entry;
        }

        foreach (var pack in this._packs)
        {
            if (pack == lastFound)
            {
                continue;
            }

            result = pack.FindEntry(in id, (ushort)hexSize, out entry);

            Debug.Assert(result is GitOdbPrefixResult.Found or GitOdbPrefixResult.NotFound);

            if (result == GitOdbPrefixResult.Found)
            {
                this._lastFound = pack;
                return entry;
            }
        }

        return null;
    }

    private GitOdbPrefixResult FindPackEntry(in GitObjectID id, ushort prefixLength, out GitPackEntry? entry)
    {
        GitPackEntry? foundEntry = null;
        var lastFound = this._lastFound;
        GitOdbPrefixResult result;

        if (this._midxFile is not null)
        {
            result = this._midxFile.FindEntry(in id, prefixLength, out var multiPackEntry);
            Debug.Assert(Enum.IsDefined(result) && (result != GitOdbPrefixResult.Found || multiPackEntry != null));

            if (result == GitOdbPrefixResult.Ambiguous)
            {
                entry = null;
                return GitOdbPrefixResult.Ambiguous;
            }

            if (result == GitOdbPrefixResult.Found && (uint)multiPackEntry!.PackIndex < (uint)this._midxPacks.Count)
            {
                foundEntry = new GitPackEntry
                {
                    Id = multiPackEntry.Id,
                    Offset = multiPackEntry.Offset,
                    PackFile = this._midxPacks[multiPackEntry.PackIndex]
                };
            }
        }

        if (lastFound != null)
        {
            result = lastFound.FindEntry(in id, prefixLength, out var tmpEntry);
            Debug.Assert(Enum.IsDefined(result) && (result != GitOdbPrefixResult.Found || tmpEntry != null));

            if (result == GitOdbPrefixResult.Ambiguous)
            {
                entry = null;
                return GitOdbPrefixResult.Ambiguous;
            }

            if (result == GitOdbPrefixResult.Found)
            {
                Debug.Assert(tmpEntry != null);

                if (foundEntry != null && !GitObjectID.Equals(in foundEntry.Id, in tmpEntry.Id))
                {
                    entry = null;
                    return GitOdbPrefixResult.Ambiguous;
                }

                foundEntry ??= tmpEntry;
            }
        }

        foreach (var pack in this._packs)
        {
            result = pack.FindEntry(in id, prefixLength, out var tmpEntry);
            Debug.Assert(Enum.IsDefined(result) && (result != GitOdbPrefixResult.Found || tmpEntry != null));

            if (result == GitOdbPrefixResult.Ambiguous)
            {
                entry = null;
                return GitOdbPrefixResult.Ambiguous;
            }

            if (result == GitOdbPrefixResult.Found)
            {
                Debug.Assert(tmpEntry != null);

                if (foundEntry != null && !GitObjectID.Equals(in foundEntry.Id, in tmpEntry.Id))
                {
                    entry = null;
                    return GitOdbPrefixResult.Ambiguous;
                }

                foundEntry ??= tmpEntry;
                this._lastFound = pack;
            }
        }

        return (entry = foundEntry) != null ? GitOdbPrefixResult.Found : GitOdbPrefixResult.NotFound;
    }

    private void RemoveMultiPackIndex()
    {
        this._packs.AddRange(this._midxPacks);
        this._midxPacks.Clear();
        this._midxFile?.Dispose();
        this._midxFile = null;
    }

    private const string dotIdxExtension = ".idx";

    private void ProcessMultiPackIndexPack(int i, string packFileName)
    {
        string packPath = GitPath.PosixJoin(this._packFolder, packFileName);

        if (packPath.Length <= dotIdxExtension.Length || !packPath.EndsWith(dotIdxExtension))
        {
            throw new GitObjectDatabaseException("Multi-pack index file contained a non-index!");
        }

        int foundPosition = this._packs.FindIndex(
            (packFile, indexPrefix) => packFile.PackName.Equals(indexPrefix, StringComparison.InvariantCulture),
            packPath.AsSpan(0, packPath.Length - dotIdxExtension.Length));

        if (foundPosition >= 0)
        {
            this._midxPacks.Insert(i, this._packs[foundPosition]);
            this._packs.RemoveAt(foundPosition);
            return;
        }

        this._midxPacks.Insert(i, GitMWindow.GetPack(packPath, this._options.ObjectIdType)!);
    }

    private void RefreshMultiPackIndex()
    {
        string midxPath = GitPath.PosixJoin(this._packFolder, Constants.MultiPackIndexFileName);

        if (this._midxFile != null)
        {
            if (!this._midxFile.NeedsRefresh(midxPath))
            {
                return;
            }

            this.RemoveMultiPackIndex();
        }

        var midx = new GitMultiPackIndexFile(midxPath, this._options.ObjectIdType);

        //new GitMultiPackIndexFile().
    }

    private void PackFileLoadCallback(string path)
    {
        if (path.Length <= dotIdxExtension.Length || !path.EndsWith(dotIdxExtension))
        {
            return;
        }

        var indexPrefix = path.AsSpan(0, path.Length - dotIdxExtension.Length);

        foreach (var packFile in this._midxPacks)
        {
            if (packFile.PackName.Equals(indexPrefix, StringComparison.InvariantCulture))
            {
                return;
            }
        }

        foreach (var packFile in this._packs)
        {
            if (packFile.PackName.Equals(indexPrefix, StringComparison.InvariantCulture))
            {
                return;
            }
        }

        var pack = GitMWindow.GetPack(path, this._options.ObjectIdType);

        if (pack == null)
        {
            return;
        }

        this._packs.Add(pack);
    }

    private sealed class WritePackObject : IGitObjectDatabaseWritePack
    {
        public GitIndexer Indexer;


        public void Dispose()
        {
            throw new NotImplementedException();
        }

        public void Append(ReadOnlySpan<byte> data, in GitIndexerProgress stats)
        {
            throw new NotImplementedException();
        }

        public void Commit(in GitIndexerProgress stats)
        {
            throw new NotImplementedException();
        }
    }
}