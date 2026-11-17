using System.Text;

using SharpGit2.Managed.Notes;
using SharpGit2.Managed.Tree;

using Xunit.Sdk;

namespace SharpGit2.Managed.Tests.Notes;

/// <summary>
/// The reading side of the notes tests (the ones that don't create notes first), plus tests of the read API and of
/// the cases where this differs from git. Notes trees are built here with the tree builder, laid out like git's.
/// </summary>
public class NotesReadTests : SharpGit2RepositoryTestBase
{
    // The note of refs/notes/fanout in testrepo.git: 84/96/071c1b46c854b31185ea97743be6a8774479
    private const string FanoutTarget = "8496071c1b46c854b31185ea97743be6a8774479";
    private const string FanoutNote = "08b041783f40edfe12bb406c9c9a8a040177c125";

    private static readonly GitSignature Signature = new(
        "alice",
        "alice@example.com",
        DateTimeOffset.FromUnixTimeSeconds(1338290525).ToOffset(TimeSpan.FromHours(1)));

    public NotesReadTests()
    {
        this.InitSandbox(nameof(NotesReadTests), null, "testrepo.git");
    }

    private GitRepository Repo => this.Repository!;

    private static GitObjectID Id(string hex) => GitObjectID.Parse(hex);

    private static string Text(GitNoteMessage message) => message is string text ? text : throw new XunitException("the message is not text");

    private GitObjectID WriteBlob(ReadOnlySpan<byte> content) => this.Repo.ObjectDatabase.Write(content, GitObjectType.Blob);

    private GitObjectID WriteBlob(string content) => this.WriteBlob(Encoding.UTF8.GetBytes(content));

    /// <summary>
    /// Writes a notes commit whose tree holds the given entries (tree entries for fanout directories) and points
    /// <paramref name="notesRef"/> at it.
    /// </summary>
    private GitObjectID WriteNotesCommit(string? notesRef, params (string Name, GitObjectID Id, GitFileMode Mode)[] entries)
    {
        var builder = new GitTree.Builder(this.Repo);

        foreach (var (name, id, mode) in entries)
        {
            builder.Insert(name, in id, mode);
        }

        var treeId = builder.Write();
        var tree = this.Repo.Objects.LookupTree(in treeId);
        var commit = this.Repo.Commits.Create(Signature, Signature, "Notes added by SharpGit2", tree);

        if (notesRef != null)
        {
            this.Repo.References.Create(notesRef, in commit, true);
        }

        return commit;
    }

    private GitObjectID WriteTree(params (string Name, GitObjectID Id, GitFileMode Mode)[] entries)
    {
        var builder = new GitTree.Builder(this.Repo);

        foreach (var (name, id, mode) in entries)
        {
            builder.Insert(name, in id, mode);
        }

        return builder.Write();
    }

    /// <summary>
    /// The flat notes tree of the <c>i-can-see-dead-notes</c> namespace, as <c>git ls-tree</c> lists it.
    /// </summary>
    private void WriteDeadNotes()
    {
        var a65f = this.WriteBlob("I decorate a65f\n");
        var c478 = this.WriteBlob("I decorate c478\n");
        var both = this.WriteBlob("I decorate 9fd7 and 4a20\n");

        Assert.Equal(Id("257b43746b6b46caa4aa788376c647cce0a33e2b"), a65f);
        Assert.Equal(Id("1ec1c8e03f461f4f5d3f3702172483662e7223f3"), c478);
        Assert.Equal(Id("1c73b1f51762155d357bcd1fd4f2c409ef80065b"), both);

        this.WriteNotesCommit(
            "refs/notes/i-can-see-dead-notes",
            ("a65fedf39aefe402d3bb6e24df4d4f5fe4547750", a65f, GitFileMode.Blob),
            ("c47800c7266a2be04c571c04d5a6614691ea99bd", c478, GitFileMode.Blob),
            ("9fd738e8f7967c078dceed8190330fc8648ee56a", both, GitFileMode.Blob),
            ("4a202b346bb0fb0db7eff3cffeb3c70babbd2045", both, GitFileMode.Blob));
    }

    [Fact]
    public void CanReadANoteInAnExistingFanout()
    {
        var note = this.Repo.Notes.Read(Id(FanoutTarget), "refs/notes/fanout");

        Assert.Equal(Id(FanoutNote), note.Id);
    }

    [Fact]
    public void EmptyIterate()
    {
        var e = Assert.Throws<GitNoteNotFoundException>(() => this.Repo.Notes.Enumerate("refs/notes/commits"));
        Assert.IsType<GitReferenceNotFoundException>(e.InnerException);

        Assert.Throws<GitNoteNotFoundException>(() => this.Repo.Notes.GetEnumerator());
    }

