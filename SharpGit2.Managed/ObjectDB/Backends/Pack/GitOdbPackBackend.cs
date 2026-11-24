using System.Buffers;
using System.Collections;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

using Mono.Unix;
using Mono.Unix.Native;

using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.ObjectDB.Backends.Pack;

/// <summary>
/// Reads objects from the pack files of an object database.
/// </summary>
/// <remarks>
/// <para>
/// Everything the backend reads is in a <see cref="PackSet"/>, which is never changed once it was published. Readers take the
/// current one once and use only that, so they never see a half-updated list. <see cref="Refresh"/>, <see cref="WriteMultiPackIndex"/>
/// and <see cref="Dispose"/> build a new set and swap it in, one at a time under a lock which readers never take.
/// </para>
/// <para>
/// A set owns one reference to each of its packs and to its multi-pack-index. A pack that falls out of the current set is released
/// right after the swap. Reads that are under way still finish, but a read that only starts after that fails with
/// <see cref="ObjectDisposedException"/> before it does anything. Readers answer that by trying again with the newer set.
/// </para>
/// </remarks>
internal sealed class GitOdbPackBackend : IGitObjectDatabaseBackend
{
    private const int FreshenFrequency = 2;

    // Every try is for a newer set than the one before, so this is only a guard against a loop that can't happen.
    private const int MaxReadAttempts = 16;

    private GitObjectDatabasePackBackendOptions options;
    private readonly string? packFolder;

    // Only changed under writeLock, by replacing it. Read without a lock.
    private PackSet current = PackSet.Empty;
    private readonly Lock writeLock = new();
    private volatile bool disposed;

    /// <summary>Everything a read needs. Immutable apart from the <see cref="LastFound"/> hint.</summary>
    private sealed class PackSet
    {
        public static readonly PackSet Empty = new([], [], null, null);

        /// <summary>Packs which aren't in the multi-pack-index.</summary>
        public readonly GitPackFile[] Packs;

        /// <summary>The packs of the multi-pack-index, in the order it refers to them.</summary>
        public readonly GitPackFile[] MidxPacks;

        public readonly GitMultiPackIndexFile? Midx;

        private GitPackFile? lastFound;

        public PackSet(GitPackFile[] packs, GitPackFile[] midxPacks, GitMultiPackIndexFile? midx, GitPackFile? lastFound)
        {
            this.Packs = packs;
            this.MidxPacks = midxPacks;
            this.Midx = midx;
            this.lastFound = lastFound;
        }

        /// <summary>The pack which last had a hit. Looked at first, as objects tend to be read together. Only a hint.</summary>
        public GitPackFile? LastFound
        {
            get => Volatile.Read(ref this.lastFound);
            set => Volatile.Write(ref this.lastFound, value);
        }

        /// <summary>
        /// Keeps everything in the set from being released until the leases are disposed.
        /// </summary>
        /// <returns><see langword="false"/> if something was already released, in which case nothing is held.</returns>
        public bool TryHoldAll(List<ReadLease> leases)
        {
            foreach (var pack in this.MidxPacks)
            {
                if (!pack.TryEnter(out var lease))
                {
                    ReleaseAll(leases);
                    return false;
                }

                leases.Add(lease);
            }

            foreach (var pack in this.Packs)
            {
                if (!pack.TryEnter(out var lease))
                {
                    ReleaseAll(leases);
                    return false;
                }

                leases.Add(lease);
            }

            if (this.Midx != null)
            {
                if (!this.Midx.TryEnter(out var lease))
                {
                    ReleaseAll(leases);
                    return false;
                }

                leases.Add(lease);
            }

            return true;
        }

        public static void ReleaseAll(List<ReadLease> leases)
        {
            foreach (var lease in leases)
            {
                lease.Dispose();
            }

            leases.Clear();
        }
    }

    public GitOdbPackBackend(int initialCapacity, in GitObjectDatabasePackBackendOptions options)
    {
        this.options = options.ObjectIdType == default ? options with { ObjectIdType = GitObjectIDType.Default } : options;
    }

    public GitOdbPackBackend(string objectsDirectory, in GitObjectDatabasePackBackendOptions options)
        : this(8, in options)
    {
        string packDir = GitPath.PosixJoin(objectsDirectory, "pack");

        if (Directory.Exists(packDir))
        {
            // Loaded packs always have full paths, and so do the files enumerated from a full folder path.
            this.packFolder = Path.GetFullPath(packDir);
            this.Refresh();
        }
    }

