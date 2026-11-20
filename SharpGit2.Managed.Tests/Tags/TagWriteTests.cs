using System.Text;

using SharpGit2.Managed.ObjectDB;

namespace SharpGit2.Managed.Tests.Tags;

/// <summary>
/// Tests for writing tags: annotated tags, lightweight tags, and a tag object written from its raw bytes.
/// </summary>
public class TagWriteTests : SharpGit2RepositoryTestBase
{
    private const string TaggerName = "Vicent Marti";
    private const string TaggerEmail = "vicent@github.com";
    private const string TaggerMessage = "This is my tag.\n\nThere are many tags, but this one is mine\n";

    private const string Tag2Id = "7b4384978d2493e851f9cca7858815fac9b10980";
    private const string TaggedCommit = "e90810b8df3e80c413d903f631643c716887138d";

    private static readonly GitSignature Tagger = new(
        TaggerName,
        TaggerEmail,
        DateTimeOffset.FromUnixTimeSeconds(123456789).ToOffset(TimeSpan.FromMinutes(60)));

    public TagWriteTests()
    {
        this.InitSandbox(nameof(TagWriteTests), null, "testrepo");
    }

    private GitRepository Repo => this.Repository!;

    private static GitObjectID Id(string hex) => GitObjectID.Parse(hex, GitObjectIDType.SHA1);

    private GitObject Target() => this.Repo.Objects.Lookup(Id(TaggedCommit), GitObjectType.Commit);

    [Fact]
    public void Basic()
    {
        // Write an annotated tag, then read it back
        var reference = this.Repo.Tags.Create("the-tag", this.Target(), Tagger, TaggerMessage, false);
        var tagId = reference.DirectTarget;

        var tag = this.Repo.Objects.LookupTag(in tagId);
        Assert.Equal(Id(TaggedCommit), tag.TargetId);

        // Check attributes were set correctly
        var tagger1 = tag.Tagger;
        Assert.NotNull(tagger1);
        Assert.Equal(TaggerName, tagger1.Value.Name);
        Assert.Equal(TaggerEmail, tagger1.Value.Email);
        Assert.Equal(123456789, tagger1.Value.When.ToUnixTimeSeconds());
        Assert.Equal(TimeSpan.FromMinutes(60), tagger1.Value.When.Offset);

        Assert.Equal(TaggerMessage, tag.Message);

        var refTag = this.Repo.References.Lookup("refs/tags/the-tag");
        Assert.Equal(tagId, refTag.DirectTarget);
        refTag.Delete();
    }

    [Fact]
    public void Overwrite()
    {
        // Creating an annotated tag whose name is already taken fails
        Assert.Throws<GitTagExistsException>(() => this.Repo.Tags.Create("e90810b", this.Target(), Tagger, TaggerMessage, false));
    }

    [Fact]
    public void Replace()
    {
        // Replace an already existing tag
        var oldTagId = this.Repo.References.Lookup("refs/tags/e90810b").DirectTarget;

        var tagId = this.Repo.Tags.Create("e90810b", this.Target(), Tagger, TaggerMessage, true).DirectTarget;

        var refTag = this.Repo.References.Lookup("refs/tags/e90810b");
        Assert.Equal(tagId, refTag.DirectTarget);
        Assert.NotEqual(oldTagId, refTag.DirectTarget);
    }

    [Fact]
    public void Lightweight()
    {
        // Write a lightweight tag, then read it back
        var objectId = this.Repo.Tags.CreateLightweight("light-tag", this.Target(), false).DirectTarget;

        Assert.Equal(Id(TaggedCommit), objectId);

        var refTag = this.Repo.References.Lookup("refs/tags/light-tag");
        Assert.Equal(Id(TaggedCommit), refTag.DirectTarget);

        this.Repo.Tags.Delete("light-tag");
    }

    [Fact]
    public void LightweightOverExisting()
    {
        // Creating a lightweight tag whose name is already taken fails
        Assert.Throws<GitTagExistsException>(() => this.Repo.Tags.CreateLightweight("e90810b", this.Target(), false));

        // The existing tag's reference is left as it was
        Assert.Equal(Id(Tag2Id), this.Repo.References.Lookup("refs/tags/e90810b").DirectTarget);
    }

    [Fact]
    public void Delete()
    {
        // Delete an already existing tag
        this.Repo.Tags.Delete("e90810b");

        Assert.Throws<GitReferenceNotFoundException>(() => this.Repo.References.Lookup("refs/tags/e90810b"));
    }

    // Deleting a tag that doesn't exist throws GitTagNotFoundException
    [Fact]
    public void DeletingAMissingTagThrowsNotFound()
    {
        Assert.Throws<GitTagNotFoundException>(() => this.Repo.Tags.Delete("no-such-tag"));
    }

