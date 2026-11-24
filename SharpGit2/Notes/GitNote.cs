using JetBrains.Annotations;

namespace SharpGit2.Managed.Notes;

/// <summary>
/// The message of a note (see <see cref="GitNote.Message"/>): a <see cref="string"/> when the note's bytes are valid
/// UTF-8, otherwise the raw bytes, exactly as stored.
/// </summary>
/// <remarks>
/// Notes have no encoding header, so the bytes are decoded strictly as UTF-8: invalid bytes are never replaced, and
/// the message is either a faithful <see cref="string"/> or the original bytes. The whole note is kept, including
/// any NUL bytes, as git does.
/// </remarks>
public union GitNoteMessage(string, byte[]);

/// <summary>A note: a blob attached to an object through a notes reference.</summary>
[PublicAPI]
public sealed class GitNote
{
    internal GitNote(in GitObjectID id, GitSignature author, GitSignature committer, GitNoteMessage message)
    {
        this.Id = id;
        this.Author = author;
        this.Committer = committer;
        this.Message = message;
    }

    /// <summary>The blob that holds the note.</summary>
    public GitObjectID Id { get; }

    /// <summary>The author of the notes commit the note was read from.</summary>
    public GitSignature Author { get; }

    /// <summary>The committer of the notes commit the note was read from.</summary>
    public GitSignature Committer { get; }

    /// <summary>The contents of the note (see <see cref="GitNoteMessage"/>).</summary>
    public GitNoteMessage Message { get; }
}

/// <summary>
/// A note in a notes tree, as returned when the notes of a tree are enumerated.
/// </summary>
/// <param name="NoteId">The blob that holds the note.</param>
/// <param name="AnnotatedId">The object the note is attached to.</param>
[PublicAPI]
public readonly record struct GitNoteEntry(GitObjectID NoteId, GitObjectID AnnotatedId);
