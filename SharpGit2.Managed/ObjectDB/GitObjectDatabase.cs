using System.Buffers;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;

using CommunityToolkit.HighPerformance.Buffers;

using JetBrains.Annotations;

using Mono.Unix.Native;

using SharpGit2.Managed.CommitGraph;
using SharpGit2.Managed.Config;
using SharpGit2.Managed.Filter;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.ObjectDB.Backends.Loose;
using SharpGit2.Managed.ObjectDB.Backends.Pack;

namespace SharpGit2.Managed.ObjectDB;

internal enum GitObjectDatabaseCapabilities
{
    FromOwner = -1
}

/// <summary>
/// An object database stores the objects (commits, trees, blobs, tags, etc.) for a repository.
/// </summary>
/// <remarks>
/// Lookups, writes and refreshes can be done from any number of threads at the same time, and are not serialized
/// by the database: the work is done by the backends, which are required to cope with concurrent use (see
/// <see cref="IGitObjectDatabaseBackend"/>). Adding backends is safe at any time too, but disposing the database
/// while other threads are still using it is not supported.
/// </remarks>
[PublicAPI]
public sealed class GitObjectDatabase : IDisposable
{
    /// <summary>
    /// The repository using this database, if any.
    /// </summary>
    /// <remarks>
    /// Set by <see cref="GitRepository.SetObjectDatabase"/> (or when the repository creates the database itself),
    /// and cleared when the repository stops using it.
    /// </remarks>
    public GitRepository? Repository
    {
        get;
        internal set
        {
            if (value != null && field != null && !ReferenceEquals(field, value))
                throw new InvalidOperationException("The object database already belongs to another repository!");

            field = value;
        }
    }

    // Whether hashes are verified strictly, from GitOptions.StrictHashVerification
    private static bool StrictHashVerification => GitOptions.StrictHashVerification;

    private readonly Lock Lock = new();

    internal readonly GitObjectIDType Options_OID_Type;

    /// <summary>
    /// The backends, in the order they are consulted. Changes replace the whole array (with <see cref="ImmutableInterlocked"/>),
    /// so lookups read it once and go through it without taking a lock.
    /// </summary>
    private ImmutableArray<BackendInternal> backends = ImmutableArray<BackendInternal>.Empty;

    private GitCommitGraph? commitGraph;
    private bool commitGraphBorrowed;

    /// <summary>
    /// Whether object files should be fsynced, as configured by the owning repository.
    /// This is only known after construction (see <see cref="SetCaps"/>), so backends should consult it when writing.
    /// </summary>
    public bool FsyncObjectFiles { get; internal set; }

    private bool disposed;

    /// <summary>Creates an object database without any backend; add some with <see cref="AddBackend"/>.</summary>
    /// <param name="type">The object ID type of the objects it holds.</param>
    public GitObjectDatabase(GitObjectIDType type = GitObjectIDType.Default)
    {
        this.Options_OID_Type = type;
    }

    /// <summary>
    /// Opens the object database in an "objects" directory, with its loose objects, pack files and alternates
    /// (<c>info/alternates</c>).
    /// </summary>
    /// <param name="objectsDir">The "objects" directory.</param>
    /// <param name="type">The object ID type of the objects it holds.</param>
    /// <exception cref="GitObjectDatabaseException">The directory can't be accessed.</exception>
    public GitObjectDatabase(string objectsDir, GitObjectIDType type = GitObjectIDType.Default) : this(type)
    {
        this.AddDefaultBackends(objectsDir, false, 0);
    }

    /// <summary>Disposes the backends and the commit-graph the database owns.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this.disposed, true))
            return;

        var old = ImmutableInterlocked.InterlockedExchange(ref this.backends, ImmutableArray<BackendInternal>.Empty);

        // Lookups which are already under way are not waited for, and may find their backend disposed
        foreach (ref readonly var backend in old.AsSpan())
        {
            backend.Backend.Dispose();
        }

        GitCommitGraph? graph;
        bool borrowed;

        lock (this.Lock)
        {
            graph = this.commitGraph;
            borrowed = this.commitGraphBorrowed;

            this.commitGraph = null;
            this.commitGraphBorrowed = false;
        }

