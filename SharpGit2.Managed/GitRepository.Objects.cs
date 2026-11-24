using System.Diagnostics.CodeAnalysis;

using BitFaster.Caching.Lru;

using CommunityToolkit.HighPerformance.Buffers;

using JetBrains.Annotations;

using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed;

public partial class GitRepository
{

    /// <summary>Looks up the objects of the repository.</summary>
    public ObjectCollection Objects => new(this);

    /// <summary>
    /// Looks up the objects of a repository, returned by <see cref="Objects"/>.
    /// </summary>
    /// <remarks>
    /// Prefix lookups take an abbreviated id: only the first <c>prefixLength</c> hex digits of the given id are matched,
    /// and at least 4 are needed.
    /// </remarks>
    [PublicAPI]
    public readonly struct ObjectCollection(GitRepository parentRepository)
    {
        /// <summary>Looks up an object by its id.</summary>
        /// <param name="id">The id of the object.</param>
        /// <param name="type">The type the object must have, or <see cref="GitObjectType.Any"/>.</param>
        /// <returns>The object.</returns>
        /// <exception cref="GitObjectNotFoundException">The object doesn't exist.</exception>
        /// <exception cref="GitObjectDatabaseException">The object is not of type <paramref name="type"/>.</exception>
        public GitObject Lookup(in GitObjectID id, GitObjectType type = GitObjectType.Any)
        {
            return parentRepository.ObjectLookup(in id, type);
        }

        /// <summary>Looks up an object by an abbreviated id.</summary>
        /// <param name="id">The id to match; the digits after the prefix are ignored.</param>
        /// <param name="prefixLength">The number of hex digits to match.</param>
        /// <param name="type">The type the object must have, or <see cref="GitObjectType.Any"/>.</param>
        /// <returns>The object.</returns>
        /// <exception cref="GitObjectNotFoundException">No object matches.</exception>
        /// <exception cref="GitObjectDatabaseException">
        /// Several objects match, or the object is not of type <paramref name="type"/>.
        /// </exception>
        /// <exception cref="GitException"><paramref name="prefixLength"/> is less than 4.</exception>
        public GitObject LookupPrefix(in GitObjectID id, ushort prefixLength, GitObjectType type = GitObjectType.Any)
        {
            return parentRepository.ObjectLookupPrefix(in id, prefixLength, type);
        }

        /// <summary>Looks up an object by its id.</summary>
        /// <param name="id">The id of the object.</param>
        /// <param name="resultObject">The object.</param>
        /// <param name="type">The type the object must have, or <see cref="GitObjectType.Any"/>.</param>
        /// <returns><see langword="false"/> if the object doesn't exist.</returns>
        /// <exception cref="GitObjectDatabaseException">The object is not of type <paramref name="type"/>.</exception>
        public bool TryLookup(in GitObjectID id, [NotNullWhen(true)] out GitObject? resultObject, GitObjectType type = GitObjectType.Any)
        {
            return parentRepository.TryObjectLookup(in id, type, out resultObject);
        }

        /// <summary>Looks up an object by an abbreviated id.</summary>
        /// <param name="id">The id to match; the digits after the prefix are ignored.</param>
        /// <param name="prefixLength">The number of hex digits to match.</param>
        /// <param name="resultObject">The object.</param>
        /// <param name="type">The type the object must have, or <see cref="GitObjectType.Any"/>.</param>
        /// <returns><see langword="false"/> if no object matches.</returns>
        /// <exception cref="GitObjectDatabaseException">
        /// Several objects match, or the object is not of type <paramref name="type"/>.
        /// </exception>
        /// <exception cref="GitException"><paramref name="prefixLength"/> is less than 4.</exception>
        public bool TryLookupPrefix(in GitObjectID id, ushort prefixLength, [NotNullWhen(true)] out GitObject? resultObject, GitObjectType type = GitObjectType.Any)
        {
            return parentRepository.TryObjectLookupPrefix(in id, prefixLength, type, out resultObject);
        }

        /// <summary>Looks up a blob by its id.</summary>
        /// <param name="id">The id of the blob.</param>
        /// <returns>The blob.</returns>
        /// <exception cref="GitObjectNotFoundException">The object doesn't exist.</exception>
        /// <exception cref="GitObjectDatabaseException">The object is not a blob.</exception>
        public GitBlob LookupBlob(in GitObjectID id)
        {
            return (GitBlob)parentRepository.ObjectLookup(in id, GitObjectType.Blob);
        }

        /// <summary>Looks up a commit by its id.</summary>
        /// <param name="id">The id of the commit.</param>
        /// <returns>The commit.</returns>
        /// <exception cref="GitObjectNotFoundException">The object doesn't exist.</exception>
        /// <exception cref="GitObjectDatabaseException">The object is not a commit.</exception>
        public GitCommit LookupCommit(in GitObjectID id)
        {
            return (GitCommit)parentRepository.ObjectLookup(in id, GitObjectType.Commit);
        }

        /// <summary>Looks up an annotated tag by its id.</summary>
        /// <param name="id">The id of the tag.</param>
        /// <returns>The tag.</returns>
        /// <exception cref="GitObjectNotFoundException">The object doesn't exist.</exception>
        /// <exception cref="GitObjectDatabaseException">The object is not a tag.</exception>
        public GitTag LookupTag(in GitObjectID id)
        {
            return (GitTag)parentRepository.ObjectLookup(in id, GitObjectType.Tag);
        }

        /// <summary>Looks up a tree by its id.</summary>
        /// <param name="id">The id of the tree.</param>
        /// <returns>The tree.</returns>
        /// <exception cref="GitObjectNotFoundException">The object doesn't exist.</exception>
        /// <exception cref="GitObjectDatabaseException">The object is not a tree.</exception>
        public GitTree LookupTree(in GitObjectID id)
        {
            return (GitTree)parentRepository.ObjectLookup(in id, GitObjectType.Tree);
        }

        /// <summary>Looks up a blob by an abbreviated id.</summary>
        /// <param name="id">The id to match; the digits after the prefix are ignored.</param>
        /// <param name="prefixLength">The number of hex digits to match.</param>
        /// <returns>The blob.</returns>
        /// <exception cref="GitObjectNotFoundException">No object matches.</exception>
        /// <exception cref="GitObjectDatabaseException">Several objects match, or the object is not a blob.</exception>
        public GitBlob LookupBlobPrefix(in GitObjectID id, ushort prefixLength)
        {
            return (GitBlob)parentRepository.ObjectLookupPrefix(in id, prefixLength, GitObjectType.Blob);
        }

        /// <summary>Looks up a commit by an abbreviated id.</summary>
        /// <param name="id">The id to match; the digits after the prefix are ignored.</param>
        /// <param name="prefixLength">The number of hex digits to match.</param>
        /// <returns>The commit.</returns>
        /// <exception cref="GitObjectNotFoundException">No object matches.</exception>
        /// <exception cref="GitObjectDatabaseException">Several objects match, or the object is not a commit.</exception>
        public GitCommit LookupCommitPrefix(in GitObjectID id, ushort prefixLength)
        {
            return (GitCommit)parentRepository.ObjectLookupPrefix(in id, prefixLength, GitObjectType.Commit);
        }

        /// <summary>Looks up an annotated tag by an abbreviated id.</summary>
        /// <param name="id">The id to match; the digits after the prefix are ignored.</param>
        /// <param name="prefixLength">The number of hex digits to match.</param>
        /// <returns>The tag.</returns>
        /// <exception cref="GitObjectNotFoundException">No object matches.</exception>
        /// <exception cref="GitObjectDatabaseException">Several objects match, or the object is not a tag.</exception>
        public GitTag LookupTagPrefix(in GitObjectID id, ushort prefixLength)
        {
            return (GitTag)parentRepository.ObjectLookupPrefix(in id, prefixLength, GitObjectType.Tag);
        }

        /// <summary>Looks up a tree by an abbreviated id.</summary>
        /// <param name="id">The id to match; the digits after the prefix are ignored.</param>
        /// <param name="prefixLength">The number of hex digits to match.</param>
        /// <returns>The tree.</returns>
        /// <exception cref="GitObjectNotFoundException">No object matches.</exception>
        /// <exception cref="GitObjectDatabaseException">Several objects match, or the object is not a tree.</exception>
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
