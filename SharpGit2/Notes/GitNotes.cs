using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Unicode;

using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Notes;

/// <summary>Reads and writes notes: blobs attached to objects through a notes reference.</summary>
/// <remarks>
/// A notes reference points at a commit whose tree maps the hex id of each annotated object to the blob of its note,
/// either flat (<c>4a202b34...</c>) or split into "fanout" directories of two hex digits (<c>4a/202b34...</c>).
/// </remarks>
internal static class GitNotes
{
    // The notes reference used when none is given and core.notesRef isn't set
    internal const string DefaultReference = "refs/notes/commits";

    // Message of the note commit made when a note is added
    internal const string DefaultMessageAdd = "Notes added by SharpGit2";

    // Message of the note commit made when a note is removed
    internal const string DefaultMessageRemove = "Notes removed by SharpGit2";

    // Message of the exception for an object that has no note
    private const string NoteNotFoundMessage = "note could not be found";

    /// <summary>The notes reference used by default: <c>core.notesRef</c>, else
    /// <c>refs/notes/commits</c>.</summary>
    internal static string GetDefaultReference(GitRepository repo)
    {
        return repo.Config.GetString("core.notesref") ?? DefaultReference;
    }

    /// <summary>Reads the note attached to <paramref name="target"/>. Throws when the notes reference or the note is
    /// missing.</summary>
    internal static GitNote Read(GitRepository repo, in GitObjectID target, string? notesRef)
    {
        var commit = RetrieveNoteCommit(repo, notesRef, out _);

        return ReadFromCommit(repo, commit, in target);
    }

    /// <summary><see cref="Read"/> that returns <see langword="false"/> instead of throwing when the notes reference
    /// doesn't exist, or the object has no note.</summary>
    internal static bool TryRead(GitRepository repo, in GitObjectID target, string? notesRef, [NotNullWhen(true)] out GitNote? note)
    {
        if (!TryRetrieveNoteCommit(repo, notesRef, out _, out var commit))
        {
            note = null;
            return false;
        }

        return TryNoteLookup(repo, commit, in target, out note);
    }

    /// <summary>Reads the note of an object from the given notes commit. Throws when there is no note.</summary>
    internal static GitNote ReadFromCommit(GitRepository repo, GitCommit notesCommit, in GitObjectID target)
    {
        if (!TryNoteLookup(repo, notesCommit, in target, out var note))
        {
            throw new GitNoteNotFoundException(NoteNotFoundMessage);
        }

        return note;
    }

    /// <summary>
    /// Enumerates the notes under a notes reference. The notes commit is looked up right away, so a missing notes
    /// reference throws here rather than when enumerating.
    /// </summary>
    internal static IEnumerable<GitNoteEntry> Enumerate(GitRepository repo, string? notesRef)
    {
        var commit = RetrieveNoteCommit(repo, notesRef, out _);

        return EnumerateCommit(repo, commit);
    }

    /// <summary>Enumerates the notes in the tree of a notes commit.</summary>
    internal static IEnumerable<GitNoteEntry> EnumerateCommit(GitRepository repo, GitCommit notesCommit)
    {
        var tree = notesCommit.GetTree();

        return Iterate(repo, tree);

        static IEnumerable<GitNoteEntry> Iterate(GitRepository repo, GitTree tree)
        {
            // Every blob (and gitlink) of the tree, recursively, in path order
            var options = new GitIteratorOptions { ObjectIdType = repo.ObjectIdType };
            var iterator = GitIterator.ForTree(tree, in options);

            foreach (var entry in iterator.Enumerate())
            {
                // Entries that aren't notes are skipped, as git does: a path that isn't a note has no annotated object id.
                if (TryProcessEntryPath(repo, entry.Path, out var annotatedId))
                {
                    yield return new GitNoteEntry(entry.Id, annotatedId);
                }
            }
        }
    }

    /// <summary>
    /// Adds the note to the notes commit of <paramref name="notesRefIn"/> (or starts one) and points the reference at
    /// the new notes commit.
    /// </summary>
    /// <returns>The blob of the note.</returns>
    internal static GitObjectID Create(
        GitRepository repo,
        GitSignature author,
        GitSignature committer,
        in GitObjectID target,
        ReadOnlySpan<byte> note,
        bool allowNoteOverwrite,
        string? notesRefIn)
    {
        // A missing notes reference starts a new notes history
        TryRetrieveNoteCommit(repo, notesRefIn, out string notesRef, out var existingNotesCommit);

        var (commitId, blobId) = CommitCreate(repo, existingNotesCommit, author, committer, in target, note, allowNoteOverwrite);

        repo.ReferenceCreate(notesRef, in commitId, true, null);

        return blobId;
    }