    public static GitOdbPackBackend OpenOnePack(string indexFile, in GitObjectDatabasePackBackendOptions options)
    {
        var pack = GitPackFile.GetPack(indexFile, options.ObjectIdType)
            ?? throw new GitObjectDatabaseException("Invalid pack file!");

        var backend = new GitOdbPackBackend(1, in options);

        backend.current = new PackSet([pack], [], null, null);

        return backend;
    }

    public void Dispose()
    {
        PackSet old;

        lock (this.writeLock)
        {
            if (this.disposed)
            {
                return;
            }

            this.disposed = true;

            // Reads that start from here on find nothing to read from, and the ones under way keep what they use.
            old = this.current;
            Volatile.Write(ref this.current, PackSet.Empty);
        }

        ReleaseSet(old);
    }

    /// <summary>Releases everything a set owns. It must not be the current one, or be shared with it.</summary>
    private static void ReleaseSet(PackSet set)
    {
        foreach (var pack in set.Packs)
        {
            pack.Dispose();
        }

        foreach (var pack in set.MidxPacks)
        {
            pack.Dispose();
        }

        set.Midx?.Dispose();
    }

    /// <summary>Gets the set to read from.</summary>
    /// <remarks>
    /// The set is read before the disposed check: <see cref="Dispose"/> marks the backend disposed and only then swaps in the
    /// empty set, so a reader that gets the empty set is sure to see the mark too. Checking first left a window where a read
    /// passed the check, then took the empty set and reported the object missing instead of failing.
    /// </remarks>
    private PackSet Snapshot()
    {
        var set = Volatile.Read(ref this.current);

        ObjectDisposedException.ThrowIf(this.disposed, this);

        return set;
    }

    /// <summary>
    /// Whether a failure is because a pack was released or removed since the set was made.
    /// A pack is only opened when it is first read, so one that was deleted since the last refresh fails when it is opened.
    /// </summary>
    private static bool IsStalePack(Exception e)
    {
        return e is ObjectDisposedException or FileNotFoundException or DirectoryNotFoundException;
    }

