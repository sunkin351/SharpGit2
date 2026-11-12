using System.Buffers;
using System.Diagnostics.CodeAnalysis;

using JetBrains.Annotations;

namespace SharpGit2.Managed.ObjectDB;

public delegate void GitIndexerProgressCallback(GitIndexerProgress stats);

[Flags]
public enum GitOdbBackendSupportedOperations
{
    /// <summary>
    /// Associated with <see cref="IGitObjectDatabaseBackend.Refresh()"/>
    /// </summary>
    Refresh = 1,

    /// <summary>
    /// Associated with <see cref="IGitObjectDatabaseBackend.Freshen"/>
    /// </summary>
    Freshen = 1 << 1,

    /// <summary>
    /// Associated with <see cref="IGitObjectDatabaseBackend.Exists"/>
    /// </summary>
    Exists = 1 << 2,

    /// <summary>
    /// Associated with <see cref="IGitObjectDatabaseBackend.ExistsPrefix"/>
    /// </summary>
    ExistsPrefix = 1 << 3,

    /// <summary>
    /// Associated with <see cref="IGitObjectDatabaseBackend.TryReadPrefix"/>
    /// </summary>
    ReadPrefix = 1 << 4,

    /// <summary>
    /// Associated with <see cref="IGitObjectDatabaseBackend.TryReadStream"/>
    /// </summary>
    ReadStream = 1 << 5,

    /// <summary>
    /// Associated with <see cref="IGitObjectDatabaseBackend.Write"/>
    /// </summary>
    Write = 1 << 6,

    /// <summary>
    /// Associated with <see cref="IGitObjectDatabaseBackend.WriteStream"/>
    /// </summary>
    WriteStream = 1 << 7,

    /// <summary>
    /// Associated with <see cref="IGitObjectDatabaseBackend.WritePack"/>
    /// </summary>
    WritePack = 1 << 8,

    /// <summary>
    /// Associated with <see cref="IGitObjectDatabaseBackend.WriteMultiPackIndex"/>
    /// </summary>
    WriteMultiPackIndex = 1 << 9,

    /// <summary>
    /// 
    /// </summary>
    ReadHeader = 1 << 10
}

public enum GitOdbPrefixResult
{
    NotFound = 0,
    Found = 1,
    Ambiguous = 2
}

/// <summary>
/// An interface for official and custom backends in the <see cref="GitObjectDatabase"/>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Implementations must be thread-safe.</b> The object database does not serialize calls to its backends: any number
/// of threads may call any member at the same time, so reads, writes, refreshes and enumerations can all overlap,
/// including several of them for the very same object. A backend which is not safe for that (it keeps unsynchronized
/// caches, shares buffers or file handles between calls, and so on) has to make itself safe, for instance by taking its own lock.
/// </para>
/// <para>
/// Some specifics:
/// <list type="bullet">
/// <item><description><see cref="Refresh"/> can run while reads are under way. Reads should see either the state before or after it, never a mix, and must not fail because of it.</description></item>
/// <item><description>Writing an object that is being written by another thread (or already exists) must not fail or corrupt it. The data is identical, so either write may win.</description></item>
/// <item><description><see cref="Database"/> is set once, before the backend is first called, and is not changed afterwards.</description></item>
/// <item><description>The <see cref="IBufferWriter{T}"/> and streams a call is given belong to that call's caller alone. Streams the backend returns are used by one thread at a time, but several can be open at once.</description></item>
/// <item><description><see cref="IDisposable.Dispose"/> is the exception: the database only disposes a backend when it is itself disposed, which is not supported while other threads are still using it.</description></item>
/// </list>
/// </para>
/// </remarks>
[PublicAPI]
public interface IGitObjectDatabaseBackend : IEnumerable<GitObjectID>, IDisposable
{
    public GitObjectDatabase Database { get; set; }

    /// <summary>
    /// Backends must declare through this property what operations are supported by this database backend.
    /// </summary>
    public GitOdbBackendSupportedOperations SupportedOperations { get; }

    /// <summary>
    /// Attempt to read an object with the given ID.
    ///
    /// This method is not optional.
    /// </summary>
    /// <param name="id">The given ID of the object</param>
    /// <param name="destination">The caller provided <seealso cref="IBufferWriter{byte}"/> which the object data is written to</param>
    /// <param name="type">The type of object returned to the caller</param>
    /// <returns>True if the object was found in the backend, false otherwise.</returns>
    bool TryRead(in GitObjectID id, IBufferWriter<byte> destination, out GitObjectType type);

    GitOdbPrefixResult TryReadPrefix(
        in GitObjectID prefixId,
        ushort prefixLength,
        out GitObjectID foundId,
        IBufferWriter<byte> destination,
        out GitObjectType type);

    bool TryReadHeader(in GitObjectID id, out long size, out GitObjectType type);

    GitOdbPrefixResult TryReadHeaderPrefix(
        in GitObjectID prefixId,
        ushort prefixLength,
        out GitObjectID foundId,
        out long size,
        out GitObjectType type);

    /// <summary>
    /// Opens a stream over the contents of an object, without having to hold all of it in memory.
    /// Only usable on backends which advertise <see cref="GitOdbBackendSupportedOperations.ReadStream"/>.
    /// </summary>
    /// <param name="size">The size of the object's contents, which the stream will produce exactly.</param>
    /// <param name="stream">The stream to read from. The caller must dispose it.</param>
    bool TryReadStream(in GitObjectID id, out GitObjectType type, out long size, [NotNullWhen(true)] out Stream? stream);

    /// <summary>
    /// Writes an object into the backend. The caller has already calculated its id, which is passed in.
    /// </summary>
    /// <param name="id">The precalculated ID of the object</param>
    /// <param name="objectData">The object data</param>
    /// <param name="type">The object type</param>
    void Write(in GitObjectID id, ReadOnlySpan<byte> objectData, GitObjectType type);

    GitOdbStream WriteStream(long sizeHint, GitObjectType type);

    bool Exists(in GitObjectID id);

    GitOdbPrefixResult ExistsPrefix(in GitObjectID prefixId, ushort prefixLength, out GitObjectID foundId);

    /// <summary>
    /// A backend with a refreshing mechanism exposes it through this member.
    /// Each call to <see cref="GitObjectDatabase.Refresh()"/> invokes it.
    /// </summary>
    void Refresh();

    IGitObjectDatabaseWritePack WritePack(GitObjectDatabase objectDatabase, GitIndexerProgressCallback? progressCallback);

    /// <summary>
    /// Like <see cref="WritePack(GitObjectDatabase, GitIndexerProgressCallback?)"/>, but lets the caller skip the
    /// check that the pack's objects have everything they refer to (needed for shallow fetches). Backends that
    /// don't check connectivity can leave the default, which ignores <paramref name="verifyConnectivity"/>.
    /// </summary>
    IGitObjectDatabaseWritePack WritePack(GitObjectDatabase objectDatabase, GitIndexerProgressCallback? progressCallback, bool verifyConnectivity)
        => this.WritePack(objectDatabase, progressCallback);

    /// <summary>
    /// If the backend supports pack files, it can create a `multi-pack-index` file that indexes all objects
    /// across all the `.pack` files.
    /// </summary>
    void WriteMultiPackIndex();

    /// <summary>
    /// Freshens an object that already exists, updating its last-used time. This happens when a write finds the
    /// object already present, so it is not written again. The implementation may update last-used timestamps.
    /// </summary>
    /// <param name="id">The object id of the object in question</param>
    bool Freshen(in GitObjectID id);
}