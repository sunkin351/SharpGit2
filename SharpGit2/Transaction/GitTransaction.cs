using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

using SharpGit2.Managed.Config;
using SharpGit2.Managed.ReferenceDB;

namespace SharpGit2.Managed.Transaction;

internal enum GitTransationType
{
    None = 0,
    Refs,
    Config
}

internal sealed class GitTransactionNode
{
    internal string Name;
    internal object Payload;
    internal GitReferenceType RefType;
    internal GitObjectID Target_ID;
    internal string? Target_Symbolic;
    internal GitReferenceLog? RefLog;
    internal string? Message;
    internal GitSignature? Signature;
    internal bool Committed, Remove;
}

/// <summary>
/// A set of changes made at once: the locks are taken when it is created, and the changes are written by
/// <see cref="Commit"/>.
/// </summary>
/// <remarks>
/// Disposing the transaction without committing discards the changes and releases the locks.
/// </remarks>
public sealed class GitTransaction : IDisposable
{
    internal readonly GitTransationType Type;
    internal readonly GitRepository? Repo;
    internal readonly GitReferenceDatabase? RefDB;
    internal readonly GitConfig? Config;
    internal readonly object? ConfigData;

    internal readonly Dictionary<string, GitTransactionNode>? Locks;

    // The backend's own transaction, for backends that apply a transaction at once (reftable)
    private readonly IGitReferenceTransaction? _backendTransaction;
    private bool _committed = false;
    private bool _disposed = false;

    internal GitTransaction(GitConfig config, object data)
    {
        this.Type = GitTransationType.Config;
        this.Config = config;
        this.ConfigData = data;
    }

    internal GitTransaction(GitRepository repo)
    {
        this.Type = GitTransationType.Refs;
        this.Repo = repo;
        this.RefDB = repo.ReferenceDatabase;
        this.Locks = new Dictionary<string, GitTransactionNode>();

        if (this.RefDB.Backend is IGitReferenceTransactionBackend backend)
        {
            this._backendTransaction = backend.BeginTransaction();
        }
    }

    internal void LockRef(string refname)
    {
        this.ThrowIfCommitted();

        ArgumentException.ThrowIfNullOrEmpty(refname);

        if (this.RefDB == null || this.Locks == null)
        {
            throw new InvalidOperationException();
        }

        if (this._backendTransaction != null)
        {
            if (this.Locks.ContainsKey(refname))
            {
                throw new ArgumentException($"The reference '{refname}' is already locked by this transaction.", nameof(refname));
            }

            this._backendTransaction.Lock(refname);
            this.Locks.Add(refname, new GitTransactionNode { Name = refname, Payload = null! });
            return;
        }

        var node = new GitTransactionNode
        {
            Name = refname,
            Payload = this.RefDB.Lock(refname)
        };

        try
        {
            this.Locks.Add(refname, node);
        }
        catch
        {
            this.RefDB.Unlock(node.Payload, false, false, null, default, null);
            throw;
        }
    }

    /// <summary>
    /// Releases the transaction's locks. This does <b>not</b> commit: anything not committed by
    /// <see cref="Commit"/> is rolled back.
    /// </summary>
    public void Dispose()
    {
        if (this._disposed)
        {
            return;
        }

        this._disposed = true;

        if (this.Type == GitTransationType.Config)
        {
            if (!this._committed)
            {
                Debug.Assert(this.Config != null);
                Debug.Assert(this.ConfigData != null);

                this.Config.Unlock(this.ConfigData, false);
            }

            return;
        }

        Debug.Assert(this.Locks != null);
        Debug.Assert(this.RefDB != null);

        if (this._backendTransaction != null)
        {
            // Aborts unless committed
            this._backendTransaction.Dispose();
            return;
        }

        // Release the locks that were never committed, including those left behind by a commit that failed halfway.
        foreach (var node in this.Locks.Values)
        {
            if (!node.Committed)
            {
                node.Committed = true;
                this.RefDB.Unlock(node.Payload, false, false, null, default, null);
            }
        }
    }

    internal void SetTarget(string refname, in GitObjectID target, GitSignature? signature, string? message)
    {
        this.ThrowIfCommitted();

        if (this.Locks == null || this.Repo == null)
        {
            throw new InvalidOperationException();
        }

        ArgumentException.ThrowIfNullOrEmpty(refname);

        if (!this.Locks.TryGetValue(refname, out var node))
        {
            ThrowRefnameNotLocked();
        }

        if (signature != null)
        {
            // Validate up front, as the reflog entry is only written when the transaction commits.
            signature.Value.ThrowIfNotWritable(nameof(signature));

            node.Signature = signature;
        }

        node.Signature ??= this.Repo.GetLogSignature();

        if (message != null)
        {
            node.Message = message;
        }

        node.Target_ID = target;
        node.Target_Symbolic = null;
        node.RefType = GitReferenceType.Direct;
    }

