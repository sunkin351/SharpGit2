using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text;

using JetBrains.Annotations;

using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed;

[PublicAPI]
public sealed class GitTag : GitObject
{
    internal override GitObjectType ObjectType => GitObjectType.Tag;

    internal override int ObjectSize => throw new NotImplementedException();

    public GitObjectType TargetType { get; private set; }

    private GitObjectID target;

    public ref readonly GitObjectID TargetId => ref this.target;

    public string Name { get; private set; }
    public string? Message { get; private set; }
    public GitSignature? Tagger { get; private set; }

    internal GitTag(in GitObjectID oid, GitRepository repository) : base(in oid, repository)
    {
    }

    public GitObject GetTarget()
    {
        return this.Repository.LookupObject(in this.target, this.TargetType) ?? throw new GitInternalException("Git Tag target not found in repository!");
    }

    protected override bool TryPeelInternal([NotNullWhen(true)] out GitObject? peeledObject)
    {
        peeledObject = this.Repository.LookupObject(in this.TargetId)!;
        return true;
    }

    internal override void Parse(ReadOnlySpan<byte> data, GitObjectIDType oidType)
    {
        int hexSize = oidType.HexSize;

        var header = "object "u8;
        if (!data.StartsWith(header)
            || (uint)header.Length + (uint)hexSize >= (uint)data.Length
            || !GitObjectID.TryParse(data.Slice(header.Length, hexSize), out this.target, oidType)
            || data[header.Length + hexSize] != '\n')
        {
            throw new GitInvalidObjectException("Git Tag invalid object field!");
        }

        data = data.Slice(header.Length + hexSize + 1);

        header = "type "u8;

        if (!data.StartsWith(header))
        {
            throw new GitInvalidObjectException("Git Tag 'type' header is either missing or isn't where it's expected to be.");
        }

        int endOfHeader = data.IndexOf((byte)'\n');

        if (endOfHeader < 0)
        {
            throw new GitInvalidObjectException();
        }

        var type = data[header.Length..endOfHeader];

        switch (type.Length)
        {
            case 6:
                if (type.SequenceEqual("commit"u8))
                {
                    this.TargetType = GitObjectType.Commit;
                    break;
                }

                goto default;
            case 4:
                if (type.SequenceEqual("tree"u8))
                {
                    this.TargetType = GitObjectType.Tree;
                    break;
                }

                if (type.SequenceEqual("blob"u8))
                {
                    this.TargetType = GitObjectType.Blob;
                    break;
                }

                goto default;
            case 3:
                if (type.SequenceEqual("tag"u8))
                {
                    this.TargetType = GitObjectType.Tag;
                    break;
                }

                goto default;

            default:
                throw new GitInvalidObjectException("Git Tag type is invalid.");
        }

        data = data.Slice(endOfHeader + 1);

        header = "tag "u8;
        if (!data.StartsWith(header) || (endOfHeader = data.IndexOf((byte)'\n')) < 0)
        {
            throw new GitInvalidObjectException();
        }

        this.Name = Encoding.UTF8.GetString(data[header.Length..endOfHeader]);

        data = data.Slice(endOfHeader + 1);

        header = "tagger "u8;
        if (data.StartsWith(header))
        {
            if ((endOfHeader = data.IndexOf((byte)'\n')) < 0)
                throw new GitInvalidObjectException();

            if (!GitSignature.TryParse(data[header.Length..endOfHeader], out var sig))
            {
                throw new GitInvalidObjectException();
            }

            this.Tagger = sig;
            data = data.Slice(endOfHeader + 1);
        }

        if (!data.IsEmpty)
        {
            if (data[0] != '\n')
            {
                int position = data.IndexOf("\n\n"u8);

                if (position < 0)
                    throw new GitInvalidObjectException();

                data = data.Slice(position + 2);
            }
            else
            {
                data = data.Slice(1);
            }

            this.Message = Encoding.UTF8.GetString(data);
        }
    }

    internal override void Parse(GitOdbObject obj, GitObjectIDType oidType)
    {
        Debug.Assert(obj.ObjectType == GitObjectType.Tag);

        this.Parse(obj.ObjectData, oidType);
    }

    public static bool IsValidTagName(string? tagName)
    {
        if (!string.IsNullOrEmpty(tagName) && !tagName.StartsWith('-'))
        {
            return GitReference.IsReferenceNameValid(Constants.RefsTagsDir + tagName);
        }

        return false;
    }
}