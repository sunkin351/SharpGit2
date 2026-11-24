using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

using CommunityToolkit.HighPerformance;
using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.Internal;
using SharpGit2.Managed.ObjectDB.Backends.Pack;

namespace SharpGit2.Managed.ObjectDB;

/// <summary>
/// Indexes a pack file as it is received, and finishes it off into a pack file and index file pair.
/// Call <see cref="Append"/> with the data as it arrives, and then <see cref="Commit"/>.
/// </summary>
[SuppressMessage("ReSharper", "LocalVariableHidesMember")]
public sealed class GitIndexer : IDisposable
{
    private const GitObjectType Offset_Delta_Object = GitPackFile.Offset_Delta_Object,
        REF_Delta_Object = GitPackFile.REF_Delta_Object;

    private const int MaxInitialCapacity = 64 * 1024;

    private FileStream packStream;

    private bool parsedHeader,
        packCommitted,
        doFsync;
    private readonly bool doVerify;
    private readonly GitObjectIDType oidType;
    private GitPackHeader packHeader;
    private readonly UnixFileMode mode;
    /// <summary>Where the next entry starts, or the entry which is being read if it isn't complete yet.</summary>
    private long readPackPosition;
    private uint processedObjects;
    private uint objectCount;
    private readonly List<Entry> objects = [];
    internal List<DeltaInfo> deltas = [];
    private readonly uint[] fanout = new uint[256];
    private IncrementalHash hashContext;
    private string? name;
    private readonly GitIndexerProgressCallback? progressCallback;
    private readonly byte[] objectBuffer = new byte[1024 * 8];

    /// <summary>Inflates the entry being read. It carries on between calls to <see cref="Append"/> when an entry is cut off.</summary>
    private readonly GitPackEntryInflater inflater = new();

    // The entry being read, as found in its header
    private GitObjectType entryType;
    private DeltaInfo entryDelta;

    /// <summary>The offset of every object in the pack which has been indexed, to find duplicates and bases of deltas.</summary>
    private readonly Dictionary<GitObjectID, long> offsetsById = [];

    /// <summary>Objects which indexed objects refer to, but which are not (yet) in the pack or the object database. Only used when verifying.</summary>
    private readonly HashSet<GitObjectID> expectedOids = [];

    private readonly List<GitObjectID> referenceBuffer = [];
    private ArrayPoolBufferWriter<byte>? verifyBuffer;

    private readonly GitObjectDatabase? odb;

    private GitObjectID.IdByteArray inBuffer;
    private int inBufferLength;
    private IncrementalHash trailer;
    private bool disposed = false;

    /// <summary>Creates an indexer, writing the pack into a temporary file until it is committed.</summary>
    /// <param name="prefix">The directory the pack and index files are written to.</param>
    /// <param name="mode">The permissions of the pack and index files, or 0 for the default (read-only).</param>
    /// <param name="odb">
    /// The object database to take the base objects of a thin pack from, and to check connectivity against, or
    /// <see langword="null"/>.
    /// </param>
    /// <param name="progress">Receives the indexing progress, or <see langword="null"/>.</param>
    /// <param name="doVerify">Whether to check that every object the pack's objects refer to is available.</param>
    /// <param name="oidType">The object ID type of the pack.</param>
    public GitIndexer(string prefix, UnixFileMode mode, GitObjectDatabase? odb, GitIndexerProgressCallback? progress, bool doVerify = true, GitObjectIDType oidType = GitObjectIDType.SHA1)
    {
        const string suffix = "pack";

        if (!Enum.IsDefined(oidType))
            throw new ArgumentOutOfRangeException(nameof(oidType));

        this.oidType = oidType;
        this.odb = odb;
        this.progressCallback = progress;
        this.mode = mode == default ? Constants.PackFileMode : mode;

        string? tmpPath = null;
        try
        {
            var hashName = oidType.GetHashAlgorithmName();

            this.hashContext = IncrementalHash.CreateHash(hashName);
            this.trailer = IncrementalHash.CreateHash(hashName);

            this.doVerify = doVerify;

            if (GitRepository.FSyncGitDir)
                this.doFsync = true;

            string path = Path.Combine(Path.GetFullPath(prefix), suffix);

            tmpPath = path;

            // Others may read the pack while it's being written, as the deltas in it are resolved through a mapping of it.
            this.packStream = FileSystemHelpers.MakeAndOpenTemporary(ref tmpPath, this.mode, FileOptions.RandomAccess, FileShare.Read);
        }
        catch
        {
            this.hashContext?.Dispose();
            this.trailer?.Dispose();
            this.inflater.Dispose();

            if (this.packStream != null)
            {
                this.packStream.Dispose();

                Debug.Assert(tmpPath != null);

                FileSystemHelpers.p_unlink(tmpPath);
            }

            throw;
        }
    }