    // Listing the notes of an unknown namespace is a not-found error
    [Fact]
    public void RetrievingAListOfNotesForAnUnknownNamespaceReturnsENOTFOUND()
    {
        int retrieved = 0;

        Assert.Throws<GitNoteNotFoundException>(() =>
        {
            foreach (var _ in this.Repo.Notes.Enumerate("refs/notes/i-am-not"))
            {
                retrieved++;
            }
        });

        Assert.Equal(0, retrieved);
    }

    [Fact]
    public void ReadGivesTheMessageAndTheNotesCommitSignatures()
    {
        var note = this.Repo.Notes.Read(Id(FanoutTarget), "refs/notes/fanout");

        Assert.Equal(Id(FanoutNote), note.Id);
        Assert.True(note.Message is string message);
        // The fixture note holds 40 hex digits, without a newline (they differ from the annotated id)
        Assert.Equal("84c6071c1b46c854b31185ea97743be6a8774479", Text(note.Message));
        Assert.Equal(Signature, note.Author);
        Assert.Equal(Signature, note.Committer);
        Assert.Equal(Signature.When, note.Author.When);
    }

    [Fact]
    public void ReadFromCommit()
    {
        var commitId = this.Repo.References.NameToId("refs/notes/fanout");
        var commit = this.Repo.Objects.LookupCommit(in commitId);

        var note = this.Repo.Notes.Read(commit, Id(FanoutTarget));
        Assert.Equal(Id(FanoutNote), note.Id);

        Assert.Throws<GitNoteNotFoundException>(() => this.Repo.Notes.Read(commit, Id("a65fedf39aefe402d3bb6e24df4d4f5fe4547750")));
    }

    [Fact]
    public void ReadingAnObjectWithoutANoteThrowsNotFound()
    {
        var target = Id("a65fedf39aefe402d3bb6e24df4d4f5fe4547750");

        var e = Assert.Throws<GitNoteNotFoundException>(() => this.Repo.Notes.Read(target, "refs/notes/fanout"));
        Assert.Null(e.InnerException);

        // The note of 8496071c is at 84/96/<rest>; an id that shares a fanout directory still has no note
        Assert.Throws<GitNoteNotFoundException>(() => this.Repo.Notes.Read(Id("8496000000000000000000000000000000000000"), "refs/notes/fanout"));
        Assert.Throws<GitNoteNotFoundException>(() => this.Repo.Notes.Read(Id("8400000000000000000000000000000000000000"), "refs/notes/fanout"));
    }

    [Fact]
    public void ReadingFromAMissingNotesReferenceThrowsNotFound()
    {
        var e = Assert.Throws<GitNoteNotFoundException>(() => this.Repo.Notes.Read(Id(FanoutTarget), "refs/notes/i-am-not"));
        Assert.IsType<GitReferenceNotFoundException>(e.InnerException);

        // The default notes reference (refs/notes/commits) doesn't exist in testrepo.git
        Assert.Throws<GitNoteNotFoundException>(() => this.Repo.Notes.Read(Id(FanoutTarget)));
    }

    [Fact]
    public void TryRead()
    {
        Assert.True(this.Repo.Notes.TryRead(Id(FanoutTarget), out var note, "refs/notes/fanout"));
        Assert.Equal(Id(FanoutNote), note.Id);

        // No note for the object
        Assert.False(this.Repo.Notes.TryRead(Id("a65fedf39aefe402d3bb6e24df4d4f5fe4547750"), out note, "refs/notes/fanout"));
        Assert.Null(note);

        // No notes reference
        Assert.False(this.Repo.Notes.TryRead(Id(FanoutTarget), out note, "refs/notes/i-am-not"));
        Assert.Null(note);
        Assert.False(this.Repo.Notes.TryRead(Id(FanoutTarget), out note));
    }

    // The default notes reference. The core.notesRef test, which creates its note, is in NotesRefTests.
    [Fact]
    public void DefaultReferenceComesFromCoreNotesRef()
    {
        Assert.Equal("refs/notes/commits", this.Repo.Notes.GetDefaultReference());

        this.Repo.Config.Set("core.notesRef", "refs/notes/fanout");

        Assert.Equal("refs/notes/fanout", this.Repo.Notes.GetDefaultReference());
        Assert.Equal(Id(FanoutNote), this.Repo.Notes.Read(Id(FanoutTarget)).Id);
        Assert.Equal(new[] { new GitNoteEntry(Id(FanoutNote), Id(FanoutTarget)) }, this.Repo.Notes);

        this.Repo.Config.DeleteEntry("core.notesRef");

        Assert.Equal("refs/notes/commits", this.Repo.Notes.GetDefaultReference());
    }

