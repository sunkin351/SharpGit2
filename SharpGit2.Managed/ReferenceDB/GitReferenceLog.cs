using System.Collections;
using System.Runtime.InteropServices;

namespace SharpGit2.Managed.ReferenceDB;

/// <summary>
/// An entry of a reference log: the reference moving from <see cref="OldId"/> to <see cref="NewId"/>.
/// </summary>
public struct GitReferenceLogEntry
{
    internal GitObjectID oldId;
    internal GitObjectID newId;
    internal GitSignature committer;
    internal string? message;

    /// <summary>
    /// The id the reference pointed to before the change; the zero id when it didn't exist.
    /// </summary>
    public readonly GitObjectID OldId => this.oldId;

    /// <summary>The id the reference points to after the change.</summary>
    public readonly GitObjectID NewId => this.newId;

    /// <summary>Who made the change, and when.</summary>
    public readonly GitSignature Committer => this.committer;

    /// <summary>The log message, or <see langword="null"/> when there is none.</summary>
    public readonly string? Message => this.message;
}

/// <summary>
/// An in-memory reference log, read with <see cref="GitRepository.ReferenceLogCollection.Read(string)"/>.
/// </summary>
/// <remarks>
/// The indexer and the enumeration are newest first: index 0 is the most recent entry. Changes made with
/// <see cref="Append"/> and <see cref="Drop"/> are only persisted by <see cref="Write"/>.
/// </remarks>
public sealed class GitReferenceLog : IReadOnlyList<GitReferenceLogEntry>
{
    internal const string RefLogDir = "logs/";
    internal const UnixFileMode DirMode = (UnixFileMode)0x1ff; /*0777*/
    internal const UnixFileMode FileMode = (UnixFileMode)0x1B6; /*0666*/

    /// <summary>The database the log was read from and is written back to.</summary>
    internal GitReferenceDatabase? DB;

    /// <summary>The name of the reference the log belongs to.</summary>
    public string ReferenceName { get; }

    internal readonly GitObjectIDType ObjectIdType;

    /// <summary>The entries, oldest first (the on-disk order); the public view is reversed.</summary>
    internal readonly List<GitReferenceLogEntry> Entries = new();

    internal GitReferenceLog(string referenceName, GitObjectIDType objectIdType)
    {
        // "HEAD" (and other one-level references) have reflogs too
        GitReference.ThrowIfInvalidReferenceName(referenceName, GitReferenceFormat.AllowOneLevel);

        this.ReferenceName = referenceName;
        this.ObjectIdType = objectIdType;
    }

    /// <summary>The number of entries.</summary>
    public int Count => this.Entries.Count;

    /// <summary>
    /// The entry at <paramref name="index"/>, where 0 is the newest entry.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">There is no entry at <paramref name="index"/>.</exception>
    public GitReferenceLogEntry this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, this.Entries.Count);

            return this.Entries[InverseIndex(index)];
        }
    }

    /// <summary>
    /// Adds an entry moving the reference from the current value of the newest entry (or the zero id) to
    /// <paramref name="newId"/>. Newlines in <paramref name="message"/> are replaced with spaces. It's only
    /// persisted by <see cref="Write"/>.
    /// </summary>
    public void Append(in GitObjectID newId, GitSignature committer, string? message)
    {
        ArgumentNullException.ThrowIfNull(committer);

        GitReferenceLogEntry entry = default;
        entry.committer = committer;
        // Newlines would break the one-entry-per-line format, so they're replaced with spaces
        entry.message = message?.Replace('\n', ' ');
        entry.oldId = this.Entries.Count == 0 ? new GitObjectID(this.ObjectIdType) : this.Entries[^1].newId;
        entry.newId = newId;

        this.Entries.Add(entry);
    }

    /// <summary>
    /// Removes the entry at <paramref name="index"/> (0 is the newest entry). It's only persisted by <see cref="Write"/>.
    /// </summary>
    /// <param name="index">The index of the entry to remove, newest first.</param>
    /// <param name="rewritePreviousEntry">
    /// <see langword="true"/> to keep the history consistent: the entry after the removed one gets its old id from the
    /// entry before it (or the zero id when the oldest entry was removed).
    /// </param>
    /// <exception cref="GitReferenceNotFoundException">There is no entry at <paramref name="index"/>.</exception>
    public void Drop(int index, bool rewritePreviousEntry)
    {
        int count = this.Entries.Count;

        if ((uint)index >= (uint)count)
        {
            throw new GitReferenceNotFoundException($"no reflog entry at index {index}");
        }

        this.Entries.RemoveAt(InverseIndex(index, count));

        if (!rewritePreviousEntry)
        {
            return;
        }

        // Nothing to rewrite when removing the newest entry, or the oldest one
        if (index == 0 || count == 1)
        {
            return;
        }

        // The entry that was newer than the removed one
        int newer = InverseIndex(index - 1);

        if (index == count - 1)
        {
            // The oldest entry has just been removed: clear the old id of the new oldest entry
            CollectionsMarshalRef(newer).oldId = new GitObjectID(this.ObjectIdType);
            return;
        }

        CollectionsMarshalRef(newer).oldId = this.Entries[InverseIndex(index)].newId;
    }

    /// <summary>
    /// Writes the log back to the reference database it was read from, replacing the stored one.
    /// </summary>
    public void Write()
    {
        if (this.DB is null)
        {
            throw new InvalidOperationException("The reference log isn't attached to a reference database");
        }

        this.DB.WriteReferenceLog(this);
    }

    /// <summary>Enumerates the entries newest first, like the indexer.</summary>
    public IEnumerator<GitReferenceLogEntry> GetEnumerator()
    {
        for (int i = this.Entries.Count - 1; i >= 0; --i)
        {
            yield return this.Entries[i];
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();

    private int InverseIndex(int index) => InverseIndex(index, this.Entries.Count);

    // Converts between newest-first indices and positions in the oldest-first list
    private static int InverseIndex(int index, int count) => count - 1 - index;

    private ref GitReferenceLogEntry CollectionsMarshalRef(int listIndex)
        => ref CollectionsMarshal.AsSpan(this.Entries)[listIndex];

    internal GitReferenceLog Duplicate()
    {
        var newObj = new GitReferenceLog(this.ReferenceName, this.ObjectIdType)
        {
            DB = this.DB
        };

        newObj.Entries.AddRange(this.Entries);

        return newObj;
    }
}
