using System.Buffers;
using System.Collections;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text;

using CommunityToolkit.HighPerformance.Buffers;

using JetBrains.Annotations;

using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed;

public sealed partial class GitRepository
{
    /// <summary>Creates, lists and deletes the tags of the repository.</summary>
    public TagCollection Tags => new(this);

    /// <summary>
    /// The tags of the repository. Enumerating it yields the tag names without <c>refs/tags/</c>.
    /// </summary>
    [PublicAPI]
    public readonly struct TagCollection(GitRepository parentRepository) : IEnumerable<string>
    {
        /// <summary>
        /// Writes an annotated tag object for <paramref name="target"/> and points <c>refs/tags/&lt;tagName&gt;</c>
        /// at it.
        /// </summary>
        /// <returns>The new reference; its <see cref="GitReference.DirectTarget"/> is the tag object's id.</returns>
        /// <exception cref="GitTagExistsException">
        /// The tag reference exists and <paramref name="allowReferenceOverwrite"/> is <see langword="false"/>.
        /// </exception>
        public GitReference Create(
            string tagName,
            GitObject target,
            GitSignature tagger,
            string message,
            bool allowReferenceOverwrite)
        {
            return parentRepository.TagCreate(tagName, target, tagger, message, allowReferenceOverwrite);
        }

        /// <summary>
        /// Writes an annotated tag object without creating a reference to it.
        /// </summary>
        /// <returns>The id of the tag object.</returns>
        public GitObjectID CreateAnnotation(string tagName, GitObject target, GitSignature tagger, string message)
        {
            return parentRepository.TagAnnotationCreate(tagName, target, tagger, message);
        }

        /// <summary>
        /// Points <c>refs/tags/&lt;tagName&gt;</c> directly at <paramref name="target"/>, without a tag object.
        /// </summary>
        /// <exception cref="GitTagExistsException">
        /// The tag reference exists and <paramref name="allowReferenceOverwrite"/> is <see langword="false"/>.
        /// </exception>
        public GitReference CreateLightweight(string tagName, GitObject target, bool allowReferenceOverwrite)
        {
            return parentRepository.TagCreateLightweight(tagName, target, allowReferenceOverwrite);
        }

        /// <summary>
        /// Writes the raw tag object <paramref name="buffer"/> after validating it (and that its target exists with
        /// the declared type), and points <c>refs/tags/&lt;name&gt;</c> at it.
        /// </summary>
        /// <exception cref="GitTagExistsException">
        /// The tag reference exists and <paramref name="allowReferenceOverwrite"/> is <see langword="false"/>.
        /// </exception>
        public GitReference CreateFromBuffer(ReadOnlySpan<byte> buffer, bool allowReferenceOverwrite)
        {
            return parentRepository.TagCreateFromBuffer(buffer, allowReferenceOverwrite);
        }

        /// <summary>
        /// Deletes the reference <c>refs/tags/&lt;tagName&gt;</c>. The tag object, if any, is left in the object
        /// database.
        /// </summary>
        /// <exception cref="GitTagNotFoundException">There is no such tag.</exception>
        public void Delete(string tagName) => parentRepository.TagDelete(tagName);

        /// <summary>
        /// The tag names (without <c>refs/tags/</c>) that match the wildmatch <paramref name="pattern"/>, where
        /// <c>*</c> also matches <c>/</c>. An empty pattern matches every tag.
        /// </summary>
        public IEnumerable<string> EnumerateNames(string pattern) => parentRepository.TagEnumerateNames(pattern);

        /// <summary>
        /// Every tag's full reference name and the id it resolves to (the tag object for an annotated tag).
        /// </summary>
        public IEnumerable<(string ReferenceName, GitObjectID Id)> Enumerate() => parentRepository.TagEnumerate();

        /// <summary>
        /// The tag names, without <c>refs/tags/</c>.
        /// </summary>
        public IEnumerator<string> GetEnumerator() => parentRepository.TagEnumerateNames("").GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
    }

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

    // An annotated tag: a tag object, pointed at by the tag reference.
    internal GitReference TagCreate(
        string tagName,
        GitObject target,
        GitSignature tagger,
        string message,
        bool allowReferenceOverwrite)
    {
        ArgumentNullException.ThrowIfNull(message);

        return this.TagCreateInternal(tagName, target, tagger, message, allowReferenceOverwrite, true);
    }

