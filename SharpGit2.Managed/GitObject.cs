using System.Buffers;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

using JetBrains.Annotations;

using SharpGit2.Managed.Describe;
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
}

[PublicAPI]
public closed class GitObject : IEquatable<GitObject>
{
    internal readonly GitObjectID Oid;

    public GitRepository Repository { get; }

    public ref readonly GitObjectID ObjectID => ref this.Oid;

    /// <summary>
    /// Whether this object is of exactly the given kind. Never true for <see cref="GitObjectType.Any"/> or
    /// <see cref="GitObjectType.Invalid"/>, which describe requests and not objects.
    /// </summary>
    internal bool IsObjectType(GitObjectType type)
    {
        return type switch
        {
            GitObjectType.Commit => this is GitCommit,
            GitObjectType.Tree => this is GitTree,
            GitObjectType.Blob => this is GitBlob,
            GitObjectType.Tag => this is GitTag,
            _ => false
        };
    }

    internal GitObject(in GitObjectID oid, GitRepository repository)
    {
        Debug.Assert(!oid.IsZero && oid.IdType == repository.ObjectIdType);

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
        if (this.IsObjectType(targetType))
        {
            peeledObject = this;
            return true;
        }

        var parent = this;
        while (parent.TryPeelInternal(out var nextObject))
        {
            if (nextObject.IsObjectType(targetType)
                || (targetType == GitObjectType.Any && nextObject.GetType() != parent.GetType()))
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

        throw new GitException(
            $"The GitObject of id '{this.Oid}' can not be successfully peeled into a {targetType}!");
    }

    /// <summary>
    /// Describes this committish (a commit, or a tag pointing to one) by the closest tag or reference, like
    /// <c>git describe</c>.
    /// </summary>
    /// <exception cref="GitDescribeNotFoundException">No tag or reference can describe the commit.</exception>
    /// <exception cref="GitDescribeException">The repository has no reference that could describe anything.</exception>
    public GitDescribeResult Describe(GitDescribeOptions? options = null) => GitDescribe.DescribeCommit(this, options);

    public GitObject LookupByPath(string path, GitObjectType type)
    {
        var entry = ((GitTree)this.Peel(GitObjectType.Tree)).GetEntryByPath(path);

        if (type != GitObjectType.Any && entry.Type != type)
        {
            throw new GitException($"Object at path '{path}' is not of the asked-for type {type}.");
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
                        throw new GitException("Existing object was found to not be in the object database!");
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

    /// <summary>
    /// Determines whether <paramref name="data"/> is the well-formed contents of an object of type
    /// <paramref name="objectType"/>, using the same rules as parsing but without creating the object.
    /// </summary>
    /// <param name="data">The object's contents, without the <c>"{type} {size}\0"</c> header.</param>
    /// <param name="objectType">The type to check the contents against. Any contents are a valid blob.</param>
    /// <param name="oidType">The kind of object ID the contents refer to other objects with.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="objectType"/> is not a commit, tree, blob or tag.
    /// </exception>
    public static bool IsRawContentValid(ReadOnlySpan<byte> data, GitObjectType objectType, GitObjectIDType oidType)
    {
        return objectType switch
        {
            GitObjectType.Blob => true,
            GitObjectType.Commit => GitCommit.IsValid(data, oidType),
            GitObjectType.Tree => GitTree.IsValid(data, oidType),
            GitObjectType.Tag => GitTag.IsValid(data, oidType),
            _ => throw new ArgumentOutOfRangeException(nameof(objectType), objectType, "Invalid object type")
        };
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

    /// <summary>
    /// Parses a line of the form <c>{header}{hex object id}\n</c> from the start of <paramref name="buffer"/>,
    /// as used by the <c>tree</c>, <c>parent</c> and <c>object</c> headers of commits and tags.
    /// </summary>
    /// <param name="buffer">The remaining object data. Advanced past the line on success; unchanged on failure.</param>
    /// <param name="header">The header including its trailing space, e.g. <c>"parent "</c>.</param>
    /// <returns>
    /// <see langword="false"/> if the buffer does not start with a complete, well-formed header line. Never throws
    /// for short or truncated input.
    /// </returns>
    internal static bool TryParseOidHeader(
        ref ReadOnlySpan<byte> buffer,
        ReadOnlySpan<byte> header,
        GitObjectIDType oidType,
        out GitObjectID id)
    {
        int lineLength = header.Length + oidType.HexSize;
        ReadOnlySpan<byte> bufferTmp = buffer;

        // The line must also contain its terminating newline.
        if ((uint)lineLength >= (uint)bufferTmp.Length
            || !bufferTmp.StartsWith(header)
            || bufferTmp[lineLength] != (byte)'\n'
            || !GitObjectID.TryParse(bufferTmp.Slice(header.Length, oidType.HexSize), out id, oidType))
        {
            id = default;
            return false;
        }

        buffer = bufferTmp.Slice(lineLength + 1);
        return true;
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