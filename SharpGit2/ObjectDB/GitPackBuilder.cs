using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;

using CommunityToolkit.HighPerformance.Buffers;

using JetBrains.Annotations;

using SharpGit2.Managed.Config;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.ObjectDB;

/// <summary>
/// The stage a <see cref="GitPackBuilder"/> reports progress for.
/// </summary>
public enum GitPackBuilderStage
{
    /// <summary>Objects are being added to the pack.</summary>
    AddingObjects,
    /// <summary>Deltas are being searched for between the objects.</summary>
    Deltafication
}

/// <summary>
/// Builds a pack file from a set of objects.
/// </summary>
/// <remarks>
/// Objects are stored as deltas against similar objects where that saves space (REF_DELTA entries;
/// see "pack.window", "pack.windowMemory", "pack.deltaCacheSize", "pack.deltaCacheLimit" and
/// "core.bigFileThreshold"), and written in write order: recent objects first, then tagged tips, commits and tags,
/// trees, and the rest grouped by delta family.<br/>
/// Instances are not thread-safe.
/// </remarks>
[PublicAPI]
public sealed class GitPackBuilder
{
    private const uint PackSignature = 0x5041434b; // "PACK"
    private const uint PackVersion = 2;

    private const int RefDeltaType = 7; // REF_DELTA object type

    // Defaults for delta search and pack writing.
    private const int DefaultWindow = 10; // Number of objects to possibly delta against
    private const int MaxDepth = 50; // Max delta depth
    private const long DefaultDeltaCacheSize = 256L * 1024 * 1024;
    private const long DefaultDeltaCacheLimit = 1000;
    private const long DefaultBigFileThreshold = 512L * 1024 * 1024;

    private static readonly TimeSpan MinProgressUpdateInterval = TimeSpan.FromSeconds(0.5);

    private readonly GitRepository repository;
    private readonly GitObjectDatabase odb;
    private readonly GitObjectIDType oidType;

    private readonly List<PackObject> objects = [];
    private readonly Dictionary<GitObjectID, PackObject> objectIndex = [];

    // Per-object state, used while inserting the objects of a walk.
    private readonly Dictionary<GitObjectID, WalkObject> walkObjects = [];

    private Action<GitPackBuilderStage, uint, uint>? progressCallback;
    private long lastProgressReportTime;

    // Pack settings, read from the repository configuration when the builder is created.
    private readonly long maxDeltaCacheSize;
    private readonly long cacheMaxSmallDeltaSize;
    private readonly long bigFileThreshold;
    private readonly long windowMemoryLimit;
    private readonly int windowSize;

    // Shared by the delta search threads
    private readonly Lock cacheLock = new();
    private readonly Lock progressLock = new();
    private long deltaCacheSize;
    private int deltifiedCount;

    // Whether the delta search ran since the last insertion
    private bool done;

    /// <summary>Creates an empty pack builder.</summary>
    /// <param name="repository">The repository the objects are read from.</param>
    public GitPackBuilder(GitRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);

        this.repository = repository;
        this.odb = repository.ObjectDatabase;
        this.oidType = repository.ObjectIdType;

        // Read the pack settings from the repository configuration.
        var config = repository.Config;

        this.maxDeltaCacheSize = ReadSize(config, "pack.deltaCacheSize", DefaultDeltaCacheSize);
        this.cacheMaxSmallDeltaSize = ReadSize(config, "pack.deltaCacheLimit", DefaultDeltaCacheLimit);
        this.bigFileThreshold = ReadSize(config, "core.bigFileThreshold", DefaultBigFileThreshold);
        this.windowSize = (int)Math.Min(ReadSize(config, "pack.window", DefaultWindow), int.MaxValue - 1);
        this.windowMemoryLimit = ReadSize(config, "pack.windowMemory", 0);

