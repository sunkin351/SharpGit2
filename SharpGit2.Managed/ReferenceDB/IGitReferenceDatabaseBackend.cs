namespace SharpGit2.Managed.ReferenceDB;

[Flags]
public enum ReferenceDatabaseBackendInitFlags
{
    IsWorktree = 1,
    ForceHead = 2
}

public interface IGitReferenceDatabaseBackend : IDisposable
{
    void Initialize(string? headTarget, UnixFileMode mode, ReferenceDatabaseBackendInitFlags flags);
    
    /// <summary>
    /// Checks whether a reference exists in the backend.
    /// </summary>
    /// <param name="referenceName">The name of the reference to check.</param>
    /// <returns>
    /// <see langword="true"/> if the reference exists, <see langword="false"/> otherwise.
    /// </returns>
    bool Exists(string referenceName);

    /// <summary>
    /// Looks up a given reference in the backend.
    /// </summary>
    /// <param name="referenceName">The name of the reference to look up.</param>
    /// <returns>
    /// An allocated reference if it's found, <see langword="null"/> otherwise.
    /// </returns>
    GitReference? Lookup(string referenceName);

    IEnumerable<GitReference> EnumerateReferences(string glob);

    IEnumerable<string> EnumerateReferenceNames(string glob);

    void Write(GitReference reference, bool force, GitSignature who, string? message);
    void Write(GitReference reference, bool force, GitSignature who, string? message, string old_target);
    void Write(GitReference reference, bool force, GitSignature who, string? message, in GitObjectID old_target);

    GitReference Rename(string old_name, string new_name, bool force, GitSignature who, string? message);

    void Delete(string referenceName);
    void Delete(string referenceName, string old_target);
    void Delete(string referenceName, in GitObjectID old_target);

    /// <summary>
    /// Asks the backend to compress or optimize its references. How that is done depends on the implementation; an
    /// on-disk database may, for example, pack its loose references.
    /// <br/><br/>
    /// A backend may implement this; if it doesn't, nothing is done.
    /// </summary>
    void Compress();

    /// <summary>
    /// Checks whether a particular reference has a log, which may be empty.
    /// </summary>
    /// <param name="referenceName">The name of the reference.</param>
    /// <returns>
    /// <see langword="true"/> if the reference has a log, <see langword="false"/> otherwise.
    /// </returns>
    bool HasLog(string referenceName);

    void EnsureLog(string referenceName);

    GitReferenceLog ReflogRead(string referenceName);

    void ReflogWrite(GitReferenceLog reflog);

    void ReflogRename(string old_name, string new_name);

    void ReflogDelete(string referenceName);

    object Lock(string referenceName);

    void Unlock(object payload, bool success, bool update_reflog, GitReference? reference, GitSignature? who, string? message);
    void Unlock(object payload, int success, bool update_reflog, GitReference? reference, GitSignature? who, string? message);
}
