using System.Diagnostics;
using System.Text;

using SharpGit2.Managed.Notes;
using SharpGit2.Managed.Tests.Network.Http;

using Xunit.Sdk;

namespace SharpGit2.Managed.Tests.Notes;

/// <summary>
/// Writing notes: the tests that write notes (the read-only ones are in <see cref="NotesReadTests"/>),
/// plus tests of the write API.
/// </summary>
public class NotesTests : SharpGit2RepositoryTestBase
{
    private static readonly GitSignature Signature = new("alice", "alice@example.com", DateTimeOffset.FromUnixTimeSeconds(1700000000));

    public NotesTests()
    {
        this.InitSandbox(nameof(NotesTests), null, "testrepo.git");
    }

    private GitRepository Repo => this.Repository!;

    private static GitObjectID Id(string hex) => GitObjectID.Parse(hex);

    private static string Text(GitNoteMessage message) => message is string text ? text : throw new XunitException("the message is not text");

    private GitObjectID CreateNote(string? notesRef, string target, string message)
    {
        return this.Repo.Notes.Create(Signature, Signature, Id(target), message, false, notesRef);
    }

    private void AssertNoteEqual(GitNote note, string message, in GitObjectID noteId)
    {
        Assert.Equal(message, Text(note.Message));
        Assert.Equal(noteId, note.Id);

        var blob = this.Repo.Objects.LookupBlob(in noteId);
        Assert.True(blob.TryGetSpan(out var content));
        Assert.Equal(message, Encoding.UTF8.GetString(content));
    }

    private GitCommit LookupCommit(in GitObjectID id) => this.Repo.Objects.LookupCommit(in id);

    private void AssertNotesSeen(string notesRef, params (string NoteId, string ObjectId)[] expected)
    {
        var notes = this.Repo.Notes.Enumerate(notesRef).ToList();

        Assert.Equal(expected.Length, notes.Count);

        foreach (var (noteId, objectId) in expected)
        {
            Assert.Contains(new GitNoteEntry(Id(noteId), Id(objectId)), notes);
        }
    }

    private static readonly string[] Messages =
    [
        "08c041783f40edfe12bb406c9c9a8a040177c125",
        "96c45fbe09ab7445fc7c60fd8d17f32494399343",
        "48cc7e38dcfc1ec87e70ec03e08c3e83d7a16aa1",
        "24c3eaafb681c3df668f9df96f58e7b8c756eb04",
        "96ca1b6ccc7858ae94684777f85ac0e7447f7040",
        "7ac2db4378a08bb244a427c357e0082ee0d57ac6",
        "e6cba23dbf4ef84fe35e884f017f4e24dc228572",
        "c8cf3462c7d8feba716deeb2ebe6583bd54589e2",
        "39c16b9834c2d665ac5f68ad91dc5b933bad8549",
        "f3c582b1397df6a664224ebbaf9d4cc952706597",
        "29cec67037fe8e89977474988219016ae7f342a6",
        "36c4cd238bf8e82e27b740e0741b025f2e8c79ab",
        "f1c45a47c02e01d5a9a326f1d9f7f756373387f8",
        "4aca84406f5daee34ab513a60717c8d7b1763ead",
        "84ce167da452552f63ed8407b55d5ece4901845f",
    ];