        if (!borrowed)
        {
            graph?.Dispose();
        }
    }

    /// <summary>
    /// Adds the loose objects and pack files of another "objects" directory as alternates, which are read but never written.
    /// </summary>
    /// <param name="alt">The "objects" directory; one that can't be accessed is skipped.</param>
    public void AddDiskAlternate(string alt)
    {
        this.AddDefaultBackends(alt, true, 0);
    }

    /// <summary>
    /// Opens the object database in an "objects" directory, with its loose objects, pack files and alternates
    /// (<c>info/alternates</c>).
    /// </summary>
    /// <param name="objectsDirectory">The "objects" directory.</param>
    /// <param name="oidType">The object ID type of the objects it holds.</param>
    /// <returns>The object database.</returns>
    /// <exception cref="GitObjectDatabaseException">The directory can't be accessed.</exception>
    public static GitObjectDatabase Open(string objectsDirectory, GitObjectIDType oidType = GitObjectIDType.Default)
    {
        return new GitObjectDatabase(objectsDirectory, oidType);
    }

    internal void SetCaps(GitObjectDatabaseCapabilities caps)
    {
        if (caps == GitObjectDatabaseCapabilities.FromOwner)
        {
            var repo = this.Repository;

            if (repo == null)
            {
                throw new GitObjectDatabaseException("Cannot access repository to set ODB Capabilities!");
            }

            this.FsyncObjectFiles = repo.ConfigMapLookup(GitConfigMapItem.FSyncObjectFiles) != 0;
        }
    }

    internal void AddDefaultBackends(string objectsDir, bool asAlternates, int alternateDepth)
    {
        ulong inode = 0;
        if (!OperatingSystem.IsWindows())
        {
            Stat stat;
            try
            {
                FileSystemHelpers.p_stat(objectsDir, out stat, true);
            }
            catch (Exception e)
            {
                if (asAlternates)
                {
                    // TODO: Warn
                    return;
                }

                throw new GitObjectDatabaseException($"Failed to load object database in '{objectsDir}'!", e);
            }

            inode = stat.st_ino;

            foreach (ref readonly var existing in this.backends.AsSpan())
            {
                if (existing.DiskINode == inode)
                {
                    return; // backend has already been added
                }
            }
        }

        GitObjectDatabaseLooseBackendFlags looseFlags = default;
        if (this.FsyncObjectFiles)
        {
            looseFlags |= GitObjectDatabaseLooseBackendFlags.FSync;
        }

        var looseBackend = LooseBackend(
            objectsDir,
            // -1 is the default level: the fastest, like git's core.looseCompression default. 0 would store the
            // objects uncompressed
            new GitObjectDatabaseLooseBackendOptions { Flags = looseFlags, CompressionLevel = -1, ObjectIdType = this.Options_OID_Type });
        this.AddBackendInternal(looseBackend, GitOptions.LooseDatabasePriority, asAlternates, inode);

        var packBackend = PackBackend(
            objectsDir,
            new GitObjectDatabasePackBackendOptions { ObjectIdType = this.Options_OID_Type });
        this.AddBackendInternal(packBackend, GitOptions.PackedDatabasePriority, asAlternates, inode);

        lock (this.Lock)
        {
            this.commitGraph ??= new GitCommitGraph(objectsDir, false, this.Options_OID_Type);
        }

        this.LoadAlternates(objectsDir, alternateDepth);
    }

    /// <summary>
    /// Adds a backend to the object database. Backends with a higher priority are consulted first, and among equal
    /// priorities, in the order they were added.
    /// </summary>
    /// <remarks>
    /// The database calls its backends from as many threads as use it, at the same time, without taking turns.
    /// A custom backend therefore has to be thread-safe, see <see cref="IGitObjectDatabaseBackend"/> for what is expected of it.
    /// The database takes ownership of the backend, and disposes it along with itself.
    /// </remarks>
    /// <param name="backend">The backend to add. It must be safe to use from multiple threads.</param>
    /// <param name="priority">The priority of the backend.</param>
    public void AddBackend(IGitObjectDatabaseBackend backend, int priority)
    {
        this.AddBackendInternal(backend, priority, false, 0);
    }

    /// <summary>
    /// Adds a backend which only provides objects, as the alternate of the repository. It is never written to.
    /// </summary>
    /// <remarks>
    /// As with <see cref="AddBackend"/>, the backend is called from multiple threads at once, so it has to be thread-safe,
    /// see <see cref="IGitObjectDatabaseBackend"/>.
    /// </remarks>
    /// <param name="backend">The backend to add. It must be safe to use from multiple threads.</param>
    /// <param name="priority">The priority of the backend.</param>
    public void AddAlternate(IGitObjectDatabaseBackend backend, int priority)
    {
        this.AddBackendInternal(backend, priority, true, 0);
    }

    private void AddBackendInternal(IGitObjectDatabaseBackend backend, int priority, bool isAlternate, ulong diskINode)
    {
        var bi = new BackendInternal()
        {
            Backend = backend,
            DiskINode = diskINode,
            IsAlternate = isAlternate,
            Priority = priority,
            SupportedOperations = backend.SupportedOperations
        };

        // Known to the backend before any lookup can reach it
        backend.Database = this;

        // Inserted after every backend that sorts the same or earlier, rather than sorting the whole list
        // afterwards. Sorting isn't stable, and backends of equal rank must stay in the order they were added in.
        ImmutableInterlocked.Update(
            ref this.backends,
            static (current, added) =>
            {
                int index = current.Length;

                for (int i = 0; i < current.Length; ++i)
                {
                    if (added.CompareTo(current[i]) < 0)
                    {
                        index = i;
                        break;
                    }
                }

                return current.Insert(index, added);
            },
            bi);
    }

    /// <summary>Reads the content of an object into a buffer.</summary>
    /// <param name="id">The id of the object.</param>
    /// <param name="destination">The buffer the content is written to.</param>
    /// <param name="type">The type of the object.</param>
    /// <returns><see langword="false"/> if the object doesn't exist.</returns>
    /// <exception cref="ArgumentException"><paramref name="id"/> is not of the database's object ID type.</exception>
    public bool TryRead(in GitObjectID id, IBufferWriter<byte> destination, out GitObjectType type)
    {
        if (id.IsZero)
        {
            type = default;
            return false;
        }

        ThrowIfWrongIdType(in id, this.Options_OID_Type);

        if (!this.TryReadOne(in id, destination, out type, false))
        {
            this.Refresh();

            if (!this.TryReadOne(in id, destination, out type, true))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Reads an object.</summary>
    /// <param name="id">The id of the object.</param>
    /// <returns>The object, or <see langword="null"/> if it doesn't exist.</returns>
    /// <exception cref="ArgumentException"><paramref name="id"/> is not of the database's object ID type.</exception>
    public GitOdbObject? Read(in GitObjectID id)
    {
        if (id.IsZero)
        {
            return null;
        }

        ThrowIfWrongIdType(in id, this.Options_OID_Type);

        if (!this.TryReadOne(in id, false, out var obj))
        {
            this.Refresh();

            if (!this.TryReadOne(in id, true, out obj))
            {
                return null;
            }
        }

        return obj;
    }

    private bool TryReadOne(in GitObjectID id, bool onlyRefreshed, out GitOdbObject? obj)
    {
        GitObjectType objectType = default;
        bool found = !onlyRefreshed && TryReadHardcoded(in id, out objectType);

        using var buffer = new ArrayPoolBufferWriter<byte>();

        if (!found)
        {
            var list = this.backends;

            for (int i = 0; i < list.Length; ++i)
            {
                var backend = list[i].Backend;

                if (backend.TryRead(in id, buffer, out objectType))
                {
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                obj = null;
                return false;
            }
        }

        if (StrictHashVerification)
        {
            var hashedId = Hash(buffer.WrittenSpan, objectType, this.Options_OID_Type);

            if (!GitObjectID.Equals(in id, in hashedId))
            {
                throw ExceptionForIdMismatch(in id, in hashedId);
            }
        }

        obj = new GitOdbObject(in id, objectType, [.. buffer.WrittenSpan]);
        return true;
    }

    private bool TryReadOne(in GitObjectID id, IBufferWriter<byte> destination, out GitObjectType type, bool onlyRefreshed)
    {
        type = default;

        // Hardcoded objects have no data to write out
        if (!onlyRefreshed && TryReadHardcoded(in id, out type))
        {
            return true;
        }

        bool found = false;

        if (StrictHashVerification)
        {
            using var buffer = new ArrayPoolBufferWriter<byte>();

            var list = this.backends;

            for (int i = 0; i < list.Length; ++i)
            {
                var backend = list[i].Backend;

                if (backend.TryRead(in id, buffer, out type))
                {
                    found = true;
                    break;
                }

                if (buffer.WrittenCount > 0)
                {
                    throw new InvalidOperationException(
                        "A Object Database Backend wrote to the buffer writer before returning that it did not find the object.");
                }
            }

            if (!found)
            {
                type = default;
                return false;
            }

            var hashedId = Hash(buffer.WrittenSpan, type, this.Options_OID_Type);

            if (!GitObjectID.Equals(in id, in hashedId))
            {
                throw ExceptionForIdMismatch(in id, in hashedId);
            }

            // The data was read into a scratch buffer to be verified, so only now is it handed to the caller
            destination.Write(buffer.WrittenSpan);
        }
        else
        {
            var list = this.backends;

            for (int i = 0; i < list.Length; ++i)
            {
                var backend = list[i].Backend;

                if (backend.TryRead(in id, destination, out type))
                {
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                type = default;
                return false;
            }
        }

        return true;
    }

    /// <summary>Reads the object whose id starts with the first <paramref name="prefixLength"/> hex digits of <paramref name="id"/>.</summary>
    /// <param name="id">The id to match; the digits after the prefix are ignored.</param>
    /// <param name="prefixLength">The number of hex digits to match.</param>
    /// <param name="odbObject">The object, when exactly one matches.</param>
    /// <returns>Whether no object, one object or several objects match; a prefix shorter than 4 digits is ambiguous.</returns>
    public GitOdbPrefixResult ReadPrefix(in GitObjectID id, ushort prefixLength, out GitOdbObject? odbObject)
    {
        ThrowIfWrongIdType(in id, this.Options_OID_Type);

        if (prefixLength < Constants.MinimumObjectIDPrefixLength)
        {
            odbObject = null;
            return GitOdbPrefixResult.Ambiguous;
        }

        int hexSize = this.Options_OID_Type.HexSize;
        ArgumentOutOfRangeException.ThrowIfGreaterThan(prefixLength, hexSize);

        if (prefixLength == hexSize)
        {
            return (odbObject = this.Read(in id)) != null ? GitOdbPrefixResult.Found : GitOdbPrefixResult.NotFound;
        }

        var key = GitObjectID.CopyPrefix(in id, prefixLength);

        var result = this.ReadPrefixOne(in key, prefixLength, false, out odbObject);
        if (result != GitOdbPrefixResult.NotFound)
        {
            return result;
        }

        this.Refresh();

        return this.ReadPrefixOne(in key, prefixLength, true, out odbObject);
    }

    private GitOdbPrefixResult ReadPrefixOne(
        in GitObjectID id,
        ushort prefixLength,
        bool onlyRefreshed,
        out GitOdbObject? odbObject)
    {
        using var buffer = new ArrayPoolBufferWriter<byte>();

        GitObjectID foundFullId = default;
        GitObjectType foundType = default;
        ImmutableArray<byte> foundData = default;

        foreach (ref readonly var backendInternal in this.backends.AsSpan())
        {
            var supportedOperations = backendInternal.SupportedOperations;
            if (onlyRefreshed && (supportedOperations & GitOdbBackendSupportedOperations.Refresh) == 0)
            {
                continue;
            }

            if ((supportedOperations & GitOdbBackendSupportedOperations.ReadPrefix) == 0)
            {
                continue;
            }

            var result = backendInternal.Backend.TryReadPrefix(
                in id,
                prefixLength,
                out var fullId,
                buffer,
                out var objectType);

            switch (result)
            {
                case GitOdbPrefixResult.NotFound:
                    buffer.FastClear(); // Make sure the buffer is cleared
                    continue;
                case GitOdbPrefixResult.Ambiguous:
                    odbObject = null;
                    return GitOdbPrefixResult.Ambiguous;
            }

            if (StrictHashVerification)
            {
                var actualId = Hash(buffer.WrittenSpan, objectType, this.Options_OID_Type);

                ThrowIfMismatch(in fullId, in actualId);
            }
            
            if (foundData.IsDefault)
            {
                foundFullId = fullId;
                foundType = objectType;
                foundData = [..buffer.WrittenSpan];
            }
            else if (!GitObjectID.Equals(in foundFullId, in fullId))
            {
                odbObject = null;
                return GitOdbPrefixResult.Ambiguous;
            }

            buffer.FastClear();
        }

        if (foundData.IsDefault)
        {
            odbObject = null;
            return GitOdbPrefixResult.NotFound;
        }

        odbObject = new GitOdbObject(in foundFullId, foundType, foundData);
        return GitOdbPrefixResult.Found;
    }

    /// <summary>Reads the size and type of an object, without reading its content when the backend can avoid it.</summary>
    /// <param name="id">The id of the object.</param>
    /// <param name="length">The size of the object's content in bytes.</param>
    /// <param name="type">The type of the object.</param>
    /// <returns><see langword="false"/> if the object doesn't exist.</returns>
    public bool TryReadHeader(in GitObjectID id, out long length, out GitObjectType type)
    {
        if (id.IsZero)
        {
            length = 0;
            type = default;
            return false;
        }

        ThrowIfWrongIdType(in id, this.Options_OID_Type);

        if (this.ReadHeaderOne(in id, false, out length, out type))
        {
            return true;
        }

        this.Refresh();

        return this.ReadHeaderOne(in id, true, out length, out type);
    }

    /// <summary>Checks whether an object exists, refreshing the backends if it isn't found at first.</summary>
    /// <param name="id">The id of the object.</param>
    /// <returns><see langword="true"/> if the object exists.</returns>
    public bool Exists(in GitObjectID id)
    {
        return this.Exists(in id, default);
    }

    /// <summary>Checks whether an object exists.</summary>
    /// <param name="id">The id of the object.</param>
    /// <param name="flags">
    /// Lookup options; <see cref="GitObjectDatabaseLookupFlags.NoRefresh"/> skips refreshing the backends when the object
    /// isn't found at first.
    /// </param>
    /// <returns><see langword="true"/> if the object exists.</returns>
    public bool Exists(in GitObjectID id, GitObjectDatabaseLookupFlags flags)
    {
        if (id.IsZero)
        {
            return false;
        }

        ThrowIfWrongIdType(in id, this.Options_OID_Type);

        if (this.ExistsOne(in id, false))
        {
            return true;
        }

        if ((flags & GitObjectDatabaseLookupFlags.NoRefresh) == 0)
        {
            this.Refresh();

            return this.ExistsOne(in id, true);
        }

        return false;
    }

    /// <summary>Checks whether an object id starts with the first <paramref name="prefixLength"/> hex digits of <paramref name="id"/>.</summary>
    /// <param name="id">The id to match; the digits after the prefix are ignored.</param>
    /// <param name="prefixLength">The number of hex digits to match, at least 4.</param>
    /// <returns>Whether no object, one object or several objects match.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="prefixLength"/> is less than 4.</exception>
    public GitOdbPrefixResult ExistsPrefix(in GitObjectID id, ushort prefixLength)
    {
        return this.ExistsPrefix(in id, prefixLength, out _);
    }

    /// <summary>Finds the object id that starts with the first <paramref name="prefixLength"/> hex digits of <paramref name="id"/>.</summary>
    /// <param name="id">The id to match; the digits after the prefix are ignored.</param>
    /// <param name="prefixLength">The number of hex digits to match, at least 4.</param>
    /// <param name="foundId">The full id, when exactly one object matches.</param>
    /// <returns>Whether no object, one object or several objects match.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="prefixLength"/> is less than 4.</exception>
    public GitOdbPrefixResult ExistsPrefix(in GitObjectID id, ushort prefixLength, out GitObjectID foundId)
    {
        ThrowIfWrongIdType(in id, this.Options_OID_Type);

        if (prefixLength < Constants.MinimumObjectIDPrefixLength)
        {
            throw new ArgumentOutOfRangeException(
                nameof(prefixLength),
                prefixLength,
                $"Prefix length too short, needs to be at least {Constants.MinimumObjectIDPrefixLength} characters long.");
        }

        int maxHex = this.Options_OID_Type.HexSize;
        if (prefixLength > maxHex)
        {
            throw new ArgumentOutOfRangeException(
                nameof(prefixLength),
                prefixLength,
                $"Prefix length is longer than {maxHex} characters (the max length of a {this.Options_OID_Type} hash).");
        }

        if (prefixLength == maxHex)
        {
            if (this.Exists(in id))
            {
                foundId = id;
                return GitOdbPrefixResult.Found;
            }
            else
            {
                foundId = default;
                return GitOdbPrefixResult.NotFound;
            }
        }

        var key = GitObjectID.CopyPrefix(in id, prefixLength);
        var result = this.ExistsPrefixOne(in key, prefixLength, false, out foundId);

        if (result != GitOdbPrefixResult.NotFound)
        {
            return result;
        }

        this.Refresh();
        return this.ExistsPrefixOne(in key, prefixLength, true, out foundId);
    }

    private GitOdbPrefixResult ExistsPrefixOne(
        in GitObjectID id,
        ushort prefixLength,
        bool onlyRefreshed,
        out GitObjectID foundId)
    {
        GitObjectID lastFound = default;
        var found = false;

        foreach (ref readonly var backend in this.backends.AsSpan())
        {
            var supportedOperations = backend.SupportedOperations;

            if (onlyRefreshed && (supportedOperations & GitOdbBackendSupportedOperations.Refresh) == 0)
            {
                continue;
            }

            if ((supportedOperations & GitOdbBackendSupportedOperations.ExistsPrefix) == 0)
            {
                continue;
            }

            switch (backend.Backend.ExistsPrefix(in id, prefixLength, out var current))
            {
                case GitOdbPrefixResult.NotFound:
                    break;
                case GitOdbPrefixResult.Found:
                    if (found)
                    {
                        if (!GitObjectID.Equals(in lastFound, in current))
                        {
                            goto case GitOdbPrefixResult.Ambiguous;
                        }
                    }
                    else
                    {
                        lastFound = current;
                        found = true;
                    }

                    break;
                case GitOdbPrefixResult.Ambiguous:
                    foundId = default;
                    return GitOdbPrefixResult.Ambiguous;
            }
        }

        if (found)
        {
            foundId = lastFound;
            return GitOdbPrefixResult.Found;
        }

        foundId = default;
        return GitOdbPrefixResult.NotFound;
    }

    /// <summary>
    /// Looks up several abbreviated object IDs at once, optionally restricted to a type of object.
    /// </summary>
    /// <remarks>
    /// Unlike most lookups, a miss does not cause the backends to be refreshed, as that would be wasteful when
    /// working through a batch where some of the objects legitimately don't exist. Call <see cref="Refresh"/> beforehand if needed.
    /// </remarks>
    /// <param name="queries">The abbreviated IDs to look up.</param>
    /// <param name="results">Receives the outcome of each query, in the same order. Must be at least as long as <paramref name="queries"/>.</param>
    /// <returns>The number of queries that were <see cref="GitObjectIDExpandStatus.Found"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="results"/> is shorter than <paramref name="queries"/>.</exception>
    public int ExpandIDs(ReadOnlySpan<GitObjectIDExpandQuery> queries, Span<GitObjectIDExpandResult> results)
    {
        if (results.Length < queries.Length)
        {
            throw new ArgumentException("The results must be able to hold a result for every query.", nameof(results));
        }

        int expanded = 0;

        for (int i = 0; i < queries.Length; ++i)
        {
            results[i] = this.ExpandOne(in queries[i]);

            if (results[i].Status == GitObjectIDExpandStatus.Found)
            {
                ++expanded;
            }
        }

        return expanded;
    }

    private GitObjectIDExpandResult ExpandOne(in GitObjectIDExpandQuery query)
    {
        int hexSize = this.Options_OID_Type.HexSize;

        if (query.Prefix.IdType != this.Options_OID_Type
            || query.PrefixLength < Constants.MinimumObjectIDPrefixLength
            || query.PrefixLength > hexSize)
        {
            return Failure(GitObjectIDExpandStatus.InvalidPrefix);
        }

        var id = query.Prefix;

        // A short ID is expanded first. Even a full ID needs its type looked up, which also confirms that it exists.
        if (query.PrefixLength < hexSize)
        {
            // Insignificant digits are cleared, so they can't affect the backends
            var key = GitObjectID.CopyPrefix(in id, query.PrefixLength);

            switch (this.ExistsPrefixOne(in key, query.PrefixLength, false, out id))
            {
                case GitOdbPrefixResult.Found:
                    break;
                case GitOdbPrefixResult.Ambiguous:
                    return Failure(GitObjectIDExpandStatus.Ambiguous);
                default:
                    return Failure(GitObjectIDExpandStatus.NotFound);
            }
        }

        if (!this.TryGetObjectTypeFast(in id, out var foundType))
        {
            return Failure(GitObjectIDExpandStatus.NotFound);
        }

        // A default (zero) required type, as in a default(GitObjectIDExpandQuery), is also taken to mean any type
        if (query.RequiredType is not (GitObjectType.Any or 0) && query.RequiredType != foundType)
        {
            return Failure(GitObjectIDExpandStatus.NotFound);
        }

        return new GitObjectIDExpandResult { Status = GitObjectIDExpandStatus.Found, Id = id, Type = foundType };

        static GitObjectIDExpandResult Failure(GitObjectIDExpandStatus status)
        {
            return new GitObjectIDExpandResult { Status = status, Type = GitObjectType.Invalid };
        }
    }

    /// <summary>Makes the backends look for objects added since they were last read, such as new pack files.</summary>
    public void Refresh()
    {
        foreach (ref readonly var backend in this.backends.AsSpan())
        {
            if ((backend.SupportedOperations & GitOdbBackendSupportedOperations.Refresh) != 0)
            {
                backend.Backend.Refresh();
            }
        }

        lock (this.Lock)
        {
            this.commitGraph?.Refresh();
        }
    }

    /// <summary>Enumerates the ids of all the objects, backend by backend.</summary>
    /// <returns>The ids; an object stored by several backends is returned once for each.</returns>
    public IEnumerable<GitObjectID> Enumerate()
    {
        var backends = this.backends.Select(x => x.Backend).ToArray();

        // The original implementation didn't bother ensuring uniqueness
        // between the IDs returned between different backends.
        return backends.SelectMany(backend => backend);
    }

    /// <summary>
    /// Writes an object to the first backend that accepts it (alternates are never written). An object that already
    /// exists is not written again.
    /// </summary>
    /// <param name="objectData">The content of the object, without the object header.</param>
    /// <param name="objectType">The type of the object.</param>
    /// <returns>The id of the object.</returns>
    /// <exception cref="GitObjectDatabaseException">No backend can write the object.</exception>
    public GitObjectID Write(ReadOnlySpan<byte> objectData, GitObjectType objectType)
    {
        var newObjectId = Hash(objectData, objectType, this.Options_OID_Type);

        if (newObjectId.IsZero)
        {
            throw new GitObjectDatabaseException("Cannot write object!");
        }

        if (this.Freshen(in newObjectId))
        {
            return newObjectId;
        }

        foreach (ref readonly var backend in this.backends.AsSpan())
        {
            if ((backend.SupportedOperations & GitOdbBackendSupportedOperations.Write) == 0)
            {
                continue;
            }

            // We don't write to alternates
            if (backend.IsAlternate)
            {
                continue;
            }

            try
            {
                backend.Backend.Write(in newObjectId, objectData, objectType);
                return newObjectId;
            }
            catch
            {
                // Assume all exceptions mean that the write operation failed,
                // and we need to try the next backend that accepts writes.
            }
        }

        // We were unable to write to any of the available backends directly,
        // try streaming the data to the backends instead.
        using var stream = this.OpenWriteStream(objectData.Length, objectType);

        stream.Write(objectData); // Write everything at once

        var writtenId = stream.FinalizeWrite();

        Debug.Assert(GitObjectID.Equals(in newObjectId, in writtenId));

        return writtenId;
    }

    /// <summary>
    /// Opens a stream to write an object of a known size, for objects too large to hold in memory.
    /// </summary>
    /// <param name="size">The size of the object's content in bytes; exactly that many bytes must be written.</param>
    /// <param name="objectType">The type of the object.</param>
    /// <returns>The stream; call <see cref="GitOdbStream.FinalizeWrite"/> to store the object and get its id.</returns>
    /// <exception cref="GitObjectDatabaseException">No backend can write the object.</exception>
    public GitOdbStream OpenWriteStream(long size, GitObjectType objectType)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(size);

        GitOdbStream? stream = null;
        foreach (ref readonly var backend in this.backends.AsSpan())
        {
            // We don't write to alternates
            if (backend.IsAlternate)
            {
                continue;
            }

            try
            {
                var supportedOperations = backend.SupportedOperations;

                if ((supportedOperations & GitOdbBackendSupportedOperations.WriteStream) != 0)
                {
                    stream = backend.Backend.WriteStream(size, objectType);
                    break;
                }
                else if ((supportedOperations & GitOdbBackendSupportedOperations.Write) != 0)
                {
                    if (size > int.MaxValue)
                    {
                        throw new NotSupportedException(
                            $"At present, an object size of greater than int.MaxValue ({int.MaxValue}) is not supported for object databases that don't support {nameof(IGitObjectDatabaseBackend)}.{nameof(IGitObjectDatabaseBackend.WriteStream)}()");
                    }

                    stream = new FakeWriteStream(backend.Backend, (int)size);
                    break;
                }
            }
            catch
            {
                // Any error will be interpreted as the backend not being able to write.
            }
        }

        if (stream == null)
        {
            throw new GitObjectDatabaseException("No object database backends are writable! (Or they errored out)");
        }

        try
        {
            stream.PostInitialize(objectType, size, this.Options_OID_Type);
        }
        catch
        {
            stream.Dispose();
            throw;
        }

        return stream;
    }

    /// <summary>Opens a stream to read the content of an object, for objects too large to hold in memory.</summary>
    /// <param name="id">The id of the object.</param>
    /// <param name="objectType">The type of the object.</param>
    /// <returns>The stream.</returns>
    /// <exception cref="GitObjectDatabaseException">The object doesn't exist in a backend that supports reading streams.</exception>
    public Stream OpenReadStream(in GitObjectID id, out GitObjectType objectType)
    {
        return this.OpenReadStream(in id, out objectType, out _);
    }

    /// <summary>Opens a stream to read the content of an object, for objects too large to hold in memory.</summary>
    /// <param name="id">The id of the object.</param>
    /// <param name="objectType">The type of the object.</param>
    /// <param name="size">The size of the object's content in bytes.</param>
    /// <returns>The stream.</returns>
    /// <exception cref="GitObjectDatabaseException">The object doesn't exist in a backend that supports reading streams.</exception>
    public Stream OpenReadStream(in GitObjectID id, out GitObjectType objectType, out long size)
    {
        ThrowIfWrongIdType(in id, this.Options_OID_Type);

        foreach (ref readonly var backend in this.backends.AsSpan())
        {
            if ((backend.SupportedOperations & GitOdbBackendSupportedOperations.ReadStream) != 0)
            {
                if (backend.Backend.TryReadStream(in id, out objectType, out size, out var stream))
                {
                    return stream;
                }
            }
        }

        throw new GitObjectDatabaseException($"The object id {id} was not found in the object database!");
    }

    /// <summary>
    /// Starts writing a pack into the first backend that can, verifying that every object its objects refer to is available.
    /// </summary>
    /// <param name="progressCallback">Receives the indexing progress, or <see langword="null"/>.</param>
    /// <returns>The writer to send the pack data to.</returns>
    public IGitObjectDatabaseWritePack WritePack(GitIndexerProgressCallback? progressCallback)
        => this.WritePack(progressCallback, true);

    /// <summary>
    /// Starts writing a pack into the first backend that can.
    /// </summary>
    /// <param name="progressCallback">Receives the indexing progress, or null.</param>
    /// <param name="verifyConnectivity">Whether the pack must hold, or the object database already have, every
    /// object its objects refer to. Pass false for a shallow fetch, whose pack lacks the parents of its shallow
    /// commits.</param>
    /// <returns>The writer to send the pack data to.</returns>
    public IGitObjectDatabaseWritePack WritePack(GitIndexerProgressCallback? progressCallback, bool verifyConnectivity)
    {
        List<Exception>? exceptions = null;

        foreach (ref readonly var backend in this.backends.AsSpan())
        {
            if (backend.IsAlternate)
            {
                continue;
            }

            if ((backend.SupportedOperations & GitOdbBackendSupportedOperations.WritePack) != 0)
            {
                try
                {
                    return backend.Backend.WritePack(this, progressCallback, verifyConnectivity);
                }
                catch (Exception e)
                {
                    exceptions ??= [];
                    exceptions.Add(e);
                }
            }
        }

        throw ExceptionForUnsupportedOperation(exceptions, nameof(this.WritePack));
    }

    /// <summary>Writes a multi-pack-index for the pack files of the first backend that supports it.</summary>
    public void WriteMultiPackIndex()
    {
        List<Exception>? exceptions = null;

        foreach (ref readonly var backend in this.backends.AsSpan())
        {
            if (backend.IsAlternate)
            {
                continue;
            }

            if ((backend.SupportedOperations & GitOdbBackendSupportedOperations.WriteMultiPackIndex) != 0)
            {
                try
                {
                    backend.Backend.WriteMultiPackIndex();
                    return;
                }
                catch (Exception e)
                {
                    exceptions ??= [];
                    exceptions.Add(e);
                }
            }
        }

        throw ExceptionForUnsupportedOperation(exceptions, nameof(this.WriteMultiPackIndex));
    }

    /// <summary>The number of backends, alternates included.</summary>
    public int BackendCount => this.backends.Length;

    /// <summary>Gets a backend, in the order they are consulted.</summary>
    /// <param name="index">The index of the backend, from 0 to <see cref="BackendCount"/> - 1.</param>
    public IGitObjectDatabaseBackend this[int index]
    {
        get
        {
            return this.backends[index].Backend;
        }
    }

    /// <summary>Replaces the commit-graph that revision walks read commits from.</summary>
    /// <param name="graph">The commit-graph, or <see langword="null"/> to stop using one.</param>
    /// <param name="databaseOwns">
    /// Whether the object database disposes <paramref name="graph"/> when it's replaced or the database is disposed;
    /// otherwise the caller stays responsible for it. Ignored when <paramref name="graph"/> is <see langword="null"/>.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="graph"/> uses a different object ID type.</exception>
    public void SetCommitGraph(GitCommitGraph? graph, bool databaseOwns)
    {
        if (graph != null && graph.OidType != this.Options_OID_Type)
        {
            throw new ArgumentException(
                $"The commit-graph uses {graph.OidType} object IDs, but the object database uses {this.Options_OID_Type}.",
                nameof(graph));
        }

        GitCommitGraph? previous;
        bool previousBorrowed;

        lock (this.Lock)
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);

            previous = this.commitGraph;
            previousBorrowed = this.commitGraphBorrowed;

            this.commitGraph = graph;
            this.commitGraphBorrowed = graph != null && !databaseOwns;
        }

        // The previous graph is released (when owned), unless it's the same one
        if (previous != null && !previousBorrowed && !ReferenceEquals(previous, graph))
        {
            previous.Dispose();
        }
    }

    private bool ExistsOne(in GitObjectID id, bool onlyRefreshed)
    {
        foreach (ref readonly var backend in this.backends.AsSpan())
        {
            var supportedOperations = backend.SupportedOperations;

            if (onlyRefreshed && (supportedOperations & GitOdbBackendSupportedOperations.Refresh) == 0)
            {
                continue;
            }

            if ((supportedOperations & GitOdbBackendSupportedOperations.Exists) != 0
                && backend.Backend.Exists(in id))
            {
                return true;
            }
        }

        return false;
    }

    private bool FreshenOne(in GitObjectID id, bool onlyRefreshed)
    {
        foreach (ref readonly var backend in this.backends.AsSpan())
        {
            var supportedOperations = backend.SupportedOperations;
            if (onlyRefreshed && (supportedOperations & GitOdbBackendSupportedOperations.Refresh) == 0)
            {
                continue;
            }

            bool found = false;
            if ((supportedOperations & GitOdbBackendSupportedOperations.Freshen) != 0)
            {
                found = backend.Backend.Freshen(in id);
            }
            else if ((supportedOperations & GitOdbBackendSupportedOperations.Exists) != 0)
            {
                found = backend.Backend.Exists(in id);
            }

            if (found)
            {
                return true;
            }
        }

        return false;
    }

    private bool ReadHeaderOne(in GitObjectID id, bool onlyRefreshed, out long size, out GitObjectType type)
    {
        if (!onlyRefreshed && (type = HardcodedType(in id)) != GitObjectType.Invalid)
        {
            size = 0;
            return true;
        }

        foreach (ref readonly var backend in this.backends.AsSpan())
        {
            var supportedOperations = backend.SupportedOperations;
            if (onlyRefreshed && (supportedOperations & GitOdbBackendSupportedOperations.Refresh) == 0)
            {
                continue;
            }

            if ((supportedOperations & GitOdbBackendSupportedOperations.ReadHeader) != 0
                && backend.Backend.TryReadHeader(in id, out size, out type))
            {
                return true;
            }
        }

        size = default;
        type = default;
        return false;
    }

    internal static int FormatObjectHeader(Span<byte> header, long objectLength, GitObjectType type)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(objectLength);

        ReadOnlySpan<byte> typeString = type switch
        {
            GitObjectType.Commit => "commit"u8,
            GitObjectType.Tree => "tree"u8,
            GitObjectType.Blob => "blob"u8,
            GitObjectType.Tag => "tag"u8,
            _ => throw new GitObjectDatabaseException($"Invalid object type! ({type})")
        };

        if (typeString.TryCopyTo(header) && (uint)typeString.Length < (uint)header.Length)
        {
            header[typeString.Length] = (byte)' ';

            if (objectLength.TryFormat(
                    header.Slice(typeString.Length + 1),
                    out int written,
                    provider: CultureInfo.InvariantCulture))
            {
                int nullTerminatorIndex = typeString.Length + 1 + written;

                if ((uint)nullTerminatorIndex < (uint)header.Length)
                {
                    header[nullTerminatorIndex] = 0; // Header is null terminated
                    return nullTerminatorIndex + 1;
                }
            }
        }

        throw new GitObjectDatabaseException("Object header creation failed!");
    }

    /// <summary>
    /// Ensures that an object ID uses the hash algorithm of the object database (or backend) it is being looked up in.
    /// IDs of different algorithms can never refer to the same object, so passing one is always a mistake by the caller.
    /// </summary>
    /// <exception cref="ArgumentException">The ID uses a different algorithm than <paramref name="expected"/>.</exception>
    internal static void ThrowIfWrongIdType(
        in GitObjectID id,
        GitObjectIDType expected,
        [CallerArgumentExpression(nameof(id))] string? paramName = null)
    {
        if (id.IdType != expected)
        {
            ThrowWrongIdType(id.IdType, expected, paramName);
        }
    }

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowWrongIdType(GitObjectIDType actual, GitObjectIDType expected, string? paramName)
    {
        throw new ArgumentException($"The object ID is a {actual} ID, but this object database uses {expected} IDs.", paramName);
    }

    internal static void ThrowIfMismatch(in GitObjectID expected, in GitObjectID actual)
    {
        if (!GitObjectID.Equals(in expected, in actual))
        {
            throw new GitObjectDatabaseException($"Object ID Mismatch, expected {expected.IdType} {expected}, computed {actual.IdType} {actual}");
        }
    }

    internal GitCommitGraphFile? GetCommitGraphFile()
    {
        lock (this.Lock)
        {
            return this.commitGraph?.GetFile();
        }
    }

    /// <summary>
    /// <see cref="GetCommitGraphFile"/> with a reference, so a refresh meanwhile can't close the file under the caller,
    /// who must <see cref="GitCommitGraphFile.Release"/> it.
    /// </summary>
    internal GitCommitGraphFile? AcquireCommitGraphFile()
    {
        lock (this.Lock)
        {
            return this.commitGraph?.AcquireFile();
        }
    }

    internal bool Freshen(in GitObjectID id)
    {
        if (this.FreshenOne(in id, false))
        {
            return true;
        }

        this.Refresh();

        return this.FreshenOne(in id, true);
    }

    /// <summary>Computes the id an object would have, without writing it.</summary>
    /// <param name="data">The content of the object, without the object header.</param>
    /// <param name="type">The type of the object.</param>
    /// <param name="oidType">The object ID type.</param>
    /// <returns>The id.</returns>
    public static GitObjectID Hash(
        ReadOnlySpan<byte> data,
        GitObjectType type,
        GitObjectIDType oidType = GitObjectIDType.SHA1)
    {
        using var hash = IncrementalHash.CreateHash(oidType.GetHashAlgorithmName());

        return Hash(data, type, hash, oidType);
    }

    /// <summary>Hashes with a hash object which is kept by the caller, to hash many objects without making one for each. The hash must have no data in it, and will be left that way.</summary>
    internal static GitObjectID Hash(
        ReadOnlySpan<byte> data,
        GitObjectType type,
        IncrementalHash hash,
        GitObjectIDType oidType)
    {
        Span<byte> buffer = stackalloc byte[32];
        int length = FormatObjectHeader(buffer, data.Length, type);

        hash.AppendData(buffer.Slice(0, length));
        hash.AppendData(data);

        int written = hash.GetHashAndReset(buffer);

        return new GitObjectID(oidType, buffer.Slice(0, written));
    }

    /// <summary>Computes the id a file's content would have as an object, without writing it and without filters.</summary>
    /// <param name="filePath">The path of the file.</param>
    /// <param name="type">The type of the object.</param>
    /// <param name="oidType">The object ID type.</param>
    /// <returns>The id.</returns>
    public static GitObjectID Hash(string filePath, GitObjectType type, GitObjectIDType oidType = GitObjectIDType.SHA1)
    {
        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);

        return HashFileStream(stream, type, oidType);
    }

    internal static GitObjectID HashFileStream(FileStream file, GitObjectType objectType, GitObjectIDType oidType)
    {
        long fileLen = file.Length;

        using var hash = IncrementalHash.CreateHash(oidType.GetHashAlgorithmName());

        HashHeader(hash, fileLen, objectType);

        long total = 0;
        byte[] array = ArrayPool<byte>.Shared.Rent(128 * 1024);
        try
        {
            Span<byte> fileBuffer = array;

            int read;
            while ((read = file.Read(fileBuffer)) > 0)
            {
                hash.AppendData(fileBuffer[..read]);
                total += read;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(array);
        }

        if (total != fileLen)
        {
            throw new GitOSException("Error reading file for hashing!");
        }

        Span<byte> buffer = stackalloc byte[GitObjectID.MaxByteSize];
        int written = hash.GetHashAndReset(buffer);

        return new GitObjectID(oidType, buffer.Slice(0, written));
    }

    internal static GitObjectID HashFileStream(
        FileStream file,
        GitObjectType objectType,
        GitObjectIDType oidType,
        GitFilterList? filters)
    {
        if (filters == null)
        {
            return HashFileStream(file, objectType, oidType);
        }

        var size = checked((int)file.Length);
        using var raw = new ArrayPoolBufferWriter<byte>(size);

        int readLength = file.ReadAtLeast(raw.GetSpan(size), size, false);
        raw.Advance(readLength);

        using var post = new ArrayPoolBufferWriter<byte>(size);

        filters.ApplyToBuffer(raw.WrittenSpan, post);

        return Hash(post.WrittenSpan, objectType, oidType);
    }

    internal static GitObjectID HashLink(string path, GitObjectIDType type)
    {
        FileSystemHelpers.p_lstat(path, out var stat, true);

        if (stat.st_mode.IsSymbolicLink)
        {
            int size = checked((int)(uint)stat.st_size);

            var buffer = size <= 256 ? stackalloc byte[256] : new byte[size];
            try
            {
                FileSystemHelpers.p_readlink(path, buffer, out int written, true);

                buffer = buffer.Slice(0, written);
            }
            catch (Exception e)
            {
                if (e is ArgumentException)
                {
                    throw;
                }

                throw new GitOSException($"Failed to read symlink data for '{path}'!", e);
            }

            return Hash(buffer, GitObjectType.Blob, type);
        }
        else
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);

            return HashFileStream(stream, GitObjectType.Blob, type);
        }
    }

    /// <summary>Creates a backend for the loose objects of an "objects" directory.</summary>
    /// <param name="objectsDir">The "objects" directory.</param>
    /// <param name="options">Options for the backend.</param>
    /// <returns>The backend, to add with <see cref="AddBackend"/>.</returns>
    public static IGitObjectDatabaseBackend LooseBackend(
        string objectsDir,
        in GitObjectDatabaseLooseBackendOptions options)
    {
        return new GitOdbLooseBackend(objectsDir, in options);
    }

    /// <summary>An empty in-memory backend.</summary>
    public static GitMempackBackend MempackBackend() => new();

    /// <summary>Creates a backend for the pack files of an "objects" directory (in its "pack" directory).</summary>
    /// <param name="objectsDir">The "objects" directory.</param>
    /// <param name="options">Options for the backend.</param>
    /// <returns>The backend, to add with <see cref="AddBackend"/>.</returns>
    public static IGitObjectDatabaseBackend PackBackend(
        string objectsDir,
        in GitObjectDatabasePackBackendOptions options)
    {
        return new GitOdbPackBackend(objectsDir, in options);
    }

    /// <summary>Creates a backend for a single pack file.</summary>
    /// <param name="indexFile">The path of the pack's ".idx" file.</param>
    /// <param name="options">Options for the backend.</param>
    /// <returns>The backend, to add with <see cref="AddBackend"/>.</returns>
    public static IGitObjectDatabaseBackend OnePackBackend(
        string indexFile,
        in GitObjectDatabasePackBackendOptions options)
    {
        return GitOdbPackBackend.OpenOnePack(indexFile, in options);
    }

    private static GitObjectType HardcodedType(in GitObjectID id)
    {
        // Equals() is false for IDs of a different algorithm, so only the constant for the ID's own algorithm can match
        return GitObjectID.Equals(in id, in Constants.EmptyTreeSHA1) || GitObjectID.Equals(in id, in Constants.EmptyTreeSHA256)
            ? GitObjectType.Tree
            : GitObjectType.Invalid;
    }

    /// <summary>
    /// Finds an object that exists without being stored (the empty tree), whose contents are empty.
    /// </summary>
    private static bool TryReadHardcoded(in GitObjectID id, out GitObjectType type)
    {
        type = HardcodedType(in id);
        return type != GitObjectType.Invalid;
    }

    private void LoadAlternates(string objectsDir, int alternateDepth)
    {
        if (alternateDepth > Constants.AlternatesMaxDepth)
        {
            return;
        }

        string alternatesPath = Path.Combine(objectsDir, "info/alternates");

        if (!Path.Exists(alternatesPath))
        {
            return;
        }

        using var reader = new StreamReader(alternatesPath);

        string? alternate;
        while ((alternate = reader.ReadLine()) != null)
        {
            if (alternate.Length == 0 || alternate[0] == '#')
            {
                continue;
            }

            if (alternate[0] == '.')
            {
                alternate = Path.GetFullPath(alternate, objectsDir);
            }

            this.AddDefaultBackends(alternate, true, alternateDepth + 1);
        }
    }

    private bool TryGetObjectTypeFast(in GitObjectID id, out GitObjectType foundType)
    {
        if (id.IsZero)
        {
            foundType = GitObjectType.Invalid;
            return false;
        }

        // Only the header is needed, and no refresh is done on a miss
        return this.ReadHeaderOne(in id, false, out _, out foundType);
    }

    private static void HashHeader(IncrementalHash context, long objectSize, GitObjectType objectType)
    {
        Span<byte> buffer = stackalloc byte[32];

        int written = FormatObjectHeader(buffer, objectSize, objectType);

        context.AppendData(buffer[..written]);
    }

    private static void ThrowNullObjectID(string message)
    {
        throw new GitObjectDatabaseException($"odb: {message}: null object id cannot exist!");
    }

    [MethodImpl(MethodImplOptions.NoInlining)] // I suspect the string interpolation will have a bunch of code bloat
    private static Exception ExceptionForIdMismatch(in GitObjectID expected, in GitObjectID actual)
    {
        return new GitObjectDatabaseException($"Object hash mismatch - expected {expected} but got {actual}");
    }

    private static Exception ExceptionForUnsupportedOperation(IList<Exception>? exceptions, string operationName)
    {
        if (exceptions is null or { Count: 0 })
        {
            return new GitObjectDatabaseException($"No backend supported using {operationName}()!");
        }

        return new GitObjectDatabaseException(
            $"Either no backend supported using {operationName}() or those that reported they did threw an exception!",
            exceptions.Count > 1 ? new AggregateException(exceptions) : exceptions[0]);
    }

    private struct BackendInternal : IComparable<BackendInternal>
    {
        public IGitObjectDatabaseBackend Backend;
        public GitOdbBackendSupportedOperations SupportedOperations;
        public int Priority;
        public bool IsAlternate;
        public ulong DiskINode;

        /// <summary>
        /// Orders backends by the order in which they are consulted: highest priority first, and among equal priorities,
        /// alternates before the repository's own backends.
        /// </summary>
        public int CompareTo(BackendInternal other)
        {
            int byPriority = other.Priority.CompareTo(this.Priority);

            return byPriority != 0
                ? byPriority
                : other.IsAlternate.CompareTo(this.IsAlternate);
        }
    }

    /// <summary>
    /// Buffers the whole object, to hand it over to backends that can't take a stream of data.
    /// </summary>
    private sealed class FakeWriteStream : GitOdbStream
    {
        private byte[]? _writtenData;
        private int _writtenCount;

        public FakeWriteStream(IGitObjectDatabaseBackend backend, int expectedSize) : base(
            backend,
            GitOdbStreamType.WriteOnly)
        {
            // The base class doesn't let more than the declared size through, so this never has to grow
            this._writtenData = ArrayPool<byte>.Shared.Rent(expectedSize);
        }

        protected override void WriteCore(ReadOnlySpan<byte> buffer)
        {
            buffer.CopyTo(this._writtenData.AsSpan(this._writtenCount));
            this._writtenCount += buffer.Length;
        }

        public override void Flush()
        {
        }

        internal override void FinalizeWriteInternal(in GitObjectID id)
        {
            this.Backend.Write(in id, this._writtenData.AsSpan(0, this._writtenCount), this.ObjectType);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && this._writtenData != null)
            {
                ArrayPool<byte>.Shared.Return(this._writtenData);
                this._writtenData = null;
            }

            base.Dispose(disposing);
        }
    }
}

/// <summary>
/// Flags for controlling the behavior of Object Database lookup operations
/// </summary>
[Flags]
public enum GitObjectDatabaseLookupFlags
{
    /// <summary>
    /// Skips <see cref="GitObjectDatabase.Refresh()"/> when a lookup fails. This is useful for a batch of lookups for
    /// objects that may legitimately not exist. With this flag, you may want to call
    /// <see cref="GitObjectDatabase.Refresh()"/> yourself before processing a batch of objects.
    /// </summary>
    NoRefresh = 1
}