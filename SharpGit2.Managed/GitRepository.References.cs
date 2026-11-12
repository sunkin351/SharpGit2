using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

using SharpGit2.Managed.ReferenceDB;

namespace SharpGit2.Managed;

public partial class GitRepository
{
    internal GitReference ReferenceCreate(
        string referenceName,
        in GitObjectID id,
        bool force,
        string? logMessage = null)
    {
        var who = GitReference.LogSignature(this);

        return this.CreateReference(referenceName, in id, force, who, logMessage);
    }

    internal GitReference ReferenceCreate(
        string referenceName,
        string symbolicTarget,
        bool force,
        string? logMessage = null)
    {
        var who = GitReference.LogSignature(this);

        return this.CreateReference(referenceName, symbolicTarget, force, who, logMessage);
    }

    internal GitReference ReferenceCreateMatching(
        string referenceName,
        in GitObjectID id,
        bool force,
        in GitObjectID oldId,
        string? logMessage = null)
    {
        var who = GitReference.LogSignature(this);

        return this.CreateReference(referenceName, in id, force, who, logMessage, in oldId);
    }

    internal GitReference ReferenceCreateMatching(
        string referenceName,
        string symbolicTarget,
        bool force,
        string oldTarget,
        string? logMessage = null)
    {
        var who = GitReference.LogSignature(this);

        return this.CreateReference(referenceName, symbolicTarget, force, who, logMessage, oldTarget);
    }

    internal GitReference ReferenceLookup(string referenceName)
    {
        if (IsPseudoReference(referenceName))
        {
            return this.LookupPseudoReference(referenceName)
                ?? throw new GitReferenceNotFoundException($"The reference '{referenceName}' could not be found!");
        }

        return this.ReferenceDatabase.Lookup(referenceName);
    }

    internal bool ReferenceTryLookup(string referenceName, out GitReference? reference)
    {
        if (IsPseudoReference(referenceName))
        {
            reference = this.LookupPseudoReference(referenceName);
            return reference != null;
        }

        return this.ReferenceDatabase.TryLookup(referenceName, out reference);
    }

    internal static bool IsPseudoReference(string referenceName) => referenceName is "MERGE_HEAD" or "FETCH_HEAD";

    /// <summary>
    /// Pseudorefs aren't stored by the reference backend, as they may hold data that doesn't follow the reference
    /// format; they are read as loose files from the git directory.
    /// </summary>
    private GitReference? LookupPseudoReference(string referenceName)
    {
        var reference = GitReferenceDatabaseFileSystemBackend.LookupLoose(this.GitDirectory, referenceName, this.ObjectIdType);

        if (reference != null)
        {
            reference.Database = this.ReferenceDatabase;
        }

        return reference;
    }

    private static readonly (string?, string?)[] _dwimformatters = [
        (null, null),
        (Constants.RefsDir, null),
        (Constants.RefsTagsDir, null),
        (Constants.RefsHeadsDir, null),
        (Constants.RefsRemotesDir, null),
        (Constants.RefsRemotesDir, "/" + Constants.GitHeadFile)
    ];

    internal bool TryReferenceLookupByDWIM(ReadOnlySpan<char> shorthand, [NotNullWhen(true)] out GitReference? reference)
    {
        ReadOnlySpan<char> name = shorthand.IsEmpty ? Constants.GitHeadFile : shorthand;

        Span<char> buffer = stackalloc char[128];

        bool foundValid = false;
        foreach ((string? before, string? after) in _dwimformatters)
        {
            var interpolate = new DefaultInterpolatedStringHandler(0, 3, null, buffer);
            interpolate.AppendFormatted(before);
            interpolate.AppendFormatted(name);
            interpolate.AppendFormatted(after);

            if (!GitReference.IsReferenceNameValid(interpolate.Text))
            {
                buffer.Clear();
                continue;
            }

            foundValid = true;
            var tmp = this.ReferenceLookupResolved(interpolate.ToStringAndClear());

            if (tmp != null)
            {
                reference = tmp;
                return true;
            }
        }

        if (!foundValid)
        {
            throw new ArgumentException($"Could not use '{name}' as a valid reference name!");
        }

        reference = null;
        return false;
    }

    internal GitReference ReferenceLookupByDWIM(ReadOnlySpan<char> shorthand)
    {
        return this.TryReferenceLookupByDWIM(shorthand, out var reference)
            ? reference
            : throw new GitReferenceException($"DWIM shorthand {shorthand} could not be resolved to a valid reference!");
    }

    internal GitReference? ReferenceLookupResolved(string referenceName, int maxDereference = -1)
    {
        if (IsPseudoReference(referenceName))
        {
            return this.LookupPseudoReference(referenceName);
        }

        referenceName = GitReference.ReferenceNormalizeForRepo(this, referenceName, true);

        var reference = this.ReferenceDatabase.Resolve(referenceName, maxDereference, false);

        return maxDereference != 0 && reference is { ReferenceType: GitReferenceType.Symbolic } ? null : reference;
    }

    internal bool ReferenceExists(string referenceName)
    {
        return this.ReferenceDatabase.Exists(referenceName);
    }