    /// <summary>
    /// Creates a notes commit with the note added to the tree of <paramref name="parent"/> (and
    /// <paramref name="parent"/> as its parent); no reference is updated.
    /// </summary>
    internal static (GitObjectID Commit, GitObjectID Blob) CommitCreate(
        GitRepository repo,
        GitCommit? parent,
        GitSignature author,
        GitSignature committer,
        in GitObjectID target,
        ReadOnlySpan<byte> note,
        bool allowNoteOverwrite)
    {
        string targetHex = target.ToString();
        var tree = parent?.GetTree();

        return NoteWrite(repo, author, committer, note, tree, targetHex, parent, allowNoteOverwrite);
    }

    /// <summary>
    /// Removes the note from the notes commit of <paramref name="notesRefIn"/> and points the reference at the new
    /// notes commit.
    /// </summary>
    internal static void Remove(
        GitRepository repo,
        GitSignature author,
        GitSignature committer,
        in GitObjectID target,
        string? notesRefIn)
    {
        var existingNotesCommit = RetrieveNoteCommit(repo, notesRefIn, out string notesRef);

        var newNotesCommit = CommitRemove(repo, existingNotesCommit, author, committer, in target);

        repo.ReferenceCreate(notesRef, in newNotesCommit, true, null);
    }

    /// <summary>
    /// Creates a notes commit with the note removed from the tree of <paramref name="notesCommit"/> (and
    /// <paramref name="notesCommit"/> as its parent); no reference is updated.
    /// </summary>
    internal static GitObjectID CommitRemove(
        GitRepository repo,
        GitCommit notesCommit,
        GitSignature author,
        GitSignature committer,
        in GitObjectID target)
    {
        string targetHex = target.ToString();
        var tree = notesCommit.GetTree();

        var treeAfterRemoval = ManipulateNoteInTree(
            repo, tree, null, targetHex, 0, RemoveNoteInTreeExists, RemoveNoteInTreeNotFound);

        return repo.CommitCreate(
            author, committer, DefaultMessageRemove, (GitTree)repo.ObjectLookup(in treeAfterRemoval, GitObjectType.Tree),
            null, [notesCommit]);
    }

    /// <summary>Writes the note as a blob, and creates a notes commit that holds it.</summary>
    private static (GitObjectID Commit, GitObjectID Blob) NoteWrite(
        GitRepository repo,
        GitSignature author,
        GitSignature committer,
        ReadOnlySpan<byte> note,
        GitTree? commitTree,
        string target,
        GitCommit? parent,
        bool allowNoteOverwrite)
    {
        // TODO: should we apply filters?
        // create note object
        var blobId = repo.ObjectDatabase.Write(note, GitObjectType.Blob);

        var treeId = ManipulateNoteInTree(
            repo, commitTree, blobId, target, 0,
            allowNoteOverwrite ? InsertNoteInTreeNotFound : InsertNoteInTreeExists,
            InsertNoteInTreeNotFound);

        var tree = (GitTree)repo.ObjectLookup(in treeId, GitObjectType.Tree);

        var commitId = parent == null
            ? repo.CommitCreate(author, committer, DefaultMessageAdd, tree, null, [])
            : repo.CommitCreate(author, committer, DefaultMessageAdd, tree, null, [parent]);

        return (commitId, blobId);
    }

    /// <summary>
    /// The callbacks of <see cref="ManipulateNoteInTree"/>: one for a level where the note exists, one for a level where
    /// it's missing. They return the rewritten tree, or throw where a note already exists or is missing.
    /// </summary>
    private delegate GitObjectID NoteTreeCallback(
        GitRepository repo,
        GitTree? parent,
        GitObjectID? noteId,
        string annotatedObjectHex,
        int fanout);

    /// <summary>
    /// Finds the level of <paramref name="parent"/> that holds the object's note (or would hold it), lets a callback
    /// rewrite that level, and rewrites the fanout directories above it.
    /// </summary>
    /// <returns>The rewritten tree.</returns>
    private static GitObjectID ManipulateNoteInTree(
        GitRepository repo,
        GitTree? parent,
        GitObjectID? noteId,
        string annotatedObjectHex,
        int fanout,
        NoteTreeCallback noteExists,
        NoteTreeCallback noteNotFound)
    {
        switch (FindSubtreeInCurrentLevel(repo, parent, annotatedObjectHex, fanout, out var subtree))
        {
            case SubtreeSearchResult.Exists:
                return noteExists(repo, parent, noteId, annotatedObjectHex, fanout);
            case SubtreeSearchResult.NotFound:
                return noteNotFound(repo, parent, noteId, annotatedObjectHex, fanout);
        }

        // An existing fanout directory was found, so search one level deeper
        var newSubtree = ManipulateNoteInTree(
            repo, subtree, noteId, annotatedObjectHex, fanout + 2, noteExists, noteNotFound);

        return TreeWrite(repo, parent, newSubtree, annotatedObjectHex.Substring(fanout, 2), GitFileMode.Tree);
    }

