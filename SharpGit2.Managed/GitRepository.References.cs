using System.Collections;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

using JetBrains.Annotations;

using SharpGit2.Managed.ReferenceDB;

namespace SharpGit2.Managed;

public partial class GitRepository
{
    /// <summary>The references of the repository.</summary>
    public ReferenceCollection References => new(this);

    // This isn't decorated with anything like `IReadOnlyCollection<T>` because this is backed by the filesystem
    // instead of managed memory.
    /// <summary>
    /// The references of a repository, returned by <see cref="References"/>.
    /// </summary>
    /// <remarks>
    /// Enumerating gives every reference, read from the reference database at that time.
    /// </remarks>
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

        /// <summary>Creates or updates a direct reference.</summary>
        /// <param name="referenceName">The full name of the reference.</param>
        /// <param name="id">The id the reference points to; the object must exist.</param>
        /// <param name="force">Whether to overwrite an existing reference.</param>
        /// <param name="logMessage">The reflog message, or <see langword="null"/> for none.</param>
        /// <returns>The reference.</returns>
        /// <exception cref="GitInvalidReferenceNameException"><paramref name="referenceName"/> is not a valid name.</exception>
        /// <exception cref="ArgumentException">The object <paramref name="id"/> doesn't exist.</exception>
        /// <exception cref="GitExistsException">The reference exists and <paramref name="force"/> is <see langword="false"/>.</exception>
        public GitReference Create(
            string referenceName,
            in GitObjectID id,
            bool force,
            string? logMessage = null)
        {
            return parentRepository.ReferenceCreate(referenceName, in id, force, logMessage);
        }

        /// <summary>Creates or updates a symbolic reference.</summary>
        /// <param name="referenceName">The full name of the reference.</param>
        /// <param name="symbolicTarget">The full name of the reference it points to, which doesn't have to exist.</param>
        /// <param name="force">Whether to overwrite an existing reference.</param>
        /// <param name="logMessage">The reflog message, or <see langword="null"/> for none.</param>
        /// <returns>The reference.</returns>
        /// <exception cref="GitInvalidReferenceNameException">A name is not valid.</exception>
        /// <exception cref="GitExistsException">The reference exists and <paramref name="force"/> is <see langword="false"/>.</exception>
        public GitReference Create(
            string referenceName,
            string symbolicTarget,
            bool force,
            string? logMessage = null)
        {
            return parentRepository.ReferenceCreate(referenceName, symbolicTarget, force, logMessage);
        }

        /// <summary>
        /// Creates or updates a direct reference, provided it currently points to <paramref name="oldId"/> (a compare-and-swap).
        /// </summary>
        /// <param name="referenceName">The full name of the reference.</param>
        /// <param name="id">The id the reference points to; the object must exist.</param>
        /// <param name="force">Whether to overwrite an existing reference.</param>
        /// <param name="oldId">The id the reference must currently point to.</param>
        /// <param name="logMessage">The reflog message, or <see langword="null"/> for none.</param>
        /// <returns>The reference.</returns>
        /// <exception cref="GitReferenceModifiedException">The reference doesn't point to <paramref name="oldId"/>.</exception>
        /// <exception cref="GitExistsException">The reference exists and <paramref name="force"/> is <see langword="false"/>.</exception>
        public GitReference CreateMatching(
            string referenceName,
            in GitObjectID id,
            bool force,
            in GitObjectID oldId,
            string? logMessage = null)
        {
            return parentRepository.ReferenceCreateMatching(referenceName, in id, force, in oldId, logMessage);
        }

        /// <summary>
        /// Creates or updates a symbolic reference, provided it currently points to <paramref name="oldTarget"/> (a compare-and-swap).
        /// </summary>
        /// <param name="referenceName">The full name of the reference.</param>
        /// <param name="symbolicTarget">The full name of the reference it points to.</param>
        /// <param name="force">Whether to overwrite an existing reference.</param>
        /// <param name="oldTarget">The name of the reference it must currently point to.</param>
        /// <param name="logMessage">The reflog message, or <see langword="null"/> for none.</param>
        /// <returns>The reference.</returns>
        /// <exception cref="GitReferenceModifiedException">The reference doesn't point to <paramref name="oldTarget"/>.</exception>
        /// <exception cref="GitExistsException">The reference exists and <paramref name="force"/> is <see langword="false"/>.</exception>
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
        /// Looks up a reference by its full name, without resolving it.
        /// </summary>
        /// <param name="referenceName">The full name of the reference, such as <c>refs/heads/main</c> or <c>HEAD</c>.</param>
        /// <returns>The reference.</returns>
        /// <exception cref="GitReferenceNotFoundException">The reference does not exist.</exception>
        /// <exception cref="GitInvalidReferenceNameException"><paramref name="referenceName"/> is not a valid name.</exception>
        public GitReference Lookup(string referenceName)
        {
            return parentRepository.ReferenceLookup(referenceName);
        }

        /// <summary>Looks up a reference by its full name, without resolving it.</summary>
        /// <param name="referenceName">The full name of the reference, such as <c>refs/heads/main</c> or <c>HEAD</c>.</param>
        /// <param name="reference">The reference.</param>
        /// <returns><see langword="false"/> if the reference doesn't exist, or the name is not valid.</returns>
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

