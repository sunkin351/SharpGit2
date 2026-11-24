using System.Buffers;
using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

using JetBrains.Annotations;

namespace SharpGit2.Managed.ObjectDB;

/// <summary>
/// An object database backend that keeps the objects written to it in memory.
/// </summary>
/// <remarks>
/// <para>
/// Add it to an object database with a high priority (999 is a common choice), and every write to that database
/// goes to memory instead, where reads find it too. Then either <see cref="Dump(GitRepository, IBufferWriter{byte})"/>
/// the objects into a pack and make that pack available to the repository, followed by <see cref="Reset"/>; or
/// <see cref="Reset"/> alone to undo the writes, like a transaction.
/// </para>
/// <para>
/// Each object is held in its own managed array: <see cref="Reset"/> drops the objects, and the garbage collector
/// reclaims them later. An object can't be larger than an array (about 2 GiB).
/// </para>
/// <para>
/// Not supported yet: looking objects up by a short (abbreviated) id. The prefix members throw
/// <see cref="NotSupportedException"/>, and the object database skips this backend for short ids, so an object that's
/// only here isn't found by one. Streams aren't supported either; the object database falls back to whole reads and
/// writes. Packs can't be written into it, so a fetch into a repository whose only storage is this backend fails.
/// </para>
/// <para>
/// Thread-safe: writes and <see cref="Reset"/> are serialized, and reads take no lock (a read that overlaps a
/// <see cref="Reset"/> may or may not find an object it's clearing).
/// </para>
/// </remarks>
[PublicAPI]
public sealed class GitMempackBackend : IGitObjectDatabaseBackend
{
    private const string PrefixNotSupported = "The in-memory backend doesn't support short object ids yet";

    // An object held in memory, with its type and contents
    private sealed class MemObject(GitObjectType type, byte[] data)
    {
        public readonly GitObjectType Type = type;
        public readonly byte[] Data = data;
    }

    // The objects, and the commits in the order they were written (guarded by writeLock)
    private readonly ConcurrentDictionary<GitObjectID, MemObject> objects = new();
    private readonly List<GitObjectID> commits = [];
    private readonly Lock writeLock = new();
    private volatile bool disposed;

    /// <summary>Creates an empty in-memory backend.</summary>
    public GitMempackBackend()
    {
        this.Database = null!;
    }

    /// <inheritdoc/>
    public GitObjectDatabase Database { get; set; }

    /// <inheritdoc/>
    public GitOdbBackendSupportedOperations SupportedOperations =>
        GitOdbBackendSupportedOperations.Exists
        | GitOdbBackendSupportedOperations.ReadHeader
        | GitOdbBackendSupportedOperations.Write;

