using System.Diagnostics.CodeAnalysis;
using System.Text;

using JetBrains.Annotations;

namespace SharpGit2.Managed;

/// <summary>An annotated tag object: a name pointing to an object, with a tagger and a message.</summary>
[PublicAPI]
public sealed class GitTag : GitObject
{
    /// <summary>The type of the object the tag points to.</summary>
    public GitObjectType TargetType { get; private set; }

    private GitObjectID target;

    /// <summary>The id of the object the tag points to.</summary>
    public ref readonly GitObjectID TargetId => ref this.target;

    /// <summary>The name of the tag, without <c>refs/tags/</c>.</summary>
    public string Name { get; private set; }
    /// <summary>The message, or <see langword="null"/> if the tag has none.</summary>
    public string? Message { get; private set; }
    /// <summary>Who made the tag, and when; <see langword="null"/> for old tags without a tagger.</summary>
    public GitSignature? Tagger { get; private set; }

    internal GitTag(in GitObjectID oid, GitRepository repository) : base(in oid, repository)
    {
    }

    /// <summary>Looks up the object the tag points to.</summary>
    /// <returns>The object, which may be another tag.</returns>
    public GitObject GetTarget()
    {
        return this.Repository.Objects.Lookup(in this.target, this.TargetType);
    }

    /// <inheritdoc/>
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
    /// <param name="data">The content of the tag object.</param>
    /// <param name="oidType">The object ID type.</param>
    /// <param name="error">Why the data isn't a valid tag.</param>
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

    /// <summary>
    /// Determines whether a name can be used for a new tag. As in git, a tag name may not start with a dash (it would
    /// look like a command-line option) and may not be <c>HEAD</c>, on top of being a valid reference name under
    /// <c>refs/tags/</c>.
    /// </summary>
    public static bool IsValidTagName(string? tagName)
    {
        if (!string.IsNullOrEmpty(tagName) && !tagName.StartsWith('-') && tagName != "HEAD")
        {
            return GitReference.IsReferenceNameValid(Constants.RefsTagsDir, tagName);
        }

        return false;
    }
}