using System.Collections;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

using JetBrains.Annotations;

using SharpGit2.Managed.ReferenceDB;

namespace SharpGit2.Managed;

public partial class GitRepository
{
    public ReferenceCollection References => new(this);

    // This isn't decorated with anything like `IReadOnlyCollection<T>` because this is backed by the filesystem
    // instead of managed memory.
    [PublicAPI]
    public readonly struct ReferenceCollection(GitRepository parentRepository) : IEnumerable<GitReference>
    {
        /// <summary>
        /// Whether any reference exists in this repository. This is an optimization point for <c>IsEmpty()</c>.
        /// </summary>
        /// <returns><see langword="true"/> if any references exist in this repository, otherwise <see langword="false"/></returns>
        public bool Any()
        {
            return parentRepository.ReferencesEnumerateNames(null).Any();
        }

        public GitReference Create(
            string referenceName,
            in GitObjectID id,
            bool force,
            string? logMessage = null)
        {
            return parentRepository.ReferenceCreate(referenceName, in id, force, logMessage);
        }

        public GitReference Create(
            string referenceName,
            string symbolicTarget,
            bool force,
            string? logMessage = null)
        {
            return parentRepository.ReferenceCreate(referenceName, symbolicTarget, force, logMessage);
        }

        public GitReference CreateMatching(
            string referenceName,
            in GitObjectID id,
            bool force,
            in GitObjectID oldId,
            string? logMessage = null)
        {
            return parentRepository.ReferenceCreateMatching(referenceName, in id, force, in oldId, logMessage);
        }

        public GitReference CreateMatching(
            string referenceName,
            string symbolicTarget,
            bool force,
            string oldTarget,
            string? logMessage = null)
        {
            return parentRepository.ReferenceCreateMatching(
                referenceName,
                symbolicTarget,
                force,
                oldTarget,
                logMessage);
        }

        /// <summary>
        /// Looks up a reference by its name.
        /// </summary>
        /// <param name="referenceName"></param>
        /// <returns></returns>
        public GitReference Lookup(string referenceName)
        {
            return parentRepository.ReferenceLookup(referenceName);
        }

        public bool TryLookup(string? referenceName, [NotNullWhen(true)] out GitReference? reference)
        {
            if (referenceName == null)
            {
                reference = null;
                return false;
            }

            return parentRepository.ReferenceTryLookup(referenceName, out reference) && reference != null;
        }

        /// <summary>
        /// Looks up a reference by its name, resolving symbolic references.
        /// </summary>
        /// <param name="referenceName"></param>
        /// <param name="maxDereference"></param>
        /// <returns></returns>
        internal GitReference? LookupResolved(string referenceName, int maxDereference = -1)
        {
            return parentRepository.ReferenceLookupResolved(referenceName, maxDereference);
        }

        public GitReference? LookupByDWIM(string shorthand)
        {
            return parentRepository.ReferenceLookupByDWIM(shorthand);
        }

        /// <summary>
        /// Attempt lookup by "Do what I mean"
        /// </summary>
        /// <param name="shorthand"></param>
        /// <param name="reference"></param>
        /// <returns></returns>
        public bool TryLookupByDwim(string shorthand, [NotNullWhen(true)] out GitReference? reference)
        {
            return parentRepository.TryReferenceLookupByDWIM(shorthand, out reference);
        }

        public bool Exists(string referenceName)
        {
            return parentRepository.ReferenceExists(referenceName);
        }

        internal void UpdateTerminal(
            string referenceName,
            in GitObjectID oid,
            GitSignature? signature,
            string logMessage)
        {
            parentRepository.ReferenceUpdateTerminal(referenceName, oid, signature, logMessage);
        }

        internal void UpdateForCommit(
            GitReference? reference,
            string referenceName,
            in GitObjectID id,
            string? operation)
        {
            parentRepository.ReferenceUpdateForCommit(reference, referenceName, in id, operation);
        }

        public void Remove(string referenceName)
        {
            parentRepository.ReferenceDelete(referenceName);
        }

        public bool TryNameToId(string referenceName, out GitObjectID id)
        {
            return parentRepository.ReferenceTryNameToID(referenceName, out id);
        }

        public GitObjectID NameToId(string referenceName)
        {
            return parentRepository.ReferenceNameToID(referenceName, true);
        }

        public IEnumerator<GitReference> GetEnumerator()
        {
            return parentRepository.ReferencesEnumerate(null).GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return this.GetEnumerator();
        }

        public IEnumerable<GitReference> EnumerateReferences()
        {
            return parentRepository.ReferencesEnumerate(null);
        }

        public IEnumerable<GitReference> EnumerateReferences(string? glob)
        {
            return parentRepository.ReferencesEnumerate(glob);
        }

        public IEnumerable<string> EnumerateReferenceNames()
        {
            return parentRepository.ReferencesEnumerateNames(null);
        }

        public IEnumerable<string> EnumerateReferenceNames(string? glob)
        {
            return parentRepository.ReferencesEnumerateNames(glob);
        }

        public bool HasLog(string referenceName)
        {
            return parentRepository.ReferenceHasLog(referenceName);
        }

        public void EnsureLog(string referenceName)
        {
            parentRepository.ReferenceEnsureLog(referenceName);
        }
    }