    [Fact]
    public void CreatingWithAnInvalidNameThrowsInvalidSpec()
    {
        // The name is checked up front (GitTag.IsValidTagName), so an invalid name throws ArgumentException
        Assert.Throws<ArgumentException>(() => this.Repo.Tags.Create("Inv@{id", this.Target(), Tagger, TaggerMessage, false));
        Assert.Throws<ArgumentException>(() => this.Repo.Tags.CreateLightweight("Inv@{id", this.Target(), false));
    }

    [Fact]
    public void DeletingWithAnInvalidNameThrowsInvalidSpec()
    {
        Assert.Throws<GitInvalidReferenceNameException>(() => this.Repo.Tags.Delete("Inv@{id"));
    }

    // Creates an annotated tag at the target commit
    private GitObjectID CreateAnnotation(string name)
    {
        return this.Repo.Tags.CreateAnnotation(name, this.Target(), Tagger, "boom!");
    }

    [Fact]
    public void CreatingAnAnnotationStoresTheNewObjectInTheOdb()
    {
        var tagId = this.CreateAnnotation("new_tag");

        var tag = this.Repo.Objects.LookupTag(in tagId);
        Assert.Equal("new_tag", tag.Name);
        Assert.Equal("boom!", tag.Message);
    }

    [Fact]
    public void CreatingAnAnnotationDoesNotCreateAReference()
    {
        this.CreateAnnotation("new_tag");

        Assert.Throws<GitReferenceNotFoundException>(() => this.Repo.References.Lookup("refs/tags/new_tag"));
    }

    [Fact]
    public void ErrorWhenCreateTagWithInvalidName()
    {
        Assert.Throws<ArgumentException>(() => this.Repo.Tags.Create("-dash", this.Target(), Tagger, TaggerMessage, false));
    }

    // Tests of the shared tag-object writer and the overwrite check of the other entry points

    [Fact]
    public void AnnotationOfAForeignTargetIsRejected()
    {
        using var other = GitRepository.Open(this.Repo.RepositoryPath!);
        var foreign = other.Objects.Lookup(Id(TaggedCommit));

        Assert.Throws<ArgumentException>(() => this.Repo.Tags.CreateAnnotation("foreign", foreign, Tagger, "boom!"));
    }

    [Fact]
    public void ReplacingALightweightTag()
    {
        var reference = this.Repo.Tags.CreateLightweight("e90810b", this.Target(), true);

        Assert.Equal(Id(TaggedCommit), reference.DirectTarget);
        Assert.Equal(Id(TaggedCommit), this.Repo.References.Lookup("refs/tags/e90810b").DirectTarget);
    }

    // Tag objects written from a raw buffer

    private static byte[] RawTag(string name, string target = TaggedCommit, string type = "commit")
    {
        return Encoding.UTF8.GetBytes(
            $"object {target}\ntype {type}\ntag {name}\ntagger {TaggerName} <{TaggerEmail}> 123456789 +0100\n\n{TaggerMessage}");
    }

    [Fact]
    public void CreateFromBuffer()
    {
        byte[] buffer = RawTag("from-buffer");

        var reference = this.Repo.Tags.CreateFromBuffer(buffer, false);
        Assert.Equal("refs/tags/from-buffer", reference.ReferenceName);

        // The buffer is written as is
        var tagId = reference.DirectTarget;
        Assert.Equal(GitObjectDatabase.Hash(buffer, GitObjectType.Tag, GitObjectIDType.SHA1), tagId);

        var tag = this.Repo.Objects.LookupTag(in tagId);
        Assert.Equal("from-buffer", tag.Name);
        Assert.Equal(Id(TaggedCommit), tag.TargetId);
        Assert.Equal(TaggerMessage, tag.Message);
    }

    [Fact]
    public void CreateFromBufferOverAnExistingTag()
    {
        Assert.Throws<GitTagExistsException>(() => this.Repo.Tags.CreateFromBuffer(RawTag("e90810b"), false));
        Assert.Equal(Id(Tag2Id), this.Repo.References.Lookup("refs/tags/e90810b").DirectTarget);

        var reference = this.Repo.Tags.CreateFromBuffer(RawTag("e90810b"), true);
        Assert.NotEqual(Id(Tag2Id), reference.DirectTarget);
    }

    [Fact]
    public void CreateFromBufferValidatesTheTarget()
    {
        // A missing target
        Assert.Throws<GitInvalidObjectException>(
            () => this.Repo.Tags.CreateFromBuffer(RawTag("missing", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"), false));

        // A target whose type isn't the declared one
        Assert.Throws<GitInvalidObjectException>(() => this.Repo.Tags.CreateFromBuffer(RawTag("mistyped", type: "tree"), false));

        // A malformed buffer
        Assert.Throws<GitInvalidObjectException>(() => this.Repo.Tags.CreateFromBuffer("object nope\n"u8, false));

        Assert.False(this.Repo.References.Exists("refs/tags/missing"));
        Assert.False(this.Repo.References.Exists("refs/tags/mistyped"));
    }
}
