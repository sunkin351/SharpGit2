using System.Buffers;
using System.Diagnostics.CodeAnalysis;

using JetBrains.Annotations;

namespace SharpGit2.Managed.ObjectDB;

/// <summary>Receives the progress of downloading and indexing a pack.</summary>
/// <param name="stats">The progress so far.</param>
public delegate void GitIndexerProgressCallback(GitIndexerProgress stats);

/// <summary>The optional operations an <see cref="IGitObjectDatabaseBackend"/> supports; the object database only calls those.</summary>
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
    /// Associated with <see cref="IGitObjectDatabaseBackend.WritePack(GitObjectDatabase, GitIndexerProgressCallback?)"/>
    /// </summary>
    WritePack = 1 << 8,

    /// <summary>
    /// Associated with <see cref="IGitObjectDatabaseBackend.WriteMultiPackIndex"/>
    /// </summary>
    WriteMultiPackIndex = 1 << 9,

    /// <summary>
    /// Associated with <see cref="IGitObjectDatabaseBackend.TryReadHeader"/> and
    /// <see cref="IGitObjectDatabaseBackend.TryReadHeaderPrefix"/>
    /// </summary>
    ReadHeader = 1 << 10
}

/// <summary>The result of looking up an object by an abbreviated id.</summary>
public enum GitOdbPrefixResult
{
    /// <summary>No object matches.</summary>
    NotFound = 0,
    /// <summary>Exactly one object matches.</summary>
    Found = 1,
    /// <summary>Several objects match.</summary>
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
    /// <summary>The object database the backend belongs to, set when the backend is added.</summary>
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
    /// <param name="destination">The caller provided <see cref="IBufferWriter{T}"/> which the object data is written to</param>
    /// <param name="type">The type of object returned to the caller</param>
    /// <returns>True if the object was found in the backend, false otherwise.</returns>
    bool TryRead(in GitObjectID id, IBufferWriter<byte> destination, out GitObjectType type);

    /// <summary>Reads the object whose id starts with the first <paramref name="prefixLength"/> hex digits of <paramref name="prefixId"/>.</summary>
    /// <param name="prefixId">The id to match; the digits after the prefix are ignored.</param>
    /// <param name="prefixLength">The number of hex digits to match.</param>
    /// <param name="foundId">The full id, when exactly one object matches.</param>
    /// <param name="destination">The buffer the object data is written to, when exactly one object matches.</param>
    /// <param name="type">The type of the object.</param>
    /// <returns>Whether no object, one object or several objects match.</returns>
    GitOdbPrefixResult TryReadPrefix(
        in GitObjectID prefixId,
        ushort prefixLength,
        out GitObjectID foundId,
        IBufferWriter<byte> destination,
        out GitObjectType type);

    /// <summary>Reads the size and type of an object, without reading its content if possible.</summary>
    /// <param name="id">The id of the object.</param>
    /// <param name="size">The size of the object's content in bytes.</param>
    /// <param name="type">The type of the object.</param>
    /// <returns><see langword="true"/> if the object was found in the backend.</returns>
    bool TryReadHeader(in GitObjectID id, out long size, out GitObjectType type);

    /// <summary>Reads the size and type of the object whose id starts with the first <paramref name="prefixLength"/> hex digits of <paramref name="prefixId"/>.</summary>
    /// <param name="prefixId">The id to match; the digits after the prefix are ignored.</param>
    /// <param name="prefixLength">The number of hex digits to match.</param>
    /// <param name="foundId">The full id, when exactly one object matches.</param>
    /// <param name="size">The size of the object's content in bytes.</param>
    /// <param name="type">The type of the object.</param>
    /// <returns>Whether no object, one object or several objects match.</returns>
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
    /// <param name="id">The id of the object.</param>
    /// <param name="type">The type of the object.</param>
    /// <returns><see langword="true"/> if the object was found in the backend.</returns>
    bool TryReadStream(in GitObjectID id, out GitObjectType type, out long size, [NotNullWhen(true)] out Stream? stream);

    /// <summary>
    /// Writes an object into the backend. The caller has already calculated its id, which is passed in.
    /// </summary>
    /// <param name="id">The precalculated ID of the object</param>
    /// <param name="objectData">The object data</param>
    /// <param name="type">The object type</param>
    void Write(in GitObjectID id, ReadOnlySpan<byte> objectData, GitObjectType type);

    /// <summary>
    /// Opens a stream to write an object. Only called on backends which advertise
    /// <see cref="GitOdbBackendSupportedOperations.WriteStream"/>.
    /// </summary>
    /// <param name="sizeHint">The size of the object's content in bytes.</param>
    /// <param name="type">The type of the object.</param>
    /// <returns>The stream; the object database initializes it and computes the id.</returns>
    GitOdbStream WriteStream(long sizeHint, GitObjectType type);

    /// <summary>Checks whether the backend has an object.</summary>
    /// <param name="id">The id of the object.</param>
    /// <returns><see langword="true"/> if the backend has the object.</returns>
    bool Exists(in GitObjectID id);

    /// <summary>Finds the object id that starts with the first <paramref name="prefixLength"/> hex digits of <paramref name="prefixId"/>.</summary>
    /// <param name="prefixId">The id to match; the digits after the prefix are ignored.</param>
    /// <param name="prefixLength">The number of hex digits to match.</param>
    /// <param name="foundId">The full id, when exactly one object matches.</param>
    /// <returns>Whether no object, one object or several objects match.</returns>
    GitOdbPrefixResult ExistsPrefix(in GitObjectID prefixId, ushort prefixLength, out GitObjectID foundId);

    /// <summary>
    /// A backend with a refreshing mechanism exposes it through this member.
    /// Each call to <see cref="GitObjectDatabase.Refresh()"/> invokes it.
    /// </summary>
    void Refresh();

    /// <summary>
    /// Starts writing a pack into the backend, verifying that every object its objects refer to is available. Only called
    /// on backends which advertise <see cref="GitOdbBackendSupportedOperations.WritePack"/>.
    /// </summary>
    /// <param name="objectDatabase">The object database, to look up the objects the pack refers to.</param>
    /// <param name="progressCallback">Receives the indexing progress, or <see langword="null"/>.</param>
    /// <returns>The writer to send the pack data to.</returns>
    IGitObjectDatabaseWritePack WritePack(GitObjectDatabase objectDatabase, GitIndexerProgressCallback? progressCallback);

    /// <summary>
    /// Like <see cref="WritePack(GitObjectDatabase, GitIndexerProgressCallback?)"/>, but lets the caller skip the
    /// check that the pack's objects have everything they refer to (needed for shallow fetches). Backends that
    /// don't check connectivity can leave the default, which ignores <paramref name="verifyConnectivity"/>.
    /// </summary>
    /// <param name="objectDatabase">The object database, to look up the objects the pack refers to.</param>
    /// <param name="progressCallback">Receives the indexing progress, or <see langword="null"/>.</param>
    /// <param name="verifyConnectivity">Whether to check that the pack's objects have everything they refer to.</param>
    /// <returns>The writer to send the pack data to.</returns>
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
    /// <returns><see langword="true"/> if the backend has the object.</returns>
    bool Freshen(in GitObjectID id);
}