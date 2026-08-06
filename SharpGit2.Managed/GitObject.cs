using System.Buffers;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

using JetBrains.Annotations;

using SharpGit2.Managed.Cache;
using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed;

[PublicAPI]
public enum GitObjectType : short
{
    /// <summary>
    /// Object can be any of the following
    /// </summary>
    Any = -2,

    /// <summary>
    /// Object is invalid
    /// </summary>
    Invalid = -1,

    /// <summary>
    /// A commit object
    /// </summary>
    Commit = 1,

    /// <summary>
    /// A tree (directory listing) object
    /// </summary>
    Tree = 2,

    /// <summary>
    /// A file revision object.
    /// </summary>
    Blob = 3,

    /// <summary>
    /// An annotated tag object
    /// </summary>
    Tag = 4,

    /// <summary>
    /// A delta, base is given by an offset
    /// </summary>
    Offset_Delta = 6,

    /// <summary>
    /// A delta, base is given by object id
    /// </summary>
    REF_Delta = 7
}

internal interface ICacheableObject
{
    ref readonly GitObjectID ObjectID { get; }

    GitObjectType ObjectType { get; }
}

[PublicAPI]
public abstract class GitObject : IEquatable<GitObject>, ICacheableObject
{
    internal readonly GitObjectID Oid;
    internal GitCacheStore Store;

    public GitRepository Repository { get; }

    public ref readonly GitObjectID ObjectID => ref this.Oid;

    GitObjectType ICacheableObject.ObjectType => this.ObjectType;

    internal abstract GitObjectType ObjectType { get; }

    internal abstract int ObjectSize { get; }

    internal GitObject(in GitObjectID oid, GitRepository repository)
    {
        Debug.Assert(oid.IdType == repository.ObjectIdType);

        this.Oid = oid;
        this.Repository = repository;
    }

    public override bool Equals(object? obj)
    {
        return obj is GitObject @object &&
               this.Equals(@object);
    }

    public override int GetHashCode()
    {
        return this.Oid.GetHashCode();
    }

    public bool Equals(GitObject? other)
    {
        return this.GetType() == other?.GetType()
            && GitObjectID.Equals(in this.Oid, in other.Oid);
    }

    public bool TryPeel(GitObjectType targetType, [NotNullWhen(true)] out GitObject? peeledObject)
    {
        if (this.ObjectType == targetType)
        {
            peeledObject = this;
            return true;
        }

        var parent = this;
        while (parent.TryPeelInternal(out var nextObject))
        {
            if (nextObject.ObjectType == targetType
                || (targetType == GitObjectType.Any && nextObject.ObjectType != parent.ObjectType))
            {
                peeledObject = nextObject;
                return true;
            }

            parent = nextObject;
        }

        peeledObject = null;
        return false;
    }

