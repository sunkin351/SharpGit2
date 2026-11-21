using System.Diagnostics.CodeAnalysis;

using BitFaster.Caching.Lru;

using CommunityToolkit.HighPerformance.Buffers;

using JetBrains.Annotations;

using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed;

public partial class GitRepository
{

    public ObjectCollection Objects => new(this);

    [PublicAPI]
    public readonly struct ObjectCollection(GitRepository parentRepository)
    {
        public GitObject Lookup(in GitObjectID id, GitObjectType type = GitObjectType.Any)
        {
            return parentRepository.ObjectLookup(in id, type);
        }

        public GitObject LookupPrefix(in GitObjectID id, ushort prefixLength, GitObjectType type = GitObjectType.Any)
        {
            return parentRepository.ObjectLookupPrefix(in id, prefixLength, type);
        }

        public bool TryLookup(in GitObjectID id, [NotNullWhen(true)] out GitObject? resultObject, GitObjectType type = GitObjectType.Any)
        {
            return parentRepository.TryObjectLookup(in id, type, out resultObject);
        }

        public bool TryLookupPrefix(in GitObjectID id, ushort prefixLength, [NotNullWhen(true)] out GitObject? resultObject, GitObjectType type = GitObjectType.Any)
        {
            return parentRepository.TryObjectLookupPrefix(in id, prefixLength, type, out resultObject);
        }

        public GitBlob LookupBlob(in GitObjectID id)
        {
            return (GitBlob)parentRepository.ObjectLookup(in id, GitObjectType.Blob);
        }

        public GitCommit LookupCommit(in GitObjectID id)
        {
            return (GitCommit)parentRepository.ObjectLookup(in id, GitObjectType.Commit);
        }

        public GitTag LookupTag(in GitObjectID id)
        {
            return (GitTag)parentRepository.ObjectLookup(in id, GitObjectType.Tag);
        }

        public GitTree LookupTree(in GitObjectID id)
        {
            return (GitTree)parentRepository.ObjectLookup(in id, GitObjectType.Tree);
        }

        public GitBlob LookupBlobPrefix(in GitObjectID id, ushort prefixLength)
        {
            return (GitBlob)parentRepository.ObjectLookupPrefix(in id, prefixLength, GitObjectType.Blob);
        }

        public GitCommit LookupCommitPrefix(in GitObjectID id, ushort prefixLength)
        {
            return (GitCommit)parentRepository.ObjectLookupPrefix(in id, prefixLength, GitObjectType.Commit);
        }

        public GitTag LookupTagPrefix(in GitObjectID id, ushort prefixLength)
        {
            return (GitTag)parentRepository.ObjectLookupPrefix(in id, prefixLength, GitObjectType.Tag);
        }

        public GitTree LookupTreePrefix(in GitObjectID id, ushort prefixLength)
        {
            return (GitTree)parentRepository.ObjectLookupPrefix(in id, prefixLength, GitObjectType.Tree);
        }
    }

    private ConcurrentLru<GitObjectID, GitObject>? objectCache;

    /// <summary>
    /// The object cache, created with <see cref="GitOptions.RepositoryObjectCacheSize"/> objects on first use;
    /// <see langword="null"/> while that is 0 (caching disabled).
    /// </summary>
    private ConcurrentLru<GitObjectID, GitObject>? GetObjectCache()
    {
        if (this.objectCache is { } cache)
        {
            return cache;
        }

        int size = GitOptions.RepositoryObjectCacheSize;

        if (size == 0)
        {
            return null;
        }

        return Interlocked.CompareExchange(ref this.objectCache, new ConcurrentLru<GitObjectID, GitObject>(size), null)
            ?? this.objectCache;
    }

    /// <summary>The number of objects in the object cache, for tests.</summary>
    internal int ObjectCacheCount => this.objectCache?.Count ?? 0;

    internal GitObject ObjectLookup(in GitObjectID id, GitObjectType type)
    {
        if (this.TryObjectLookup(in id, type, out var obj))
        {
            return obj;
        }

        throw new GitObjectNotFoundException("Object database does not contain the given object ID!");
    }

