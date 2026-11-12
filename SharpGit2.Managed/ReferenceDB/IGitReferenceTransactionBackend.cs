namespace SharpGit2.Managed.ReferenceDB;

/// <summary>
/// A reference database backend whose transactions apply all their updates at once, instead of locking each
/// reference separately.
/// </summary>
/// <remarks>
/// <see cref="Transaction.GitTransaction"/> uses this instead of the per-reference
/// <see cref="IGitReferenceDatabaseBackend.Lock"/>/<see cref="IGitReferenceDatabaseBackend.Unlock"/> pair when a
/// backend provides it. The reftable backend needs it: it writes a transaction as a single table while holding the
/// stack's lock, which per-reference unlocking can't express.
/// </remarks>
internal interface IGitReferenceTransactionBackend
{
    /// <summary>Starts a transaction; disposing it without committing aborts it.</summary>
    IGitReferenceTransaction BeginTransaction();
}

/// <summary>A transaction of an <see cref="IGitReferenceTransactionBackend"/>.</summary>
internal interface IGitReferenceTransaction : IDisposable
{
    /// <summary>Locks the reference for this transaction. Throws when another writer holds the lock.</summary>
    void Lock(string referenceName);

    /// <summary>
    /// Applies the updates of locked references and releases the locks. Either all updates are applied or none.
    /// </summary>
    void Commit(IReadOnlyList<GitReferenceUpdate> updates);
}

/// <summary>One locked reference's part of a transaction.</summary>
internal sealed record GitReferenceUpdate(string ReferenceName)
{
    /// <summary>The new value; null leaves the reference as it is (or deletes it with <see cref="Delete"/>).</summary>
    public GitReference? NewValue { get; init; }

    public bool Delete { get; init; }

    /// <summary>Replaces the reference's reflog. A new value then adds no reflog entry of its own.</summary>
    public GitReferenceLog? Reflog { get; init; }

    /// <summary>Whether a new value adds a reflog entry (when reflogs are written for the reference at all).</summary>
    public bool UpdateReflog { get; init; } = true;

    public GitSignature Signature { get; init; }

    public string? Message { get; init; }
}
