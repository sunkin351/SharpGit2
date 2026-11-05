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
        return this.Repository.Objects.Lookup(in this.target, this.TargetType);
    }

    protected override bool TryPeelInternal([NotNullWhen(true)] out GitObject? peeledObject)
    {
        peeledObject = this.GetTarget();
        return true;
    }

    internal override void Parse(ReadOnlySpan<byte> data, GitObjectIDType oidType)
    {
        if (!TryParse(data, oidType, this, out string? error))
        {
            throw new GitInvalidObjectException(error);
        }
    }

    /// <summary>
    /// Checks that <paramref name="data"/> is a well-formed tag, without creating any objects.
    /// </summary>
    internal static bool IsValid(ReadOnlySpan<byte> data, GitObjectIDType oidType)
    {
        return TryParse(data, oidType, null, out _);
    }

    /// <summary>
    /// The tag grammar, shared by parsing and validation so the two cannot disagree.
    /// </summary>
    /// <param name="target">
    /// The tag to fill in, or <see langword="null"/> to only check the syntax. Nothing is allocated in that case.
    /// </param>
    private static bool TryParse(
        ReadOnlySpan<byte> data,
        GitObjectIDType oidType,
        GitTag? target,
        [NotNullWhen(false)] out string? error)
    {
        if (!TryParseOidHeader(ref data, "object "u8, oidType, out var targetId))
        {
            error = "Git Tag invalid object field!";
            return false;
        }

        var header = "type "u8;

        if (!data.StartsWith(header))
        {
            error = "Git Tag 'type' header is either missing or isn't where it's expected to be.";
            return false;
        }

        int endOfHeader = data.IndexOf((byte)'\n');

        if (endOfHeader < 0)
        {
            error = "Git Tag 'type' header is not terminated.";
            return false;
        }

        var targetType = data[header.Length..endOfHeader] switch
        {
            var type when type.SequenceEqual("commit"u8) => GitObjectType.Commit,
            var type when type.SequenceEqual("tree"u8) => GitObjectType.Tree,
            var type when type.SequenceEqual("blob"u8) => GitObjectType.Blob,
            var type when type.SequenceEqual("tag"u8) => GitObjectType.Tag,
            _ => GitObjectType.Invalid
        };

        if (targetType == GitObjectType.Invalid)
        {
            error = "Git Tag type is invalid.";
            return false;
        }

        data = data.Slice(endOfHeader + 1);

        header = "tag "u8;
        if (!data.StartsWith(header) || (endOfHeader = data.IndexOf((byte)'\n')) < 0)
        {
            error = "Git Tag 'tag' header is missing or not terminated.";
            return false;
        }

        var name = data[header.Length..endOfHeader];

        data = data.Slice(endOfHeader + 1);

        GitSignature? tagger = null;

        header = "tagger "u8;
        if (data.StartsWith(header))
        {
            if ((endOfHeader = data.IndexOf((byte)'\n')) < 0)
            {
                error = "Git Tag 'tagger' header is not terminated.";
                return false;
            }

            var signature = data[header.Length..endOfHeader];

            if (target != null)
            {
                if (!GitSignature.TryParseStored(signature, out var parsed))
                {
                    error = "Git Tag 'tagger' header is malformed.";
                    return false;
                }

                tagger = parsed;
            }
            else if (!GitSignature.CanParseStored(signature))
            {
                error = "Git Tag 'tagger' header is malformed.";
                return false;
            }

            data = data.Slice(endOfHeader + 1);
        }

        bool hasMessage = !data.IsEmpty;

        if (hasMessage)
        {
            if (data[0] != '\n')
            {
                int position = data.IndexOf("\n\n"u8);

                if (position < 0)
                {
                    error = "Git Tag contains no message.";
                    return false;
                }

                data = data.Slice(position + 2);
            }
            else
            {
                data = data.Slice(1);
            }
        }

        if (target != null)
        {
            target.target = targetId;
            target.TargetType = targetType;
            target.Name = Encoding.UTF8.GetString(name);
            target.Tagger = tagger;
            target.Message = hasMessage ? Encoding.UTF8.GetString(data) : null;
        }

        error = null;
        return true;
    }

    internal override void Parse(GitOdbObject obj, GitObjectIDType oidType)
    {
        Debug.Assert(obj.ObjectType == GitObjectType.Tag);

        this.Parse(obj.ObjectData, oidType);
    }

    /// <summary>
    /// Determines whether a name can be used for a new tag. As in git, a tag name may not start with a dash (it would
    /// look like a command-line option) and may not be <c>HEAD</c>, on top of being a valid reference name under
    /// <c>refs/tags/</c>.
    /// </summary>
    public static bool IsValidTagName(string? tagName)
    {
        if (!string.IsNullOrEmpty(tagName) && !tagName.StartsWith('-') && tagName != "HEAD")
        {
            return GitReference.IsReferenceNameValid(Constants.RefsTagsDir + tagName);
        }

        return false;
    }
}