    /// <summary>The number of objects in memory.</summary>
    public int ObjectCount
    {
        get
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);
            return this.objects.Count;
        }
    }

    /// <inheritdoc/>
    public void Write(in GitObjectID id, ReadOnlySpan<byte> objectData, GitObjectType type)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        if (this.objects.ContainsKey(id))
        {
            return;
        }

        var obj = new MemObject(type, objectData.ToArray());

        lock (this.writeLock)
        {
            if (this.objects.TryAdd(id, obj) && type == GitObjectType.Commit)
            {
                this.commits.Add(id);
            }
        }
    }

    /// <inheritdoc/>
    public bool Exists(in GitObjectID id)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        return this.objects.ContainsKey(id);
    }

    /// <inheritdoc/>
    public bool TryRead(in GitObjectID id, IBufferWriter<byte> destination, out GitObjectType type)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        if (!this.objects.TryGetValue(id, out var obj))
        {
            type = default;
            return false;
        }

        destination.Write(obj.Data);
        type = obj.Type;
        return true;
    }

    /// <inheritdoc/>
    public bool TryReadHeader(in GitObjectID id, out long size, out GitObjectType type)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        if (!this.objects.TryGetValue(id, out var obj))
        {
            size = 0;
            type = default;
            return false;
        }

        size = obj.Data.Length;
        type = obj.Type;
        return true;
    }

    /// <summary>Not supported yet (see the remarks of <see cref="GitMempackBackend"/>).</summary>
    /// <exception cref="NotSupportedException">Always.</exception>
    public GitOdbPrefixResult TryReadPrefix(in GitObjectID prefixId, ushort prefixLength, out GitObjectID foundId, IBufferWriter<byte> destination, out GitObjectType type) =>
        throw new NotSupportedException(PrefixNotSupported);

    /// <summary>Not supported yet (see the remarks of <see cref="GitMempackBackend"/>).</summary>
    /// <exception cref="NotSupportedException">Always.</exception>
    public GitOdbPrefixResult TryReadHeaderPrefix(in GitObjectID prefixId, ushort prefixLength, out GitObjectID foundId, out long size, out GitObjectType type) =>
        throw new NotSupportedException(PrefixNotSupported);

    /// <summary>Not supported yet (see the remarks of <see cref="GitMempackBackend"/>).</summary>
    /// <exception cref="NotSupportedException">Always.</exception>
    public GitOdbPrefixResult ExistsPrefix(in GitObjectID prefixId, ushort prefixLength, out GitObjectID foundId) =>
        throw new NotSupportedException(PrefixNotSupported);

    /// <summary>Not supported; the object database reads the whole object instead.</summary>
    /// <exception cref="NotSupportedException">Always.</exception>
    public bool TryReadStream(in GitObjectID id, out GitObjectType type, out long size, [NotNullWhen(true)] out Stream? stream) =>
        throw new NotSupportedException();

    /// <summary>Not supported; the object database buffers the object and calls <see cref="Write"/>.</summary>
    /// <exception cref="NotSupportedException">Always.</exception>
    public GitOdbStream WriteStream(long sizeHint, GitObjectType type) => throw new NotSupportedException();

    /// <summary>Not supported.</summary>
    /// <exception cref="NotSupportedException">Always.</exception>
    public IGitObjectDatabaseWritePack WritePack(GitObjectDatabase objectDatabase, GitIndexerProgressCallback? progressCallback) =>
        throw new NotSupportedException();

    /// <summary>Not supported.</summary>
    /// <exception cref="NotSupportedException">Always.</exception>
    public void WriteMultiPackIndex() => throw new NotSupportedException();

    /// <inheritdoc/>
    public void Refresh()
    {
    }

    /// <inheritdoc/>
    public bool Freshen(in GitObjectID id) => this.Exists(in id);

    /// <summary>The ids of the objects in memory, as of the call.</summary>
    public IEnumerator<GitObjectID> GetEnumerator()
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        return ((IEnumerable<GitObjectID>)this.objects.Keys).GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();

    /// <summary>
    /// Writes a pack of the commits written here, and everything they reach, to <paramref name="destination"/>. It's the
    /// caller's job to make the pack available to the repository (for instance through
    /// <see cref="GitObjectDatabase.WritePack(GitIndexerProgressCallback?)"/>) before calling <see cref="Reset"/>.
    /// Objects that no commit written here reaches aren't in the pack (see <see cref="WriteThinPack"/>).
    /// </summary>
    /// <param name="repository">The repository whose object database holds this backend.</param>
    /// <param name="destination">Receives the pack.</param>
    public void Dump(GitRepository repository, IBufferWriter<byte> destination)
    {
        ArgumentNullException.ThrowIfNull(destination);

        this.CreateDumpBuilder(repository).WriteTo(destination);
    }

    /// <inheritdoc cref="Dump(GitRepository, IBufferWriter{byte})"/>
    public void Dump(GitRepository repository, Stream destination)
    {
        ArgumentNullException.ThrowIfNull(destination);

        this.CreateDumpBuilder(repository).WriteTo(destination);
    }

    // Builds the pack of the commits written here, and everything they reach
    private GitPackBuilder CreateDumpBuilder(GitRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ObjectDisposedException.ThrowIf(this.disposed, this);

        GitObjectID[] commits;

        lock (this.writeLock)
        {
            commits = [.. this.commits];
        }

        var packBuilder = new GitPackBuilder(repository);
        packBuilder.SetParallelism(0);

        foreach (var commit in commits)
        {
            packBuilder.InsertCommit(in commit);
        }

        return packBuilder;
    }

    /// <summary>
    /// Inserts every object in memory into <paramref name="packBuilder"/>, without what they refer to: a thin pack. It
    /// doesn't write the pack, or <see cref="Reset"/> this backend.
    /// </summary>
    public void WriteThinPack(GitPackBuilder packBuilder)
    {
        ArgumentNullException.ThrowIfNull(packBuilder);
        ObjectDisposedException.ThrowIf(this.disposed, this);

        foreach (var id in this.objects.Keys)
        {
            packBuilder.Insert(in id, null);
        }
    }

    /// <summary>
    /// Forgets every object in memory: after a <see cref="Dump(GitRepository, IBufferWriter{byte})"/> whose pack the
    /// repository has, or to undo the writes.
    /// </summary>
    public void Reset()
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        lock (this.writeLock)
        {
            this.objects.Clear();
            this.commits.Clear();
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (this.writeLock)
        {
            this.disposed = true;
            this.objects.Clear();
            this.commits.Clear();
        }
    }
}
