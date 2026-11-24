using System.Collections.Immutable;

using JetBrains.Annotations;

namespace SharpGit2.Managed.ObjectDB;

/// <summary>An object read from the object database: its id, type and raw content.</summary>
[PublicAPI]
public sealed class GitOdbObject
{
    internal readonly GitObjectID Oid;
    private readonly GitObjectType type;
    private readonly ImmutableArray<byte> data;

    internal GitOdbObject(in GitObjectID id, GitObjectType type, ImmutableArray<byte> data)
    {
        this.Oid = id;
        this.type = type;
        this.data = data;
    }

    /// <summary>The id of the object.</summary>
    public ref readonly GitObjectID ObjectID => ref this.Oid;

    /// <summary>The content of the object, without the object header.</summary>
    public ReadOnlySpan<byte> ObjectData => this.data.AsSpan();

    /// <summary>The type of the object.</summary>
    public GitObjectType ObjectType => this.type;
}