    /// <summary>Releases the indexer; an uncommitted pack is deleted.</summary>
    public void Dispose()
    {
        if (this.disposed)
            return;

        this.disposed = true;

        this.hashContext.Dispose();
        this.trailer.Dispose();
        this.inflater.Dispose();
        this.verifyBuffer?.Dispose();

        string path = this.packStream.Name;

        this.packStream.Dispose();

        if (!this.packCommitted)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Nothing more can be done about a temporary file
            }
        }
    }

    /// <summary>The name of the pack, which is the checksum at its end in hexadecimal. Only known once it has been committed.</summary>
    internal string? Name => this.name;

    /// <summary>
    /// Adds data to the pack. The data can be split up anywhere, including within the objects of the pack.
    /// </summary>
    /// <exception cref="OperationCanceledException">Cancellation was requested. The indexer can continue to be used afterwards.</exception>
    public void Append(ReadOnlySpan<byte> data, GitIndexerProgress stats, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        ArgumentNullException.ThrowIfNull(stats);

        this.AppendToPack(data);

        this.HashPartially(data);

        if (!this.parsedHeader)
        {
            if (this.packStream.Length < Unsafe.SizeOf<GitPackHeader>())
            {
                return;
            }

            this.packHeader = this.ParseHeader();
            this.parsedHeader = true;
            this.objectCount = BinaryPrimitives.ReverseEndianness(this.packHeader.HeaderEntries);
            this.readPackPosition = Unsafe.SizeOf<GitPackHeader>();

            Debug.Assert(GitOptions.MaxPackObjects <= int.MaxValue);

            uint totalObjects = this.objectCount <= GitOptions.MaxPackObjects ? this.objectCount : throw new GitIndexerException("Too many objects!");

            // The header is not to be trusted with how much memory to set aside up front
            this.objects.EnsureCapacity((int)Math.Min(totalObjects, MaxInitialCapacity));
            this.offsetsById.EnsureCapacity((int)Math.Min(totalObjects, MaxInitialCapacity));
            this.deltas.EnsureCapacity((int)Math.Min(totalObjects / 2, MaxInitialCapacity));

            stats.ReceivedObjects = 0;
            stats.LocalObjects = 0;
            stats.TotalDeltas = 0;
            stats.IndexedDeltas = 0;
            stats.IndexedObjects = 0;
            stats.TotalObjects = totalObjects;

            this.ReportProgress(stats, cancellationToken);
        }

        this.ReadObjects(stats, cancellationToken);
    }

    /// <summary>
    /// Finishes the pack: resolves its deltas, checks it, and writes it and its index into the pack directory.
    /// </summary>
    /// <exception cref="OperationCanceledException">Cancellation was requested. The indexer can't be committed any more.</exception>
    public void Commit(GitIndexerProgress stats, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        ArgumentNullException.ThrowIfNull(stats);

        if (this.packCommitted)
            throw new InvalidOperationException("The pack has already been committed!");

        if (!this.parsedHeader)
            throw new InvalidDataException("Incomplete pack header!");

        // Catch up on anything an earlier Append didn't get to, such as when it was cancelled
        this.ReadObjects(stats, cancellationToken);

        if (this.processedObjects < this.objectCount)
        {
            throw new InvalidDataException(
                $"Unexpected end of the pack! Only {this.processedObjects} of the {this.objectCount} objects it holds could be read. (early EOF)");
        }

        int checksumSize = this.oidType.HashSize;

        long expectedEnd = this.readPackPosition + checksumSize;
        long end = this.packStream.Length;
        if (expectedEnd != end)
        {
            throw new InvalidDataException(
                expectedEnd < end
                ? "Unexpected data at the end of the pack!"
                : "Missing Trailer at the end of the pack!");
        }

        this.packStream.Seek(-checksumSize, SeekOrigin.End);

        GitObjectID.IdByteArray inlineArray = default;
        Span<byte> buffer = ((Span<byte>)inlineArray)[..checksumSize];

        this.packStream.ReadExactly(buffer);

        Debug.Assert(buffer.SequenceEqual(((Span<byte>)this.inBuffer)[..checksumSize]));

        byte[] hash = this.trailer.GetCurrentHash();

        Debug.Assert(hash.Length == buffer.Length);

        if (!buffer.SequenceEqual(hash))
        {
            throw new InvalidDataException("Pack file trailer mismatch!");
        }

        stats.TotalDeltas = stats.TotalObjects - stats.IndexedObjects;

        if (this.ResolveDeltas(stats, cancellationToken))
        {
            // Bases were added to the pack, so it has a new checksum
            hash = this.trailer.GetCurrentHash();
        }

        if (stats.IndexedObjects != stats.TotalObjects)
        {
            throw new InvalidDataException("Unexpected end of the pack! (early EOF)");
        }

        // Is the resulting graph fully connected? If not, the pack is incomplete and thus corrupt.
        if (this.expectedOids.Count > 0)
        {
            throw new InvalidDataException($"The pack is missing {this.expectedOids.Count} objects!");
        }

        cancellationToken.ThrowIfCancellationRequested();

        this.objects.Sort(static (a, b) => a.Oid.CompareTo(b.Oid));

        // The pack is named after its trailer, so that packs with different content have different names
        this.name = Convert.ToHexStringLower(hash);

        string packDirectory = Path.GetDirectoryName(this.packStream.Name)!;

        this.WriteIndex(hash, packDirectory);

        // The pack is finished with and put in its place after its index, so that a pack in place has an index to go with it
        string tempPackPath = this.packStream.Name;

        if (this.doFsync)
        {
            this.packStream.Flush(true);
        }

        this.packStream.Dispose();

        File.Move(tempPackPath, Path.Combine(packDirectory, $"pack-{this.name}.pack"), overwrite: true);

        if (this.doFsync)
        {
            FileSystemHelpers.FSyncDirectory(packDirectory);
        }

        this.packCommitted = true;
    }

    internal void SetFSync(bool doFsync) => this.doFsync = doFsync;

    private void ReportProgress(GitIndexerProgress stats, CancellationToken cancellationToken)
    {
        this.progressCallback?.Invoke(stats);

        cancellationToken.ThrowIfCancellationRequested();
    }

    private void AppendToPack(ReadOnlySpan<byte> data)
    {
        this.packStream.Seek(0, SeekOrigin.End);
        this.packStream.Write(data);
    }

    private void HashPartially(ReadOnlySpan<byte> data)
    {
        int oidSize = this.oidType.HashSize;
        Span<byte> inBuffer = ((Span<byte>)this.inBuffer)[..oidSize];

        if (data.Length >= oidSize)
        {
            if (this.inBufferLength > 0)
            {
                this.trailer.AppendData(inBuffer[..this.inBufferLength]);
            }

            this.trailer.AppendData(data[..^oidSize]);

            data[^oidSize..].CopyTo(inBuffer);
            this.inBufferLength = oidSize;
            return;
        }

        if (this.inBufferLength + data.Length <= oidSize)
        {
            data.CopyTo(((Span<byte>)this.inBuffer)[this.inBufferLength..]);
            this.inBufferLength += data.Length;
            return;
        }

        int toKeep = oidSize - data.Length,
            toExpel = this.inBufferLength - toKeep;

        this.trailer.AppendData(inBuffer[..toExpel]);

        inBuffer.Slice(toExpel, toKeep).CopyTo(inBuffer);
        data.CopyTo(inBuffer.Slice(toKeep));
        this.inBufferLength += data.Length - toExpel;

        Debug.Assert(this.inBufferLength <= oidSize);
    }

    private GitPackHeader ParseHeader()
    {
        this.packStream.Position = 0;
        var header = this.packStream.Read<GitPackHeader>(); // CommunityToolkit.HighPerformance extension

        if (BinaryPrimitives.ReverseEndianness(header.HeaderSignature) != GitPackFile.PackSignature)
        {
            throw new InvalidDataException("Wrong pack signature");
        }

        if (!Constants.SupportedPackVersion((int)BinaryPrimitives.ReverseEndianness(header.HeaderVersion)))
        {
            throw new NotSupportedException("Unsupported pack version");
        }

        return header;
    }

    /// <summary>Reads as many of the objects as the data available allows.</summary>
    private void ReadObjects(GitIndexerProgress stats, CancellationToken cancellationToken)
    {
        while (this.processedObjects < this.objectCount)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!this.ReadStreamObject(stats, cancellationToken))
                break;
        }
    }

    /// <summary>
    /// Reads the next entry of the pack as far as the data allows, indexing it once it is complete if it is not a delta.
    /// An entry which is cut off is carried on with by the next call, once more data has arrived.
    /// </summary>
    /// <returns><see langword="false"/> if more data is needed to finish the entry.</returns>
    private bool ReadStreamObject(GitIndexerProgress stats, CancellationToken cancellationToken)
    {
        var packStream = this.packStream;
        long entryStart = this.readPackPosition;

        if (!this.inflater.IsActive && !this.BeginEntry(entryStart))
        {
            return false;
        }

        bool isDelta = this.entryType is Offset_Delta_Object or REF_Delta_Object;

        // The data of commits, trees and tags is needed to check that what they refer to is there
        var contents = this.doVerify && this.entryType is GitObjectType.Commit or GitObjectType.Tree or GitObjectType.Tag
            ? this.verifyBuffer
            : null;

        var result = this.inflater.Continue(
            packStream,
            this.objectBuffer,
            isDelta ? null : this.hashContext,
            contents);

        if (result == GitPackEntryInflateResult.Incomplete)
        {
            return false;
        }

        uint crc = this.inflater.Crc32;

        if (isDelta)
        {
            var delta = this.entryDelta;
            delta.Offset = entryStart;
            delta.Crc32 = crc;

            this.deltas.Add(delta);
        }
        else
        {
            Entry entry = default;

            entry.Offset = entryStart;
            entry.Crc32 = crc;
            entry.Oid.IdType = this.oidType;

            this.hashContext.GetHashAndReset(entry.Oid.Id);

            if (contents != null)
            {
                this.CheckConnectivity(entry.Oid, this.entryType, contents.WrittenSpan);
            }
            else if (this.doVerify)
            {
                // Every object, blobs included, crosses itself off the expected list. A blob refers to nothing, so its contents
                // aren't needed for that.
                this.expectedOids.Remove(entry.Oid);
            }

            this.AddEntry(in entry);

            stats.IndexedObjects += 1;
        }

        stats.ReceivedObjects += 1;

        this.readPackPosition = this.inflater.EndPosition;
        this.processedObjects += 1;

        this.ReportProgress(stats, cancellationToken);

        return true;
    }

    /// <summary>
    /// Reads the header of the entry at <paramref name="entryStart"/> and starts inflating its data.
    /// </summary>
    /// <returns><see langword="false"/> if the header isn't all there yet. Nothing is changed in that case.</returns>
    private bool BeginEntry(long entryStart)
    {
        var packStream = this.packStream;
        long fileLength = packStream.Length;
        int oidSize = this.oidType.HashSize;

        if (fileLength <= entryStart + oidSize)
        {
            return false;
        }

        Span<byte> header = stackalloc byte[32];
        header.Clear();

        packStream.Position = entryStart;

        int read = packStream.ReadAtLeast(header, header.Length, false);

        if (!GitPackFile.TryParseObjectHeader(header[..read], out int consumed, out var type, out long size))
        {
            return false;
        }

        Debug.Assert((uint)consumed < 16);

        long dataStart;
        DeltaInfo delta = default;

        switch (type)
        {
            case REF_Delta_Object:
            {
                dataStart = entryStart + consumed + oidSize;

                if (dataStart >= fileLength)
                {
                    return false;
                }

                GitObjectID.IdByteArray baseId = default;
                Span<byte> baseIdSpan = ((Span<byte>)baseId)[..oidSize];

                packStream.Position = entryStart + consumed;
                packStream.ReadExactly(baseIdSpan);

                delta.BaseOffset = -1;
                delta.BaseId = new GitObjectID(this.oidType, baseIdSpan);
                break;
            }
            case Offset_Delta_Object:
            {
                // The offset of the base is a variable length number, counted backwards from the start of this entry
                int i = consumed;

                if (i >= read)
                {
                    return false;
                }

                byte c = header[i++];
                ulong distance = (uint)c & 127;

                while ((c & 128) != 0)
                {
                    if (i >= read)
                    {
                        return false;
                    }

                    if (i - consumed >= 10)
                    {
                        throw new InvalidDataException("Pack delta offset too large!");
                    }

                    c = header[i++];

                    distance++;

                    if ((distance & (ulong.MaxValue << (sizeof(ulong) * 8 - 7))) != 0)
                    {
                        throw new InvalidDataException("Pack delta offset too large!");
                    }

                    distance = (distance << 7) | ((uint)c & 127);
                }

                if (distance == 0 || (ulong)entryStart <= distance)
                {
                    throw new InvalidDataException("Pack delta base is out of bounds!");
                }

                delta.BaseOffset = entryStart - (long)distance;
                dataStart = entryStart + i;
                break;
            }
            case GitObjectType.Commit or GitObjectType.Tree or GitObjectType.Blob or GitObjectType.Tag:
            {
                dataStart = entryStart + consumed;

                // Prime the hash context with the object header
                Span<byte> objectHeader = stackalloc byte[32];
                int written = GitObjectDatabase.FormatObjectHeader(objectHeader, size, type);

                this.hashContext.Reset();
                this.hashContext.AppendData(objectHeader[..written]);
                break;
            }
            default:
                throw new InvalidDataException("Invalid Pack File type in header!");
        }

        if (this.doVerify && type is GitObjectType.Commit or GitObjectType.Tree or GitObjectType.Tag)
        {
            (this.verifyBuffer ??= new ArrayPoolBufferWriter<byte>()).Clear();
        }

        this.entryType = type;
        this.entryDelta = delta;
        this.inflater.Begin(packStream, entryStart, dataStart, size);

        return true;
    }

    private void AddEntry(in Entry entry)
    {
        if (!this.offsetsById.TryAdd(entry.Oid, entry.Offset))
        {
            throw new InvalidDataException($"duplicate object {entry.Oid} found in pack");
        }

        this.objects.Add(entry);

        for (int i = entry.Oid.Id[0]; i < this.fanout.Length; ++i)
        {
            this.fanout[i] += 1;
        }
    }

    /// <summary>
    /// Takes note of what the object refers to, which the pack or the object database must hold as well.
    /// </summary>
    private void CheckConnectivity(GitObjectID id, GitObjectType type, ReadOnlySpan<byte> contents)
    {
        // This is one of the objects which was expected
        this.expectedOids.Remove(id);

        // An object which is known already has everything it needs, as the object database is assumed to be complete
        if (this.IsKnownByOdb(in id))
        {
            return;
        }

        this.referenceBuffer.Clear();

        GitObjectReferences.Collect(type, contents, this.oidType, this.referenceBuffer);

        foreach (var reference in this.referenceBuffer)
        {
            var referenced = reference;

            if (!this.offsetsById.ContainsKey(referenced) && !this.IsKnownByOdb(in referenced))
            {
                this.expectedOids.Add(referenced);
            }
        }
    }

    // A lookup of many objects is no reason to keep refreshing the object database
    private bool IsKnownByOdb(in GitObjectID id) => this.odb != null && this.odb.Exists(in id, GitObjectDatabaseLookupFlags.NoRefresh);

    /// <summary>
    /// Works out the object that each delta in the pack makes, and indexes them.
    /// A delta can only be resolved once its base is, so the deltas are done in the order of what depends on what.
    /// What is left when the bases that are in the pack are used up is a thin pack, which gets the missing bases added.
    /// </summary>
    /// <returns><see langword="true"/> if the pack was changed by adding bases to it.</returns>
    private bool ResolveDeltas(GitIndexerProgress stats, CancellationToken cancellationToken)
    {
        if (this.deltas.Count == 0)
        {
            return false;
        }

        List<int> pending = new(this.deltas.Count);
        CollectionsMarshal.SetCount(pending, this.deltas.Count);
        CollectionsMarshal.AsSpan(pending).InitToIndexes();

        bool fixedThinPack = false;

        while (true)
        {
            pending = this.ResolveRound(pending, stats, cancellationToken);

            if (pending.Count == 0)
            {
                break;
            }

            this.FixThinPack(pending, stats, cancellationToken);
            fixedThinPack = true;
        }

        if (fixedThinPack)
        {
            this.FinishThinPack(stats);
        }

        return fixedThinPack;
    }

    /// <returns>The indexes of the deltas which could not be resolved as their base is not there.</returns>
    private List<int> ResolveRound(List<int> pending, GitIndexerProgress stats, CancellationToken cancellationToken)
    {
        // Make what was written visible to the mapping of the file
        this.packStream.Flush();

        var pack = new GitPackFile(this.packStream.Name, this.oidType);
        try
        {
            pack.OpenPackOnly();

            // By now the objects are known, so this isn't a guess from the header
            pack.IndexCache.EnsureCapacity(this.objects.Count);

            foreach (var entry in this.objects)
            {
                pack.IndexCache[entry.Oid] = new GitPackEntry { PackFile = pack, Offset = entry.Offset, Id = entry.Oid };
            }

            var deltaByOffset = new Dictionary<long, int>(pending.Count);
            foreach (int i in pending)
            {
                deltaByOffset.Add(this.deltas[i].Offset, i);
            }

            var waitingOnOffset = new Dictionary<long, List<int>>();
            var waitingOnId = new Dictionary<GitObjectID, List<int>>();
            var ready = new Queue<int>();

            foreach (int i in pending)
            {
                var delta = this.deltas[i];

                if (delta.BaseOffset >= 0)
                {
                    if (deltaByOffset.ContainsKey(delta.BaseOffset))
                    {
                        AddWaiting(waitingOnOffset, delta.BaseOffset, i);
                        continue;
                    }
                }
                else if (!this.offsetsById.ContainsKey(delta.BaseId))
                {
                    AddWaiting(waitingOnId, delta.BaseId, i);
                    continue;
                }

                ready.Enqueue(i);
            }

            using var buffer = new ArrayPoolBufferWriter<byte>();

            while (ready.TryDequeue(out int index))
            {
                cancellationToken.ThrowIfCancellationRequested();

                var delta = this.deltas[index];

                buffer.Clear();

                if (!pack.TryUnpack(delta.Offset, buffer, out var type))
                {
                    throw new InvalidDataException("Unable to resolve a delta in the pack!");
                }

                var entry = new Entry { Offset = delta.Offset, Crc32 = delta.Crc32 };
                entry.Oid = GitObjectDatabase.Hash(buffer.WrittenSpan, type, this.hashContext, this.oidType);

                if (this.doVerify)
                {
                    this.CheckConnectivity(entry.Oid, type, buffer.WrittenSpan);
                }

                this.AddEntry(in entry);

                stats.IndexedObjects += 1;
                stats.IndexedDeltas += 1;

                this.ReportProgress(stats, cancellationToken);

                // What was waiting for this delta can be done now
                if (waitingOnOffset.Remove(delta.Offset, out var dependents))
                {
                    foreach (int dependent in dependents)
                    {
                        ready.Enqueue(dependent);
                    }
                }

                if (waitingOnId.Remove(entry.Oid, out dependents))
                {
                    // Only a delta which is waiting on the ID needs to find this entry through it
                    pack.IndexCache[entry.Oid] = new GitPackEntry { PackFile = pack, Offset = entry.Offset, Id = entry.Oid };

                    foreach (int dependent in dependents)
                    {
                        ready.Enqueue(dependent);
                    }
                }
            }

            // Everything which was not done is still waiting for its base
            pending.Clear();

            foreach (var list in waitingOnOffset.Values)
            {
                pending.AddRange(list);
            }

            foreach (var list in waitingOnId.Values)
            {
                pending.AddRange(list);
            }

            return pending;
        }
        finally
        {
            pack.Free(false);
        }

        static void AddWaiting<TKey>(Dictionary<TKey, List<int>> waiting, TKey key, int index)
            where TKey : notnull
        {
            if (!waiting.TryGetValue(key, out var list))
            {
                waiting[key] = list = [];
            }

            list.Add(index);
        }
    }

    /// <summary>
    /// Deals with deltas whose base is not in the pack. Such a "thin" pack depends on the object database
    /// of whoever it is sent to, and is made whole by adding the bases to the end of it.
    /// </summary>
    /// <remarks>
    /// The pack is left with a placeholder where the checksum goes, as the rest of the pack code expects a trailer to be there.
    /// <see cref="FinishThinPack"/> puts the real one in.
    /// </remarks>
    private void FixThinPack(List<int> pending, GitIndexerProgress stats, CancellationToken cancellationToken)
    {
        if (this.odb == null)
        {
            throw new GitIndexerException("cannot fix a thin pack without an ODB");
        }

        var missing = new HashSet<GitObjectID>();

        foreach (int i in pending)
        {
            var delta = this.deltas[i];

            if (delta.BaseOffset < 0 && !this.offsetsById.ContainsKey(delta.BaseId))
            {
                missing.Add(delta.BaseId);
            }
        }

        if (missing.Count == 0)
        {
            // Every base is there, so these are deltas which depend on each other in a circle
            throw new InvalidDataException("Unable to resolve the deltas in the pack: they depend on each other!");
        }

        int oidSize = this.oidType.HashSize;
        var packStream = this.packStream;

        // The trailer is overwritten by the bases
        packStream.SetLength(packStream.Length - oidSize);

        using var contents = new ArrayPoolBufferWriter<byte>();
        using var compressed = new MemoryStream();
        Span<byte> header = stackalloc byte[16];

        foreach (var id in missing)
        {
            cancellationToken.ThrowIfCancellationRequested();

            contents.Clear();

            var baseId = id;

            if (!this.odb.TryRead(in baseId, contents, out var type))
            {
                throw new GitIndexerException("missing delta bases");
            }

            int headerLength = WriteObjectHeader(header, type, contents.WrittenCount);

            compressed.SetLength(0);

            using (var zstream = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            {
                zstream.Write(contents.WrittenSpan);
            }

            long entryStart = packStream.Length;

            packStream.Seek(0, SeekOrigin.End);
            packStream.Write(header[..headerLength]);
            packStream.Write(compressed.GetBuffer().AsSpan(0, (int)compressed.Length));

            packStream.Position = entryStart;
            uint crc = Utilities.GetCrc32ForStream(packStream, packStream.Length - entryStart);

            var entry = new Entry { Oid = id, Offset = entryStart, Crc32 = crc };

            this.AddEntry(in entry);
            this.expectedOids.Remove(id);

            stats.LocalObjects += 1;

            this.ReportProgress(stats, cancellationToken);
        }

        // A placeholder for the trailer
        packStream.Seek(0, SeekOrigin.End);
        packStream.Write(stackalloc byte[oidSize]);
    }

    /// <summary>
    /// Updates the number of objects in the header of a pack which had bases added to it, and works out and writes its checksum again.
    /// </summary>
    private void FinishThinPack(GitIndexerProgress stats)
    {
        int oidSize = this.oidType.HashSize;
        var packStream = this.packStream;

        this.packHeader.HeaderEntries = BinaryPrimitives.ReverseEndianness(this.objectCount + stats.LocalObjects);

        packStream.Position = 0;
        packStream.Write(in this.packHeader); // CommunityToolkit.HighPerformance extension

        packStream.Flush();

        this.trailer.GetHashAndReset();

        byte[] buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            packStream.Position = 0;

            for (long remaining = packStream.Length - oidSize; remaining > 0;)
            {
                int read = packStream.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));

                if (read <= 0)
                {
                    throw new EndOfStreamException();
                }

                this.trailer.AppendData(buffer, 0, read);
                remaining -= read;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        packStream.Seek(-oidSize, SeekOrigin.End);
        packStream.Write(this.trailer.GetCurrentHash());
        packStream.Flush();
    }

    /// <summary>Writes the header of an entry in a pack: its type and size, with the size in groups of 7 bits after the first 4.</summary>
    internal static int WriteObjectHeader(Span<byte> destination, GitObjectType type, long size)
    {
        int length = 0;
        byte c = (byte)(((int)type << 4) | (int)(size & 15));

        size >>= 4;

        while (size != 0)
        {
            destination[length++] = (byte)(c | 0x80);
            c = (byte)(size & 0x7f);
            size >>= 7;
        }

        destination[length++] = c;

        return length;
    }

    private void WriteIndex(byte[] packChecksum, string packDirectory)
    {
        int oidSize = this.oidType.HashSize;

        using var idxHash = IncrementalHash.CreateHash(this.oidType.GetHashAlgorithmName());

        // The index is written to a temporary file, and moved into place once it is complete
        using var file = new GitFileBuffer(
            Path.Combine(packDirectory, "pack"),
            GitFileBuffer.Flags.Temporary | (this.doFsync ? GitFileBuffer.Flags.FSync : 0),
            this.mode);

        using var output = new IndexOutput(file, idxHash);

        // Header: signature, and version 2
        output.WriteUInt32(GitPackFile.PackIdxSignature);
        output.WriteUInt32(2);

        // The fanout table
        foreach (uint count in this.fanout)
        {
            output.WriteUInt32(count);
        }

        // The object names
        foreach (var entry in this.objects)
        {
            output.Write(((ReadOnlySpan<byte>)entry.Oid.Id)[..oidSize]);
        }

        // The CRC32 values
        foreach (var entry in this.objects)
        {
            output.WriteUInt32(entry.Crc32);
        }

        // The offsets, with those which don't fit in 31 bits pointing into the next table
        uint longOffsets = 0;
        foreach (var entry in this.objects)
        {
            output.WriteUInt32(entry.Offset > int.MaxValue ? 0x80000000u | longOffsets++ : (uint)entry.Offset);
        }

        foreach (var entry in this.objects)
        {
            if (entry.Offset > int.MaxValue)
            {
                output.WriteUInt64((ulong)entry.Offset);
            }
        }

        // The checksum of the pack, and then of everything above and that
        output.Write(packChecksum);

        byte[] indexChecksum = output.FinishHash();

        output.Write(indexChecksum, hash: false);
        output.Flush();

        file.Commit(Path.Combine(packDirectory, $"pack-{this.name}.idx"));
    }

    /// <summary>Writes to the index file, in big endian, while hashing what's written.</summary>
    private sealed class IndexOutput : IDisposable
    {
        private readonly GitFileBuffer file;
        private readonly IncrementalHash hash;
        private readonly byte[] buffer = ArrayPool<byte>.Shared.Rent(16 * 1024);
        private int used;

        public IndexOutput(GitFileBuffer file, IncrementalHash hash)
        {
            this.file = file;
            this.hash = hash;
        }

        public void Dispose() => ArrayPool<byte>.Shared.Return(this.buffer);

        public void Write(ReadOnlySpan<byte> data, bool hash = true)
        {
            while (!data.IsEmpty)
            {
                if (this.used == this.buffer.Length)
                {
                    this.Flush();
                }

                int count = Math.Min(data.Length, this.buffer.Length - this.used);

                data[..count].CopyTo(this.buffer.AsSpan(this.used));
                this.used += count;
                data = data[count..];

                if (hash)
                {
                    // Hashed as it goes into the buffer, so that the checksum is of what has been written so far
                    this.hash.AppendData(this.buffer, this.used - count, count);
                }
            }
        }

        public void WriteUInt32(uint value)
        {
            Span<byte> bytes = stackalloc byte[sizeof(uint)];

            BinaryPrimitives.WriteUInt32BigEndian(bytes, value);

            this.Write(bytes);
        }

        public void WriteUInt64(ulong value)
        {
            Span<byte> bytes = stackalloc byte[sizeof(ulong)];

            BinaryPrimitives.WriteUInt64BigEndian(bytes, value);

            this.Write(bytes);
        }

        public byte[] FinishHash() => this.hash.GetCurrentHash();

        public void Flush()
        {
            this.file.Write(this.buffer.AsSpan(0, this.used));
            this.used = 0;
        }
    }

    internal struct DeltaInfo
    {
        public long Offset;
        public uint Crc32;

        /// <summary>The offset of the entry that this delta is made against, or -1 if it is made against <see cref="BaseId"/>.</summary>
        public long BaseOffset;
        public GitObjectID BaseId;
    }

    private struct Entry
    {
        public GitObjectID Oid;
        public uint Crc32;
        public long Offset;
    }
}