        static long ReadSize(GitConfig config, string key, long fallback)
        {
            long? value = config.GetInt64(key);

            if (value < 0)
            {
                throw new GitConfigException($"configuration value '{key}' is too large");
            }

            return value ?? fallback;
        }
    }

    /// <summary>
    /// The name of the pack written by <see cref="WriteTo(string, UnixFileMode, GitIndexerProgressCallback?)"/>
    /// ("pack-&lt;checksum&gt;"), or null before.
    /// </summary>
    public string? Name { get; private set; }

    /// <summary>
    /// The number of objects inserted.
    /// </summary>
    public int ObjectCount => this.objects.Count;

    /// <summary>
    /// The number of objects written so far.
    /// </summary>
    public int WrittenObjects { get; private set; }

    /// <summary>
    /// The number of threads used to search for deltas (0 means one per CPU core).
    /// </summary>
    public uint Parallelism { get; private set; } = 1;

    /// <summary>
    /// Sets the number of threads used to search for deltas.
    /// </summary>
    /// <remarks>
    /// No threads are started by default. A value of 0 auto-detects the number of CPU cores.
    /// </remarks>
    public void SetParallelism(uint threadCount)
    {
        this.Parallelism = threadCount == 0 ? (uint)Environment.ProcessorCount : threadCount;
    }

    /// <summary>
    /// Sets the progress callback, called with the stage, the current and the total count at most twice a second.
    /// </summary>
    public void SetCallbacks(Action<GitPackBuilderStage, uint, uint>? progressCallback)
    {
        this.progressCallback = progressCallback;
    }

    /// <summary>
    /// Inserts a single object.
    /// </summary>
    /// <remarks>
    /// For the best pack, insert commits before the trees and blobs they reference, newest first.
    /// </remarks>
    /// <param name="id">The ID of the object</param>
    /// <param name="name">The name of the object (its path), used to pair objects for deltas; may be null</param>
    /// <exception cref="GitObjectNotFoundException">The object does not exist.</exception>
    public void Insert(in GitObjectID id, string? name)
    {
        // The object is already known, so there is nothing to add.
        if (this.objectIndex.ContainsKey(id))
        {
            return;
        }

        if (!this.odb.TryReadHeader(in id, out long size, out var type))
        {
            throw new GitObjectNotFoundException($"Object '{id}' could not be found!");
        }

        var po = new PackObject(id, type, size, this.objects.Count, NameHash(name));

        this.objects.Add(po);
        this.objectIndex.Add(id, po);

        this.done = false;

        if (this.progressCallback is { } callback)
        {
            long now = Environment.TickCount64;

            if (TimeSpan.FromMilliseconds(now - this.lastProgressReportTime) >= MinProgressUpdateInterval)
            {
                this.lastProgressReportTime = now;
                callback(GitPackBuilderStage.AddingObjects, (uint)this.objects.Count, 0);
            }
        }
    }

    /// <summary>
    /// Inserts a tree with all the trees and blobs it references (submodule commits are skipped).
    /// </summary>
    public void InsertTree(in GitObjectID id)
    {
        var tree = this.repository.Objects.LookupTree(in id);

        this.Insert(in id, null);

        tree.Walk(GitTreeWalkMode.Pre, (root, entry) =>
        {
            // A commit entry in a tree is a submodule, so it is skipped.
            if (entry.IsSubmodule)
            {
                return 0;
            }

            this.Insert(in entry.ObjectId, root + entry.FileName);
            return 0;
        });
    }

    /// <summary>
    /// Inserts a commit and the full tree it references.
    /// </summary>
    public void InsertCommit(in GitObjectID id)
    {
        var commit = this.repository.Objects.LookupCommit(in id);

        this.Insert(in id, null);
        this.InsertTree(in commit.TreeId);
    }

    /// <summary>
    /// Inserts an object and everything it references: a commit with its tree, a tree with its contents, a tag
    /// with its target.
    /// </summary>
    public void InsertRecursive(in GitObjectID id, string? name)
    {
        var obj = this.repository.Objects.Lookup(in id, GitObjectType.Any);

        switch (obj)
        {
            case GitBlob:
                this.Insert(in id, name);
                break;
            case GitTree:
                this.InsertTree(in id);
                break;
            case GitCommit:
                this.InsertCommit(in id);
                break;
            case GitTag tag:
                this.Insert(in id, name);
                this.InsertRecursive(in tag.TargetId, null);
                break;
            default:
                throw new GitInvalidObjectException("Unknown object type!");
        }
    }

    /// <summary>
    /// Inserts the commits of a revision walk with their trees and blobs, leaving out the trees and blobs of the
    /// hidden commits.
    /// </summary>
    /// <remarks>The walk is consumed (and so reset) by this call.</remarks>
    public void InsertWalk(GitRevWalk walk)
    {
        ArgumentNullException.ThrowIfNull(walk);

        this.MarkEdgesUninteresting(walk);

        // TODO: Also marking the edge commits' parents as uninteresting may be faster. That assumes the remote
        // does not hold a history made of one commit at its far end.

        // Walk down each tree to its blobs and insert them, stopping at uninteresting objects.
        while (walk.Next(out var id))
        {
            var obj = this.RetrieveObject(in id);

            if (obj.Seen || obj.Uninteresting)
            {
                continue;
            }

            this.InsertWalkCommit(obj);
        }
    }

    /// <summary>
    /// Writes the pack to a stream.
    /// </summary>
    public void WriteTo(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        this.WritePack(stream.Write);
    }

    /// <summary>
    /// Writes the pack to a buffer.
    /// </summary>
    public void WriteTo(IBufferWriter<byte> writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        this.WritePack(writer.Write);
    }

    /// <summary>
    /// Writes the pack into an object database through its pack writer (e.g. while fetching).
    /// </summary>
    public void WriteTo(IGitObjectDatabaseWritePack writePack, GitIndexerProgress stats, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(writePack);
        ArgumentNullException.ThrowIfNull(stats);

        this.WritePack(data =>
        {
            // Counts the bytes received, then appends them to the pack writer.
            stats.AddReceivedBytes((ulong)data.Length);
            writePack.Append(data, stats, cancellationToken);
        });
    }

    /// <summary>
    /// Writes and indexes the pack in <paramref name="directory"/> (".pack" and ".idx" files), setting
    /// <see cref="Name"/>.
    /// </summary>
    /// <param name="directory">The directory to write to, or null for the repository's "objects/pack".</param>
    /// <param name="mode">The file mode of the pack files, or 0 for the default.</param>
    /// <param name="progressCallback">Receives the indexing progress, may be null.</param>
    public void WriteTo(string? directory, UnixFileMode mode, GitIndexerProgressCallback? progressCallback)
    {
        directory ??= Path.Combine(this.repository.GetItemPath(GitRepositoryItemType.Objects), "pack");

        using var indexer = new GitIndexer(directory, mode, this.odb, progressCallback, oidType: this.oidType);

        var stats = new GitIndexerProgress();

        this.WritePack(data => indexer.Append(data, stats));

        indexer.Commit(stats);

        this.Name = indexer.Name;
    }

    /// <summary>
    /// Computes a sort key from the final sixteen non-whitespace characters, so names ending alike
    /// (such as ".c" suffixes) sort next to each other.
    /// </summary>
    private static uint NameHash(string? name)
    {
        if (name == null)
        {
            return 0;
        }

        uint hash = 0;

        foreach (byte c in Encoding.UTF8.GetBytes(name))
        {
            if (c is (byte)' ' or (byte)'\t' or (byte)'\n' or (byte)'\v' or (byte)'\f' or (byte)'\r')
            {
                continue;
            }

            hash = (hash >> 2) + ((uint)c << 24);
        }

        return hash;
    }

    /// <summary>
    /// Prepares the pack for writing, which lets callers do this slow step before they start sending.
    /// </summary>
    internal void Prepare()
    {
        if (this.objects.Count == 0 || this.done || this.windowSize == 0)
        {
            // Nothing to do
            return;
        }

        // Although progress is not reported during deltafication, the deltafication stage itself is reported.
        this.progressCallback?.Invoke(GitPackBuilderStage.Deltafication, 0, (uint)this.objects.Count);

        // Only objects within the size limits are candidates.
        var deltaList = this.objects.Where(po => po.Size >= 50 && po.Size <= this.bigFileThreshold).ToArray();

        if (deltaList.Length > 1)
        {
            Array.Sort(deltaList, TypeSizeSort);
            this.FindDeltasInParallel(deltaList, this.windowSize + 1, MaxDepth);
        }

        this.ReportDeltaProgress(this.objects.Count, true);

        this.done = true;
    }

    /// <summary>
    /// Orders objects by type, name hash and size (all descending), then newest first.
    /// </summary>
    private static int TypeSizeSort(PackObject a, PackObject b)
    {
        int result = b.Type.CompareTo(a.Type);

        if (result == 0)
        {
            result = b.Hash.CompareTo(a.Hash);
        }

        if (result == 0)
        {
            result = b.Size.CompareTo(a.Size);
        }

        return result != 0 ? result : a.Order.CompareTo(b.Order);
    }

    /// <summary>
    /// Reports the delta search progress, at most twice a second unless forced.
    /// </summary>
    private void ReportDeltaProgress(int count, bool force)
    {
        if (this.progressCallback is not { } callback)
        {
            return;
        }

        long now = Environment.TickCount64;

        if (force || TimeSpan.FromMilliseconds(now - this.lastProgressReportTime) >= MinProgressUpdateInterval)
        {
            this.lastProgressReportTime = now;
            callback(GitPackBuilderStage.Deltafication, (uint)count, (uint)this.objects.Count);
        }
    }

    /// <summary>
    /// Searches for deltas in parallel: splits the list among the threads, on "path" boundaries.
    /// </summary>
    /// <remarks>
    /// Each thread keeps its own part of the list, which can only make the search finish later, not change the
    /// validity of the pack.
    /// </remarks>
    private void FindDeltasInParallel(PackObject[] list, int window, int depth)
    {
        int threads = (int)Math.Max(1, this.Parallelism);

        if (threads <= 1)
        {
            this.FindDeltas(new ArraySegment<PackObject>(list), window, depth);
            return;
        }

        var segments = new List<ArraySegment<PackObject>>(threads);
        int position = 0, remaining = list.Length;

        // Partition the work among the threads
        for (int i = 0; i < threads; i++)
        {
            int subSize = remaining / (threads - i);

            // Segments that are too small would find no deltas, so they are not split further.
            if (subSize < 2 * window && i + 1 < threads)
            {
                subSize = 0;
            }

            // Try to split chunks on "path" boundaries
            while (subSize != 0 && subSize < remaining
                && list[position + subSize].Hash != 0
                && list[position + subSize].Hash == list[position + subSize - 1].Hash)
            {
                subSize++;
            }

            if (subSize != 0)
            {
                segments.Add(new ArraySegment<PackObject>(list, position, subSize));
            }

            position += subSize;
            remaining -= subSize;
        }

        try
        {
            Parallel.ForEach(segments, new ParallelOptions { MaxDegreeOfParallelism = threads }, segment => this.FindDeltas(segment, window, depth));
        }
        catch (AggregateException ex) when (ex.InnerExceptions.Count > 0)
        {
            ExceptionDispatchInfo.Throw(ex.InnerExceptions[0]);
        }
    }

    /// <summary>
    /// An object in the delta search window.
    /// </summary>
    private sealed class WindowEntry
    {
        public PackObject? Object;
        public byte[]? Data;
        public GitDeltaIndex? Index;
        public int Depth;
    }

    /// <summary>
    /// Tries each object against the previous ones in a sliding window.
    /// </summary>
    private void FindDeltas(ArraySegment<PackObject> list, int window, int depth)
    {
        var array = new WindowEntry[window];

        for (int i = 0; i < window; i++)
        {
            array[i] = new WindowEntry();
        }

        int index = 0, count = 0, listPosition = 0;
        long memoryUsage = 0;

        while (true)
        {
            var n = array[index];
            PackObject po;

            lock (this.progressLock)
            {
                if (listPosition >= list.Count)
                {
                    break;
                }

                this.deltifiedCount += 1;
                this.ReportDeltaProgress(this.deltifiedCount, false);

                po = list[listPosition++];
            }

            memoryUsage -= FreeUnpacked(n);
            n.Object = po;

            while (this.windowMemoryLimit != 0 && memoryUsage > this.windowMemoryLimit && count > 1)
            {
                int tail = (index + window - count) % window;
                memoryUsage -= FreeUnpacked(array[tail]);
                count--;
            }

            // If the current object is at the pack's edge, take into account the depth of the objects that depend on it;
            // otherwise they would become too deep.
            int maxDepth = depth;
            bool skip = false;

            if (po.DeltaChild != null)
            {
                int deltaLimit = CheckDeltaLimit(po, 0);

                if (deltaLimit > maxDepth)
                {
                    skip = true;
                }
                else
                {
                    maxDepth -= deltaLimit;
                }
            }

            if (!skip)
            {
                int bestBase = -1;

                for (int j = window - 1; j > 0; j--)
                {
                    int otherIndex = index + j;

                    if (otherIndex >= window)
                    {
                        otherIndex -= window;
                    }

                    var m = array[otherIndex];

                    if (m.Object == null)
                    {
                        break;
                    }

                    int result = this.TryDelta(n, m, maxDepth, ref memoryUsage);

                    if (result < 0)
                    {
                        break;
                    }

                    if (result > 0)
                    {
                        bestBase = otherIndex;
                    }
                }

                // A delta whose data is cached is best compressed right away.
                if (po.DeltaData != null)
                {
                    byte[] compressed = Compress(po.DeltaData);

                    lock (this.cacheLock)
                    {
                        this.deltaCacheSize -= po.DeltaSize;
                        this.deltaCacheSize += compressed.Length;
                    }

                    po.DeltaData = compressed;
                    po.ZDeltaSize = compressed.Length;
                }

                // If n became a delta and is already at maximum depth, leaving it in the window is pointless, so it is evicted first.
                if (po.Delta != null && maxDepth <= n.Depth)
                {
                    continue;
                }

                // Move the best delta base up in the window, behind the object just deltified, so it stays longer.
                // It is the first base tried next.
                if (po.Delta != null)
                {
                    var swap = array[bestBase];
                    int distance = (window + index - bestBase) % window;
                    int destination = bestBase;

                    while (distance-- > 0)
                    {
                        int source = (destination + 1) % window;
                        array[destination] = array[source];
                        destination = source;
                    }

                    array[destination] = swap;
                }
            }

            // next:
            index++;

            if (count + 1 < window)
            {
                count++;
            }

            if (index >= window)
            {
                index = 0;
            }
        }
    }

    /// <summary>
    /// Returns the deepest level of the delta chains below an object, which starts at level n.
    /// </summary>
    private static int CheckDeltaLimit(PackObject me, int n)
    {
        int m = n;

        for (var child = me.DeltaChild; child != null; child = child.DeltaSibling)
        {
            m = Math.Max(m, CheckDeltaLimit(child, n + 1));
        }

        return m;
    }

    /// <summary>
    /// Empties a window slot and returns the memory it held.
    /// </summary>
    private static long FreeUnpacked(WindowEntry n)
    {
        long freed = 0;

        if (n.Index != null)
        {
            freed += n.Index.MemorySize;
            n.Index = null;
        }

        if (n.Data != null)
        {
            freed += n.Object!.Size;
            n.Data = null;
        }

        n.Object = null;
        n.Depth = 0;

        return freed;
    }

    /// <summary>
    /// Tells whether a delta is worth caching: the objects must be large enough compared to the delta's size.
    /// </summary>
    private bool DeltaCacheable(long sourceSize, long targetSize, long deltaSize)
    {
        long newSize = this.deltaCacheSize + deltaSize;

        if (newSize < 0 || (this.maxDeltaCacheSize != 0 && newSize > this.maxDeltaCacheSize))
        {
            return false;
        }

        if (deltaSize < this.cacheMaxSmallDeltaSize)
        {
            return true;
        }

        // Cache the delta if the objects are large enough compared to the delta's size.
        return (sourceSize >> 20) + (targetSize >> 21) > (deltaSize >> 10);
    }

    /// <summary>
    /// Tries to make <paramref name="target"/> a delta against <paramref name="source"/>.
    /// Returns -1 when the types differ (the rest of the window won't match either), 1 when this is the best delta so
    /// far, otherwise 0.
    /// </summary>
    private int TryDelta(WindowEntry target, WindowEntry source, int maxDepth, ref long memoryUsage)
    {
        var targetObject = target.Object!;
        var sourceObject = source.Object!;

        // There is no point in diffing objects of different types.
        if (targetObject.Type != sourceObject.Type)
        {
            return -1;
        }

        // Let's not bust the allowed depth
        if (source.Depth >= maxDepth)
        {
            return 0;
        }

        // Now some size filtering heuristics. Sizes are unsigned, so the arithmetic below is unsigned too.
        ulong targetSize = (ulong)targetObject.Size;
        ulong maxSize;
        int referenceDepth;

        if (targetObject.Delta == null)
        {
            maxSize = targetSize / 2 - 20;
            referenceDepth = 1;
        }
        else
        {
            maxSize = (ulong)targetObject.DeltaSize;
            referenceDepth = target.Depth;
        }

        ulong denominator = unchecked((ulong)maxDepth - (ulong)referenceDepth + 1);

        if (denominator == 0)
        {
            return 0;
        }

        maxSize = unchecked(maxSize * ((ulong)maxDepth - (ulong)source.Depth) / denominator);

        if (maxSize == 0)
        {
            return 0;
        }

        ulong sourceSize = (ulong)sourceObject.Size;
        ulong sizeDifference = sourceSize < targetSize ? targetSize - sourceSize : 0;

        if (sizeDifference >= maxSize)
        {
            return 0;
        }

        if (targetSize < sourceSize / 32)
        {
            return 0;
        }

        // Load data if not already done
        if (target.Data == null)
        {
            target.Data = this.ReadObjectData(targetObject, "target");
            memoryUsage += target.Data.Length;
        }

        if (source.Data == null)
        {
            source.Data = this.ReadObjectData(sourceObject, "source");
            memoryUsage += source.Data.Length;
        }

        if (source.Index == null)
        {
            source.Index = GitDeltaIndex.Create(source.Data);

            if (source.Index == null)
            {
                return 0;
            }

            memoryUsage += source.Index.MemorySize;
        }

        if (maxSize > uint.MaxValue)
        {
            maxSize = 0;
        }

        byte[]? delta = source.Index.CreateDelta(target.Data, (long)maxSize);

        if (delta == null)
        {
            return 0;
        }

        // Prefer only shallower same-sized deltas
        if (targetObject.Delta != null && delta.Length == targetObject.DeltaSize && source.Depth + 1 >= target.Depth)
        {
            return 0;
        }

        lock (this.cacheLock)
        {
            if (targetObject.DeltaData != null)
            {
                this.deltaCacheSize -= targetObject.DeltaSize;
                targetObject.DeltaData = null;
            }

            if (this.DeltaCacheable((long)sourceSize, (long)targetSize, delta.Length))
            {
                this.deltaCacheSize += delta.Length;
                targetObject.DeltaData = delta;
            }

            // Otherwise the delta is created again when writing the pack
        }

        targetObject.Delta = sourceObject;
        targetObject.DeltaSize = delta.Length;
        targetObject.ZDeltaSize = 0;
        target.Depth = source.Depth + 1;

        return 1;
    }

    private byte[] ReadObjectData(PackObject po, string which)
    {
        using var buffer = new ArrayPoolBufferWriter<byte>((int)Math.Min(po.Size + 1, int.MaxValue));

        if (!this.odb.TryRead(in po.Id, buffer, out _))
        {
            throw new GitObjectNotFoundException($"Object '{po.Id}' could not be found!");
        }

        if (buffer.WrittenCount != po.Size)
        {
            throw new GitInvalidObjectException($"inconsistent {which} object length");
        }

        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>
    /// A complete zlib stream of no data: header, an empty final block and the Adler-32 of nothing.
    /// </summary>
    private static ReadOnlySpan<byte> EmptyZLibStream => [0x78, 0x9C, 0x03, 0x00, 0x00, 0x00, 0x00, 0x01];

    /// <summary>
    /// zlib-compresses <paramref name="data"/>.
    /// </summary>
    private static byte[] Compress(ReadOnlySpan<byte> data)
    {
        // ZLibStream writes nothing at all when it is given no data, but an empty object still needs a zlib stream
        // (an empty tree or blob)
        if (data.IsEmpty)
        {
            return EmptyZLibStream.ToArray();
        }

        using var compressed = new MemoryStream();

        using (var zstream = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            zstream.Write(data);
        }

        return compressed.ToArray();
    }

    /// <summary>
    /// Adds an object to the write order.
    /// </summary>
    private static void AddToWriteOrder(List<PackObject> writeOrder, PackObject po)
    {
        if (po.Filled)
        {
            return;
        }

        writeOrder.Add(po);
        po.Filled = true;
    }

    /// <summary>
    /// Adds the descendants of an object to the write order.
    /// </summary>
    private static void AddDescendantsToWriteOrder(List<PackObject> writeOrder, PackObject? po)
    {
        bool addToOrder = true;

        while (po != null)
        {
            if (addToOrder)
            {
                // Add this node...
                AddToWriteOrder(writeOrder, po);

                // ...and all its siblings
                for (var sibling = po.DeltaSibling; sibling != null; sibling = sibling.DeltaSibling)
                {
                    AddToWriteOrder(writeOrder, sibling);
                }
            }

            // Descend a level to add the left subtree's nodes, if there are any.
            if (po.DeltaChild != null)
            {
                addToOrder = true;
                po = po.DeltaChild;
            }
            else
            {
                addToOrder = false;

                // The sibling might have children, which come next.
                if (po.DeltaSibling != null)
                {
                    po = po.DeltaSibling;
                    continue;
                }

                // Go back to our parent node
                po = po.Delta;

                // This is the right side of a subtree: go up until the path can go right again.
                while (po != null && po.DeltaSibling == null)
                {
                    po = po.Delta;
                }

                if (po == null)
                {
                    // Done - we hit our original root node
                    return;
                }

                // Pass it to the sibling at this level.
                po = po.DeltaSibling;
            }
        }
    }

    /// <summary>
    /// Adds an object and its delta family (its descendants and their siblings) to the write order.
    /// </summary>
    private static void AddFamilyToWriteOrder(List<PackObject> writeOrder, PackObject po)
    {
        var root = po;

        while (root.Delta != null)
        {
            root = root.Delta;
        }

        AddDescendantsToWriteOrder(writeOrder, root);
    }

    /// <summary>
    /// Computes the write order: recent objects first, then tagged tips, commits and tags, trees, and the
    /// rest grouped by delta family.
    /// </summary>
    private List<PackObject> ComputeWriteOrder()
    {
        var objects = this.objects;
        var writeOrder = new List<PackObject>(objects.Count);

        foreach (var po in objects)
        {
            po.Tagged = false;
            po.Filled = false;
            po.DeltaChild = null;
            po.DeltaSibling = null;
        }

        // Fully connect the delta child and sibling links. Keep the delta siblings sorted in the original recency order.
        for (int i = objects.Count; i > 0;)
        {
            var po = objects[--i];

            if (po.Delta == null)
            {
                continue;
            }

            // Mark me as the first child
            po.DeltaSibling = po.Delta.DeltaChild;
            po.Delta.DeltaChild = po;
        }

        // Mark the objects at the tip of tags. Tags are not peeled, so the tagged object itself is marked.
        foreach (string name in this.repository.References.EnumerateReferenceNames())
        {
            if (name.StartsWith(Constants.RefsTagsDir, StringComparison.Ordinal)
                && this.repository.References.TryLookup(name, out var reference)
                && reference.ReferenceType == GitReferenceType.Direct
                && this.objectIndex.TryGetValue(reference.DirectTarget, out var tagged))
            {
                tagged.Tagged = true;
            }
        }

        // Give the objects in the original recency order until a tagged tip is seen.
        int index;

        for (index = 0; index < objects.Count; index++)
        {
            var po = objects[index];

            if (po.Tagged)
            {
                break;
            }

            AddToWriteOrder(writeOrder, po);
        }

        int lastUntagged = index;

        // Then fill all the tagged tips
        for (; index < objects.Count; index++)
        {
            if (objects[index].Tagged)
            {
                AddToWriteOrder(writeOrder, objects[index]);
            }
        }

        // And then all remaining commits and tags
        for (index = lastUntagged; index < objects.Count; index++)
        {
            if (objects[index].Type is GitObjectType.Commit or GitObjectType.Tag)
            {
                AddToWriteOrder(writeOrder, objects[index]);
            }
        }

        // And then all the trees
        for (index = lastUntagged; index < objects.Count; index++)
        {
            if (objects[index].Type == GitObjectType.Tree)
            {
                AddToWriteOrder(writeOrder, objects[index]);
            }
        }

        // Finally, all the rest.
        for (index = lastUntagged; index < objects.Count; index++)
        {
            if (!objects[index].Filled)
            {
                AddFamilyToWriteOrder(writeOrder, objects[index]);
            }
        }

        if (writeOrder.Count != objects.Count)
        {
            throw new GitInternalException("invalid write order");
        }

        return writeOrder;
    }

    private enum WriteOneStatus
    {
        Skip, // Already written
        Written, // Normal
        Recursive // Already scheduled to be written
    }

    /// <summary>
    /// Writes the pack header, every object (its delta base first), and the checksum trailer.
    /// </summary>
    private void WritePack(Action<ReadOnlySpan<byte>> write)
    {
        this.Prepare();

        var writeOrder = this.ComputeWriteOrder();

        using var hash = IncrementalHash.CreateHash(this.oidType.GetHashAlgorithmName());

        void WriteAndHash(ReadOnlySpan<byte> data)
        {
            write(data);
            hash.AppendData(data);
        }

        Span<byte> header = stackalloc byte[12];
        BinaryPrimitives.WriteUInt32BigEndian(header, PackSignature);
        BinaryPrimitives.WriteUInt32BigEndian(header[4..], PackVersion);
        BinaryPrimitives.WriteUInt32BigEndian(header[8..], checked((uint)this.objects.Count));

        WriteAndHash(header);

        // The pack can be written more than once.
        foreach (var po in this.objects)
        {
            po.Written = false;
            po.Recursing = false;
        }

        this.WrittenObjects = 0;

        try
        {
            foreach (var po in writeOrder)
            {
                this.WriteOne(po, WriteAndHash);
            }
        }
        finally
        {
            // If writing was cancelled, we must still let go of the cached deltas
            foreach (var po in writeOrder)
            {
                po.DeltaData = null;
                po.ZDeltaSize = 0;
            }
        }

        Span<byte> trailer = stackalloc byte[64]; // large enough for any hash
        int trailerLength = hash.GetHashAndReset(trailer);

        write(trailer[..trailerLength]);
    }

    /// <summary>
    /// Writes one object, and its delta base first if it has not been written yet.
    /// </summary>
    private WriteOneStatus WriteOne(PackObject po, WriteAction write)
    {
        if (po.Recursing)
        {
            return WriteOneStatus.Recursive;
        }

        if (po.Written)
        {
            return WriteOneStatus.Skip;
        }

        if (po.Delta != null)
        {
            po.Recursing = true;

            // We cannot depend on this one
            if (this.WriteOne(po.Delta, write) == WriteOneStatus.Recursive)
            {
                po.Delta = null;
            }
        }

        po.Written = true;
        po.Recursing = false;

        this.WriteObject(po, write);

        return WriteOneStatus.Written;
    }

    private delegate void WriteAction(ReadOnlySpan<byte> data);

    /// <summary>
    /// Writes an object: a delta (REF_DELTA, naming its base) when there is a base, otherwise the whole
    /// object.
    /// </summary>
    private void WriteObject(PackObject po, WriteAction write)
    {
        Span<byte> objectHeader = stackalloc byte[16];

        if (po.Delta != null)
        {
            bool compressed = po.ZDeltaSize != 0;
            byte[] data = po.DeltaData ?? this.GetDelta(po);

            int headerLength = GitIndexer.WriteObjectHeader(objectHeader, (GitObjectType)RefDeltaType, po.DeltaSize);
            write(objectHeader[..headerLength]);

            var baseId = po.Delta.Id;
            write(((ReadOnlySpan<byte>)baseId.Id)[..this.oidType.HashSize]);

            write(compressed && po.DeltaData != null ? data : Compress(data));

            po.DeltaData = null;
            po.ZDeltaSize = 0;
        }
        else
        {
            using var content = new ArrayPoolBufferWriter<byte>((int)Math.Min(po.Size + 1, int.MaxValue));

            if (!this.odb.TryRead(in po.Id, content, out var type))
            {
                throw new GitObjectNotFoundException($"Object '{po.Id}' could not be found!");
            }

            int headerLength = GitIndexer.WriteObjectHeader(objectHeader, type, content.WrittenCount);
            write(objectHeader[..headerLength]);

            write(Compress(content.WrittenSpan));
        }

        this.WrittenObjects++;
    }

    /// <summary>
    /// Creates a delta again, for an object whose delta was too large to cache.
    /// </summary>
    private byte[] GetDelta(PackObject po)
    {
        byte[] source = this.ReadObjectData(po.Delta!, "source");
        byte[] target = this.ReadObjectData(po, "target");

        byte[]? delta = GitDeltaIndex.Create(source, target, 0);

        if (delta == null || delta.Length != po.DeltaSize)
        {
            throw new GitInvalidObjectException("delta size changed");
        }

        return delta;
    }

    /// <summary>
    /// Gets the walk entry of an object, creating it the first time the object is seen.
    /// </summary>
    private WalkObject RetrieveObject(in GitObjectID id)
    {
        if (!this.walkObjects.TryGetValue(id, out var obj))
        {
            obj = new WalkObject(id);
            this.walkObjects.Add(id, obj);
        }

        return obj;
    }

    /// <summary>
    /// Marks a tree and everything it references as uninteresting.
    /// </summary>
    private void MarkTreeUninteresting(in GitObjectID id)
    {
        var obj = this.RetrieveObject(in id);

        if (obj.Uninteresting)
        {
            return;
        }

        obj.Uninteresting = true;

        var tree = this.repository.Objects.LookupTree(in id);

        for (int i = 0; i < tree.EntryCount; i++)
        {
            var entry = tree[i];

            switch (entry.Type)
            {
                case GitObjectType.Tree:
                    this.MarkTreeUninteresting(in entry.ObjectId);
                    break;
                case GitObjectType.Blob:
                    this.RetrieveObject(in entry.ObjectId).Uninteresting = true;
                    break;
                default:
                    // A submodule or other unknown entry is not wanted.
                    break;
            }
        }
    }

    /// <summary>
    /// Marks the edges of the walk as uninteresting: the hidden commits of the walk are already uninteresting, but their
    /// trees and blobs must be marked too.
    /// </summary>
    private void MarkEdgesUninteresting(GitRevWalk walk)
    {
        for (var list = walk.UserInput; list != null; list = list.Next)
        {
            if (!list.Item.Uninteresting)
            {
                continue;
            }

            var commit = this.repository.Objects.LookupCommit(in list.Item.Oid);

            this.MarkTreeUninteresting(in commit.TreeId);
        }
    }

    /// <summary>
    /// Inserts the trees and blobs of a tree from the walk, recursively.
    /// </summary>
    private void InsertWalkTree(GitTree tree)
    {
        var obj = this.RetrieveObject(in tree.Oid);

        if (obj.Seen || obj.Uninteresting)
        {
            return;
        }

        obj.Seen = true;

        this.Insert(in obj.Id, null);

        for (int i = 0; i < tree.EntryCount; i++)
        {
            var entry = tree[i];

            switch (entry.Type)
            {
                case GitObjectType.Tree:
                    this.InsertWalkTree(this.repository.Objects.LookupTree(in entry.ObjectId));
                    break;
                case GitObjectType.Blob:
                    if (this.RetrieveObject(in entry.ObjectId).Uninteresting)
                    {
                        continue;
                    }

                    this.Insert(in entry.ObjectId, entry.FileName);
                    break;
                default:
                    // A submodule or other unknown entry is not wanted.
                    break;
            }
        }
    }

    /// <summary>
    /// Inserts a commit of the walk, and the tree it references.
    /// </summary>
    private void InsertWalkCommit(WalkObject obj)
    {
        obj.Seen = true;

        this.Insert(in obj.Id, null);

        var commit = this.repository.Objects.LookupCommit(in obj.Id);

        this.InsertWalkTree(this.repository.Objects.LookupTree(in commit.TreeId));
    }

    /// <summary>
    /// An object in the pack, as written by the write order and delta search.
    /// </summary>
    private sealed class PackObject(in GitObjectID id, GitObjectType type, long size, int order, uint hash)
    {
        public readonly GitObjectID Id = id;
        public readonly GitObjectType Type = type;
        public readonly long Size = size;

        // The insertion order, which the object list is kept in.
        public readonly int Order = order;

        // Name hint hash
        public readonly uint Hash = hash;

        // Delta base object
        public PackObject? Delta;

        // Deltified objects who base on me, and other deltified objects who use the same base as me
        public PackObject? DeltaChild, DeltaSibling;

        // The delta, when cached (compressed once ZDeltaSize is set)
        public byte[]? DeltaData;
        public long DeltaSize, ZDeltaSize;

        public bool Written, Recursing, Tagged, Filled;
    }

    /// <summary>
    /// The state of an object in the walk: whether it was seen, and whether it is uninteresting.
    /// </summary>
    private sealed class WalkObject(in GitObjectID id)
    {
        public readonly GitObjectID Id = id;
        public bool Seen;
        public bool Uninteresting;
    }
}