    [Fact]
    public void ASymbolicNotesReferenceIsResolved()
    {
        this.Repo.References.Create("refs/notes/link", "refs/notes/fanout", false);

        Assert.Equal(Id(FanoutNote), this.Repo.Notes.Read(Id(FanoutTarget), "refs/notes/link").Id);
    }

    [Fact]
    public void EnumerateAFanoutTree()
    {
        Assert.Equal(new[] { new GitNoteEntry(Id(FanoutNote), Id(FanoutTarget)) }, this.Repo.Notes.Enumerate("refs/notes/fanout"));
    }

    // The listing of notes in a given namespace, in the order git notes list gives
    [Fact]
    public void EnumerateAFlatTreeInPathOrder()
    {
        this.WriteDeadNotes();

        GitNoteEntry[] expected =
        [
            new(Id("1c73b1f51762155d357bcd1fd4f2c409ef80065b"), Id("4a202b346bb0fb0db7eff3cffeb3c70babbd2045")),
            new(Id("1c73b1f51762155d357bcd1fd4f2c409ef80065b"), Id("9fd738e8f7967c078dceed8190330fc8648ee56a")),
            new(Id("257b43746b6b46caa4aa788376c647cce0a33e2b"), Id("a65fedf39aefe402d3bb6e24df4d4f5fe4547750")),
            new(Id("1ec1c8e03f461f4f5d3f3702172483662e7223f3"), Id("c47800c7266a2be04c571c04d5a6614691ea99bd")),
        ];

        var notes = this.Repo.Notes.Enumerate("refs/notes/i-can-see-dead-notes");

        Assert.Equal(expected, notes);

        // The enumerable can be enumerated again
        Assert.Equal(expected, notes);

        // Every listed note reads back (like the iterate tests)
        foreach (var entry in notes)
        {
            Assert.Equal(entry.NoteId, this.Repo.Notes.Read(entry.AnnotatedId, "refs/notes/i-can-see-dead-notes").Id);
        }

        Assert.Equal("I decorate a65f\n", Text(this.Repo.Notes.Read(Id("a65fedf39aefe402d3bb6e24df4d4f5fe4547750"), "refs/notes/i-can-see-dead-notes").Message));
    }

    [Fact]
    public void EnumerateFromCommit()
    {
        this.WriteDeadNotes();

        var commitId = this.Repo.References.NameToId("refs/notes/i-can-see-dead-notes");
        var commit = this.Repo.Objects.LookupCommit(in commitId);

        Assert.Equal(this.Repo.Notes.Enumerate("refs/notes/i-can-see-dead-notes"), this.Repo.Notes.Enumerate(commit));
    }

    // Stopping an enumeration early stops the enumeration
    [Fact]
    public void EnumerationCanStopEarly()
    {
        this.WriteDeadNotes();

        Assert.Equal(2, this.Repo.Notes.Enumerate("refs/notes/i-can-see-dead-notes").Take(2).Count());
    }

