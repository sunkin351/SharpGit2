using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text;

using BitFaster.Caching.Lru;

using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed;

public partial class GitRepository
{
    private ConcurrentLru<GitObjectID, GitObject>? objectCache;

    private ConcurrentLru<GitObjectID, GitObject> GetObjectCache()
    {
        return LazyInitializer.EnsureInitialized(
            ref this.objectCache,
            () => new ConcurrentLru<GitObjectID, GitObject>(512));
    }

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

        if (cache.TryGet(id, out obj))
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

        obj = cache.GetOrAdd(id, static (id, args) =>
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
        }, (this, odb, length, actualType));

        return true;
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

    internal GitObjectID CreateCommitInternal(
        string? updateRef,
        GitSignature author,
        GitSignature committer,
        string message,
        Encoding? messageEncoding,
        in GitObjectID tree,
        ReadOnlySpan<GitObjectID> parents,
        bool validate)
    {
        messageEncoding ??= Encoding.UTF8;

        if (messageEncoding.GetByteCount(['\0']) != 1)
        {
            throw new ArgumentException("The chosen message encoding is not applicable to git commit messages!");
        }

        GitReference? reference = null;

        if (updateRef != null)
        {
            reference = this.ReferenceLookupResolved(updateRef, 10);

            Debug.Assert(reference == null || reference.ReferenceType == GitReferenceType.Direct);
        }

        this.ValidateTreeAndParents(in tree, parents, reference, validate);

        using var buffer = new ArrayPoolBufferWriter<byte>();

        GitCommit.WriteCommitData(buffer, author, committer, message, messageEncoding, in tree, parents);

        var odb = this.ObjectDatabase;

        odb.Freshen(in tree);

        var commitId = odb.Write(buffer.WrittenSpan, GitObjectType.Commit);

        if (updateRef != null)
        {
            this.ReferenceUpdateForCommit(reference, updateRef, in commitId, "commit");
        }

        return commitId;
    }

    private void ValidateTreeAndParents(in GitObjectID tree, ReadOnlySpan<GitObjectID> parents, GitReference? currentTip, bool validate)
    {
        if (validate)
        {
            if (!this.IsValidObjectId(in tree, GitObjectType.Tree))
            {
                throw new ArgumentException("Tree object id is not valid!");
            }

            for (int i = 0; i < parents.Length; ++i)
            {
                if (!this.IsValidObjectId(in parents[i], GitObjectType.Commit))
                {
                    throw new ArgumentException("Parent object id is not valid!");
                }
            }
        }

        if (currentTip != null && (parents.Length == 0 || !GitObjectID.Equals(in currentTip.DirectTarget, in parents[0])))
        {
            throw new ArgumentException($"Current tip of branch '{currentTip.ReferenceName}' does not match the first parent in the commit parent list.");
        }
    }
}