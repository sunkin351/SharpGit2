using System.Buffers;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

using JetBrains.Annotations;

using SharpGit2.Managed.Describe;
using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed;

/// <summary>The type of a git object.</summary>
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

/// <summary>
/// An object of the repository: a <see cref="GitCommit"/>, <see cref="GitTree"/>, <see cref="GitBlob"/> or
/// <see cref="GitTag"/>.
/// </summary>
/// <remarks>
/// Objects are immutable. Two objects are equal when they have the same type and id.
/// </remarks>
[PublicAPI]
public closed class GitObject : IEquatable<GitObject>
{
    internal readonly GitObjectID Oid;

    /// <summary>The repository the object was read from.</summary>
    public GitRepository Repository { get; }

    /// <summary>The id of the object.</summary>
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

    /// <inheritdoc/>
    public override bool Equals(object? obj)
    {
        return obj is GitObject @object &&
               this.Equals(@object);
    }

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        return this.Oid.GetHashCode();
    }

    /// <summary>Checks whether two objects have the same type and id.</summary>
    /// <param name="other">The object to compare with.</param>
    /// <returns><see langword="true"/> if the objects are equal.</returns>
    public bool Equals(GitObject? other)
    {
        return this.GetType() == other?.GetType()
            && GitObjectID.Equals(in this.Oid, in other.Oid);
    }

    /// <summary>
    /// Peels the object until reaching an object of <paramref name="targetType"/>: a tag peels to its target, a commit
    /// to its tree.
    /// </summary>
    /// <param name="targetType">
    /// The type of object wanted; <see cref="GitObjectType.Any"/> peels until reaching an object of a different type.
    /// </param>
    /// <param name="peeledObject">The object reached; this object if it is already of <paramref name="targetType"/>.</param>
    /// <returns><see langword="false"/> if the object can't be peeled to <paramref name="targetType"/>.</returns>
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

    /// <summary>
    /// Peels the object until reaching an object of <paramref name="targetType"/>: a tag peels to its target, a commit
    /// to its tree.
    /// </summary>
    /// <param name="targetType">
    /// The type of object wanted; <see cref="GitObjectType.Any"/> peels until reaching an object of a different type.
    /// </param>
    /// <returns>The object reached; this object if it is already of <paramref name="targetType"/>.</returns>
    /// <exception cref="GitException">The object can't be peeled to <paramref name="targetType"/>.</exception>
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

    /// <summary>Looks up the object at a path in the tree this object peels to.</summary>
    /// <param name="path">The path, relative to the tree, with <c>/</c> separators.</param>
    /// <param name="type">The type the object must have, or <see cref="GitObjectType.Any"/>.</param>
    /// <returns>The object.</returns>
    /// <exception cref="GitTreeException">The path doesn't exist.</exception>
    /// <exception cref="GitException">The object can't be peeled to a tree, or the object at the path is not of type <paramref name="type"/>.</exception>
    public GitObject LookupByPath(string path, GitObjectType type)
    {
        var entry = ((GitTree)this.Peel(GitObjectType.Tree)).GetEntryByPath(path);

        if (type != GitObjectType.Any && entry.Type != type)
        {
            throw new GitException($"Object at path '{path}' is not of the asked-for type {type}.");
        }

        return this.Repository.ObjectLookup(in entry.Oid, GitObjectType.Any);
    }

    /// <summary>
    /// Gets the shortest abbreviation of the object's id that is unique in the repository, at least <c>core.abbrev</c>
    /// digits long (7 by default).
    /// </summary>
    /// <returns>The abbreviated id, in hex.</returns>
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

    /// <summary>Peels the object one step: a tag to its target, a commit to its tree.</summary>
    /// <param name="peeledObject">The next object.</param>
    /// <returns><see langword="false"/> if the object can't be peeled further.</returns>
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
    /// <param name="oidType">The object ID type.</param>
    /// <param name="id">The parsed id.</param>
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