    // Entries that aren't notes are skipped, like `git notes list` does (checked with git 2.56:
    // the same tree lists only the note).
    [Fact]
    public void EntriesThatAreNotNotesAreSkipped()
    {
        var target = Id("a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        var note = this.WriteBlob("hello\n");
        var other = this.WriteBlob("not a note\n");

        var fanout = this.WriteTree(("5fedf39aefe402d3bb6e24df4d4f5fe4547750", note, GitFileMode.Blob));
        var shortDir = this.WriteTree(("00", other, GitFileMode.Blob));

        this.WriteNotesCommit(
            "refs/notes/mixed",
            ("a6", fanout, GitFileMode.Tree),
            ("README", other, GitFileMode.Blob),
            ("abc", other, GitFileMode.Blob),
            ("zz1234", other, GitFileMode.Blob),
            ("c47800c7266a2be04c571c04d5a6614691ea99bd00", other, GitFileMode.Blob),
            ("ff", shortDir, GitFileMode.Tree));

        Assert.Equal(new[] { new GitNoteEntry(note, target) }, this.Repo.Notes.Enumerate("refs/notes/mixed"));
        Assert.Equal("hello\n", Text(this.Repo.Notes.Read(target, "refs/notes/mixed").Message));
    }

    // The whole message is kept, NULs included, as git shows it (checked with git 2.56)
    [Fact]
    public void TheMessageKeepsNulBytes()
    {
        var target = Id("a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        var blob = this.WriteBlob("a\0b\n"u8);

        this.WriteNotesCommit("refs/notes/nul", (target.ToString(), blob, GitFileMode.Blob));

        var note = this.Repo.Notes.Read(target, "refs/notes/nul");

        Assert.Equal("a\0b\n", Text(note.Message));
    }

    [Fact]
    public void AMessageThatIsNotUtf8IsKeptAsBytes()
    {
        var target = Id("a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        byte[] latin1 = [(byte)'c', 0xE9, (byte)'\n'];
        var blob = this.WriteBlob(latin1);

        this.WriteNotesCommit("refs/notes/latin1", (target.ToString(), blob, GitFileMode.Blob));

        var note = this.Repo.Notes.Read(target, "refs/notes/latin1");

        Assert.True(note.Message is byte[]);
        Assert.Equal(latin1, note.Message is byte[] bytes ? bytes : null);
    }

    // When the notes reference doesn't point at a commit, reading a note fails, as in git ("Failed to read notes tree").
    // Here the commit lookup's error is thrown.
    [Fact]
    public void ANotesReferenceThatIsNotACommitThrows()
    {
        var blob = this.WriteBlob("hello\n");
        this.Repo.References.Create("refs/notes/blob", in blob, false);

        Assert.Throws<GitObjectDatabaseException>(() => this.Repo.Notes.Read(Id(FanoutTarget), "refs/notes/blob"));
        Assert.Throws<GitObjectDatabaseException>(() => this.Repo.Notes.TryRead(Id(FanoutTarget), out _, "refs/notes/blob"));
        Assert.Throws<GitObjectDatabaseException>(() => this.Repo.Notes.Enumerate("refs/notes/blob"));
    }

    [Fact]
    public void NotesCommitsOfAnotherRepositoryAreRejected()
    {
        using var other = GitRepository.Open(Fixture("testrepo.git"), GitRepositoryOpenFlags.Bare);
        var commitId = other.References.NameToId("refs/notes/fanout");
        var foreign = other.Objects.LookupCommit(in commitId);

        Assert.Throws<ArgumentException>(() => this.Repo.Notes.Read(foreign, Id(FanoutTarget)));
        Assert.Throws<ArgumentException>(() => this.Repo.Notes.Enumerate(foreign));
    }

    // testrepo_256.git's refs/notes/fanout annotates a SHA-1 sized id: in a SHA-256 repository it isn't a note entry
    // (`git notes --ref fanout list` lists nothing)
    [Fact]
    public void Sha256FixtureFanoutHasNoNoteEntries()
    {
        using var repo = GitRepository.Open(Fixture("testrepo_256.git"), GitRepositoryOpenFlags.Bare);

        Assert.Equal(GitObjectIDType.SHA256, repo.ObjectIdType);
        Assert.Empty(repo.Notes.Enumerate("refs/notes/fanout"));
    }

    [Fact]
    public void Sha256FanoutNote()
    {
        string path = Path.Combine(this.SandboxPath, "sha256.git");
        using var repo = GitRepository.InitRepository(path, new GitRepositoryInitOptions
        {
            Flags = GitRepositoryInitFlags.MakePath | GitRepositoryInitFlags.Bare,
            ObjectIDType = GitObjectIDType.SHA256,
        });

        Assert.SkipUnless(
            repo.ObjectIdType == GitObjectIDType.SHA256,
            "SHA-256 repositories are only created by the 'SHA256 GitObjectIDs' build configurations");

        var target = repo.ObjectDatabase.Write("annotated\n"u8, GitObjectType.Blob);
        var noteBlob = repo.ObjectDatabase.Write("a SHA-256 note\n"u8, GitObjectType.Blob);
        string hex = target.ToString();

        var inner = new GitTree.Builder(repo);
        inner.Insert(hex[4..], in noteBlob, GitFileMode.Blob);
        var innerId = inner.Write();

        var middle = new GitTree.Builder(repo);
        middle.Insert(hex[2..4], in innerId, GitFileMode.Tree);
        var middleId = middle.Write();

        var root = new GitTree.Builder(repo);
        root.Insert(hex[..2], in middleId, GitFileMode.Tree);
        var rootId = root.Write();

        var commit = repo.Commits.Create(Signature, Signature, "notes", repo.Objects.LookupTree(in rootId));
        repo.References.Create("refs/notes/commits", in commit, false);

        var note = repo.Notes.Read(in target);
        Assert.Equal(noteBlob, note.Id);
        Assert.Equal("a SHA-256 note\n", Text(note.Message));
        Assert.Equal(new[] { new GitNoteEntry(noteBlob, target) }, repo.Notes);
    }
}
