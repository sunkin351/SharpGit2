using System.Diagnostics.CodeAnalysis;
using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed;

public sealed class GitTag : GitObject
{

    internal override GitObjectType ObjectType => GitObjectType.Tag;
    
    internal override int ObjectSize => throw new NotImplementedException();
    
    internal GitTag(in GitObjectID oid, GitRepository repository) : base(in oid, repository)
    {
    }

    public ref readonly GitObjectID Target => throw new NotImplementedException();

    protected override bool TryPeelInternal([NotNullWhen(true)] out GitObject? peeledObject)
    {
        throw new NotImplementedException();
    }

    internal override void Parse(ReadOnlySpan<byte> data, GitObjectIDType oidType)
    {
        throw new NotImplementedException();
    }

    internal override void Parse(GitOdbObject obj, GitObjectIDType oidType)
    {
        throw new NotImplementedException();
    }
}