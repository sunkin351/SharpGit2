using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;

using CommunityToolkit.HighPerformance.Buffers;

using JetBrains.Annotations;

using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.ObjectDB;

/// <summary>
/// The stage a <see cref="GitPackBuilder"/> reports progress for.
/// </summary>
public enum GitPackBuilderStage
{
    AddingObjects,
    Deltafication
}

/// <summary>
/// Builds a pack file from a set of objects.
/// </summary>
/// <remarks>
/// This first version does not search for deltas: every object is stored whole (zlib-compressed). The packs
/// are valid, only larger than they would be with deltas. Objects are written in insertion order.<br/>
/// Instances are not thread-safe.
/// </remarks>
[PublicAPI]
public sealed class GitPackBuilder
{
    private const uint PackSignature = 0x5041434b; // "PACK"
    private const uint PackVersion = 2;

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

    public GitPackBuilder(GitRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);

        this.repository = repository;
        this.odb = repository.ObjectDatabase;
        this.oidType = repository.ObjectIdType;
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
    /// <remarks>Stored only; the delta search does not use it yet.</remarks>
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

        var po = new PackObject(id, type, size);

        this.objects.Add(po);
        this.objectIndex.Add(id, po);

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
    /// Prepares the pack for writing. The delta search is not implemented yet, so this only reports the
    /// (empty) deltafication stage, which lets callers do this slow step before they start sending.
    /// </summary>
    internal void Prepare()
    {
        if (this.objects.Count != 0)
        {
            this.progressCallback?.Invoke(GitPackBuilderStage.Deltafication, (uint)this.objects.Count, (uint)this.objects.Count);
        }
    }

    /// <summary>
    /// Writes the pack header, each object (its type and size header, then the zlib-compressed content), and the
    /// checksum trailer.
    /// </summary>
    private void WritePack(Action<ReadOnlySpan<byte>> write)
    {
        this.Prepare();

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

        this.WrittenObjects = 0;

        using var content = new ArrayPoolBufferWriter<byte>(4096);
        using var compressed = new MemoryStream();
        Span<byte> objectHeader = stackalloc byte[16];

        foreach (var po in this.objects)
        {
            content.Clear();

            if (!this.odb.TryRead(in po.Id, content, out var type))
            {
                throw new GitObjectNotFoundException($"Object '{po.Id}' could not be found!");
            }

            int headerLength = GitIndexer.WriteObjectHeader(objectHeader, type, content.WrittenCount);
            WriteAndHash(objectHeader[..headerLength]);

            compressed.SetLength(0);

            using (var zstream = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            {
                zstream.Write(content.WrittenSpan);
            }

            WriteAndHash(compressed.GetBuffer().AsSpan(0, (int)compressed.Length));

            this.WrittenObjects++;
        }

        Span<byte> trailer = stackalloc byte[64]; // large enough for any hash
        int trailerLength = hash.GetHashAndReset(trailer);

        write(trailer[..trailerLength]);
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
    /// An object in the pack, with the fields used without delta search.
    /// </summary>
    private sealed class PackObject(in GitObjectID id, GitObjectType type, long size)
    {
        public readonly GitObjectID Id = id;
        public readonly GitObjectType Type = type;
        public readonly long Size = size;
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
