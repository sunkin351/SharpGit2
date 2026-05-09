using BitFaster.Caching.Lru;

namespace SharpGit2.Managed;

public partial class GitRepository
{
    internal static bool StrictObjectInputValidation = true;
    
    private ConcurrentLru<GitObjectID, GitObject>? _objectCache;
    
    internal GitObject ObjectLookup(in GitObjectID id, GitObjectType type)
    {
        var cache = LazyInitializer.EnsureInitialized(ref _objectCache, () => new(512));
            
        return cache.GetOrAdd(id, (id, args) =>
        {
            var (repository, type) = args;
                
            var obj = repository.ObjectDatabase.Read(in id);

            return obj is not null
                ? GitObject.FromODBObject(repository, obj, type)
                : throw new GitObjectDatabaseException("Object database does not contain the given object ID!");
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

        GitObjectID shortId = GitObjectID.CopyPrefix(in id, prefixLength);
        
        var odbObject = this.ObjectDatabase.Read(in shortId, prefixLength);
        
        if (odbObject is null)
            throw new GitObjectDatabaseException("Object database does not contain the given object ID!");

        var cache = LazyInitializer.EnsureInitialized(ref _objectCache, () => new(512));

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
            var (_, type) = this.ObjectDatabase.ReadHeader(in id);

            if (expectedType != GitObjectType.Any && type != expectedType)
                return false;
        }
        catch (GitObjectDatabaseException)
        {
            return false;
        }

        return true;
    }
}