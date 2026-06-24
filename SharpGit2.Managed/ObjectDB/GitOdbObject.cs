using System.Collections.Immutable;

using JetBrains.Annotations;

namespace SharpGit2.Managed.ObjectDB;

[PublicAPI]
public sealed class GitOdbObject
{
    internal readonly GitObjectID Oid;
    internal readonly GitRawObject RawObject;

    internal GitOdbObject(in GitObjectID id, in GitRawObject rawObject)
    {
        this.Oid = id;
        this.RawObject = rawObject;
    }

    internal GitOdbObject(in GitObjectID id, GitObjectType type, ImmutableArray<byte> data)
    {
        this.Oid = id;
        this.RawObject.Type = type;
        this.RawObject.Data = data;
    }

    public ref readonly GitObjectID ObjectID => ref this.Oid;

    public ReadOnlySpan<byte> ObjectData => this.RawObject.Data.AsSpan();

    public GitObjectType ObjectType => this.RawObject.Type;
}