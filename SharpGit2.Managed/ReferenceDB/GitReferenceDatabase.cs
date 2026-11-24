using System.Diagnostics.CodeAnalysis;

using SharpGit2.Managed.Config;
using SharpGit2.Managed.ReferenceDB.RefTable;

namespace SharpGit2.Managed.ReferenceDB;

/// <summary>How a repository stores its references (the <c>extensions.refStorage</c> setting).</summary>
public enum GitReferenceDatabaseType
{
    /// <summary>Loose files under "refs/" and the "packed-refs" file, with reflogs under "logs/".</summary>
    Files = 1,
    /// <summary>The reftable format, in the "reftable/" directory.</summary>
    Reftable = 2,
}

/// <summary>
/// The references and reflogs of a repository, stored by a backend (<see cref="IGitReferenceDatabaseBackend"/>).
/// </summary>
/// <remarks>
/// Use <see cref="GitRepository.References"/> and <see cref="GitRepository.ReferenceLogs"/> to work with references.
/// </remarks>
public sealed class GitReferenceDatabase : IDisposable
{
    internal const string InvalidHead = Constants.RefsHeadsDir + ".invalid";

    /// <summary>
    /// Creates a new reference database with no backends.
    /// </summary>
    /// <remarks>
    /// Before the reference database can be used for reading and writing, a backend must be set via
    /// <see cref="GitReferenceDatabase.Backend"/>.
    /// </remarks>
    /// <param name="repository">The repository the references belong to.</param>
    public GitReferenceDatabase(GitRepository repository)
    {
        this.Repository = repository;
    }

    /// <summary>The repository the references belong to.</summary>
    public GitRepository Repository { get; }

    private volatile IGitReferenceDatabaseBackend? _backend;

    /// <summary>The backend storing the references; setting it disposes the previous one.</summary>
    /// <exception cref="ObjectDisposedException">The database was disposed.</exception>
    public IGitReferenceDatabaseBackend? Backend
    {
        get => this._backend;
        set
        {
            ObjectDisposedException.ThrowIf(this._disposed, this);

#pragma warning disable CS0420 // Interlocked accesses the volatile field atomically
            Interlocked.Exchange(ref this._backend, value)?.Dispose();
#pragma warning restore CS0420
        }
    }

    private volatile bool _disposed = false;