    // Removes the note's entry from the level where it exists
    private static GitObjectID RemoveNoteInTreeExists(GitRepository repo, GitTree? parent, GitObjectID? noteId, string annotatedObjectHex, int fanout)
    {
        return TreeWrite(repo, parent, null, annotatedObjectHex[fanout..], 0);
    }

    // Throws: the object has no note to remove
    private static GitObjectID RemoveNoteInTreeNotFound(GitRepository repo, GitTree? parent, GitObjectID? noteId, string annotatedObjectHex, int fanout)
    {
        throw new GitNoteNotFoundException($"object '{annotatedObjectHex}' has no note");
    }

    // Throws: the object already has a note, and overwriting isn't allowed
    private static GitObjectID InsertNoteInTreeExists(GitRepository repo, GitTree? parent, GitObjectID? noteId, string annotatedObjectHex, int fanout)
    {
        throw new GitNoteExistsException($"note for '{annotatedObjectHex}' exists already");
    }

    // Inserts the note's blob into the tree at this level
    private static GitObjectID InsertNoteInTreeNotFound(GitRepository repo, GitTree? parent, GitObjectID? noteId, string annotatedObjectHex, int fanout)
    {
        // There's no fanout directory at this level, so the entry goes here
        return TreeWrite(repo, parent, noteId, annotatedObjectHex[fanout..], GitFileMode.Blob);
    }

    /// <summary>
    /// Returns <paramref name="sourceTree"/> with the entry inserted (or, without <paramref name="objectId"/>,
    /// removed).
    /// </summary>
    private static GitObjectID TreeWrite(
        GitRepository repo,
        GitTree? sourceTree,
        GitObjectID? objectId,
        string treeEntryName,
        GitFileMode attributes)
    {
        var builder = new GitTree.Builder(repo, sourceTree);

        if (objectId is { } id)
        {
            builder.Insert(treeEntryName, in id, attributes);
        }
        else if (!builder.Remove(treeEntryName))
        {
            // Unreachable: the entry was just found
            throw new GitTreeException("failed to remove entry: file isn't in the tree");
        }

        return builder.Write();
    }

    /// <summary>
    /// Retrieves the notes commit for callers that need the commit: a missing notes reference throws
    /// <see cref="GitNoteNotFoundException"/>.
    /// </summary>
    internal static GitCommit RetrieveNoteCommit(GitRepository repo, string? notesRefIn, out string notesRef)
    {
        if (!TryRetrieveNoteCommit(repo, notesRefIn, out notesRef, out var commit))
        {
            throw new GitNoteNotFoundException(
                $"the notes reference '{notesRef}' does not exist",
                new GitReferenceNotFoundException($"reference '{notesRef}' not found"));
        }

        return commit;
    }

    /// <summary>
    /// Retrieves the notes commit: <see langword="false"/> when the notes reference doesn't exist (or doesn't resolve
    /// to an id).
    /// </summary>
    /// <remarks>
    /// A reference that resolves to an object that isn't a commit throws the object lookup's error instead of returning
    /// <see langword="false"/>.
    /// </remarks>
    internal static bool TryRetrieveNoteCommit(
        GitRepository repo,
        string? notesRefIn,
        out string notesRef,
        [NotNullWhen(true)] out GitCommit? commit)
    {
        // The default reference applies when no notes reference is given
        notesRef = notesRefIn ?? GetDefaultReference(repo);

        // Resolve the reference to an id
        if (!repo.ReferenceTryNameToID(notesRef, out var id))
        {
            commit = null;
            return false;
        }

        commit = (GitCommit)repo.ObjectLookup(in id, GitObjectType.Commit);
        return true;
    }

    /// <summary>
    /// Looks up the note of an object in the tree of a notes commit: <see langword="false"/> when the object has no note.
    /// </summary>
    private static bool TryNoteLookup(GitRepository repo, GitCommit notesCommit, in GitObjectID target, [NotNullWhen(true)] out GitNote? note)
    {
        string targetHex = target.ToString();
        var tree = notesCommit.GetTree();
        int fanout = 0;

        if (!TryFindSubtree(repo, tree, targetHex, ref fanout, out var subtree)
            || !TryFindBlob(subtree, targetHex.AsSpan(fanout), out var blobId))
        {
            note = null;
            return false;
        }

        var blob = (GitBlob)repo.ObjectLookup(in blobId, GitObjectType.Blob);

        note = NoteNew(in blobId, notesCommit, blob);
        return true;
    }

    /// <summary>Creates a note from its blob, with the author and committer of the notes commit.</summary>
    private static GitNote NoteNew(in GitObjectID noteId, GitCommit commit, GitBlob blob)
    {
        // The whole blob is kept, including any NUL bytes, as git does.
        var content = blob.GetRawContent().Span;

        GitNoteMessage message = Utf8.IsValid(content) ? Encoding.UTF8.GetString(content) : content.ToArray();

        return new GitNote(in noteId, commit.Author, commit.Committer, message);
    }