    internal void SetSymbolicTarget(string refname, string target, GitSignature? signature, string? message)
    {
        this.ThrowIfCommitted();

        if (this.Locks == null || this.Repo == null)
        {
            throw new InvalidOperationException();
        }

        ArgumentException.ThrowIfNullOrEmpty(refname);
        ArgumentException.ThrowIfNullOrEmpty(target);

        if (!this.Locks.TryGetValue(refname, out var node))
        {
            ThrowRefnameNotLocked();
        }

        if (signature != null)
        {
            // Validate up front, as the reflog entry is only written when the transaction commits.
            signature.Value.ThrowIfNotWritable(nameof(signature));

            node.Signature = signature;
        }

        node.Signature ??= this.Repo.GetLogSignature();

        if (message != null)
        {
            node.Message = message;
        }

        node.Target_ID = default;
        node.Target_Symbolic = target;
        node.RefType = GitReferenceType.Symbolic;
    }

    internal void Remove(string refname)
    {
        this.ThrowIfCommitted();

        if (this.Locks == null)
        {
            throw new InvalidOperationException();
        }

        if (!this.Locks.TryGetValue(refname, out var node))
        {
            ThrowRefnameNotLocked();
        }

        node.Remove = true;
        node.RefType = GitReferenceType.Direct; // The id will be ignored
    }

    internal void SetReflog(string refname, GitReferenceLog reflog)
    {
        this.ThrowIfCommitted();

        if (this.Locks == null)
        {
            throw new InvalidOperationException();
        }

        ArgumentException.ThrowIfNullOrEmpty(refname);
        ArgumentNullException.ThrowIfNull(reflog);

        if (!this.Locks.TryGetValue(refname, out var node))
        {
            ThrowRefnameNotLocked();
        }

        node.RefLog = reflog.Duplicate();
    }

    private static void UpdateTarget(GitReferenceDatabase db, GitTransactionNode node)
    {
        Debug.Assert(db != null);
        Debug.Assert(node != null);

        var reference = node.RefType switch
        {
            GitReferenceType.Direct => GitReference.Create(node.Name, node.Target_ID, null),
            GitReferenceType.Symbolic => GitReference.Create(node.Name, node.Target_Symbolic!),
            _ => throw new InvalidOperationException()
        };

        // The backend consumes the lock whether or not it succeeds, so it must never be released a second time.
        node.Committed = true;

        // A removal need not have a signature.
        var signature = node.Signature ?? default;

        switch (node)
        {
            case { Remove: true }:
                db.Unlock(node.Payload, 2, false, reference, signature, node.Message);
                break;
            case { RefType: GitReferenceType.Direct or GitReferenceType.Symbolic }:
                db.Unlock(node.Payload, true, node.RefLog == null, reference, signature, node.Message);
                break;
            default:
                throw new InvalidOperationException();
        }
    }

    /// <summary>Writes the changes and releases the locks. Does nothing if the transaction was already committed.</summary>
    public void Commit()
    {
        if (this._committed)
        {
            return;
        }

        this._committed = true;

        if (this.Type == GitTransationType.Config)
        {
            Debug.Assert(this.Config != null);
            Debug.Assert(this.ConfigData != null);

            this.Config.Unlock(this.ConfigData, true);
            return;
        }

        Debug.Assert(this.Type == GitTransationType.Refs);
        Debug.Assert(this.Locks != null);
        Debug.Assert(this.RefDB != null);

        if (this._backendTransaction != null)
        {
            var updates = new List<GitReferenceUpdate>(this.Locks.Count);

            foreach (var node in this.Locks.Values)
            {
                node.Committed = true;
                updates.Add(new GitReferenceUpdate(node.Name)
                {
                    NewValue = node.Remove ? null : node.RefType switch
                    {
                        GitReferenceType.Direct => GitReference.Create(node.Name, node.Target_ID, null),
                        GitReferenceType.Symbolic => GitReference.Create(node.Name, node.Target_Symbolic!),
                        _ => null,
                    },
                    Delete = node.Remove,
                    Reflog = node.RefLog,
                    Signature = node.Signature ?? default,
                    Message = node.Message,
                });
            }

            this._backendTransaction.Commit(updates);
            return;
        }

        foreach (var node in this.Locks.Values)
        {
            if (node.RefLog != null)
            {
                Debug.Assert(this.RefDB.Backend != null);
                this.RefDB.Backend.ReflogWrite(node.RefLog);
            }

            if (node.RefType == GitReferenceType.Invalid)
            {
                // The ref was locked but not modified
                node.Committed = true;
                this.RefDB.Unlock(node.Payload, false, false, null, default, null);
            }
            else
            {
                UpdateTarget(this.RefDB, node);
            }
        }
    }

    [DoesNotReturn]
    private static void ThrowRefnameNotLocked()
    {
        throw new ArgumentException("The specified reference was not locked!");
    }

    private void ThrowIfCommitted()
    {
        if (this._committed)
        {
            Throw();
        }

        static void Throw()
        {
            throw new InvalidOperationException("This transaction has been committed and shouldn't be used further.");
        }
    }
}