    /// <summary>
    /// Asks the <see cref="GitReferenceDatabase"/> to compress or optimize its references. How that is done depends on
    /// the implementation; an on-disk database may, for example, pack its loose references.
    /// </summary>
    public void Compress()
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        this.ThrowIfBackendNotSet().Compress();
    }

    internal void Initialize(string? headTarget, UnixFileMode mode, ReferenceDatabaseBackendInitFlags flags)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        this.ThrowIfBackendNotSet().Initialize(headTarget, mode, flags);
    }

    internal bool Exists(string referenceName)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        return this.ThrowIfBackendNotSet().Exists(referenceName);
    }

    internal GitReference Lookup(string referenceName)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        var reference = this.ThrowIfBackendNotSet().Lookup(referenceName)
            ?? throw new GitReferenceNotFoundException($"The reference '{referenceName}' could not be found!");

        reference.Database = this;

        return reference;
    }

    internal bool TryLookup(string referenceName, [NotNullWhen(true)] out GitReference? reference)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        var tmp = this.ThrowIfBackendNotSet().Lookup(referenceName);
        if (tmp != null)
        {
            tmp.Database = this;
            reference = tmp;
            return true;
        }

        reference = null;
        return false;
    }

    internal GitReference? Resolve(string referenceName, int maxDereference, bool throwOnError)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        if (!this.TryLookup(referenceName, out var reference))
        {
            if (throwOnError)
            {
                throw new GitReferenceNotFoundException($"A reference by the name '{referenceName}' does not exist!");
            }

            return null;
        }

        maxDereference = maxDereference < 0
            ? Constants.DefaultReferenceNestingLevel
            : Math.Min(maxDereference, Constants.MaxReferenceNestingLevel);

        for (var nesting = 0; nesting < maxDereference; ++nesting)
        {
            if (reference.ReferenceType == GitReferenceType.Direct)
            {
                return reference;
            }

            if (!this.TryLookup(reference.SymbolicTarget!, out var resolved))
            {
                // A symbolic reference whose target doesn't exist is still returned.
                return reference;
            }

            reference = resolved;
        }

        if (reference.ReferenceType != GitReferenceType.Direct && maxDereference != 0)
        {
            if (throwOnError)
            {
                throw new GitReferenceException("Max nesting level reached before finding direct reference!");
            }

            return null;
        }

        return reference;
    }

    internal GitReference Rename(
        string referenceName,
        string newName,
        bool force,
        GitSignature signature,
        string? logMessage)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        ArgumentException.ThrowIfNullOrWhiteSpace(referenceName);
        ArgumentException.ThrowIfNullOrWhiteSpace(newName);

        signature.ThrowIfNotWritable(nameof(signature));

        var reference = this.ThrowIfBackendNotSet().Rename(referenceName, newName, force, signature, logMessage);

        reference.Database = this;

        return reference;
    }

    internal IEnumerable<GitReference> EnumerateReferences(string? glob)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        return Associate(this, this.ThrowIfBackendNotSet().EnumerateReferences(glob));

        // The reference gets the database of the iterator that produced it.
        static IEnumerable<GitReference> Associate(GitReferenceDatabase database, IEnumerable<GitReference> references)
        {
            foreach (var reference in references)
            {
                reference.Database = database;
                yield return reference;
            }
        }
    }

    internal IEnumerable<string> EnumerateReferenceNames(string? glob)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        return this.ThrowIfBackendNotSet().EnumerateReferenceNames(glob);
    }

    internal void Write(GitReference reference, bool force, GitSignature signature, string? logMessage)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);
        ArgumentNullException.ThrowIfNull(reference);

        signature.ThrowIfNotWritable(nameof(signature));

        reference.Database = this;

        this.ThrowIfBackendNotSet().Write(reference, force, signature, logMessage);
    }

    internal void Write(
        GitReference reference,
        bool force,
        GitSignature signature,
        string? logMessage,
        in GitObjectID oldId)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);
        ArgumentNullException.ThrowIfNull(reference);

        signature.ThrowIfNotWritable(nameof(signature));

        reference.Database = this;

        this.ThrowIfBackendNotSet().Write(reference, force, signature, logMessage, in oldId);
    }

    internal void Write(
        GitReference reference,
        bool force,
        GitSignature signature,
        string? logMessage,
        string oldTarget)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);
        ArgumentNullException.ThrowIfNull(reference);

        signature.ThrowIfNotWritable(nameof(signature));

        reference.Database = this;

        this.ThrowIfBackendNotSet().Write(reference, force, signature, logMessage, oldTarget);
    }

    internal void Delete(string referenceName)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        ArgumentException.ThrowIfNullOrWhiteSpace(referenceName);

        this.ThrowIfBackendNotSet().Delete(referenceName);
    }

    internal void Delete(string referenceName, in GitObjectID directTarget)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        ArgumentException.ThrowIfNullOrWhiteSpace(referenceName);

        this.ThrowIfBackendNotSet().Delete(referenceName, in directTarget);
    }

    internal void Delete(string referenceName, string symbolicTarget)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        ArgumentException.ThrowIfNullOrWhiteSpace(referenceName);

        this.ThrowIfBackendNotSet().Delete(referenceName, symbolicTarget);
    }

    internal GitReferenceLog ReadReferenceLog(string referenceName)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        ArgumentException.ThrowIfNullOrWhiteSpace(referenceName);

        var reflog = this.ThrowIfBackendNotSet().ReflogRead(referenceName);

        // The log read here is attached to the database it is written back to.
        reflog.DB = this;
        return reflog;
    }

    internal void RenameReferenceLog(string oldName, string newName)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        ArgumentException.ThrowIfNullOrWhiteSpace(oldName);
        ArgumentException.ThrowIfNullOrWhiteSpace(newName);

        this.ThrowIfBackendNotSet().ReflogRename(oldName, newName);
    }

    internal void DeleteReferenceLog(string referenceName)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        ArgumentException.ThrowIfNullOrWhiteSpace(referenceName);

        this.ThrowIfBackendNotSet().ReflogDelete(referenceName);
    }

    internal void WriteReferenceLog(GitReferenceLog reflog)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        ArgumentNullException.ThrowIfNull(reflog);

        this.ThrowIfBackendNotSet().ReflogWrite(reflog);
    }

    internal bool ShouldWriteReferenceLog(GitReference reference)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);
        ArgumentNullException.ThrowIfNull(reference);

        int value = this.Repository.Config.ConfigMapLookup(GitConfigMapItem.LogalLRefUpdates);

        // When unset, the default is the opposite of the repository being bare.
        if (value == GitConfigMapValues.LogalLRefUpdatesUnset)
        {
            value = this.Repository.IsBare ? GitConfigMapValues.LogalLRefUpdatesFalse : GitConfigMapValues.LogalLRefUpdatesTrue;
        }

        switch (value)
        {
            case 1: // true
                string refName = reference.ReferenceName;
                return this.HasLog(refName)
                       || refName == Constants.GitHeadFile
                       || refName.StartsWith(Constants.RefsHeadsDir)
                       || refName.StartsWith(Constants.RefsRemotesDir)
                       || refName.StartsWith(Constants.RefsNotesDir);

            case 3: // always
                return true;
            case 0: // false
            case 2: // unset
            default:
                return false;
        }
    }

    internal bool ShouldWriteHeadReferenceLog(GitReference reference)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        ArgumentNullException.ThrowIfNull(reference);

        // A symbolic update doesn't move the commit HEAD points to.
        if (reference.ReferenceType == GitReferenceType.Symbolic)
        {
            return false;
        }

        var head = this.Lookup(Constants.GitHeadFile);

        if (head!.ReferenceType == GitReferenceType.Direct)
        {
            return false;
        }

        var resolved = this.Resolve(head.SymbolicTarget!, -1, false);

        string name;
        if (resolved == null)
        {
            name = head.SymbolicTarget!;
        }
        else if (resolved.ReferenceType == GitReferenceType.Symbolic)
        {
            name = resolved.SymbolicTarget!;
        }
        else
        {
            name = resolved.ReferenceName;
        }

        return reference.ReferenceName == name;
    }

    /// <summary>Checks whether a reference has a reflog, which may be empty.</summary>
    /// <param name="referenceName">The full name of the reference.</param>
    /// <returns><see langword="true"/> if the reference has a reflog.</returns>
    public bool HasLog(string referenceName)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        return this.ThrowIfBackendNotSet().HasLog(referenceName);
    }

    /// <summary>Makes sure a reference has a reflog, creating an empty one, so that its updates are logged.</summary>
    /// <param name="referenceName">The full name of the reference.</param>
    public void EnsureLog(string referenceName)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        this.ThrowIfBackendNotSet().EnsureLog(referenceName);
    }

    internal object Lock(string referenceName)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        return this.ThrowIfBackendNotSet().Lock(referenceName);
    }

    internal void Unlock(
        object payload,
        bool success,
        bool updateReflog,
        GitReference? reference,
        GitSignature signature,
        string? message)
    {
        this.Unlock(payload, success ? 1 : 0, updateReflog, reference, signature, message);
    }

    internal void Unlock(
        object payload,
        int success,
        bool updateReflog,
        GitReference? reference,
        GitSignature signature,
        string? message)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        this.ThrowIfBackendNotSet().Unlock(payload, success, updateReflog, reference, signature, message);
    }


    /// <summary>Disposes the backend.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, true))
        {
            return;
        }

        // The backend used to live in the property's own backing field, so it was never disposed here
#pragma warning disable CS0420
        Interlocked.Exchange(ref this._backend, null)?.Dispose();
#pragma warning restore CS0420
    }

    private IGitReferenceDatabaseBackend ThrowIfBackendNotSet()
    {
        return this.Backend ?? throw new InvalidOperationException("Reference database backend has not been set!");
    }

    /// <summary>
    /// Create a new reference database with the backend of the repository's ref format: loose and packed refs, or
    /// reftables.
    /// </summary>
    /// <param name="repo">The repository</param>
    /// <returns>The created reference database</returns>
    public static GitReferenceDatabase Open(GitRepository repo)
    {
        // The backend for the repository's ref format.
        return new GitReferenceDatabase(repo)
        {
            Backend = repo.ReferenceDatabaseType switch
            {
                GitReferenceDatabaseType.Reftable => new GitReferenceDatabaseReftableBackend(repo),
                _ => new GitReferenceDatabaseFileSystemBackend(repo),
            }
        };
    }
}