    /// <summary>The result of <see cref="FindSubtreeInCurrentLevel"/>.</summary>
    internal enum SubtreeSearchResult
    {
        /// <summary>A fanout directory for the object was found.</summary>
        Found,

        /// <summary>The note's blob is at this level.</summary>
        Exists,

        /// <summary>Neither a fanout directory nor the note was found.</summary>
        NotFound,
    }

    /// <summary>
    /// Looks in <paramref name="parent"/> for the fanout directory of the object (the two hex digits at
    /// <paramref name="fanout"/>) or for its note (the rest of the hex id).
    /// </summary>
    internal static SubtreeSearchResult FindSubtreeInCurrentLevel(
        GitRepository repo,
        GitTree? parent,
        string annotatedObjectHex,
        int fanout,
        out GitTree? subtree)
    {
        subtree = null;

        if (parent == null)
        {
            return SubtreeSearchResult.NotFound;
        }

        var rest = annotatedObjectHex.AsSpan(fanout);

        for (int i = 0; i < parent.EntryCount; i++)
        {
            var entry = parent[i];
            var name = entry.FileNameBytes.AsSpan();

            if (!IsHex(name))
            {
                continue;
            }

            // rest may be shorter than two digits; nothing matches then
            if (entry.IsTree && name.Length == 2 && rest.Length >= 2 && name[0] == rest[0] && name[1] == rest[1])
            {
                subtree = (GitTree)repo.ObjectLookup(in entry.ObjectId, GitObjectType.Tree);
                return SubtreeSearchResult.Found;
            }

            // Not a directory: check whether this entry is the note's blob
            if (EqualsAscii(name, rest))
            {
                return SubtreeSearchResult.Exists;
            }
        }

        return SubtreeSearchResult.NotFound;
    }

    /// <summary>
    /// Finds the tree that holds the note's blob, with <paramref name="fanout"/> moved past the fanout directories on
    /// the way.
    /// </summary>
    private static bool TryFindSubtree(
        GitRepository repo,
        GitTree root,
        string target,
        ref int fanout,
        [NotNullWhen(true)] out GitTree? tree)
    {
        while (true)
        {
            switch (FindSubtreeInCurrentLevel(repo, root, target, fanout, out var subtree))
            {
                case SubtreeSearchResult.Exists:
                    tree = root;
                    return true;
                case SubtreeSearchResult.NotFound:
                    tree = null;
                    return false;
            }

            fanout += 2;
            root = subtree!;
        }
    }

    /// <summary>Finds the entry of the note's blob in a tree.</summary>
    private static bool TryFindBlob(GitTree tree, ReadOnlySpan<char> target, out GitObjectID blobId)
    {
        for (int i = 0; i < tree.EntryCount; i++)
        {
            var entry = tree[i];

            if (EqualsAscii(entry.FileNameBytes.AsSpan(), target))
            {
                // found matching note object - return
                blobId = entry.ObjectId;
                return true;
            }
        }

        blobId = default;
        return false;
    }

    /// <summary>
    /// Gets the annotated object of a note from the note's path, with the fanout slashes removed. <see langword="false"/>
    /// when the path isn't a note's (a non-hex character, or the wrong length).
    /// </summary>
    private static bool TryProcessEntryPath(GitRepository repo, string entryPath, out GitObjectID annotatedId)
    {
        var idType = repo.ObjectIdType;
        Span<char> hex = stackalloc char[GitObjectID.MaxHexSize];
        int length = 0;

        foreach (char c in entryPath)
        {
            if (c == '/')
            {
                continue;
            }

            if (!char.IsAsciiHexDigit(c) || length == idType.HexSize)
            {
                // This is not a note entry
                annotatedId = default;
                return false;
            }

            hex[length++] = c;
        }

        if (length != idType.HexSize)
        {
            // This is not a note entry
            annotatedId = default;
            return false;
        }

        annotatedId = GitObjectID.Parse(hex[..length], idType);
        return true;
    }

    // Whether the name consists only of hex digits
    private static bool IsHex(ReadOnlySpan<byte> name)
    {
        foreach (byte b in name)
        {
            if (!char.IsAsciiHexDigit((char)b))
            {
                return false;
            }
        }

        return true;
    }

    // Compares a tree entry name with (ASCII) hex digits
    private static bool EqualsAscii(ReadOnlySpan<byte> name, ReadOnlySpan<char> hex)
    {
        if (name.Length != hex.Length)
        {
            return false;
        }

        for (int i = 0; i < name.Length; i++)
        {
            if (name[i] != hex[i])
            {
                return false;
            }
        }

        return true;
    }
}
