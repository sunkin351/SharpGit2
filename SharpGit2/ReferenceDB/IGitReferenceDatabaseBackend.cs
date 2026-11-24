namespace SharpGit2.Managed.ReferenceDB;

/// <summary>Options for <see cref="IGitReferenceDatabaseBackend.Initialize"/>.</summary>
[Flags]
public enum ReferenceDatabaseBackendInitFlags
{
    /// <summary>The storage is that of a linked worktree, which shares the references of its main repository.</summary>
    IsWorktree = 1,
    /// <summary>Write HEAD even if it already exists.</summary>
    ForceHead = 2
}

/// <summary>
/// Stores the references and reflogs of a <see cref="GitReferenceDatabase"/>.
/// </summary>
/// <remarks>
/// Reference names given to a backend are full, normalized names, such as <c>refs/heads/main</c>.
/// </remarks>
public interface IGitReferenceDatabaseBackend : IDisposable
{
    /// <summary>Creates the storage of a new repository.</summary>
    /// <param name="headTarget">The reference HEAD points to, or <see langword="null"/> to leave HEAD alone.</param>
    /// <param name="mode">The permissions of the created files and directories (see <see cref="GitRepositoryInitOptions.Mode"/>).</param>
    /// <param name="flags">Options for the initialization.</param>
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

    /// <summary>Enumerates the references whose name matches a glob.</summary>
    /// <param name="glob">A glob pattern such as <c>refs/tags/*</c>, or <see langword="null"/> for all references.</param>
    /// <returns>The references.</returns>
    IEnumerable<GitReference> EnumerateReferences(string glob);

    /// <summary>Enumerates the names of the references that match a glob.</summary>
    /// <param name="glob">A glob pattern such as <c>refs/tags/*</c>, or <see langword="null"/> for all references.</param>
    /// <returns>The full names of the references.</returns>
    IEnumerable<string> EnumerateReferenceNames(string glob);

    /// <summary>Writes a reference, and appends to its reflog as configured.</summary>
    /// <param name="reference">The reference to write.</param>
    /// <param name="force">Whether to overwrite an existing reference.</param>
    /// <param name="who">The identity for the reflog entry.</param>
    /// <param name="message">The reflog message, or <see langword="null"/> for none.</param>
    /// <exception cref="GitExistsException">The reference exists and <paramref name="force"/> is <see langword="false"/>.</exception>
    void Write(GitReference reference, bool force, GitSignature who, string? message);
    /// <summary>Writes a reference, provided it currently is a symbolic reference to <paramref name="old_target"/>.</summary>
    /// <param name="reference">The reference to write.</param>
    /// <param name="force">Whether to overwrite an existing reference.</param>
    /// <param name="who">The identity for the reflog entry.</param>
    /// <param name="message">The reflog message, or <see langword="null"/> for none.</param>
    /// <param name="old_target">The name of the reference it must currently point to.</param>
    /// <exception cref="GitReferenceModifiedException">The reference doesn't point to <paramref name="old_target"/>.</exception>
    void Write(GitReference reference, bool force, GitSignature who, string? message, string old_target);
    /// <summary>Writes a reference, provided it currently points to <paramref name="old_target"/>.</summary>
    /// <param name="reference">The reference to write.</param>
    /// <param name="force">Whether to overwrite an existing reference.</param>
    /// <param name="who">The identity for the reflog entry.</param>
    /// <param name="message">The reflog message, or <see langword="null"/> for none.</param>
    /// <param name="old_target">The id the reference must currently point to.</param>
    /// <exception cref="GitReferenceModifiedException">The reference doesn't point to <paramref name="old_target"/>.</exception>
    void Write(GitReference reference, bool force, GitSignature who, string? message, in GitObjectID old_target);

    /// <summary>Renames a reference, with its reflog.</summary>
    /// <param name="old_name">The current name.</param>
    /// <param name="new_name">The new name.</param>
    /// <param name="force">Whether to overwrite an existing reference named <paramref name="new_name"/>.</param>
    /// <param name="who">The identity for the reflog entry.</param>
    /// <param name="message">The reflog message, or <see langword="null"/> for none.</param>
    /// <returns>The renamed reference.</returns>
    GitReference Rename(string old_name, string new_name, bool force, GitSignature who, string? message);

    /// <summary>Deletes a reference, and its reflog.</summary>
    /// <param name="referenceName">The name of the reference.</param>
    void Delete(string referenceName);
    /// <summary>Deletes a reference, provided it currently is a symbolic reference to <paramref name="old_target"/>.</summary>
    /// <param name="referenceName">The name of the reference.</param>
    /// <param name="old_target">The name of the reference it must currently point to.</param>
    /// <exception cref="GitReferenceModifiedException">The reference doesn't point to <paramref name="old_target"/>.</exception>
    void Delete(string referenceName, string old_target);
    /// <summary>Deletes a reference, provided it currently points to <paramref name="old_target"/>.</summary>
    /// <param name="referenceName">The name of the reference.</param>
    /// <param name="old_target">The id the reference must currently point to.</param>
    /// <exception cref="GitReferenceModifiedException">The reference doesn't point to <paramref name="old_target"/>.</exception>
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

    /// <summary>Makes sure a reference has a reflog, creating an empty one.</summary>
    /// <param name="referenceName">The name of the reference.</param>
    void EnsureLog(string referenceName);

    /// <summary>Reads the reflog of a reference.</summary>
    /// <param name="referenceName">The name of the reference.</param>
    /// <returns>The reflog; empty if the reference has none.</returns>
    GitReferenceLog ReflogRead(string referenceName);

    /// <summary>Writes a reflog, replacing the stored one.</summary>
    /// <param name="reflog">The reflog to write.</param>
    void ReflogWrite(GitReferenceLog reflog);

    /// <summary>Moves the reflog of a reference to another name, replacing any reflog there.</summary>
    /// <param name="old_name">The name of the reference whose reflog is moved.</param>
    /// <param name="new_name">The new name.</param>
    void ReflogRename(string old_name, string new_name);

    /// <summary>Deletes the reflog of a reference, if it has one.</summary>
    /// <param name="referenceName">The name of the reference.</param>
    void ReflogDelete(string referenceName);

    /// <summary>Locks a reference for a transaction, until <see cref="Unlock"/> is called.</summary>
    /// <param name="referenceName">The name of the reference.</param>
    /// <returns>A value identifying the lock, passed back to <see cref="Unlock"/>.</returns>
    object Lock(string referenceName);

    /// <summary>Releases a lock taken by <see cref="Lock"/>, applying the change it was taken for or discarding it.</summary>
    /// <param name="payload">The value <see cref="Lock"/> returned.</param>
    /// <param name="success">0 to discard the change, 2 to delete the reference, any other value to write <paramref name="reference"/>.</param>
    /// <param name="update_reflog">Whether to append to the reflog of the reference.</param>
    /// <param name="reference">The reference to write, or whose name to delete; <see langword="null"/> when discarding.</param>
    /// <param name="signature">The identity for the reflog entry.</param>
    /// <param name="message">The reflog message, or <see langword="null"/> for none.</param>
    void Unlock(
        object payload,
        int success,
        bool update_reflog,
        GitReference? reference,
        GitSignature signature,
        string? message);
}