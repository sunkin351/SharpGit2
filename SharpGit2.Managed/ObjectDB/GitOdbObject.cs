using JetBrains.Annotations;

namespace SharpGit2.Managed.ObjectDB;

[PublicAPI]
public sealed class GitOdbObject
{
    internal readonly GitObjectID Oid;
    internal readonly GitRawObject RawObject;
    
    internal GitOdbObject(in GitObjectID id, in GitRawObject rawObject)
    {
        Oid = id;
        RawObject = rawObject;
    }

    internal GitOdbObject(in GitObjectID id, GitObjectType type, byte[] data)
    {
        Oid = id;
        RawObject.Type = type;
        RawObject.Data = data;
    }

    public ref readonly GitObjectID ObjectID => ref this.Oid;

    public ReadOnlySpan<byte> ObjectData => RawObject.Data;

    public GitObjectType ObjectType => RawObject.Type;
}
