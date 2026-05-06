using System.Security.Cryptography;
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

    public ref readonly GitObjectID ObjectID { get => ref Oid; }

    GitObjectType ICacheableObject.ObjectType => this.ObjectType;

    internal abstract GitObjectType ObjectType { get; }

    internal abstract int ObjectSize { get; }

    internal GitObject(in GitObjectID oid, GitRepository repository)
    {
        Oid = oid;
        Repository = repository;
    }

    public override bool Equals(object? obj)
    {
        return obj is GitObject @object &&
               this.Equals(@object);
    }

    public override int GetHashCode()
    {
        return Oid.GetHashCode();
    }

    public bool Equals(GitObject? other)
    {
        return this.GetType() == other?.GetType()
            && GitObjectID.Equals(in this.Oid, in other.Oid);
    }

    public GitObject Peel(GitObjectType targetType = GitObjectType.Any)
    {
        throw new NotImplementedException();
    }
    
    internal abstract void Parse(ReadOnlySpan<byte> data, GitObjectIDType oidType);
    
    internal abstract void Parse(GitOdbObject obj, GitObjectIDType oidType);

    internal static GitObject FromRaw(ReadOnlySpan<byte> data, GitObjectType objectType, GitObjectIDType oidType, GitRepository repository)
    {
        if (objectType is not GitObjectType.Commit
            and not GitObjectType.Tree
            and not GitObjectType.Blob
            and not GitObjectType.Tag)
        {
            throw new ArgumentOutOfRangeException(nameof(objectType));
        }
        
        ArgumentNullException.ThrowIfNull(repository);

        GitObjectID objectId = GitObjectDatabase.Hash(data, objectType, oidType);
        
        GitObject obj = objectType switch
        {
            GitObjectType.Commit => new GitCommit(in objectId, repository),
            GitObjectType.Tree => new GitTree(in objectId, repository),
            GitObjectType.Blob => new GitBlob(in objectId, repository),
            GitObjectType.Tag => new GitTag(in objectId, repository),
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
}