    public GitObject Peel(GitObjectType targetType = GitObjectType.Any)
    {
        if (this.TryPeel(targetType, out var peeledObject))
        {
            return peeledObject;
        }

        throw new Git2Exception(
            $"The GitObject of id '{this.Oid}' can not be successfully peeled into a {targetType}!");
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="path"></param>
    /// <param name="type"></param>
    /// <returns></returns>
    /// <exception cref="Git2Exception"></exception>
    public GitObject LookupByPath(string path, GitObjectType type)
    {
        var entry = ((GitTree)this.Peel(GitObjectType.Tree)).GetEntryByPath(path);

        if (type != GitObjectType.Any && entry.Type != type)
        {
            throw new Git2Exception($"Object at path '{path}' is not of the asked-for type {type}.");
        }

        return this.Repository.ObjectLookup(in entry.Oid, GitObjectType.Any);
    }

    public string GetShortId()
    {
        var repository = this.Repository;
        int length = repository.AbbreviationLength();

        Debug.Assert(unchecked((uint)length <= (uint)GitObjectID.MaxHexSize));

        int maxHexSize = this.Oid.IdType.HexSize;
        if (length < maxHexSize)
        {
            var database = repository.ObjectDatabase;

            for (; length < maxHexSize; ++length)
            {
#if DEBUG
                var result = database.ExistsPrefix(in this.Oid, unchecked((ushort)length), out var foundId);

                Debug.Assert(
                    result != GitOdbPrefixResult.Found || GitObjectID.Equals(in this.Oid, in foundId),
                    "Found ID Does not match ID input");
#else
                GitOdbPrefixResult result = database.ExistsPrefix(in this.Oid, unchecked((ushort)length));
#endif
                switch (result)
                {
                    case GitOdbPrefixResult.Ambiguous:
                        continue;
                    case GitOdbPrefixResult.NotFound:
                        throw new Git2Exception("Existing object was found to not be in the object database!");
                }

                break;
            }

            // Don't allocate more heap memory than necessary, initial buffer on the stack
            Span<char> buffer = stackalloc char[GitObjectID.MaxHexSize];

            bool success = this.Oid.TryFormat(buffer, out int written);
            Debug.Assert(success && written >= length);

            return buffer.Slice(0, length).ToString();
        }

        return this.Oid.ToString();
    }

    protected abstract bool TryPeelInternal([NotNullWhen(true)] out GitObject? peeledObject);

    internal abstract void Parse(ReadOnlySpan<byte> data, GitObjectIDType oidType);

    internal abstract void Parse(GitOdbObject obj, GitObjectIDType oidType);

    internal static GitObject FromRaw(
        ReadOnlySpan<byte> data,
        GitObjectType objectType,
        GitObjectIDType oidType,
        GitRepository repository)
    {
        if (objectType is not GitObjectType.Commit
            and not GitObjectType.Tree
            and not GitObjectType.Blob
            and not GitObjectType.Tag)
        {
            throw new ArgumentOutOfRangeException(nameof(objectType), objectType, "Invalid object type");
        }

        ArgumentNullException.ThrowIfNull(repository);

        var objectId = GitObjectDatabase.Hash(data, objectType, oidType);

        GitObject obj = objectType switch
        {
            GitObjectType.Commit => new GitCommit(in objectId, repository),
            GitObjectType.Tree => new GitTree(in objectId, repository),
            GitObjectType.Blob => new GitBlob(in objectId, repository),
            GitObjectType.Tag => new GitTag(in objectId, repository)
        };

        obj.Parse(data, oidType);

        return obj;
    }

    [Pure]
    internal static GitObjectType ObjectTypeFromFilemode(GitFileMode mode)
    {
        return mode switch
        {
            GitFileMode.Tree => GitObjectType.Tree,
            GitFileMode.Commit => GitObjectType.Commit,
            GitFileMode.Blob or GitFileMode.BlobExecutable or GitFileMode.Link => GitObjectType.Blob,
            _ => GitObjectType.Invalid
        };
    }

    internal static GitObject FromODBObject(GitRepository repository, GitOdbObject odbObject, GitObjectType type)
    {
        if (type != GitObjectType.Any && type != odbObject.RawObject.Type)
        {
            ThrowObjectTypeMismatch();
        }

        GitObject obj = type switch
        {
            GitObjectType.Commit => new GitCommit(in odbObject.Oid, repository),
            GitObjectType.Tree => new GitTree(in odbObject.Oid, repository),
            GitObjectType.Blob => new GitBlob(in odbObject.Oid, repository),
            GitObjectType.Tag => new GitTag(in odbObject.Oid, repository)
        };

        obj.Parse(odbObject, repository.ObjectIdType);

        return obj;
    }

    internal static bool RawContentIsValid(
        ReadOnlySpan<byte> data,
        GitObjectType objectType,
        GitObjectIDType oidType = GitObjectIDType.SHA1)
    {
        if (objectType == GitObjectType.Blob)
        {
            return true;
        }

        try
        {
            // Original implementation parsed the object and just freed it after as a form of validation.
            // TODO: Attempt to make this more efficient.
            _ = FromRaw(data, objectType, oidType, null!);
        }
        catch (GitInvalidObjectException)
        {
            return false;
        }

        return true;
    }

    internal static GitObjectID ParseOidHeader(
        ref ReadOnlySpan<byte> buffer,
        ReadOnlySpan<byte> header,
        GitObjectIDType oidType)
    {
        var bufferTmp = buffer;
        int hexSize = oidType.HexSize;

        if ((uint)(header.Length + hexSize + 1) > (uint)bufferTmp.Length
            || !bufferTmp.StartsWith(header)
            || bufferTmp[header.Length + hexSize] != (byte)'\n'
            || !GitObjectID.TryParse(bufferTmp[header.Length..], out var id, oidType))
        {
            throw new InvalidDataException();
        }

        buffer = bufferTmp.Slice(header.Length + hexSize + 1);
        return id;
    }

    internal static void WriteOidHeader(
        IBufferWriter<byte> bufferWriter,
        ReadOnlySpan<byte> header,
        in GitObjectID id)
    {
        int hexSize = id.IdType.HexSize;

        int size = checked(header.Length + hexSize + 1);
        var span = bufferWriter.GetSpan(size);

        header.CopyTo(span);

        bool success = id.TryFormat(span[header.Length..], out int written);
        Debug.Assert(success && written == hexSize);

        span[header.Length + hexSize] = (byte)'\n';

        bufferWriter.Advance(size);
    }

    internal static void ThrowObjectTypeMismatch()
    {
        throw new GitObjectDatabaseException("The requested type does not match the type in the ODB!");
    }
}