using System.Buffers;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text;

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

    internal static void WriteCommitData(
        IBufferWriter<byte> destination,
        GitSignature author,
        GitSignature committer,
        string? message,
        Encoding messageEncoding,
        in GitObjectID tree,
        ReadOnlySpan<GitObjectID> parents)
    {
        ArgumentNullException.ThrowIfNull(destination);

        WriteOidHeader(destination, "tree "u8, in tree);

        for (int i = 0; i < parents.Length; ++i)
        {
            WriteOidHeader(destination, "parent "u8, in parents[i]);
        }

        author.WriteToBuffer("author "u8, destination);
        committer.WriteToBuffer("committer "u8, destination);

        if (message != null && !string.Equals(messageEncoding.WebName, "utf-8", StringComparison.OrdinalIgnoreCase))
        {
            destination.Write("encoding "u8);

            Encoding.UTF8.GetBytes(messageEncoding.WebName, destination);

            var span = destination.GetSpan(2);
            span[1] = (byte)'\n'; // Reverse order to allow the JIT to skip the second bounds check
            span[0] = (byte)'\n';
            destination.Advance(2);
        }
        else
        {
            destination.GetSpan(1)[0] = (byte)'\n';
            destination.Advance(1);
        }

        if (message != null)
        {
            messageEncoding.GetBytes(message, destination);
        }
    }
}