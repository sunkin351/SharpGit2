using System.Buffers;
using System.Diagnostics;
using System.Text;

using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed;

public sealed partial class GitRepository
{
    private GitObjectID WriteTagAnnotation(string tagName, GitObject target, GitSignature tagger, string? message)
    {
        tagger.ThrowIfNotWritable(nameof(tagger));

        using var buffer = new ArrayPoolBufferWriter<byte>();

        var header = "object "u8;

        var span = buffer.GetSpan(header.Length + GitObjectID.MaxHexSize + 1);

        header.CopyTo(span);

        bool success = target.ObjectID.TryFormat(span[header.Length..], out var written);
        Debug.Assert(success);

        span[header.Length + written] = (byte)'\n';
        buffer.Advance(header.Length + written + 1);

        header = "type "u8;

        span = buffer.GetSpan(header.Length + 7);

        header.CopyTo(span);

        var type = target switch
        {
            GitCommit => "commit\n"u8,
            GitTree => "tree\n"u8,
            GitBlob => "blob\n"u8,
            GitTag => "tag\n"u8,
            _ => throw new GitInternalException("Unknown kind of object (should not be possible)")
        };

        type.CopyTo(span[header.Length..]);
        buffer.Advance(header.Length + type.Length);

        buffer.Write("tag "u8);
        Encoding.UTF8.GetBytes(tagName, buffer);
        buffer.Write("\n"u8);

        tagger.WriteToBuffer("tagger "u8, buffer);

        buffer.Write([(byte)'\n']);

        if (message != null)
        {
            Encoding.UTF8.GetBytes(message, buffer);
        }

        return this.ObjectDatabase.Write(buffer.WrittenSpan, GitObjectType.Tag);
    }

    internal GitReference TagCreate(
        string tagName,
        GitObject target,
        GitSignature tagger,
        string? message,
        bool allowReferenceOverwrite,
        bool createTagAnnotation)
    {
        this.ValidateTagAndTarget(tagName, target);

        string refName = Constants.RefsTagsDir + tagName;
        GitObjectID id;

        if (createTagAnnotation)
        {
            if (!allowReferenceOverwrite && this.ReferenceExists(refName))
            {
                throw new GitExistsException("Tag reference already exists!");
            }

            id = this.WriteTagAnnotation(tagName, target, tagger, message);
        }
        else
        {
            id = target.ObjectID;
        }

        return this.ReferenceCreate(refName, in id, allowReferenceOverwrite, null);
    }

    private void ValidateTagAndTarget(string tagName, GitObject target)
    {
        ArgumentNullException.ThrowIfNull(tagName);
        ArgumentNullException.ThrowIfNull(target);

        if (!GitTag.IsValidTagName(tagName))
        {
            throw new ArgumentException($"The tag name '{tagName}' is not valid!");
        }

        if (target.Repository != this)
        {
            throw new ArgumentException("The target given does not belong to this repository!");
        }
    }

    internal GitReference TagCreateFromBuffer(ReadOnlySpan<byte> buffer, bool allowReferenceOverwrite)
    {
        var odb = this.ObjectDatabase;

        var tag = new GitTag(default, this);

        tag.Parse(buffer, this.ObjectIdType);

        if (!odb.TryReadHeader(in tag.TargetId, out _, out var actualType))
        {
            throw new GitInvalidObjectException("Tag target was not found!");
        }

        if (tag.TargetType != actualType)
        {
            throw new GitInvalidObjectException("Tag target was not of the expected type!");
        }

        string refName = Constants.RefsTagsDir + tag.Name;
        if (!allowReferenceOverwrite && this.ReferenceExists(refName))
        {
            throw new GitExistsException("Tag reference already exists!");
        }

        var id = odb.Write(buffer, GitObjectType.Tag);

        return this.ReferenceCreate(refName, in id, allowReferenceOverwrite, null);
    }

    internal void TagDelete(string tagName)
    {
        this.ReferenceLookup(Constants.RefsTagsDir + tagName)?.Delete();
    }

    internal IEnumerable<string> EnumerateTags()
    {
        return this.ReferencesEnumerateNames(Constants.RefsTagsDir + "*");
    }
}