    private void CreateDeadNotes()
    {
        this.CreateNote("refs/notes/i-can-see-dead-notes", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750", "I decorate a65f\n");
        this.CreateNote("refs/notes/i-can-see-dead-notes", "c47800c7266a2be04c571c04d5a6614691ea99bd", "I decorate c478\n");
        this.CreateNote("refs/notes/i-can-see-dead-notes", "9fd738e8f7967c078dceed8190330fc8648ee56a", "I decorate 9fd7 and 4a20\n");
        this.CreateNote("refs/notes/i-can-see-dead-notes", "4a202b346bb0fb0db7eff3cffeb3c70babbd2045", "I decorate 9fd7 and 4a20\n");
    }

    [Fact]
    public void CanCreateANote()
    {
        this.CreateNote("refs/notes/i-can-see-dead-notes", "4a202b346bb0fb0db7eff3cffeb3c70babbd2045", "I decorate 4a20\n");

        this.AssertNotesSeen("refs/notes/i-can-see-dead-notes",
            ("1c9b1bc36730582a42d56eeee0dc58673d7ae869", "4a202b346bb0fb0db7eff3cffeb3c70babbd2045"));
    }

    [Fact]
    public void CanCreateANoteFromCommit()
    {
        var (notesCommit, _) = this.Repo.Notes.CreateCommit(null, Signature, Signature, Id("4a202b346bb0fb0db7eff3cffeb3c70babbd2045"), "I decorate 4a20\n", true);

        // Creating a note from a commit doesn't update any reference, so this creates the reference that points to the commit
        this.Repo.References.Create("refs/notes/i-can-see-dead-notes", in notesCommit, false);

        this.AssertNotesSeen("refs/notes/i-can-see-dead-notes",
            ("1c9b1bc36730582a42d56eeee0dc58673d7ae869", "4a202b346bb0fb0db7eff3cffeb3c70babbd2045"));
    }

    [Fact]
    public void CanCreateANoteFromCommitGivenAnExistingCommit()
    {
        var (notesCommit, _) = this.Repo.Notes.CreateCommit(null, Signature, Signature, Id("4a202b346bb0fb0db7eff3cffeb3c70babbd2045"), "I decorate 4a20\n", false);

        var existing = this.LookupCommit(in notesCommit);

        (notesCommit, _) = this.Repo.Notes.CreateCommit(existing, Signature, Signature, Id("9fd738e8f7967c078dceed8190330fc8648ee56a"), "I decorate 9fd7\n", false);

        this.Repo.References.Create("refs/notes/i-can-see-dead-notes", in notesCommit, false);

        this.AssertNotesSeen("refs/notes/i-can-see-dead-notes",
            ("1c9b1bc36730582a42d56eeee0dc58673d7ae869", "4a202b346bb0fb0db7eff3cffeb3c70babbd2045"),
            ("1aaf94147c21f981e0a20bf57b89137c5a6aae52", "9fd738e8f7967c078dceed8190330fc8648ee56a"));
    }

    [Fact]
    public void CanRetrieveAListOfNotesForAGivenNamespace()
    {
        this.CreateDeadNotes();

        GitNoteEntry[] expected =
        [
            new(Id("1c73b1f51762155d357bcd1fd4f2c409ef80065b"), Id("4a202b346bb0fb0db7eff3cffeb3c70babbd2045")),
            new(Id("1c73b1f51762155d357bcd1fd4f2c409ef80065b"), Id("9fd738e8f7967c078dceed8190330fc8648ee56a")),
            new(Id("257b43746b6b46caa4aa788376c647cce0a33e2b"), Id("a65fedf39aefe402d3bb6e24df4d4f5fe4547750")),
            new(Id("1ec1c8e03f461f4f5d3f3702172483662e7223f3"), Id("c47800c7266a2be04c571c04d5a6614691ea99bd")),
        ];

        Assert.Equal(expected, this.Repo.Notes.Enumerate("refs/notes/i-can-see-dead-notes"));
    }

    // The enumeration stops after 2 notes
    [Fact]
    public void CanCancelForeach()
    {
        this.CreateDeadNotes();

        int retrieved = 0;

        foreach (var _ in this.Repo.Notes.Enumerate("refs/notes/i-can-see-dead-notes"))
        {
            if (++retrieved > 2)
            {
                break;
            }
        }

        Assert.Equal(3, retrieved);
    }

    [Fact]
    public void InsertingANoteWithoutPassingANamespaceUsesTheDefaultNamespace()
    {
        var target = Id("08b041783f40edfe12bb406c9c9a8a040177c125");
        string defaultRef = this.Repo.Notes.GetDefaultReference();

        var noteId = this.CreateNote(null, "08b041783f40edfe12bb406c9c9a8a040177c125", "hello world\n");

        this.AssertNoteEqual(this.Repo.Notes.Read(in target), "hello world\n", in noteId);
        this.AssertNoteEqual(this.Repo.Notes.Read(in target, defaultRef), "hello world\n", in noteId);
    }

    [Fact]
    public void CanInsertANoteWithACustomNamespace()
    {
        var target = Id("08b041783f40edfe12bb406c9c9a8a040177c125");

        var noteId = this.CreateNote("refs/notes/some/namespace", "08b041783f40edfe12bb406c9c9a8a040177c125", "hello world on a custom namespace\n");

        this.AssertNoteEqual(this.Repo.Notes.Read(in target, "refs/notes/some/namespace"), "hello world on a custom namespace\n", in noteId);
    }

    // Creating a note on a target that already has one is an error
    [Fact]
    public void CreatingANoteOnATargetWhichAlreadyHasOneReturnsEEXISTS()
    {
        var target = Id("08b041783f40edfe12bb406c9c9a8a040177c125");

        this.CreateNote(null, "08b041783f40edfe12bb406c9c9a8a040177c125", "hello world\n");
        Assert.Throws<GitNoteExistsException>(() => this.Repo.Notes.Create(Signature, Signature, in target, "hello world\n", false));

        this.CreateNote("refs/notes/some/namespace", "08b041783f40edfe12bb406c9c9a8a040177c125", "hello world\n");
        Assert.Throws<GitNoteExistsException>(() => this.Repo.Notes.Create(Signature, Signature, in target, "hello world\n", false, "refs/notes/some/namespace"));
    }

    [Fact]
    public void CreatingANoteOnATargetCanOverwriteExistingNote()
    {
        var target = Id("08b041783f40edfe12bb406c9c9a8a040177c125");

        this.CreateNote(null, "08b041783f40edfe12bb406c9c9a8a040177c125", "hello old world\n");
        var noteId = this.Repo.Notes.Create(Signature, Signature, in target, "hello new world\n", true);

        this.AssertNoteEqual(this.Repo.Notes.Read(in target), "hello new world\n", in noteId);

        this.CreateNote("refs/notes/some/namespace", "08b041783f40edfe12bb406c9c9a8a040177c125", "hello old world\n");
        noteId = this.Repo.Notes.Create(Signature, Signature, in target, "hello new ref world\n", true, "refs/notes/some/namespace");

        this.AssertNoteEqual(this.Repo.Notes.Read(in target, "refs/notes/some/namespace"), "hello new ref world\n", in noteId);
    }

    [Fact]
    public void CanReadANote()
    {
        this.CreateNote("refs/notes/i-can-see-dead-notes", "4a202b346bb0fb0db7eff3cffeb3c70babbd2045", "I decorate 4a20\n");

        var note = this.Repo.Notes.Read(Id("4a202b346bb0fb0db7eff3cffeb3c70babbd2045"), "refs/notes/i-can-see-dead-notes");

        Assert.Equal("I decorate 4a20\n", Text(note.Message));
    }

    [Fact]
    public void CanReadANoteFromACommit()
    {
        var target = Id("4a202b346bb0fb0db7eff3cffeb3c70babbd2045");
        var (notesCommitId, _) = this.Repo.Notes.CreateCommit(null, Signature, Signature, in target, "I decorate 4a20\n", true);
        var notesCommit = this.LookupCommit(in notesCommitId);

        var note = this.Repo.Notes.Read(notesCommit, in target);

        Assert.Equal("I decorate 4a20\n", Text(note.Message));
    }

    [Fact]
    public void AttemptToReadANoteFromACommitWithNoNoteFails()
    {
        var target = Id("4a202b346bb0fb0db7eff3cffeb3c70babbd2045");
        var (notesCommitId, _) = this.Repo.Notes.CreateCommit(null, Signature, Signature, in target, "I decorate 4a20\n", true);

        notesCommitId = this.Repo.Notes.RemoveCommit(this.LookupCommit(in notesCommitId), Signature, Signature, in target);
        var notesCommit = this.LookupCommit(in notesCommitId);

        Assert.Throws<GitNoteNotFoundException>(() => this.Repo.Notes.Read(notesCommit, in target));
    }

    [Fact]
    public void CanInsertANoteInAnExistingFanout()
    {
        var target = Id("08b041783f40edfe12bb406c9c9a8a040177c125");

        foreach (string message in Messages)
        {
            var noteId = this.Repo.Notes.Create(Signature, Signature, in target, message, false, "refs/notes/fanout");
            this.Repo.Notes.Read(in target, "refs/notes/fanout");

            target = noteId;
        }
    }

    [Fact]
    public void CanRemoveANote()
    {
        var target = Id("4a202b346bb0fb0db7eff3cffeb3c70babbd2045");

        this.CreateNote("refs/notes/i-can-see-dead-notes", "4a202b346bb0fb0db7eff3cffeb3c70babbd2045", "I decorate 4a20\n");

        this.Repo.Notes.Remove(Signature, Signature, in target, "refs/notes/i-can-see-dead-notes");

        Assert.Throws<GitNoteNotFoundException>(() => this.Repo.Notes.Read(in target, "refs/notes/i-can-see-dead-notes"));
    }

    [Fact]
    public void CanRemoveANoteFromCommit()
    {
        var target = Id("4a202b346bb0fb0db7eff3cffeb3c70babbd2045");
        var (notesCommitId, _) = this.Repo.Notes.CreateCommit(null, Signature, Signature, in target, "I decorate 4a20\n", false);

        notesCommitId = this.Repo.Notes.RemoveCommit(this.LookupCommit(in notesCommitId), Signature, Signature, in target);

        // Removing a note from a commit doesn't update any reference, so this creates the reference that points to the commit
        this.Repo.References.Create("refs/notes/i-can-see-dead-notes", in notesCommitId, false);

        Assert.Throws<GitNoteNotFoundException>(() => this.Repo.Notes.Read(in target, "refs/notes/i-can-see-dead-notes"));
    }

    [Fact]
    public void CanRemoveANoteInAnExistingFanout()
    {
        var target = Id("8496071c1b46c854b31185ea97743be6a8774479");

        this.Repo.Notes.Remove(Signature, Signature, in target, "refs/notes/fanout");

        Assert.Throws<GitNoteNotFoundException>(() => this.Repo.Notes.Read(in target, "refs/notes/fanout"));
    }

    // Removing a note that doesn't exist is a not-found error
    [Fact]
    public void RemovingANoteWhichDoesntExistsReturnsENOTFOUND()
    {
        var target = Id("8496071c1b46c854b31185ea97743be6a8774479");

        this.Repo.Notes.Remove(Signature, Signature, in target, "refs/notes/fanout");

        var e = Assert.Throws<GitNoteNotFoundException>(() => this.Repo.Notes.Remove(Signature, Signature, in target, "refs/notes/fanout"));
        Assert.Null(e.InnerException);
    }

    [Fact]
    public void CanIterateDefaultNamespace()
    {
        string[] messages = ["I decorate a65f\n", "I decorate c478\n"];

        this.CreateNote("refs/notes/commits", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750", messages[0]);
        this.CreateNote("refs/notes/commits", "c47800c7266a2be04c571c04d5a6614691ea99bd", messages[1]);

        int i = 0;
        foreach (var entry in this.Repo.Notes)
        {
            Assert.Equal(messages[i], Text(this.Repo.Notes.Read(entry.AnnotatedId).Message));
            i++;
        }

        Assert.Equal(2, i);
    }

    [Fact]
    public void CanIterateCustomNamespace()
    {
        string[] messages = ["I decorate a65f\n", "I decorate c478\n"];

        this.CreateNote("refs/notes/beer", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750", messages[0]);
        this.CreateNote("refs/notes/beer", "c47800c7266a2be04c571c04d5a6614691ea99bd", messages[1]);

        int i = 0;
        foreach (var entry in this.Repo.Notes.Enumerate("refs/notes/beer"))
        {
            Assert.Equal(messages[i], Text(this.Repo.Notes.Read(entry.AnnotatedId, "refs/notes/beer").Message));
            i++;
        }

        Assert.Equal(2, i);
    }

    [Fact]
    public void IterateFromCommit()
    {
        string[] messages = ["I decorate a65f\n", "I decorate c478\n"];
        GitObjectID[] ids = [Id("a65fedf39aefe402d3bb6e24df4d4f5fe4547750"), Id("c47800c7266a2be04c571c04d5a6614691ea99bd")];

        var (first, _) = this.Repo.Notes.CreateCommit(null, Signature, Signature, in ids[0], messages[0], false);
        var (second, _) = this.Repo.Notes.CreateCommit(this.LookupCommit(in first), Signature, Signature, in ids[1], messages[1], false);
        var notesCommit = this.LookupCommit(in second);

        int i = 0;
        foreach (var entry in this.Repo.Notes.Enumerate(notesCommit))
        {
            Assert.Equal(messages[i], Text(this.Repo.Notes.Read(notesCommit, entry.AnnotatedId).Message));
            i++;
        }

        Assert.Equal(2, i);
    }

    [Fact]
    public void CreateWritesANotesCommitAndMovesTheReference()
    {
        var target = Id("a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        var committer = new GitSignature("bob", "bob@example.com", DateTimeOffset.FromUnixTimeSeconds(1700000100));

        var blob = this.Repo.Notes.Create(Signature, committer, in target, "first\n", false);

        var first = this.LookupCommit(this.Repo.References.NameToId("refs/notes/commits"));
        Assert.Equal("Notes added by SharpGit2", first.Message is string m ? m : null);
        Assert.Equal(Signature, first.Author);
        Assert.Equal(committer, first.Committer);
        Assert.Empty(first.Parents);
        Assert.Equal(blob, first.GetTree()[target.ToString()].ObjectId);

        var note = this.Repo.Notes.Read(in target);
        Assert.Equal(Signature, note.Author);
        Assert.Equal(committer, note.Committer);

        this.Repo.Notes.Remove(Signature, committer, in target);

        var second = this.LookupCommit(this.Repo.References.NameToId("refs/notes/commits"));
        Assert.Equal("Notes removed by SharpGit2", second.Message is string m2 ? m2 : null);
        Assert.Single(second.Parents);
        Assert.Equal(first.ObjectID, second.Parents[0]);
        Assert.Equal(0, second.GetTree().EntryCount);
        Assert.Empty(this.Repo.Notes);
    }

    // A note goes into the deepest existing fanout directory of its id, without making new ones
    [Fact]
    public void CreateUsesExistingFanoutDirectories()
    {
        var target = Id("8400000000000000000000000000000000000000");

        var blob = this.Repo.Notes.Create(Signature, Signature, in target, "in the fanout\n", false, "refs/notes/fanout");

        var root = this.LookupCommit(this.Repo.References.NameToId("refs/notes/fanout")).GetTree();
        Assert.Equal(1, root.EntryCount);

        var fanout = this.Repo.Objects.LookupTree(in root["84"].ObjectId);
        Assert.Equal(blob, fanout["00000000000000000000000000000000000000"].ObjectId);
        Assert.True(fanout["96"].IsTree);

        Assert.Equal(
            new[]
            {
                new GitNoteEntry(blob, target),
                new GitNoteEntry(Id("08b041783f40edfe12bb406c9c9a8a040177c125"), Id("8496071c1b46c854b31185ea97743be6a8774479")),
            },
            this.Repo.Notes.Enumerate("refs/notes/fanout"));
    }

    [Fact]
    public void OverwriteReplacesTheNoteInItsFanoutDirectory()
    {
        var target = Id("8496071c1b46c854b31185ea97743be6a8774479");

        Assert.Throws<GitNoteExistsException>(() => this.Repo.Notes.Create(Signature, Signature, in target, "new\n", false, "refs/notes/fanout"));

        var blob = this.Repo.Notes.Create(Signature, Signature, in target, "new\n", true, "refs/notes/fanout");

        Assert.Equal(new[] { new GitNoteEntry(blob, target) }, this.Repo.Notes.Enumerate("refs/notes/fanout"));
        Assert.Equal("new\n", Text(this.Repo.Notes.Read(in target, "refs/notes/fanout").Message));
    }

    // The emptied fanout directories stay as empty trees; git prunes them
    [Fact]
    public void RemoveKeepsEmptiedFanoutDirectories()
    {
        var target = Id("8496071c1b46c854b31185ea97743be6a8774479");

        this.Repo.Notes.Remove(Signature, Signature, in target, "refs/notes/fanout");

        var root = this.LookupCommit(this.Repo.References.NameToId("refs/notes/fanout")).GetTree();
        var level1 = this.Repo.Objects.LookupTree(in root["84"].ObjectId);
        var level2 = this.Repo.Objects.LookupTree(in level1["96"].ObjectId);

        Assert.Equal(0, level2.EntryCount);
        Assert.Empty(this.Repo.Notes.Enumerate("refs/notes/fanout"));
    }

    [Fact]
    public void RemovingFromAMissingNotesReferenceThrowsNotFound()
    {
        var e = Assert.Throws<GitNoteNotFoundException>(() =>
            this.Repo.Notes.Remove(Signature, Signature, Id("8496071c1b46c854b31185ea97743be6a8774479"), "refs/notes/i-am-not"));

        Assert.IsType<GitReferenceNotFoundException>(e.InnerException);
    }

    // Copying a note that isn't UTF-8 (what rebase does) keeps its bytes
    [Fact]
    public void RawMessagesRoundTrip()
    {
        var from = Id("a65fedf39aefe402d3bb6e24df4d4f5fe4547750");
        var to = Id("c47800c7266a2be04c571c04d5a6614691ea99bd");
        byte[] latin1 = [(byte)'c', 0xE9, 0, (byte)'\n'];

        this.Repo.Notes.Create(Signature, Signature, in from, latin1, false);

        var note = this.Repo.Notes.Read(in from);
        Assert.True(note.Message is byte[]);

        var copy = this.Repo.Notes.Create(note.Author, Signature, in to, note.Message is byte[] bytes ? bytes : [], false);

        Assert.Equal(note.Id, copy);
        Assert.Equal(latin1, this.Repo.Notes.Read(in to).Message is byte[] copied ? copied : null);

        var (commit, blob) = this.Repo.Notes.CreateCommit(null, Signature, Signature, in to, latin1.AsSpan(), false);
        Assert.Equal(note.Id, blob);
        Assert.Equal(latin1, this.Repo.Notes.Read(this.LookupCommit(in commit), in to).Message is byte[] fromCommit ? fromCommit : null);
    }

    // A notes reference that isn't a commit makes creation fail too
    [Fact]
    public void CreatingOnANotesReferenceThatIsNotACommitThrows()
    {
        var blob = this.Repo.ObjectDatabase.Write("hello\n"u8, GitObjectType.Blob);
        this.Repo.References.Create("refs/notes/blob", in blob, false);

        Assert.Throws<GitObjectDatabaseException>(() =>
            this.Repo.Notes.Create(Signature, Signature, Id("a65fedf39aefe402d3bb6e24df4d4f5fe4547750"), "x\n", false, "refs/notes/blob"));
        Assert.Throws<GitObjectDatabaseException>(() =>
            this.Repo.Notes.Remove(Signature, Signature, Id("a65fedf39aefe402d3bb6e24df4d4f5fe4547750"), "refs/notes/blob"));

        Assert.Equal(blob, this.Repo.References.NameToId("refs/notes/blob"));
    }

    [Fact]
    public void AnInvalidNotesReferenceNameIsRejected()
    {
        Assert.ThrowsAny<GitException>(() =>
            this.Repo.Notes.Create(Signature, Signature, Id("a65fedf39aefe402d3bb6e24df4d4f5fe4547750"), "x\n", false, "refs/notes/bad..name"));
    }

    [Fact]
    public void NotesCommitsOfAnotherRepositoryAreRejected()
    {
        using var other = GitRepository.Open(Fixture("testrepo.git"), GitRepositoryOpenFlags.Bare);
        var foreign = other.Objects.LookupCommit(other.References.NameToId("refs/notes/fanout"));
        var target = Id("8496071c1b46c854b31185ea97743be6a8774479");

        Assert.Throws<ArgumentException>(() => this.Repo.Notes.CreateCommit(foreign, Signature, Signature, in target, "x\n", true));
        Assert.Throws<ArgumentException>(() => this.Repo.Notes.RemoveCommit(foreign, Signature, Signature, in target));
    }

    // git reads the notes this writes (flat and in an existing fanout)
    [Fact]
    public void GitReadsTheNotes()
    {
        Assert.SkipUnless(GitHttpBackendHandler.IsGitAvailable, "git is not installed");

        this.CreateNote(null, "a65fedf39aefe402d3bb6e24df4d4f5fe4547750", "flat\n");
        this.Repo.Notes.Create(Signature, Signature, Id("8400000000000000000000000000000000000000"), "fanout\n", false, "refs/notes/fanout");

        string path = this.Repo.RepositoryPath!;

        Assert.Equal("flat\n", Git(path, "notes", "show", "a65fedf39aefe402d3bb6e24df4d4f5fe4547750"));
        Assert.Equal("fanout\n", Git(path, "notes", "--ref", "fanout", "show", "8400000000000000000000000000000000000000"));
        Assert.Equal("84c6071c1b46c854b31185ea97743be6a8774479", Git(path, "notes", "--ref", "fanout", "show", "8496071c1b46c854b31185ea97743be6a8774479"));
    }

    private static string Git(string directory, params string[] arguments)
    {
        var info = new ProcessStartInfo("git", ["-C", directory, .. arguments])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        using var process = Process.Start(info)!;
        string output = process.StandardOutput.ReadToEnd();
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();

        Assert.True(process.ExitCode == 0, error);
        return output;
    }
}