    /// <summary>
    /// Works out whether a read which failed for a reason <see cref="IsStalePack"/> likes should be tried again with a newer set.
    /// </summary>
    private bool TryRecover(PackSet used, Exception failure, ref int attempt)
    {
        if (this.disposed)
        {
            return false;
        }

        // If nothing replaced the set, then the failure may be because of a file that is gone. Looking at the folder tells.
        // That doesn't help with a pack which was released, which only happens when a newer set exists.
        if (ReferenceEquals(used, Volatile.Read(ref this.current)) && failure is not ObjectDisposedException && this.packFolder != null)
        {
            try
            {
                this.Refresh();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or GitObjectDatabaseException or ObjectDisposedException)
            {
                return false;
            }
        }

        return !ReferenceEquals(used, Volatile.Read(ref this.current)) && ++attempt < MaxReadAttempts;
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
                  | GitOdbBackendSupportedOperations.ReadHeader
                  | GitOdbBackendSupportedOperations.ReadStream;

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

        var leases = new List<ReadLease>();
        PackSet set;

        // The enumeration reads from one set. Everything in it is held until it is done, so a refresh meanwhile can't pull a pack out
        // from under it. Nothing was returned yet if holding or opening fails, so starting over with a newer set is harmless.
        for (int attempt = 0; ; )
        {
            set = this.Snapshot();

            try
            {
                if (set.TryHoldAll(leases))
                {
                    try
                    {
                        // Packs are opened when first read, which must not be left to happen between two ids that are returned.
                        foreach (var pack in set.MidxPacks)
                        {
                            pack.Open();
                        }

                        foreach (var pack in set.Packs)
                        {
                            pack.Open();
                        }

                        break;
                    }
                    catch
                    {
                        PackSet.ReleaseAll(leases);
                        throw;
                    }
                }

                if (!this.TryRecover(set, new ObjectDisposedException(nameof(GitPackFile)), ref attempt))
                {
                    throw new ObjectDisposedException(nameof(GitOdbPackBackend));
                }
            }
            catch (Exception e) when (IsStalePack(e) && e is not ObjectDisposedException { ObjectName: nameof(GitOdbPackBackend) })
            {
                if (!this.TryRecover(set, e, ref attempt))
                {
                    throw;
                }
            }
        }

        try
        {
            if (set.Midx != null)
            {
                foreach (var id in set.Midx.EnumerateEntries())
                {
                    yield return id;
                }
            }

            foreach (var pack in set.Packs)
            {
                foreach (var id in pack)
                {
                    yield return id;
                }
            }
        }
        finally
        {
            PackSet.ReleaseAll(leases);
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

        for (int attempt = 0; ; )
        {
            var set = this.Snapshot();

            try
            {
                if (!this.TryFindPackEntry(set, in id, out var entry))
                {
                    type = default;
                    return false;
                }

                // Nothing was written to the destination if the pack was released, as that is noticed before anything is read.
                type = entry.PackFile.Unpack(entry.Offset, destination);
                return true;
            }
            catch (Exception e) when (IsStalePack(e))
            {
                if (!this.TryRecover(set, e, ref attempt))
                {
                    throw;
                }
            }
        }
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

        for (int attempt = 0; ; )
        {
            var set = this.Snapshot();

            try
            {
                var result = this.TryFindPackEntry(set, in prefixId, prefixLength, out var entry);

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
            catch (Exception e) when (IsStalePack(e))
            {
                if (!this.TryRecover(set, e, ref attempt))
                {
                    throw;
                }
            }
        }
    }

    public bool TryReadHeader(in GitObjectID id, out long size, out GitObjectType type)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        GitObjectDatabase.ThrowIfWrongIdType(in id, this.options.ObjectIdType);

        for (int attempt = 0; ; )
        {
            var set = this.Snapshot();

            try
            {
                if (this.TryFindPackEntry(set, in id, out var entry))
                {
                    (size, type) = entry.PackFile.ResolveHeader(entry.Offset);
                    return true;
                }

                size = 0;
                type = default;
                return false;
            }
            catch (Exception e) when (IsStalePack(e))
            {
                if (!this.TryRecover(set, e, ref attempt))
                {
                    throw;
                }
            }
        }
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

        for (int attempt = 0; ; )
        {
            var set = this.Snapshot();

            try
            {
                var result = this.TryFindPackEntry(set, in prefixId, prefixLength, out var entry);

                if (result == GitOdbPrefixResult.Found)
                {
                    (size, type) = entry.PackFile.ResolveHeader(entry.Offset);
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
            catch (Exception e) when (IsStalePack(e))
            {
                if (!this.TryRecover(set, e, ref attempt))
                {
                    throw;
                }
            }
        }
    }

    public bool TryReadStream(in GitObjectID id, out GitObjectType type, out long size, [NotNullWhen(true)] out Stream? stream)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        GitObjectDatabase.ThrowIfWrongIdType(in id, this.options.ObjectIdType);

        for (int attempt = 0; ; )
        {
            var set = this.Snapshot();

            try
            {
                if (!this.TryFindPackEntry(set, in id, out var entry))
                {
                    type = default;
                    size = 0;
                    stream = null;
                    return false;
                }

                return entry.PackFile.TryOpenObjectStream(entry.Offset, out type, out size, out stream);
            }
            catch (Exception e) when (IsStalePack(e))
            {
                if (!this.TryRecover(set, e, ref attempt))
                {
                    throw;
                }
            }
        }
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

        for (int attempt = 0; ; )
        {
            var set = this.Snapshot();

            try
            {
                return this.TryFindPackEntry(set, in id, out _);
            }
            catch (Exception e) when (IsStalePack(e))
            {
                if (!this.TryRecover(set, e, ref attempt))
                {
                    throw;
                }
            }
        }
    }

    public GitOdbPrefixResult ExistsPrefix(in GitObjectID prefixId, ushort prefixLength, out GitObjectID foundId)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        GitObjectDatabase.ThrowIfWrongIdType(in prefixId, this.options.ObjectIdType);

        int maxLength = this.options.ObjectIdType.HexSize;
        ArgumentOutOfRangeException.ThrowIfGreaterThan(prefixLength, maxLength);

        if (prefixLength < Constants.MinimumObjectIDPrefixLength)
        {
            foundId = default;
            return GitOdbPrefixResult.Ambiguous;
        }

        if (prefixLength == maxLength)
        {
            foundId = prefixId;
            foundId.IdType = this.options.ObjectIdType;

            if (this.Exists(in foundId))
            {
                return GitOdbPrefixResult.Found;
            }

            foundId = default;
            return GitOdbPrefixResult.NotFound;
        }

        for (int attempt = 0; ; )
        {
            var set = this.Snapshot();

            try
            {
                var result = this.TryFindPackEntry(set, in prefixId, prefixLength, out var entry);

                if (result == GitOdbPrefixResult.Found)
                {
                    foundId = entry.Id;
                    return GitOdbPrefixResult.Found;
                }

                foundId = default;
                return result;
            }
            catch (Exception e) when (IsStalePack(e))
            {
                if (!this.TryRecover(set, e, ref attempt))
                {
                    throw;
                }
            }
        }
    }

    public IGitObjectDatabaseWritePack WritePack(GitObjectDatabase objectDatabase, GitIndexerProgressCallback? progressCallback)
        => this.WritePack(objectDatabase, progressCallback, true);

    public IGitObjectDatabaseWritePack WritePack(GitObjectDatabase objectDatabase, GitIndexerProgressCallback? progressCallback, bool verifyConnectivity)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        if (this.packFolder == null)
        {
            throw new NotSupportedException("A backend of a single pack has no folder to write packs to.");
        }

        ArgumentNullException.ThrowIfNull(objectDatabase);

        // The pack is indexed with the backend's object format
        var indexer = new GitIndexer(this.packFolder, 0, objectDatabase, progressCallback, verifyConnectivity, this.options.ObjectIdType);

        return new WritePackObject(this, indexer);
    }

