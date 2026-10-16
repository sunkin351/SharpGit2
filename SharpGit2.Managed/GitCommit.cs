using System.Buffers;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

using JetBrains.Annotations;

using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Tree;

using ValueCollections;

namespace SharpGit2.Managed;

[PublicAPI]
public sealed class GitCommit : GitObject
{
    internal override GitObjectType ObjectType => GitObjectType.Commit;

    internal override int ObjectSize => throw new NotImplementedException();

    public ImmutableArray<GitObjectID> Parents { get; private set; }

    public string Message { get; private set; }

    public GitSignature Author { get; private set; }
    public GitSignature Committer { get; private set; }

    private GitObjectID tree;

    internal GitCommit(in GitObjectID oid, GitRepository repository) : base(in oid, repository)
    {
    }

    public ref readonly GitObjectID TreeId => ref this.tree;

    public DateTimeOffset CommitTime => this.Committer.When;

    public GitTree GetTree()
    {
        return this.Repository.Objects.LookupTree(in this.tree);
    }

    private static void TestMethod(in GitObjectID id, string encodingName)
    {
        throw new NotSupportedException(
            $"The character encoding of the commit '{id}' (encoding name: '{encodingName}') was not available through `System.Text.Encoding.GetEncoding(string name)`! Consider using Encoding.RegisterProvider() to provide the missing encoding.");
    }

    internal override void Parse(ReadOnlySpan<byte> data, GitObjectIDType oidType)
    {
        int hexSize = oidType.HexSize;

        // Tree
        ReadOnlySpan<byte> header = "tree "u8;
        if (!data.StartsWith(header)
            || header.Length + hexSize >= data.Length
            || !GitObjectID.TryParse(data.Slice(header.Length, hexSize), out this.tree, oidType)
            || data[header.Length + hexSize] != '\n')
        {
            goto error_bad_object_data;
        }

        if (!this.Repository.ObjectIsValid(in this.tree, GitObjectType.Tree))
        {
            goto error_bad_object_data;
        }

        data = data.Slice(header.Length + hexSize + 1);

        // Parents
        header = "parent "u8;

        InlineArray4<GitObjectID> idBuffer = default;

        using (var list = ValueList<GitObjectID>.FromBuffer(idBuffer))
        {
            while (data.StartsWith(header))
            {
                if (!GitObjectID.TryParse(data.Slice(header.Length, hexSize), out var parentCommit, oidType)
                    || data[header.Length + hexSize] != '\n'
                    || !this.Repository.ObjectIsValid(in parentCommit, GitObjectType.Commit))
                {
                    goto error_bad_object_data;
                }

                list.Add(parentCommit);

                data = data.Slice(header.Length + hexSize + 1);
            }

            this.Parents = [.. list.AsSpan()];
        }

        // Author
        header = "author "u8;
        bool hasAuthor = false;

        int endOfLine;
        // Some tools create multiple author fields...
        while (data.StartsWith(header))
        {
            endOfLine = data.Slice(header.Length).IndexOf((byte)'\n');

            if (endOfLine < 0 || !GitSignature.TryParse(data.Slice(header.Length, endOfLine), out var tmp))
            {
                goto error_bad_object_data;
            }

            // ignore the extras.
            if (!hasAuthor)
            {
                this.Author = tmp;
                hasAuthor = true;
            }

            data = data.Slice(header.Length + endOfLine + 1);
        }

        if (!hasAuthor)
        {
            goto error_bad_object_data;
        }

        // Committer
        header = "committer "u8;
        if (!data.StartsWith(header))
        {
            goto error_bad_object_data;
        }

        endOfLine = data.Slice(header.Length).IndexOf((byte)'\n');

        if (endOfLine < 0 || !GitSignature.TryParse(data.Slice(header.Length, endOfLine), out var committer))
        {
            goto error_bad_object_data;
        }

        this.Committer = committer;
        data = data.Slice(header.Length + endOfLine + 1);

        if (data.StartsWith(header)) // Multiple committers are not tolerated.
        {
            goto error_bad_object_data;
        }

        var messageEncoding = Encoding.UTF8;
        bool encodingFound = false;

        if (!data.StartsWith((byte)'\n'))
        {
            // Additional (optional) headers, only one of which we are interested in.
            header = "encoding "u8;
            while (data.Length > 0)
            {
                endOfLine = data.IndexOf((byte)'\n');

                if (endOfLine < 0)
                {
                    data = default;
                    break;
                }

                if (endOfLine == 0)
                {
                    data = data.Slice(1);
                    break;
                }

                if (data.StartsWith(header))
                {
                    if (encodingFound)
                        throw new GitInvalidObjectException("Multiple encoding headers in commit object? What were they thinking?");

                    string encodingName = Encoding.UTF8.GetString(data[header.Length..endOfLine]);

                    if (!string.Equals(encodingName, "utf-8", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(encodingName, "utf8", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            messageEncoding = Encoding.GetEncoding(encodingName);
                        }
                        catch (ArgumentException e)
                        {
                            throw new NotSupportedException(
                                $"The character encoding of the commit '{this.ObjectID}' (encoding name: '{encodingName}') was not available through `System.Text.Encoding.GetEncoding(string name)`! Consider using Encoding.RegisterProvider() to provide the missing encoding.",
                                e);
                        }
                    }

                    encodingFound = true;
                }

                data = data.Slice(endOfLine + 1);
            }
        }
        else
        {
            data = data.Slice(1);
        }

        this.Message = messageEncoding.GetString(data);
        return;

    error_bad_object_data:
        throw new GitInvalidObjectException("Failed to parse bad commit object!");
    }

    internal override void Parse(GitOdbObject obj, GitObjectIDType oidType)
    {
        Debug.Assert(obj.ObjectType == GitObjectType.Commit);

        this.Parse(obj.ObjectData, oidType);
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

    public GitCommit GetParent(int index)
    {
        var parents = ImmutableCollectionsMarshal.AsArray(this.Parents);
        if (parents != null && (uint)index < (uint)parents.Length)
        {
            return (GitCommit)this.Repository.ObjectLookup(in parents[index], GitObjectType.Commit);
        }

        throw new IndexOutOfRangeException("Invalid parent index!");
    }

    public GitCommit NthGenerationAncestor(int n)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(n);

        if (n == 0)
            return this;

        var current = this; // No need to duplicate, objects should not be modifiable.

        while (n > 0)
        {
            current = current.GetParent(0);

            n -= 1;
        }

        return current;
    }
}