    /// <summary>
    /// Looks up an object without throwing if it does not exist.
    /// </summary>
    /// <returns><see langword="false"/> if the object does not exist in the database.</returns>
    /// <exception cref="GitObjectDatabaseException">The object exists, but is not of the requested type.</exception>
    internal bool TryObjectLookup(in GitObjectID id, GitObjectType type, [NotNullWhen(true)] out GitObject? obj)
    {
        var cache = this.GetObjectCache();

        if (cache != null && cache.TryGet(id, out obj))
        {
            // Cached objects were not validated against this request's type.
            EnsureObjectType(obj, type);
            return true;
        }

        var odb = this.ObjectDatabase;

        if (!odb.TryReadHeader(in id, out long length, out var actualType))
        {
            obj = null;
            return false;
        }

        if (type != GitObjectType.Any && type != actualType)
        {
            GitObject.ThrowObjectTypeMismatch();
        }

        // Only objects below their type's size limit are cached, and nothing is cached when caching is off
        if (cache == null || length >= GitOptions.GetCacheObjectLimit(actualType))
        {
            obj = CreateObject(id, (this, odb, length, actualType));
            return true;
        }

        obj = cache.GetOrAdd(id, CreateObject, (this, odb, length, actualType));

        return true;

        static GitObject CreateObject(GitObjectID id, (GitRepository, GitObjectDatabase, long, GitObjectType) args)
        {
            var (repository, odb, length, actualType) = args;

            GitObject newObject = actualType switch
            {
                GitObjectType.Commit => new GitCommit(in id, repository),
                GitObjectType.Tree => new GitTree(in id, repository),
                GitObjectType.Blob => new GitBlob(in id, repository),
                GitObjectType.Tag => new GitTag(in id, repository),
                _ => throw new GitInternalException("Object database returned an invalid object type (should not be possible)")
            };

            if (newObject is GitBlob blob && length > 1024 * 64)
            {
                blob.MustStream(length);
            }
            else
            {
                using var buffer = new ArrayPoolBufferWriter<byte>((int)length);

                if (!odb.TryRead(in id, buffer, out _))
                {
                    throw new GitObjectDatabaseException("Object disappeared from the database as we went to retrieve it.");
                }

                newObject.Parse(buffer.WrittenSpan, repository.ObjectIdType);

                if (newObject is GitCommit commit)
                {
                    commit.ApplyGrafts();
                }
            }

            return newObject;
        }
    }

    private static void EnsureObjectType(GitObject obj, GitObjectType type)
    {
        if (type != GitObjectType.Any && !obj.IsObjectType(type))
        {
            GitObject.ThrowObjectTypeMismatch();
        }
    }

    internal GitObject ObjectLookupPrefix(in GitObjectID id, ushort prefixLength, GitObjectType type)
    {
        if (this.TryObjectLookupPrefix(in id, prefixLength, type, out var obj))
        {
            return obj;
        }

        throw new GitObjectNotFoundException("Object database does not contain the given object ID!");
    }

    /// <summary>
    /// Looks up an object by an abbreviated ID without throwing if no object matches.
    /// </summary>
    /// <returns><see langword="false"/> if no object matches the prefix.</returns>
    /// <exception cref="GitObjectDatabaseException">
    /// The prefix is ambiguous, or the object exists but is not of the requested type.
    /// </exception>
    internal bool TryObjectLookupPrefix(
        in GitObjectID id,
        ushort prefixLength,
        GitObjectType type,
        [NotNullWhen(true)] out GitObject? obj)
    {
        if (prefixLength < Constants.MinimumObjectIDPrefixLength)
        {
            throw new GitException("Ambiguous Lookup - OID Prefix is too short!");
        }

        int hexSize = this.ObjectIdType.HexSize;
        ArgumentOutOfRangeException.ThrowIfGreaterThan(prefixLength, hexSize);

        if (prefixLength == hexSize)
        {
            return this.TryObjectLookup(in id, type, out obj);
        }

        var shortId = GitObjectID.CopyPrefix(in id, prefixLength);

        // Resolve the prefix without reading any content, then load the object like any other lookup. That way a
        // prefix lookup hits the cache, checks the type from the header, and streams large blobs instead of
        // reading them into memory just to learn their ID.
        var result = this.ObjectDatabase.ExistsPrefix(in shortId, prefixLength, out var fullId);

        if (result == GitOdbPrefixResult.NotFound)
        {
            obj = null;
            return false;
        }

        if (result == GitOdbPrefixResult.Ambiguous)
        {
            throw new GitObjectDatabaseException("Object ID Prefix is ambiguous!");
        }

        return this.TryObjectLookup(in fullId, type, out obj);
    }
}