    internal void ReferenceUpdateTerminal(
        string referenceName,
        in GitObjectID oid,
        GitSignature? signature,
        string logMessage)
    {
        var who = signature ?? GitReference.LogSignature(this);

        var database = this.ReferenceDatabase;

        var reference = database.Resolve(referenceName, -1, false);

        if (reference == null) // not found
        {
            this.CreateReference(referenceName, in oid, false, who, logMessage);
            return;
        }

        if (reference.ReferenceType == GitReferenceType.Symbolic)
        {
            this.CreateReference(reference.SymbolicTarget!, in oid, false, who, logMessage);
        }
        else
        {
            this.CreateReference(reference.ReferenceName, in oid, true, who, logMessage, in reference.DirectTarget);
        }
    }

    internal void ReferenceUpdateForCommit(
        GitReference? reference,
        string referenceName,
        in GitObjectID id,
        string? operation)
    {
        var commit = (GitCommit)this.ObjectLookup(in id, GitObjectType.Commit);
        var reflogMessage =
            $"{operation ?? "commit"}{commit.Parents.Length switch { 0 => " (initial)", 1 => "", _ => " (merge)" }}: {commit.Message}";

        var who = commit.Committer;

        if (reference != null)
        {
            if (reference.ReferenceType != GitReferenceType.Direct)
            {
                throw new InvalidOperationException("Cannot set OID on symbolic reference!");
            }

            this.CreateReference(reference.ReferenceName, in id, true, who, reflogMessage, in reference.DirectTarget);
        }
        else
        {
            this.ReferenceUpdateTerminal(referenceName, in id, who, reflogMessage);
        }
    }

    internal void ReferenceDelete(string referenceName)
    {
        this.ReferenceDatabase.Delete(referenceName);
    }

    internal IEnumerable<GitReference> ReferencesEnumerate(string? glob)
    {
        return this.ReferenceDatabase.EnumerateReferences(glob);
    }

    internal IEnumerable<string> ReferencesEnumerateNames(string? glob)
    {
        return this.ReferenceDatabase.EnumerateReferenceNames(glob);
    }

    internal bool ReferenceHasLog(string referenceName)
    {
        return this.ReferenceDatabase.HasLog(referenceName);
    }

    internal void ReferenceEnsureLog(string referenceName)
    {
        this.ReferenceDatabase.EnsureLog(referenceName);
    }

    internal bool ReferenceTryNameToID(string referenceName, out GitObjectID id)
    {
        var reference = this.ReferenceLookupResolved(referenceName);

        if (reference != null)
        {
            id = reference.DirectTarget;
            return true;
        }

        id = default;
        return false;
    }

    internal GitObjectID ReferenceNameToID(string referenceName, bool throwIfNotFound)
    {
        var reference = this.ReferenceLookupResolved(referenceName);

        if (reference == null)
        {
            if (throwIfNotFound)
                throw new GitReferenceException("Reference name was not found, or did not resolve to an ID (it was unborn)!");

            return default(GitObjectID) with { IdType = this.ObjectIdType };
        }

        Debug.Assert(reference.ReferenceType == GitReferenceType.Direct);

        return reference.DirectTarget;
    }

    private GitReference CreateReference(
        string referenceName,
        in GitObjectID oid,
        bool force,
        GitSignature signature,
        string? logMessage)
    {
        string normalized = GitReference.ReferenceNormalizeForRepo(this, referenceName, true);

        this.ValidateObjectID(in oid);
        var reference = new GitReference(normalized, oid, null);

        this.ReferenceDatabase.Write(reference, force, signature, logMessage);

        return reference;
    }

    private GitReference CreateReference(
        string referenceName,
        in GitObjectID oid,
        bool force,
        GitSignature signature,
        string? logMessage,
        in GitObjectID oldId)
    {
        string normalized = GitReference.ReferenceNormalizeForRepo(this, referenceName, true);

        this.ValidateObjectID(in oid);
        var reference = new GitReference(normalized, oid, null);

        this.ReferenceDatabase.Write(reference, force, signature, logMessage, oldId);

        return reference;
    }

    private GitReference CreateReference(
        string referenceName,
        string symbolicTarget,
        bool force,
        GitSignature signature,
        string? logMessage,
        string? oldTarget = null)
    {
        string normalized = GitReference.ReferenceNormalizeForRepo(this, referenceName, true);
        string normalizedTarget = GitReference.ReferenceNormalizeForRepo(this, symbolicTarget, GitOptions.StrictSymbolicReferenceCreation);

        var reference = new GitReference(normalized, normalizedTarget);

        var database = this.ReferenceDatabase;

        if (oldTarget == null)
        {
            database.Write(reference, force, signature, logMessage);
        }
        else
        {
            database.Write(reference, force, signature, logMessage, oldTarget);
        }

        return reference;
    }

    private void ValidateObjectID(in GitObjectID oid)
    {
        if (!this.IsValidObjectId(in oid, GitObjectType.Any))
        {
            throw new ArgumentException("Target OID for the reference doesn't exist in this repository!");
        }
    }
}