    public void Refresh()
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        if (this.packFolder == null)
            return;

        lock (this.writeLock)
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);

            this.RefreshLocked();
        }
    }

    private void RefreshLocked()
    {
        var old = this.current;

        if (!FileSystemHelpers.p_stat(this.packFolder, out var stat) || !stat.st_mode.IsDirectory)
            throw new GitObjectDatabaseException("Failed to refresh pack files!");

        var loaded = new Dictionary<string, GitPackFile>(old.MidxPacks.Length + old.Packs.Length, PackNameComparer.Instance);

        foreach (var pack in old.MidxPacks)
        {
            loaded[pack.PackName] = pack;
        }

        foreach (var pack in old.Packs)
        {
            loaded[pack.PackName] = pack;
        }

        var lookup = loaded.GetAlternateLookup<ReadOnlySpan<char>>();
        var present = new HashSet<GitPackFile>(loaded.Count);
        var packs = new List<GitPackFile>(old.Packs);

        // References taken here belong to nobody until the new set is published.
        var added = new List<GitPackFile>();
        var removed = new List<GitPackFile>();
        GitMultiPackIndexFile? retiredMidx = null;

        GitMultiPackIndexFile? midx;
        GitPackFile[] midxPacks;

        try
        {
            foreach (string indexFile in Directory.EnumerateFiles(this.packFolder, "*.idx"))
            {
                var stem = indexFile.AsSpan(0, indexFile.Length - dotIdxExtension.Length);

                if (lookup.TryGetValue(stem, out var existing))
                {
                    present.Add(existing);
                    continue;
                }

                GitPackFile? pack;
                try
                {
                    pack = GitPackFile.GetPack(indexFile, this.options.ObjectIdType);
                }
                catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException
                                              || (e is GitObjectDatabaseException && !File.Exists(Path.ChangeExtension(indexFile, dotPackExtension))))
                {
                    // Removed since the folder was listed, for example by a garbage collection. The next refresh will know.
                    continue;
                }

                if (pack == null)
                    continue;

                added.Add(pack);
                present.Add(pack);
                packs.Add(pack);
            }

            // Only swept once the whole folder was listed, so a failed listing never makes us forget packs that still exist.
            // Packs of the multi-pack-index are kept: their positions are referenced by the index, which is dropped as a whole
            // when it goes stale.
            packs.RemoveAll(pack =>
            {
                if (present.Contains(pack))
                {
                    return false;
                }

                removed.Add(pack);
                return true;
            });

            // The index refers to its packs by position, so it is no good once one of them is gone. It is dropped as a whole,
            // and the packs which are left go back to being on their own.
            var basis = old;

            if (old.Midx != null && old.MidxPacks.Any(pack => !present.Contains(pack)))
            {
                foreach (var pack in old.MidxPacks)
                {
                    if (present.Contains(pack))
                    {
                        packs.Add(pack);
                    }
                    else
                    {
                        removed.Add(pack);
                    }
                }

                retiredMidx = old.Midx;
                basis = new PackSet(old.Packs, [], null, old.LastFound);
            }

            try
            {
                // The file may have been written again without the pack that is gone, in which case it is used.
                (midx, midxPacks, var retired) = this.ResolveMultiPackIndex(basis, packs, added);
                retiredMidx ??= retired;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or GitObjectDatabaseException)
            {
                // Failing here is fine, for example if the file is corrupt or was replaced while it was read.
                // The multi-pack-index is then not used.
                midx = null;
                midxPacks = [];

                if (basis.Midx != null)
                {
                    packs.AddRange(basis.MidxPacks);
                    retiredMidx = basis.Midx;
                }
            }
        }
        catch
        {
            foreach (var pack in added)
            {
                pack.Dispose();
            }

            throw;
        }

        if (added.Count == 0 && removed.Count == 0 && retiredMidx == null && ReferenceEquals(midx, old.Midx))
        {
            return;
        }

        var lastFound = old.LastFound;
        var packArray = packs.ToArray();

        if (lastFound != null && Array.IndexOf(packArray, lastFound) < 0 && Array.IndexOf(midxPacks, lastFound) < 0)
        {
            lastFound = null;
        }

        Volatile.Write(ref this.current, new PackSet(packArray, midxPacks, midx, lastFound));

        // Only now that nobody gets the old set any more. Others holding the same pack keep it open, as it is refcounted.
        foreach (var pack in removed)
        {
            pack.Dispose();
        }

        retiredMidx?.Dispose();
    }

    /// <summary>
    /// Works out which multi-pack-index to use. Either it succeeds, or it changes nothing and throws.
    /// </summary>
    /// <param name="packs">The packs outside of the index. Packs move in and out of this list as the index changes.</param>
    /// <param name="added">References which were taken since the last set. The ones which this takes are added.</param>
    /// <returns>The index and its packs, and the index of <paramref name="old"/> if it is no longer used.</returns>
    /// <param name="old">The current set of packs.</param>
    private (GitMultiPackIndexFile? midx, GitPackFile[] midxPacks, GitMultiPackIndexFile? retired) ResolveMultiPackIndex(
        PackSet old,
        List<GitPackFile> packs,
        List<GitPackFile> added)
    {
        string midxPath = GitPath.PosixJoin(this.packFolder, Constants.MultiPackIndexFileName);

        // Most repositories have none, so don't depend on an exception to find that out.
        if (!File.Exists(midxPath))
        {
            if (old.Midx == null)
            {
                return (null, [], null);
            }

            packs.AddRange(old.MidxPacks);
            return (null, [], old.Midx);
        }

        if (old.Midx != null && !old.Midx.NeedsRefresh(midxPath))
        {
            return (old.Midx, old.MidxPacks, null);
        }

        var file = new GitMultiPackIndexFile(midxPath, this.options.ObjectIdType);

        // Worked on separately, so that it can be thrown away if something goes wrong.
        var candidates = new List<GitPackFile>(packs);
        if (old.Midx != null)
        {
            candidates.AddRange(old.MidxPacks);
        }

        var midxPacks = new List<GitPackFile>(file.PackFileNames.Count);
        var acquired = new List<GitPackFile>();

        try
        {
            foreach (var packName in file.PackFileNames)
            {
                this.ProcessMultiPackIndexPack(packName, candidates, midxPacks, acquired);
            }
        }
        catch
        {
            file.Dispose();

            foreach (var pack in acquired)
            {
                pack.Dispose();
            }

            throw;
        }

        packs.Clear();
        packs.AddRange(candidates);
        added.AddRange(acquired);

        return (file, midxPacks.ToArray(), old.Midx);
    }

    private void ProcessMultiPackIndexPack(string packFileName, List<GitPackFile> candidates, List<GitPackFile> midxPacks, List<GitPackFile> acquired)
    {
        string packPath = GitPath.PosixJoin(this.packFolder, packFileName);

        if (packPath.Length <= dotIdxExtension.Length || !packPath.EndsWith(dotIdxExtension, StringComparison.Ordinal))
        {
            throw new GitObjectDatabaseException("Multi-pack index file contained a non-index!");
        }

        int foundPosition = candidates.FindIndex(
            (packFile, indexPrefix) =>
            {
                Debug.Assert(packFile.PackName.EndsWith(".pack", StringComparison.Ordinal));
                return packFile.PackName.AsSpan()[..^5].SequenceEqual(indexPrefix);
            },
            packPath.AsSpan(0, packPath.Length - dotIdxExtension.Length));

        if (foundPosition >= 0)
        {
            midxPacks.Add(candidates[foundPosition]);
            candidates.RemoveAt(foundPosition);
            return;
        }

        // A pack that was removed can still be in the pack cache, in which case it would be handed out without a look at the file.
        if (!File.Exists(Path.ChangeExtension(packPath, dotPackExtension)))
        {
            throw new GitObjectDatabaseException("Multi-pack index refers to a pack that is gone!");
        }

        var pack = GitPackFile.GetPack(packPath, this.options.ObjectIdType);
        acquired.Add(pack);
        midxPacks.Add(pack);
    }

    public void WriteMultiPackIndex()
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        if (this.packFolder == null)
        {
            throw new NotSupportedException("A backend of a single pack has no folder to write a multi-pack-index to.");
        }

        lock (this.writeLock)
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);

            // The index lists what is in the folder, not what we knew of when we last looked.
            this.RefreshLocked();

            var old = this.current;

            using var writer = new GitMultiPackIndexFile.Writer(this.packFolder, this.options.ObjectIdType);

            foreach (var pack in old.MidxPacks)
            {
                writer.Add(this.GetIndexPath(pack));
            }

            foreach (var pack in old.Packs)
            {
                writer.Add(this.GetIndexPath(pack));
            }

            // The old index is let go of before it is replaced, as a mapped file can't be replaced everywhere.
            // Reads use the packs on their own until the new index is in place.
            if (old.Midx != null)
            {
                Volatile.Write(ref this.current, new PackSet([.. old.Packs, .. old.MidxPacks], [], null, old.LastFound));
                old.Midx.Dispose();
            }

            writer.Commit();

            this.LoadMultiPackIndexLocked();
        }
    }

    private void LoadMultiPackIndexLocked()
    {
        var old = this.current;
        var packs = new List<GitPackFile>(old.Packs);
        var added = new List<GitPackFile>();

        var (midx, midxPacks, retired) = this.ResolveMultiPackIndex(old, packs, added);

        if (ReferenceEquals(midx, old.Midx))
        {
            return;
        }

        var packArray = packs.ToArray();
        Volatile.Write(ref this.current, new PackSet(packArray, midxPacks, midx, old.LastFound));

        retired?.Dispose();
    }

    public bool Freshen(in GitObjectID id)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        GitObjectDatabase.ThrowIfWrongIdType(in id, this.options.ObjectIdType);

        GitPackEntry entry;

        for (int attempt = 0; ; )
        {
            var set = this.Snapshot();

            try
            {
                if (!this.TryFindPackEntry(set, in id, out entry))
                {
                    return false;
                }

                break;
            }
            catch (Exception e) when (IsStalePack(e))
            {
                if (!this.TryRecover(set, e, ref attempt))
                {
                    throw;
                }
            }
        }

        var now = DateTime.UtcNow;

        if (entry.PackFile.LastFreshen > now - new TimeSpan(0, 0, FreshenFrequency))
        {
            return true;
        }

        // The path-based setters work on read-only files, which packs usually are.
        try
        {
            if (OperatingSystem.IsWindows())
            {
                File.SetLastAccessTimeUtc(entry.PackFile.PackName, now);
                File.SetLastWriteTimeUtc(entry.PackFile.PackName, now);
            }
            else
            {
                // Same as the Windows version above, in a single system call.
                if (Syscall.utimensat(Syscall.AT_FDCWD, entry.PackFile.PackName, null, default) < 0)
                {
                    UnixMarshal.ThrowExceptionForLastError();
                }
            }

            entry.PackFile.LastFreshen = now;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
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
        return string.CompareOrdinal(pack.PackName, path);
    }

    private bool TryFindPackEntry(PackSet set, in GitObjectID id, out GitPackEntry entry)
    {
        int hexSize = this.options.ObjectIdType.HexSize;
        GitOdbPrefixResult result;

        if (set.Midx != null)
        {
            result = set.Midx.FindEntry(in id, (ushort)hexSize, out var multiPackEntry);

            Debug.Assert(result is GitOdbPrefixResult.Found or GitOdbPrefixResult.NotFound);

            if (result == GitOdbPrefixResult.Found && (uint)multiPackEntry!.PackIndex < (uint)set.MidxPacks.Length)
            {
                entry = new GitPackEntry()
                {
                    Id = multiPackEntry.Id,
                    Offset = multiPackEntry.Offset,
                    PackFile = set.MidxPacks[multiPackEntry.PackIndex]
                };
                return true;
            }
        }

        var lastFound = set.LastFound;

        entry = default;
        result = lastFound?.FindEntry(in id, (ushort)hexSize, out entry) ?? GitOdbPrefixResult.NotFound;
        if (result == GitOdbPrefixResult.Found)
        {
            return true;
        }

        foreach (var pack in set.Packs)
        {
            if (pack == lastFound)
            {
                continue;
            }

            result = pack.FindEntry(in id, (ushort)hexSize, out entry);

            Debug.Assert(result is GitOdbPrefixResult.Found or GitOdbPrefixResult.NotFound);

            if (result == GitOdbPrefixResult.Found)
            {
                set.LastFound = pack;
                return true;
            }
        }

        return false;
    }

    private GitOdbPrefixResult TryFindPackEntry(PackSet set, in GitObjectID id, ushort prefixLength, out GitPackEntry entry)
    {
        GitPackEntry foundEntry = default;
        bool found = false;

        var lastFound = set.LastFound;
        GitOdbPrefixResult result;

        if (set.Midx is not null)
        {
            result = set.Midx.FindEntry(in id, prefixLength, out var multiPackEntry);
            Debug.Assert(Enum.IsDefined(result) && (result != GitOdbPrefixResult.Found || multiPackEntry != null));

            if (result == GitOdbPrefixResult.Ambiguous)
            {
                entry = default;
                return GitOdbPrefixResult.Ambiguous;
            }

            if (result == GitOdbPrefixResult.Found && (uint)multiPackEntry!.PackIndex < (uint)set.MidxPacks.Length)
            {
                foundEntry = new GitPackEntry
                {
                    Id = multiPackEntry.Id,
                    Offset = multiPackEntry.Offset,
                    PackFile = set.MidxPacks[multiPackEntry.PackIndex]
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

        foreach (var pack in set.Packs)
        {
            if (pack == lastFound)
            {
                continue;
            }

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
                    set.LastFound = pack;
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

    private const string dotIdxExtension = ".idx";
    private const string dotPackExtension = ".pack";

    /// <summary>
    /// Compares pack file names with the stem of an index file path, without having to slice either into a new string.
    /// </summary>
    private sealed class PackNameComparer : IEqualityComparer<string>, IAlternateEqualityComparer<ReadOnlySpan<char>, string>
    {
        public static readonly PackNameComparer Instance = new();

        public bool Equals(string? x, string? y)
        {
            return string.Equals(x, y, StringComparison.Ordinal);
        }

        public int GetHashCode(string obj)
        {
            return GetHashCode(obj.AsSpan(0, obj.Length - dotPackExtension.Length));
        }

        public bool Equals(ReadOnlySpan<char> alternate, string other)
        {
            return other.Length - dotPackExtension.Length == alternate.Length
                   && other.AsSpan(0, alternate.Length).SequenceEqual(alternate);
        }

        public int GetHashCode(ReadOnlySpan<char> alternate)
        {
            return string.GetHashCode(alternate);
        }

        public string Create(ReadOnlySpan<char> alternate)
        {
            throw new NotSupportedException();
        }
    }

    private string GetIndexPath(GitPackFile packFile)
    {
        if (!packFile.PackName.EndsWith(".pack", StringComparison.Ordinal))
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

            // The pack is in the folder now. Nobody else would tell this backend, and the one who received it expects to find it.
            this._backend.Refresh();
        }
    }
}