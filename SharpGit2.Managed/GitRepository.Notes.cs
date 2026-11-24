using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Text;

using SharpGit2.Managed.Notes;

namespace SharpGit2.Managed;

// Notes.
public partial class GitRepository
{
    /// <summary>
    /// The notes attached to objects; enumerating it gives the notes of the default notes reference (see
    /// <see cref="NoteCollection.GetDefaultReference"/>).
    /// </summary>
    public NoteCollection Notes => new(this);

    /// <summary>The notes attached to the objects of a repository, returned by <see cref="Notes"/>.</summary>
    public readonly struct NoteCollection(GitRepository parentRepository) : IEnumerable<GitNoteEntry>
    {
        /// <summary>
        /// The default notes reference: <c>core.notesRef</c>, else <c>refs/notes/commits</c>. The configuration is read on
        /// every call.
        /// </summary>
        public string GetDefaultReference()
        {
            return parentRepository.NoteGetDefaultReference();
        }

        /// <summary>
        /// Reads the note of an object.
        /// </summary>
        /// <param name="target">The annotated object.</param>
        /// <param name="notesRef">The notes reference; <see langword="null"/> for the default one.</param>
        /// <exception cref="GitNoteNotFoundException">
        /// The notes reference doesn't exist (the inner exception is a <see cref="GitReferenceNotFoundException"/>),
        /// or the object has no note.
        /// </exception>
        public GitNote Read(in GitObjectID target, string? notesRef = null)
        {
            return parentRepository.NoteRead(in target, notesRef);
        }

        /// <summary>
        /// Reads the note of an object (see <see cref="Read(in GitObjectID, string?)"/>), without throwing when there
        /// is none.
        /// </summary>
        /// <returns>
        /// <see langword="false"/> when the notes reference doesn't exist or the object has no note.
        /// </returns>
        public bool TryRead(in GitObjectID target, [NotNullWhen(true)] out GitNote? note, string? notesRef = null)
        {
            return parentRepository.NoteTryRead(in target, notesRef, out note);
        }

        /// <summary>
        /// Reads the note of an object from a notes commit.
        /// </summary>
        /// <param name="notesCommit">The notes commit, which holds the notes in its tree.</param>
        /// <param name="target">The annotated object.</param>
        /// <exception cref="GitNoteNotFoundException">The object has no note.</exception>
        public GitNote Read(GitCommit notesCommit, in GitObjectID target)
        {
            return parentRepository.NoteReadFromCommit(notesCommit, in target);
        }

        /// <summary>
        /// Adds a note to an object: the note is added to the tree of the notes reference's commit in a new notes commit,
        /// and the reference is moved to it (or created).
        /// </summary>
        /// <remarks>
        /// The note is added without fanout directories (existing ones are kept and used), the commit message is
        /// <c>Notes added by SharpGit2</c>, and the reference is updated without checking that it
        /// didn't move in the meantime.
        /// </remarks>
        /// <param name="author">The author of the notes commit.</param>
        /// <param name="committer">The committer of the notes commit.</param>
        /// <param name="target">The object to annotate.</param>
        /// <param name="message">The contents of the note, written as UTF-8.</param>
        /// <param name="force">Whether an existing note of the object is replaced.</param>
        /// <param name="notesRef">The notes reference; <see langword="null"/> for the default one.</param>
        /// <returns>The blob of the note.</returns>
        /// <exception cref="GitNoteExistsException">
        /// The object already has a note, and <paramref name="force"/> is <see langword="false"/>.
        /// </exception>
        public GitObjectID Create(
            GitSignature author,
            GitSignature committer,
            in GitObjectID target,
            string message,
            bool force,
            string? notesRef = null)
        {
            return parentRepository.NoteCreate(author, committer, in target, message, force, notesRef);
        }

        /// <summary>
        /// Adds a note with raw contents to an object, like <see cref="Create(GitSignature, GitSignature, in GitObjectID, string, bool, string?)"/>;
        /// for contents that aren't UTF-8 (copying a note read as bytes, for example).
        /// </summary>
        /// <inheritdoc cref="Create(GitSignature, GitSignature, in GitObjectID, string, bool, string?)"/>
        public GitObjectID Create(
            GitSignature author,
            GitSignature committer,
            in GitObjectID target,
            ReadOnlySpan<byte> message,
            bool force,
            string? notesRef = null)
        {
            return parentRepository.NoteCreate(author, committer, in target, message, force, notesRef);
        }

        /// <summary>
        /// Creates a notes commit that adds a note to an object. No reference is updated.
        /// </summary>
        /// <param name="parent">
        /// The notes commit to add the note to, which becomes the parent; <see langword="null"/> to start a new notes
        /// history.
        /// </param>
        /// <returns>The new notes commit and the blob of the note.</returns>
        /// <inheritdoc cref="Create(GitSignature, GitSignature, in GitObjectID, string, bool, string?)"/>
        /// <param name="author">The author of the notes commit.</param>
        /// <param name="committer">The committer of the notes commit.</param>
        /// <param name="target">The object to annotate.</param>
        /// <param name="message">The contents of the note, written as UTF-8.</param>
        /// <param name="force">Whether an existing note of the object is replaced.</param>
        public (GitObjectID Commit, GitObjectID Blob) CreateCommit(
            GitCommit? parent,
            GitSignature author,
            GitSignature committer,
            in GitObjectID target,
            string message,
            bool force)
        {
            return parentRepository.NoteCreateCommit(parent, author, committer, in target, message, force);
        }

        /// <summary>
        /// Creates a notes commit that adds a note with raw contents to an object, like
        /// <see cref="CreateCommit(GitCommit?, GitSignature, GitSignature, in GitObjectID, string, bool)"/>.
        /// </summary>
        /// <inheritdoc cref="CreateCommit(GitCommit?, GitSignature, GitSignature, in GitObjectID, string, bool)"/>
        public (GitObjectID Commit, GitObjectID Blob) CreateCommit(
            GitCommit? parent,
            GitSignature author,
            GitSignature committer,
            in GitObjectID target,
            ReadOnlySpan<byte> message,
            bool force)
        {
            return parentRepository.NoteCreateCommit(parent, author, committer, in target, message, force);
        }

        /// <summary>
        /// Removes the note of an object: a new notes commit without the note, and the notes reference is moved to it.
        /// </summary>
        /// <remarks>
        /// Emptied fanout directories stay in the notes tree (as empty trees), and the commit message is
        /// <c>Notes removed by SharpGit2</c>.
        /// </remarks>
        /// <param name="author">The author of the notes commit.</param>
        /// <param name="committer">The committer of the notes commit.</param>
        /// <param name="target">The annotated object.</param>
        /// <param name="notesRef">The notes reference; <see langword="null"/> for the default one.</param>
        /// <exception cref="GitNoteNotFoundException">
        /// The notes reference doesn't exist (the inner exception is a <see cref="GitReferenceNotFoundException"/>),
        /// or the object has no note.
        /// </exception>
        public void Remove(GitSignature author, GitSignature committer, in GitObjectID target, string? notesRef = null)
        {
            parentRepository.NoteRemove(author, committer, in target, notesRef);
        }

        /// <summary>
        /// Creates a notes commit that removes the note of an object. No reference is updated.
        /// </summary>
        /// <param name="notesCommit">The notes commit to remove the note from, which becomes the parent.</param>
        /// <returns>The new notes commit.</returns>
        /// <exception cref="GitNoteNotFoundException">The object has no note.</exception>
        /// <inheritdoc cref="Remove"/>
        /// <param name="author">The author of the notes commit.</param>
        /// <param name="committer">The committer of the notes commit.</param>
        /// <param name="target">The annotated object.</param>
        public GitObjectID RemoveCommit(GitCommit notesCommit, GitSignature author, GitSignature committer, in GitObjectID target)
        {
            return parentRepository.NoteRemoveCommit(notesCommit, author, committer, in target);
        }

        /// <summary>
        /// The notes of a notes reference, in the order of their paths in the notes tree.
        /// </summary>
        /// <param name="notesRef">The notes reference; <see langword="null"/> for the default one.</param>
        /// <exception cref="GitNoteNotFoundException">
        /// The notes reference doesn't exist (thrown by this call, not when enumerating).
        /// </exception>
        public IEnumerable<GitNoteEntry> Enumerate(string? notesRef = null)
        {
            return parentRepository.NoteEnumerate(notesRef);
        }

        /// <summary>
        /// The notes of a notes commit.
        /// </summary>
        public IEnumerable<GitNoteEntry> Enumerate(GitCommit notesCommit)
        {
            return parentRepository.NoteEnumerate(notesCommit);
        }

        /// <exception cref="GitNoteNotFoundException">The default notes reference doesn't exist.</exception>
        public IEnumerator<GitNoteEntry> GetEnumerator()
        {
            return parentRepository.NoteEnumerate((string?)null).GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
    }

    /// <summary>
    /// Implements <see cref="NoteCollection.GetDefaultReference"/>.
    /// </summary>
    internal string NoteGetDefaultReference() => GitNotes.GetDefaultReference(this);

    /// <summary>
    /// Implements <see cref="NoteCollection.Read(in GitObjectID, string?)"/>.
    /// </summary>
    internal GitNote NoteRead(in GitObjectID target, string? notesRef) => GitNotes.Read(this, in target, notesRef);

    /// <summary>
    /// Implements <see cref="NoteCollection.TryRead"/>.
    /// </summary>
    internal bool NoteTryRead(in GitObjectID target, string? notesRef, [NotNullWhen(true)] out GitNote? note)
    {
        return GitNotes.TryRead(this, in target, notesRef, out note);
    }

    /// <summary>
    /// Implements <see cref="NoteCollection.Read(GitCommit, in GitObjectID)"/>.
    /// </summary>
    internal GitNote NoteReadFromCommit(GitCommit notesCommit, in GitObjectID target)
    {
        this.ThrowIfNotOwned(notesCommit, nameof(notesCommit));

        return GitNotes.ReadFromCommit(this, notesCommit, in target);
    }

    /// <summary>
    /// Implements <see cref="NoteCollection.Create(GitSignature, GitSignature, in GitObjectID, string, bool, string?)"/>.
    /// </summary>
    internal GitObjectID NoteCreate(GitSignature author, GitSignature committer, in GitObjectID target, string message, bool force, string? notesRef)
    {
        ArgumentNullException.ThrowIfNull(message);

        return GitNotes.Create(this, author, committer, in target, Encoding.UTF8.GetBytes(message), force, notesRef);
    }

    /// <summary>
    /// Implements <see cref="NoteCollection.Create(GitSignature, GitSignature, in GitObjectID, ReadOnlySpan{byte}, bool, string?)"/>.
    /// </summary>
    internal GitObjectID NoteCreate(GitSignature author, GitSignature committer, in GitObjectID target, ReadOnlySpan<byte> message, bool force, string? notesRef)
    {
        return GitNotes.Create(this, author, committer, in target, message, force, notesRef);
    }

    /// <summary>
    /// Implements <see cref="NoteCollection.CreateCommit(GitCommit?, GitSignature, GitSignature, in GitObjectID, string, bool)"/>.
    /// </summary>
    internal (GitObjectID Commit, GitObjectID Blob) NoteCreateCommit(
        GitCommit? parent,
        GitSignature author,
        GitSignature committer,
        in GitObjectID target,
        string message,
        bool force)
    {
        ArgumentNullException.ThrowIfNull(message);

        return this.NoteCreateCommit(parent, author, committer, in target, Encoding.UTF8.GetBytes(message), force);
    }

    /// <summary>
    /// Implements <see cref="NoteCollection.CreateCommit(GitCommit?, GitSignature, GitSignature, in GitObjectID, ReadOnlySpan{byte}, bool)"/>.
    /// </summary>
    internal (GitObjectID Commit, GitObjectID Blob) NoteCreateCommit(
        GitCommit? parent,
        GitSignature author,
        GitSignature committer,
        in GitObjectID target,
        ReadOnlySpan<byte> message,
        bool force)
    {
        if (parent != null)
        {
            this.ThrowIfNotOwned(parent, nameof(parent));
        }

        return GitNotes.CommitCreate(this, parent, author, committer, in target, message, force);
    }

    /// <summary>
    /// Implements <see cref="NoteCollection.Remove"/>.
    /// </summary>
    internal void NoteRemove(GitSignature author, GitSignature committer, in GitObjectID target, string? notesRef)
    {
        GitNotes.Remove(this, author, committer, in target, notesRef);
    }

    /// <summary>
    /// Implements <see cref="NoteCollection.RemoveCommit"/>.
    /// </summary>
    internal GitObjectID NoteRemoveCommit(GitCommit notesCommit, GitSignature author, GitSignature committer, in GitObjectID target)
    {
        this.ThrowIfNotOwned(notesCommit, nameof(notesCommit));

        return GitNotes.CommitRemove(this, notesCommit, author, committer, in target);
    }

    /// <summary>
    /// Implements <see cref="NoteCollection.Enumerate(string?)"/>.
    /// </summary>
    internal IEnumerable<GitNoteEntry> NoteEnumerate(string? notesRef) => GitNotes.Enumerate(this, notesRef);

    /// <summary>
    /// Implements <see cref="NoteCollection.Enumerate(GitCommit)"/>.
    /// </summary>
    internal IEnumerable<GitNoteEntry> NoteEnumerate(GitCommit notesCommit)
    {
        this.ThrowIfNotOwned(notesCommit, nameof(notesCommit));

        return GitNotes.EnumerateCommit(this, notesCommit);
    }
}