        /// <summary>
        /// Looks up a reference by a short name, the way git does (see <see cref="TryLookupByDwim"/>).
        /// </summary>
        /// <param name="shorthand">The short name, such as <c>main</c>, <c>v1.0</c> or <c>origin/main</c>.</param>
        /// <returns>The resolved reference.</returns>
        /// <exception cref="GitReferenceNotFoundException">No reference matches.</exception>
        /// <exception cref="ArgumentException"><paramref name="shorthand"/> can't form a valid reference name.</exception>
        public GitReference? LookupByDWIM(string shorthand)
        {
            return parentRepository.ReferenceLookupByDWIM(shorthand);
        }

        /// <summary>
        /// Looks up a reference by a short name, the way git does: <paramref name="shorthand"/> is tried as is, then
        /// under <c>refs/</c>, <c>refs/tags/</c>, <c>refs/heads/</c>, <c>refs/remotes/</c>, and as
        /// <c>refs/remotes/&lt;name&gt;/HEAD</c>. The reference found is resolved.
        /// </summary>
        /// <param name="shorthand">The short name, such as <c>main</c>, <c>v1.0</c> or <c>origin/main</c>.</param>
        /// <param name="reference">The resolved reference.</param>
        /// <returns><see langword="false"/> if no reference matches.</returns>
        /// <exception cref="ArgumentException"><paramref name="shorthand"/> can't form a valid reference name.</exception>
        public bool TryLookupByDwim(string shorthand, [NotNullWhen(true)] out GitReference? reference)
        {
            return parentRepository.TryReferenceLookupByDWIM(shorthand, out reference);
        }

        /// <summary>Checks whether a reference exists.</summary>
        /// <param name="referenceName">The full name of the reference.</param>
        /// <returns><see langword="true"/> if the reference exists.</returns>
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

        /// <summary>Deletes a reference, and its reflog.</summary>
        /// <param name="referenceName">The full name of the reference.</param>
        public void Remove(string referenceName)
        {
            parentRepository.ReferenceDelete(referenceName);
        }

        /// <summary>Resolves a reference by its full name to the id it ends up pointing to.</summary>
        /// <param name="referenceName">The full name of the reference.</param>
        /// <param name="id">The id.</param>
        /// <returns><see langword="false"/> if the reference doesn't exist or doesn't resolve to an id (an unborn branch).</returns>
        public bool TryNameToId(string referenceName, out GitObjectID id)
        {
            return parentRepository.ReferenceTryNameToID(referenceName, out id);
        }

        /// <summary>Resolves a reference by its full name to the id it ends up pointing to.</summary>
        /// <param name="referenceName">The full name of the reference.</param>
        /// <returns>The id.</returns>
        /// <exception cref="GitReferenceNotFoundException">
        /// The reference doesn't exist or doesn't resolve to an id (an unborn branch).
        /// </exception>
        public GitObjectID NameToId(string referenceName)
        {
            return parentRepository.ReferenceNameToID(referenceName, true);
        }

        /// <summary>Enumerates all the references.</summary>
        /// <returns>An enumerator over the references.</returns>
        public IEnumerator<GitReference> GetEnumerator()
        {
            return parentRepository.ReferencesEnumerate(null).GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return this.GetEnumerator();
        }

        /// <summary>Enumerates all the references.</summary>
        /// <returns>The references.</returns>
        public IEnumerable<GitReference> EnumerateReferences()
        {
            return parentRepository.ReferencesEnumerate(null);
        }

        /// <summary>Enumerates the references whose name matches a glob.</summary>
        /// <param name="glob">A glob pattern such as <c>refs/tags/v1.*</c>, or <see langword="null"/> for all references.</param>
        /// <returns>The references.</returns>
        public IEnumerable<GitReference> EnumerateReferences(string? glob)
        {
            return parentRepository.ReferencesEnumerate(glob);
        }

        /// <summary>Enumerates the names of all the references.</summary>
        /// <returns>The full names of the references.</returns>
        public IEnumerable<string> EnumerateReferenceNames()
        {
            return parentRepository.ReferencesEnumerateNames(null);
        }

        /// <summary>Enumerates the names of the references that match a glob.</summary>
        /// <param name="glob">A glob pattern such as <c>refs/tags/v1.*</c>, or <see langword="null"/> for all references.</param>
        /// <returns>The full names of the references.</returns>
        public IEnumerable<string> EnumerateReferenceNames(string? glob)
        {
            return parentRepository.ReferencesEnumerateNames(glob);
        }

        /// <summary>Checks whether a reference has a reflog.</summary>
        /// <param name="referenceName">The full name of the reference.</param>
        /// <returns><see langword="true"/> if the reference has a reflog.</returns>
        public bool HasLog(string referenceName)
        {
            return parentRepository.ReferenceHasLog(referenceName);
        }

        /// <summary>Makes sure a reference has a reflog, creating an empty one, so that its updates are logged.</summary>
        /// <param name="referenceName">The full name of the reference.</param>
        public void EnsureLog(string referenceName)
        {
            parentRepository.ReferenceEnsureLog(referenceName);
        }
    }

    /// <summary>The reflogs of the repository.</summary>
    public ReferenceLogCollection ReferenceLogs => new(this);

    /// <summary>The reflogs of a repository, returned by <see cref="ReferenceLogs"/>.</summary>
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