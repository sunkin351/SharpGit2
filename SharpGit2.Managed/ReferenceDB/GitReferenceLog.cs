using System.Diagnostics.CodeAnalysis;

namespace SharpGit2.Managed.ReferenceDB;

internal struct GitReferenceLogEntry
{
    internal GitObjectID ObjectID_Old;
    internal GitObjectID ObjectID_Current;
    internal GitSignature Committer;
    internal string? Message;
}

public sealed class GitReferenceLog
{
    internal const string RefLogDir = "logs/";
    internal const UnixFileMode DirMode = (UnixFileMode)0x1ff; /*0777*/
    internal const UnixFileMode FileMode = (UnixFileMode)0x1B6; /*0666*/

    internal GitReferenceDatabase DB;

    public required string ReferenceName
    {
        get;
        set
        {
            // "HEAD" (and other one-level references) have reflogs too
            GitReference.ThrowIfInvalidReferenceName(value, GitReferenceFormat.AllowOneLevel);
            field = value;
        }
    }

    internal GitObjectIDType ObjectIdType;
    internal readonly List<GitReferenceLogEntry> Entries = new();

    public GitReferenceLog()
    {
    }

    [SetsRequiredMembers]
    internal GitReferenceLog(string referenceName, GitObjectIDType objectIdType)
    {
        this.ReferenceName = referenceName;
        this.ObjectIdType = objectIdType;
    }

    /// <summary>
    /// Adds an entry moving the reference from the current value of the newest entry (or the zero id) to
    /// <paramref name="newId"/>. It's only written by WriteReferenceLog.
    /// </summary>
    internal void Append(in GitObjectID newId, GitSignature committer, string? message)
    {
        GitReferenceLogEntry entry = default;
        entry.Committer = committer;
        // Newlines would break the one-entry-per-line format, so they're replaced with spaces
        entry.Message = message?.Replace('\n', ' ');
        entry.ObjectID_Old = this.Entries.Count == 0 ? new GitObjectID(this.ObjectIdType) : this.Entries[^1].ObjectID_Current;
        entry.ObjectID_Current = newId;

        this.Entries.Add(entry);
    }

    internal GitReferenceLog Duplicate()
    {
        var newObj = new GitReferenceLog()
        {
            ReferenceName = this.ReferenceName
        };

        newObj.Entries.AddRange(this.Entries);

        return newObj;
    }
}