using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using JetBrains.Annotations;
using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed;

[PublicAPI]
public sealed class GitCommit : GitObject
{
    internal override GitObjectType ObjectType => GitObjectType.Commit;

    internal override int ObjectSize => throw new NotImplementedException();
    
    public ImmutableArray<GitObjectID> Parents { get; private set; }
    
    public string Summary { get; private set; }
    
    public GitSignature Committer { get; private set; }

    internal GitCommit(in GitObjectID oid, GitRepository repository) : base(in oid, repository)
    {
    }

    public GitTree GetTree()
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
        peeledObject = this.GetTree();
        return true;
    }
}