    public ReferenceLogCollection ReferenceLogs => new(this);

    public readonly struct ReferenceLogCollection(GitRepository parentRepository)
    {
        /// <summary>
        /// Reads the reflog of a reference; a reference without one gets an empty log.
        /// </summary>
        /// <remarks>
        /// The log is a snapshot: change it with <see cref="GitReferenceLog.Append"/> and
        /// <see cref="GitReferenceLog.Drop"/>, then persist it with <see cref="GitReferenceLog.Write"/>.
        /// </remarks>
        public GitReferenceLog Read(string referenceName)
        {
            return parentRepository.ReferenceDatabase.ReadReferenceLog(referenceName);
        }

        /// <summary>
        /// Moves the reflog of <paramref name="oldName"/> to <paramref name="newName"/>, replacing any reflog there.
        /// Does nothing when <paramref name="oldName"/> has no reflog. The reference itself isn't renamed.
        /// </summary>
        /// <exception cref="GitInvalidReferenceNameException"><paramref name="newName"/> isn't a valid reference name.</exception>
        public void Rename(string oldName, string newName)
        {
            parentRepository.ReferenceDatabase.RenameReferenceLog(oldName, newName);
        }

        /// <summary>
        /// Deletes the reflog of a reference, if it has one. The reference itself isn't deleted.
        /// </summary>
        public void Delete(string referenceName)
        {
            parentRepository.ReferenceDatabase.DeleteReferenceLog(referenceName);
        }
    }

    internal GitReference ReferenceCreate(
        string referenceName,
        in GitObjectID id,
        bool force,
        string? logMessage = null)
    {
        var who = this.GetLogSignature();

        return this.CreateReference(referenceName, in id, force, who, logMessage);
    }

    internal GitReference ReferenceCreate(
        string referenceName,
        string symbolicTarget,
        bool force,
        string? logMessage = null)
    {
        var who = this.GetLogSignature();

        return this.CreateReference(referenceName, symbolicTarget, force, who, logMessage);
    }

    internal GitReference ReferenceCreateMatching(
        string referenceName,
        in GitObjectID id,
        bool force,
        in GitObjectID oldId,
        string? logMessage = null)
    {
        var who = this.GetLogSignature();

        return this.CreateReference(referenceName, in id, force, who, logMessage, in oldId);
    }

    internal GitReference ReferenceCreateMatching(
        string referenceName,
        string symbolicTarget,
        bool force,
        string oldTarget,
        string? logMessage = null)
    {
        var who = this.GetLogSignature();

        return this.CreateReference(referenceName, symbolicTarget, force, who, logMessage, oldTarget);
    }

    internal GitReference ReferenceLookup(string referenceName)
    {
        if (IsPseudoReference(referenceName))
        {
            return this.LookupPseudoReference(referenceName)
                ?? throw new GitReferenceNotFoundException($"The reference '{referenceName}' could not be found!");
        }

        // An invalid name is reported as an invalid reference name, not as not found.
        referenceName = GitReference.ReferenceNormalizeForRepo(this, referenceName, true);

        return this.ReferenceDatabase.Lookup(referenceName);
    }

    internal bool ReferenceTryLookup(string referenceName, out GitReference? reference)
    {
        if (IsPseudoReference(referenceName))
        {
            reference = this.LookupPseudoReference(referenceName);
            return reference != null;
        }

        // An invalid name can't be found
        if (!GitReference.IsReferenceNameValid(referenceName))
        {
            reference = null;
            return false;
        }

        referenceName = GitReference.ReferenceNormalizeForRepo(this, referenceName, true);

        return this.ReferenceDatabase.TryLookup(referenceName, out reference);
    }

    internal static bool IsPseudoReference(string referenceName) => referenceName is "MERGE_HEAD" or "FETCH_HEAD";

    /// <summary>
    /// Pseudorefs aren't stored by the reference backend, as they may hold data that doesn't follow the reference
    /// format; they are read as loose files from the git directory.
    /// </summary>
    private GitReference? LookupPseudoReference(string referenceName)
    {
        // A repository without a git directory has none.
        if (this.GitDirectory is null)
        {
            return null;
        }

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
            : throw new GitReferenceNotFoundException($"no reference found for shorthand '{shorthand}'");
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
        var who = signature ?? this.GetLogSignature();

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
            $"{operation ?? "commit"}{commit.Parents.Length switch { 0 => " (initial)", 1 => "", _ => " (merge)" }}: {commit.GetReflogSummary()}";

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
                throw new GitReferenceNotFoundException($"The reference '{referenceName}' was not found, or did not resolve to an ID (it was unborn)!");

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
        var reference = GitReference.Create(normalized, oid, null);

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
        var reference = GitReference.Create(normalized, oid, null);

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

        var reference = GitReference.Create(normalized, normalizedTarget);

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