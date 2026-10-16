using System.Buffers;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

using CommunityToolkit.HighPerformance.Buffers;

using JetBrains.Annotations;

using Mono.Unix.Native;

using SharpGit2.Managed.Cache;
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

public struct GitRawObject
{
    public GitObjectType Type;
    public ImmutableArray<byte> Data; // TODO: Figure out a better buffering scheme

    public GitRawObject()
    {
        this.Type = GitObjectType.Invalid;
        this.Data = [];
    }

    public GitObjectID HashObject(GitObjectIDType type)
    {
        Span<byte> buffer = stackalloc byte[32];
        int length = GitObjectDatabase.FormatObjectHeader(buffer, this.Data.Length, this.Type);

        using var hash = IncrementalHash.CreateHash(type.GetHashAlgorithmName());

        hash.AppendData(buffer.Slice(0, length));
        hash.AppendData(this.Data.AsSpan());

        int written = hash.GetHashAndReset(buffer);

        return new GitObjectID(type, buffer.Slice(0, written));
    }
}

/// <summary>
/// An object database stores the objects (commits, trees, blobs, tags, etc.) for a repository.
/// </summary>
[PublicAPI]
public sealed class GitObjectDatabase : IDisposable
{
    public GitRepository Repository
    {
        get;
        internal set
        {
            ArgumentNullException.ThrowIfNull(value);

            if (field != null)
                throw new InvalidOperationException("Repository has already been set for this object!");

            field = value;
        }
    }

    internal static bool StrictHashVerification { get; set; } = true;

    private readonly Lock Lock = new();

    internal readonly GitObjectIDType Options_OID_Type;

    private readonly List<BackendInternal> backends = [];

    private readonly GitCache ownCache = new();
    private GitCommitGraph? commitGraph;
    private bool doFsync;
    private bool disposed;

    public GitObjectDatabase(GitObjectIDType type = GitObjectIDType.Default)
    {
        Debug.Assert(type != default);

        this.Options_OID_Type = type;
    }