    // A lightweight tag: the reference points directly at the target.
    internal GitReference TagCreateLightweight(string tagName, GitObject target, bool allowReferenceOverwrite)
    {
        return this.TagCreateInternal(tagName, target, null, null, allowReferenceOverwrite, false);
    }

    // The tag object only, without a reference to it.
    internal GitObjectID TagAnnotationCreate(string tagName, GitObject target, GitSignature tagger, string message)
    {
        ArgumentNullException.ThrowIfNull(tagName);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(message);

        // The target must belong to this repository: a foreign one would write a tag of an object this repository lacks.
        if (target.Repository != this)
        {
            throw new ArgumentException("The target given does not belong to this repository!", nameof(target));
        }

        return this.WriteTagAnnotation(tagName, target, tagger, message);
    }

    // Writes the tag object and the reference that points at it.
    private GitReference TagCreateInternal(
        string tagName,
        GitObject target,
        GitSignature? tagger,
        string? message,
        bool allowReferenceOverwrite,
        bool createTagAnnotation)
    {
        this.ValidateTagAndTarget(tagName, target);

        string refName = Constants.RefsTagsDir + tagName;

        // Reject a tag name that clashes with an existing reference, unless overwriting was requested explicitly.
        if (!allowReferenceOverwrite && this.ReferenceExists(refName))
        {
            ThrowTagExists(tagName, null);
        }

        GitObjectID id = createTagAnnotation
            ? this.WriteTagAnnotation(tagName, target, tagger.GetValueOrDefault(), message!)
            : target.ObjectID;

        return this.CreateTagReference(refName, tagName, in id, allowReferenceOverwrite);
    }

    private GitReference CreateTagReference(string refName, string tagName, in GitObjectID id, bool allowReferenceOverwrite)
    {
        try
        {
            return this.ReferenceCreate(refName, in id, allowReferenceOverwrite, null);
        }
        catch (GitExistsException e)
        {
            ThrowTagExists(tagName, e);
            throw; // Unreachable
        }
    }

    [DoesNotReturn]
    private static void ThrowTagExists(string tagName, GitExistsException? inner)
    {
        string message = $"Tag '{tagName}' already exists!";

        throw inner == null ? new GitTagExistsException(message) : new GitTagExistsException(message, inner);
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

        // Parsed into a throwaway object, which gives the id the buffer will have.
        var tagId = GitObjectDatabase.Hash(buffer, GitObjectType.Tag, this.ObjectIdType);
        var tag = new GitTag(in tagId, this);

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
            ThrowTagExists(tag.Name, null);
        }

        var id = odb.Write(buffer, GitObjectType.Tag);

        return this.CreateTagReference(refName, tag.Name, in id, allowReferenceOverwrite);
    }

    // The tag object, if any, is left in the object database.
    internal void TagDelete(string tagName)
    {
        ArgumentNullException.ThrowIfNull(tagName);

        // As with reference lookups, an invalid name is an error, not a missing tag.
        string referenceName = GitReference.ReferenceNormalizeForRepo(this, Constants.RefsTagsDir + tagName, true);

        if (!this.References.TryLookup(referenceName, out var reference))
        {
            throw new GitTagNotFoundException($"Tag '{tagName}' not found!");
        }

        reference.Delete();
    }

    // Every reference under refs/tags/, resolved to an id.
    internal IEnumerable<(string ReferenceName, GitObjectID Id)> TagEnumerate()
    {
        foreach (string referenceName in this.ReferencesEnumerateNames(null))
        {
            if (!GitReference.ReferenceNameIsTag(referenceName))
            {
                continue;
            }

            yield return (referenceName, this.ReferenceNameToID(referenceName, true));
        }
    }

    // The tag names matching the pattern.
    internal IEnumerable<string> TagEnumerateNames(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);

        return Enumerate(this, pattern);

        static IEnumerable<string> Enumerate(GitRepository repo, string pattern)
        {
            // Each tag is resolved through the same path as TagEnumerate, so broken tags fail the same way.
            foreach (var (referenceName, _) in repo.TagEnumerate())
            {
                var tagName = referenceName.AsSpan(Constants.RefsTagsDir.Length);

                if (pattern.Length == 0 || WildMatch.Match(pattern, tagName, 0) == WildMatch.Result.Match)
                {
                    yield return tagName.ToString();
                }
            }
        }
    }
}