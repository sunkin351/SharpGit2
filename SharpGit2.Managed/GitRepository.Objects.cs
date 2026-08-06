using System.Diagnostics;
using System.Text;

using BitFaster.Caching.Lru;

using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed;

public partial class GitRepository
{
    internal static bool StrictObjectInputValidation = true;

    private ConcurrentLru<GitObjectID, GitObject>? objectCache;

    internal GitObject ObjectLookup(in GitObjectID id, GitObjectType type)
    {
        var cache = LazyInitializer.EnsureInitialized(
            ref this.objectCache,
            () => new ConcurrentLru<GitObjectID, GitObject>(512));
            
        return cache.GetOrAdd(id, static (id, args) =>
        {
            var (repository, type) = args;
            var odb = repository.ObjectDatabase;

            if (odb.TryReadHeader(in id, out long length, out var actualType))
            {
                if (type != GitObjectType.Any && type != actualType)
                    GitObject.ThrowObjectTypeMismatch();

                GitObject obj = actualType switch
                {
                    GitObjectType.Commit => new GitCommit(in id, repository),
                    GitObjectType.Tree => new GitTree(in id, repository),
                    GitObjectType.Blob => new GitBlob(in id, repository),
                    GitObjectType.Tag => new GitTag(in id, repository),
                    _ => throw new GitInternalException("Object database returned an invalid object type (should not be possible)")
                };

                if (obj is GitBlob blob && length > 1024 * 64)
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

                    obj.Parse(buffer.WrittenSpan, repository.ObjectIdType);
                }

                return obj;
            }

            throw new GitObjectDatabaseException("Object database does not contain the given object ID!");
        }, (this, type));
    }

    internal GitObject ObjectLookupPrefix(in GitObjectID id, ushort prefixLength, GitObjectType type)
    {
        if (prefixLength < Constants.MinimumObjectIDPrefixLength)
        {
            throw new Git2Exception("Ambiguous Lookup - OID Prefix is too short!");
        }

        int hexSize = this.ObjectIdType.HexSize;
        ArgumentOutOfRangeException.ThrowIfGreaterThan(prefixLength, hexSize);

        if (prefixLength == hexSize)
        {
            return this.ObjectLookup(in id, type);
        }

        var shortId = GitObjectID.CopyPrefix(in id, prefixLength);

        var result = this.ObjectDatabase.ReadPrefix(in shortId, prefixLength, out var odbObject);

        if (result == GitOdbPrefixResult.NotFound)
        {
            throw new GitObjectDatabaseException("Object database does not contain the given object ID!");
        }

        if (result == GitOdbPrefixResult.Ambiguous)
        {
            throw new GitObjectDatabaseException("Object ID Prefix is ambiguous!");
        }

        Debug.Assert(odbObject != null);
        var cache = LazyInitializer.EnsureInitialized(
            ref this.objectCache,
            () => new ConcurrentLru<GitObjectID, GitObject>(512));

        return cache.GetOrAdd(
            odbObject.Oid,
            (_, args) => GitObject.FromODBObject(args.Item1, args.odbObject, args.type),
            (this, odbObject, type));
    }

    internal bool ObjectIsValid(in GitObjectID id, GitObjectType expectedType)
    {
        if (!StrictObjectInputValidation)
        {
            return true;
        }

        try
        {
            if (!this.ObjectDatabase.TryReadHeader(in id, out _, out var type))
            {
                return false;
            }

            if (expectedType != GitObjectType.Any && type != expectedType)
            {
                return false;
            }
        }
        catch (GitObjectDatabaseException)
        {
            return false;
        }

        return true;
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