    public GitObjectDatabase(string objectsDir, GitObjectIDType type = GitObjectIDType.Default) : this(type)
    {
        this.AddDefaultBackends(objectsDir, false, 0);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref this.disposed, true))
            return;

        lock (this.Lock)
        {
            foreach (ref var backend in CollectionsMarshal.AsSpan(this.backends))
            {
                backend.Backend.Dispose();
            }

            this.backends.Clear();
        }

        this.commitGraph = null;
    }

    public void AddDiskAlternate(string alt)
    {
        this.AddDefaultBackends(alt, true, 0);
    }

    public static GitObjectDatabase Open(string objectsDirectory, GitObjectIDType oidType = GitObjectIDType.Default)
    {
        return new GitObjectDatabase(objectsDirectory, oidType);
    }

    internal void SetCaps(GitObjectDatabaseCapabilities caps)
    {
        if (caps == GitObjectDatabaseCapabilities.FromOwner)
        {
            var repo = this.Repository;

            if (repo == null!)
            {
                throw new GitObjectDatabaseException("Cannot access repository to set ODB Capabilities!");
            }

            this.doFsync = repo.ConfigMapLookup(GitConfigMapItem.FSyncObjectFiles) != 0;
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

            lock (this.Lock)
            {
                int count = this.backends.Count;

                for (int i = 0; i < count; ++i)
                {
                    if (this.backends[i].DiskINode == inode)
                    {
                        return; // backend has already been added
                    }
                }
            }
        }

        GitObjectDatabaseLooseBackendFlags looseFlags = default;
        if (this.doFsync)
        {
            looseFlags |= GitObjectDatabaseLooseBackendFlags.FSync;
        }

        var looseBackend = LooseBackend(
            objectsDir,
            new GitObjectDatabaseLooseBackendOptions { Flags = looseFlags, ObjectIdType = this.Options_OID_Type });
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

    public void AddBackend(IGitObjectDatabaseBackend backend, int priority)
    {
        this.AddBackendInternal(backend, priority, false, 0);
    }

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

        lock (this.Lock)
        {
            this.backends.Add(bi);
            this.backends.Sort();

            backend.Database = this;
        }
    }

    public bool TryRead(in GitObjectID id, IBufferWriter<byte> destination, out GitObjectType type)
    {
        if (id.IsZero)
        {
            type = default;
            return false;
        }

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

    public GitOdbObject? Read(in GitObjectID id)
    {
        if (id.IsZero)
        {
            return null;
        }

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
        GitRawObject rawObject = default;

        bool found = !onlyRefreshed && ReadHardcoded(ref rawObject, in id);

        using var buffer = new ArrayPoolBufferWriter<byte>();

        if (!found)
        {
            lock (this.Lock)
            {
                for (int i = 0; i < this.backends.Count; ++i)
                {
                    var backend = this.backends[i].Backend;

                    if (backend.TryRead(in id, buffer, out var objectType))
                    {
                        rawObject.Type = objectType;
                        found = true;
                        break;
                    }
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
            var hashedId = Hash(buffer.WrittenSpan, rawObject.Type, this.Options_OID_Type);

            if (!GitObjectID.Equals(in id, in hashedId))
            {
                throw ExceptionForIdMismatch(in id, in hashedId);
            }
        }

        rawObject.Data = [..buffer.WrittenSpan];

        obj = new GitOdbObject(in id, in rawObject);
        return true;
    }

    private bool TryReadOne(in GitObjectID id, IBufferWriter<byte> destination, out GitObjectType type, bool onlyRefreshed)
    {
        type = default;

        GitRawObject rawObject = default;

        bool found = !onlyRefreshed && ReadHardcoded(ref rawObject, in id);

        if (!found)
        {
            if (StrictHashVerification)
            {
                using var buffer = new ArrayPoolBufferWriter<byte>();

                lock (this.Lock)
                {
                    for (int i = 0; i < this.backends.Count; ++i)
                    {
                        var backend = this.backends[i].Backend;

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
            }
            else
            {
                lock (this.Lock)
                {
                    for (int i = 0; i < this.backends.Count; ++i)
                    {
                        var backend = this.backends[i].Backend;

                        if (backend.TryRead(in id, destination, out type))
                        {
                            found = true;
                            break;
                        }
                    }
                }

                if (!found)
                {
                    type = default;
                    return false;
                }
            }
        }

        return true;
    }

    public GitOdbPrefixResult ReadPrefix(in GitObjectID id, ushort prefixLength, out GitOdbObject? odbObject)
    {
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
        lock (this.Lock)
        {
            using var buffer = new ArrayPoolBufferWriter<byte>();

            GitObjectID foundFullId = default;
            GitObjectType foundType = default;
            ImmutableArray<byte> foundData = default;

            foreach (ref readonly var backendInternal in CollectionsMarshal.AsSpan(this.backends))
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
    }

    public bool TryReadHeader(in GitObjectID id, out long length, out GitObjectType type)
    {
        if (id.IsZero)
        {
            length = 0;
            type = default;
            return false;
        }

        if (this.ReadHeaderOne(in id, false, out length, out type))
        {
            return true;
        }

        this.Refresh();

        return this.ReadHeaderOne(in id, true, out length, out type);
    }

    public bool Exists(in GitObjectID id)
    {
        return this.Exists(in id, default);
    }

    public bool Exists(in GitObjectID id, GitObjectDatabaseLookupFlags flags)
    {
        if (id.IsZero)
        {
            return false;
        }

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

    public GitOdbPrefixResult ExistsPrefix(in GitObjectID id, ushort prefixLength)
    {
        return this.ExistsPrefix(in id, prefixLength, out _);
    }

    public GitOdbPrefixResult ExistsPrefix(in GitObjectID id, ushort prefixLength, out GitObjectID foundId)
    {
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

        lock (this.Lock)
        {
            foreach (ref readonly var backend in CollectionsMarshal.AsSpan(this.backends))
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
        }

        if (found)
        {
            foundId = lastFound;
            return GitOdbPrefixResult.Found;
        }

        foundId = default;
        return GitOdbPrefixResult.NotFound;
    }

    public void ExpandIDs(Span<GitObjectIDExpandStruct> ids)
    {
        int hexSize = this.Options_OID_Type.HexSize;

        for (int i = 0; i < ids.Length; ++i)
        {
            ref var query = ref ids[i];

            if (query.Type == default)
            {
                query.Type = GitObjectType.Any;
            }

            if (query.Length >= Constants.MinimumObjectIDPrefixLength && query.Length < hexSize)
            {
                if (this.ExistsPrefixOne(in query.Id, query.Length, false, out var foundId) == GitOdbPrefixResult.Found)
                {
                    query.Id = foundId;
                    query.Length = (ushort)hexSize;
                }
            }

            if (query.Length < hexSize || !this.TryGetObjectTypeFast(in query.Id, out var foundType))
            {
                query = default; // Not found, delete entry
                continue;
            }

            if (query.Type == GitObjectType.Any)
            {
                query.Type = foundType;
            }
            else if (query.Type != foundType)
            {
                query = default; // Error, delete entry
            }
        }
    }

    public void Refresh()
    {
        lock (this.Lock)
        {
            foreach (ref readonly var backend in CollectionsMarshal.AsSpan(this.backends))
            {
                if ((backend.SupportedOperations & GitOdbBackendSupportedOperations.Refresh) != 0)
                {
                    backend.Backend.Refresh();
                }
            }

            this.commitGraph?.Refresh();
        }
    }

    public IEnumerable<GitObjectID> Enumerate()
    {
        IGitObjectDatabaseBackend[] backends;
        lock (this.Lock)
        {
            backends = this.backends.Select(x => x.Backend).ToArray();
        }

        // The original implementation didn't bother ensuring uniqueness
        // between the IDs returned between different backends.
        return backends.SelectMany(backend => backend);
    }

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

        lock (this.Lock)
        {
            foreach (ref readonly var backend in CollectionsMarshal.AsSpan(this.backends))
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
        }

        // We were unable to write to any of the available backends directly,
        // try streaming the data to the backends instead.
        using var stream = this.OpenWriteStream(objectData.Length, objectType);

        stream.Write(objectData); // Write everything at once

        stream.FinalizeWriteInternal(in newObjectId);

        return newObjectId;
    }

    public GitOdbStream OpenWriteStream(long size, GitObjectType objectType)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(size);

        GitOdbStream? stream = null;
        lock (this.Lock)
        {
            foreach (ref readonly var backend in CollectionsMarshal.AsSpan(this.backends))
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

                        stream = new FakeWriteStream(backend.Backend, objectType, (int)size);
                        break;
                    }
                }
                catch
                {
                    // Any error will be interpreted as the backend not being able to write.
                }
            }
        }

        if (stream == null)
        {
            throw new GitObjectDatabaseException("No object database backends are writable! (Or they errored out)");
        }

        stream.PostInitialize(
            IncrementalHash.CreateHash(this.Options_OID_Type.GetHashAlgorithmName()),
            size,
            this.Options_OID_Type);

        return stream;
    }

    public Stream OpenReadStream(in GitObjectID id, out GitObjectType objectType)
    {
        lock (this.Lock)
        {
            foreach (ref readonly var backend in CollectionsMarshal.AsSpan(this.backends))
            {
                if ((backend.SupportedOperations & GitOdbBackendSupportedOperations.ReadStream) != 0)
                {
                    if (backend.Backend.TryReadStream(in id, out objectType, out var stream))
                    {
                        return stream;
                    }
                }
            }
        }

        throw new GitObjectDatabaseException($"The object id {id} was not found in the object database!");
    }

    public IGitObjectDatabaseWritePack WritePack(GitIndexerProgressCallback? progressCallback)
    {
        List<Exception>? exceptions = null;

        lock (this.Lock)
        {
            foreach (ref readonly var backend in CollectionsMarshal.AsSpan(this.backends))
            {
                if (backend.IsAlternate)
                {
                    continue;
                }

                if ((backend.SupportedOperations & GitOdbBackendSupportedOperations.WritePack) != 0)
                {
                    try
                    {
                        return backend.Backend.WritePack(this, progressCallback);
                    }
                    catch (Exception e)
                    {
                        exceptions ??= [];
                        exceptions.Add(e);
                    }
                }
            }
        }

        throw ExceptionForUnsupportedOperation(exceptions, nameof(this.WritePack));
    }

    public void WriteMultiPackIndex()
    {
        List<Exception>? exceptions = null;

        lock (this.Lock)
        {
            foreach (ref readonly var backend in CollectionsMarshal.AsSpan(this.backends))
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
        }

        throw ExceptionForUnsupportedOperation(exceptions, nameof(this.WriteMultiPackIndex));
    }

    public int BackendCount => this.backends.Count;

    public IGitObjectDatabaseBackend this[int index]
    {
        get
        {
            lock (this.Lock)
            {
                return this.backends[index].Backend;
            }
        }
    }

    public void SetCommitGraph(GitCommitGraph graph)
    {
        lock (this.Lock)
        {
            this.commitGraph = graph;
        }
    }

    private bool ExistsOne(in GitObjectID id, bool onlyRefreshed)
    {
        lock (this.Lock)
        {
            foreach (ref readonly var backend in CollectionsMarshal.AsSpan(this.backends))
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
    }

    private bool FreshenOne(in GitObjectID id, bool onlyRefreshed)
    {
        lock (this.Lock)
        {
            foreach (ref readonly var backend in CollectionsMarshal.AsSpan(this.backends))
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
    }

    private bool ReadHeaderOne(in GitObjectID id, bool onlyRefreshed, out long size, out GitObjectType type)
    {
        if (!onlyRefreshed && (type = HardcodedType(in id)) != GitObjectType.Invalid)
        {
            size = 0;
            return true;
        }

        lock (this.Lock)
        {
            foreach (ref readonly var backend in CollectionsMarshal.AsSpan(this.backends))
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

    internal bool Freshen(in GitObjectID id)
    {
        if (this.FreshenOne(in id, false))
        {
            return true;
        }

        this.Refresh();

        return this.FreshenOne(in id, true);
    }

    public static GitObjectID Hash(
        ReadOnlySpan<byte> data,
        GitObjectType type,
        GitObjectIDType oidType = GitObjectIDType.SHA1)
    {
        Span<byte> buffer = stackalloc byte[32];
        int length = FormatObjectHeader(buffer, data.Length, type);

        using var hash = IncrementalHash.CreateHash(oidType.GetHashAlgorithmName());

        hash.AppendData(buffer.Slice(0, length));
        hash.AppendData(data);

        int written = hash.GetHashAndReset(buffer);

        return new GitObjectID(oidType, buffer.Slice(0, written));
    }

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

    public static IGitObjectDatabaseBackend LooseBackend(
        string objectsDir,
        in GitObjectDatabaseLooseBackendOptions options)
    {
        return new GitOdbLooseBackend(objectsDir, in options);
    }

    public static IGitObjectDatabaseBackend PackBackend(
        string objectsDir,
        in GitObjectDatabasePackBackendOptions options)
    {
        return new GitOdbPackBackend(objectsDir, in options);
    }

    public static IGitObjectDatabaseBackend OnePackBackend(
        string indexFile,
        in GitObjectDatabasePackBackendOptions options)
    {
        return GitOdbPackBackend.OpenOnePack(indexFile, in options);
    }

    private GitObjectType ObjectTypeFast(in GitObjectID id)
    {
        throw new NotImplementedException();
    }

    private static GitObjectType HardcodedType(in GitObjectID id)
    {
        return GitObjectID.Equals(in id, in Constants.EmptyTreeSHA1) ? GitObjectType.Tree : GitObjectType.Invalid;
    }

    private static bool ReadHardcoded(ref GitRawObject raw, in GitObjectID id)
    {
        var type = HardcodedType(in id);
        if (type == GitObjectType.Invalid)
        {
            return false;
        }

        raw.Type = type;
        raw.Data = [];
        return true;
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

        throw new NotImplementedException();
    }

    private static void HashHeader(IncrementalHash context, long objectSize, GitObjectType objectType)
    {
        Span<byte> buffer = stackalloc byte[32];

        int written = FormatObjectHeader(buffer, objectSize, objectType);

        context.AppendData(buffer.Slice(0, written));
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

        public int CompareTo(BackendInternal other)
        {
            return this.Priority == other.Priority
                ? this.IsAlternate.CompareTo(other.IsAlternate)
                : this.Priority.CompareTo(other.Priority);
        }
    }

    private sealed class FakeWriteStream : GitOdbStream
    {
        private GitObjectType _objectType;
        private byte[] _writtenData;
        private int _writtenCount;
        private bool _disposed;

        public FakeWriteStream(IGitObjectDatabaseBackend backend, GitObjectType objectType, int expectedSize) : base(
            backend,
            GitOdbStreamType.WriteOnly)
        {
            this._objectType = objectType;

            this._writtenData = ArrayPool<byte>.Shared.Rent(expectedSize);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            ObjectDisposedException.ThrowIf(this._disposed, this);

            this.EnsureCapacity(buffer.Length);

            int count = this._writtenCount;
            buffer.CopyTo(this._writtenData.AsSpan(count));
            this._writtenCount = checked(count + buffer.Length);

            Debug.Assert(this.HashContext != null);
            this.HashContext.AppendData(buffer);
        }

        public override void Flush()
        {
            ObjectDisposedException.ThrowIf(this._disposed, this);
        }

        internal override void FinalizeWriteInternal(in GitObjectID id)
        {
            ObjectDisposedException.ThrowIf(this._disposed, this);

            Debug.Assert(!id.IsZero);
            Debug.Assert(this.HashContext != null);
            Debug.Assert(this.OidType == id.IdType);

            Span<byte> buffer = stackalloc byte[GitObjectID.MaxByteSize];
            int written = this.HashContext!.GetCurrentHash(buffer);
            Debug.Assert(written == this.OidType.HashSize);

            ThrowIfMismatch(in id, new GitObjectID(this.OidType, buffer.Slice(0, written)));

            this.Backend.Write(in id, this._writtenData.AsSpan(0, this._writtenCount), this._objectType);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ArrayPool<byte>.Shared.Return(this._writtenData);
                this._writtenData = null!;
            }

            this._disposed = true;
        }

        private void EnsureCapacity(int inputLength)
        {
            Debug.Assert(inputLength >= 0);

            byte[] array = this._writtenData;
            int writtenCount = this._writtenCount;

            Debug.Assert(writtenCount >= 0);

            int neededCap = checked(writtenCount + inputLength);

            if (array.Length < neededCap)
            {
                byte[] newArray = ArrayPool<byte>.Shared.Rent(neededCap);

                Array.Copy(array, newArray, writtenCount);

                this._writtenData = newArray;
                ArrayPool<byte>.Shared.Return(array);
            }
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