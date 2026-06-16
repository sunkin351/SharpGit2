using System.Diagnostics.CodeAnalysis;

using JetBrains.Annotations;

using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed;

[PublicAPI]
public sealed class GitBlob : GitObject
{
    internal override GitObjectType ObjectType => GitObjectType.Blob;

    internal override int ObjectSize => throw new NotImplementedException();

    internal GitBlob(in GitObjectID oid, GitRepository repository) : base(in oid, repository)
    {
    }

    public long RawSize { get; }

    public bool TryGetSpan(out ReadOnlySpan<byte> span)
    {
        throw new NotImplementedException();
    }

    public Stream GetContentStream()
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

    protected override bool TryPeelInternal([NotNullWhen(true)] out GitObject? peeledObject)
    {
        peeledObject = null;
        return false;
    }
}