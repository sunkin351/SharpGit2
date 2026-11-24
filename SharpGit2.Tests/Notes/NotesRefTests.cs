namespace SharpGit2.Managed.Tests.Notes;

/// <summary>
/// Tests of the notes reference.
/// </summary>
public class NotesRefTests : SharpGit2RepositoryTestBase
{
    public NotesRefTests()
    {
        this.InitSandbox(nameof(NotesRefTests), null, "testrepo.git");
    }

    [Fact]
    public void ConfigCoreNotesRef()
    {
        var repo = this.Repository!;
        var signature = new GitSignature("alice", "alice@example.com", DateTimeOffset.Now);
        var oid = GitObjectID.Parse("8496071c1b46c854b31185ea97743be6a8774479");

        repo.Config.Set("core.notesRef", "refs/notes/mydefaultnotesref");

        var noteId = repo.Notes.Create(signature, signature, in oid, "test123test\n", false);

        var note = repo.Notes.Read(in oid);
        Assert.Equal("test123test\n", note.Message is string m ? m : null);
        Assert.Equal(noteId, note.Id);

        note = repo.Notes.Read(in oid, "refs/notes/mydefaultnotesref");
        Assert.Equal("test123test\n", note.Message is string m2 ? m2 : null);
        Assert.Equal(noteId, note.Id);

        Assert.Equal("refs/notes/mydefaultnotesref", repo.Notes.GetDefaultReference());

        repo.Config.DeleteEntry("core.notesRef");

        Assert.Equal("refs/notes/commits", repo.Notes.GetDefaultReference());
    }
}
