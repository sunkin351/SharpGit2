using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.ReferenceDB.RefTable;

/// <summary>
/// The reftable reference backend: references and reflogs live in a stack of tables in
/// "&lt;commondir&gt;/reftable", per-worktree references of a worktree in "&lt;gitdir&gt;/reftable".
/// </summary>
/// <remarks>
/// Transactions work like git's reftable backend: a transaction locks the stacks of its
/// references and writes all of its updates as one table per stack when it commits.
/// </remarks>
internal sealed class GitReferenceDatabaseReftableBackend : IGitReferenceDatabaseBackend, IGitReferenceTransactionBackend
{
    private enum StackKind
    {
        Main,
        Worktree,
    }

    private readonly GitRepository repository;

    // The write options only set the lock timeout
    private readonly ReftableWriteOptions writeOptions = new() { LockTimeoutMilliseconds = 100 };

    // Idle stacks; a stack in use is taken out, so concurrent users load their own
    private ReftableStack? mainStack;
    private ReftableStack? worktreeStack;
    private volatile bool disposed;

    /// <summary>Creates the backend.</summary>
    public GitReferenceDatabaseReftableBackend(GitRepository repository)
    {
        // Namespaces aren't supported yet
        if (repository.Namespace != null)
        {
            throw new GitReferenceException("reftable backend does not support namespaces");
        }

        this.repository = repository;
    }

    // A repository without a git directory always uses the files backend
    private string MainDirectory => Path.Combine(this.repository.CommonDirectory ?? this.repository.RepositoryPath!, "reftable");

    private string WorktreeDirectory => Path.Combine(this.repository.RepositoryPath!, "reftable");

    #region Stacks

    // The worktree stack only exists in worktrees; elsewhere per-worktree references live in the main stack
    private StackKind Effective(StackKind kind) => kind == StackKind.Worktree && !this.repository.IsWorktree ? StackKind.Main : kind;

    private static StackKind KindFor(string referenceName) =>
        GitReferenceDatabaseFileSystemBackend.IsPerWorktreeRef(referenceName) ? StackKind.Worktree : StackKind.Main;

    private ref ReftableStack? Slot(StackKind kind) => ref kind == StackKind.Main ? ref this.mainStack : ref this.worktreeStack;

    /// <summary>Takes the stack out of the backend, up to date.</summary>
    private ReftableStack TakeStack(StackKind kind)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        kind = this.Effective(kind);

        var stack = Interlocked.Exchange(ref this.Slot(kind), null);

        if (stack != null)
        {
            try
            {
                stack.Reload();
            }
            catch (ReftableException e)
            {
                stack.Dispose();
                throw Translate(e, "failed reloading stack");
            }

            return stack;
        }

        var options = new ReftableStackOptions { IdType = this.repository.ObjectIdType, SuppressDeletions = true };

        try
        {
            return ReftableStack.Open(kind == StackKind.Main ? this.MainDirectory : this.WorktreeDirectory, options);
        }
        catch (ReftableException e)
        {
            throw Translate(e, "failed loading stack");
        }
    }

    /// <summary>Returns a stack for reuse unless another one took its place.</summary>
    private void ReturnStack(StackKind kind, ReftableStack? stack)
    {
        if (stack == null)
        {
            return;
        }

        if (this.disposed || Interlocked.CompareExchange(ref this.Slot(this.Effective(kind)), stack, null) != null)
        {
            stack.Dispose();
        }
    }

    private T WithStack<T>(string referenceName, Func<ReftableStack, T> action)
    {
        var kind = KindFor(referenceName);
        var stack = this.TakeStack(kind);

        try
        {
            return action(stack);
        }
        finally
        {
            this.ReturnStack(kind, stack);
        }
    }

    // Adds a table to the reference's stack, translating the library's errors
    private void AddTable(string referenceName, Action<ReftableStack, ReftableWriter> writeTable) => this.WithStack(referenceName, stack =>
    {
        try
        {
            stack.Add(writer => writeTable(stack, writer), this.writeOptions);
        }
        catch (ReftableException e)
        {
            throw Translate(e, "failed stack update");
        }

        return 0;
    });

    /// <summary>Maps the reftable library's errors to the matching exceptions.</summary>
    internal static GitException Translate(ReftableException e, string message)
    {
        string text = $"{message}: {e.Message}";

        return e.Error switch
        {
            ReftableError.NotExist => new GitReferenceNotFoundException(text, e),

            ReftableError.Lock => new GitReferenceLockedException(text, e),
            ReftableError.Outdated => new GitReferenceModifiedException(text, e),
            _ => new GitReferenceException(text, e),
        };
    }

    #endregion

    #region Records

    private GitReference ReferenceFromRecord(ReftableRefRecord record) => record.Kind switch
    {
        ReftableRefValueType.SymRef => GitReference.Create(record.RefName, record.SymbolicTarget!),
        ReftableRefValueType.Val1 => GitReference.Create(record.RefName, record.Value, null),
        ReftableRefValueType.Val2 => GitReference.Create(record.RefName, record.Value, record.TargetValue),
        _ => throw new GitReferenceException($"invalid reftable record for '{record.RefName}'"),
    };

    private static bool TryReadRef(ReftableStack stack, string name, [NotNullWhen(true)] out ReftableRefRecord? record)
    {
        try
        {
            return stack.TryReadRef(name, out record);
        }
        catch (ReftableException e)
        {
            throw Translate(e, "failed reading reference");
        }
    }

    private enum RefCheck
    {
        Match,
        Modified,
        NotFound,
    }

    /// <summary>
    /// Compares a reference with an expected value. A zero ID matches a missing
    /// reference; no expectation at all always matches.
    /// </summary>
    /// <summary>
    /// The outcomes of a failed check: the reference is missing, or it has a different value.
    /// </summary>
    private static void ThrowIfNotMatch(RefCheck check, string name)
    {
        switch (check)
        {
            case RefCheck.NotFound:
                throw new GitReferenceNotFoundException($"reference '{name}' not found");
            case RefCheck.Modified:
                throw new GitReferenceModifiedException("old reference value does not match");
        }
    }

    private static RefCheck CheckRef(ReftableStack stack, string name, GitObjectID? expectedId, string? expectedTarget)
    {
        if (expectedId == null && expectedTarget == null)
        {
            return RefCheck.Match;
        }

        if (!TryReadRef(stack, name, out var record))
        {
            return expectedId is { IsZero: true } ? RefCheck.Match : RefCheck.NotFound;
        }

        bool hasId = record.Kind is ReftableRefValueType.Val1 or ReftableRefValueType.Val2;

        if (expectedId != null && !hasId)
        {
            return RefCheck.Modified;
        }

        if (expectedTarget != null && record.Kind != ReftableRefValueType.SymRef)
        {
            return RefCheck.Modified;
        }

        if (expectedId != null && !GitObjectID.Equals(record.Value, expectedId.Value))
        {
            return RefCheck.Modified;
        }

        if (expectedTarget != null && record.SymbolicTarget != expectedTarget)
        {
            return RefCheck.Modified;
        }

        return RefCheck.Match;
    }

    /// <summary>
    /// Checks that <paramref name="newName"/> can be written: it mustn't exist unless forced, nor have references
    /// below or above it in the hierarchy. A transaction passes the
    /// names it deletes, which then don't conflict, and the names it creates, which do.
    /// </summary>
    private static void CheckRefnameAvailable(ReftableStack stack, string? oldName, string newName, bool force,
        IReadOnlySet<string>? deleted = null, IEnumerable<string>? created = null)
    {
        // The reference itself existing is only fine when forced
        if (TryReadRef(stack, newName, out _) && deleted?.Contains(newName) != true)
        {
            if (!force)
            {
                throw new GitExistsException($"failed to write reference '{newName}': a reference with that name already exists.");
            }

            return;
        }

        // Refs nested under the new name would clash: refs/heads/foo and refs/heads/foo/bar can't both exist
        string prefix = newName + "/";

        try
        {
            using var iterator = stack.CreateRefIterator();
            iterator.SeekRef(prefix);

            while (iterator.NextRef(out var record))
            {
                // The reference about to be renamed; later ones may still conflict
                if (record.RefName == oldName || deleted?.Contains(record.RefName) == true)
                {
                    continue;
                }

                // Past the new name's prefix: no conflicts
                if (!record.RefName.StartsWith(prefix, StringComparison.Ordinal))
                {
                    break;
                }

                // A directory is in the way.
                throw new GitDirectoryException($"cannot lock ref '{newName}', there are refs beneath that folder");
            }
        }
        catch (ReftableException e)
        {
            throw Translate(e, "could not check for nested conflicts");
        }

        // And no reference at a prefix: no "refs/heads" when creating "refs/heads/branch"
        for (int slash = newName.LastIndexOf('/'); slash > 0; slash = newName.LastIndexOf('/', slash - 1))
        {
            string parent = newName[..slash];

            // Nothing can conflict further up from the reference being renamed, or it couldn't have existed
            if (parent == oldName)
            {
                break;
            }

            if (TryReadRef(stack, parent, out _) && deleted?.Contains(parent) != true)
            {
                throw new GitReferenceException($"path to reference '{newName}' collides with existing one");
            }
        }

        if (created != null)
        {
            foreach (string other in created)
            {
                if (other != newName
                    && (other.StartsWith(prefix, StringComparison.Ordinal) || newName.StartsWith(other + "/", StringComparison.Ordinal)))
                {
                    throw new GitReferenceException($"cannot lock ref '{newName}': '{other}' is updated in the same transaction");
                }
            }
        }
    }

    /// <summary>A reflog entry, with git's time zone encoding.</summary>
    private static ReftableLogRecord LogRecord(string refName, ulong updateIndex, GitSignature? who, in GitObjectID oldId,
        in GitObjectID newId, string? message)
    {
        var record = new ReftableLogRecord
        {
            RefName = refName,
            UpdateIndex = updateIndex,
            Kind = ReftableLogValueType.Update,
            OldId = oldId,
            NewId = newId,
            Message = message is null ? null : NormalizeMessage(message),
        };

        if (who is { } signature)
        {
            record.Name = signature.Name;
            record.Email = signature.Email;
            record.Time = (ulong)Math.Max(0, signature.When.ToUnixTimeSeconds());

            // git stores the offset as written, e.g. -0130 as -130, and so does this
            int minutes = (int)signature.When.Offset.TotalMinutes;
            int absolute = Math.Abs(minutes);
            record.TimeZoneOffset = (short)(Math.Sign(minutes) * (absolute / 60 * 100 + absolute % 60));
        }

        return record;
    }

    // A reflog message is a single line: newlines become spaces, as in the files backend
    private static string NormalizeMessage(string message) => message.TrimEnd('\n').Replace('\n', ' ');

    private static int OffsetMinutes(short timeZone)
    {
        int absolute = Math.Abs((int)timeZone);
        return Math.Sign(timeZone) * (absolute / 100 * 60 + absolute % 100);
    }

    /// <summary>
    /// The log records deleting each entry of a reflog, and with <paramref name="newName"/> recreating it under that
    /// name at the same update index.
    /// </summary>
    private static List<ReftableLogRecord> ReflogDeleteOrRenameUpdates(ReftableStack stack, string oldName, string? newName)
    {
        if (newName != null && !GitReference.IsReferenceNameValid(newName))
        {
            throw new GitInvalidReferenceNameException($"invalid reference name '{newName}'");
        }

        var updates = new List<ReftableLogRecord>();

        try
        {
            using var iterator = stack.CreateLogIterator();
            iterator.SeekLog(oldName);

            while (iterator.NextLog(out var log) && log.RefName == oldName)
            {
                updates.Add(new ReftableLogRecord { RefName = oldName, UpdateIndex = log.UpdateIndex, Kind = ReftableLogValueType.Deletion });

                if (newName != null)
                {
                    var creation = log.Clone();
                    creation.RefName = newName;
                    updates.Add(creation);
                }
            }
        }
        catch (ReftableException e)
        {
            throw Translate(e, "could not get old reflog entries");
        }

        return updates;
    }

    // Peel tags to whatever they finally point to, like git
    private bool TryPeelTag(in GitObjectID target, out GitObjectID peeled)
    {
        peeled = default;

        try
        {
            if (this.repository.ObjectLookup(in target, GitObjectType.Any) is not GitTag tag)
            {
                return false;
            }

            foreach (var type in (ReadOnlySpan<GitObjectType>)[GitObjectType.Commit, GitObjectType.Tree, GitObjectType.Blob])
            {
                if (tag.TryPeel(type, out var result))
                {
                    peeled = result.Oid;
                    return true;
                }
            }
        }
        catch (GitException)
        {
            // A missing object is stored without its peeled value
        }

        return false;
    }

    /// <summary>
    /// The records of writing <paramref name="reference"/> at <paramref name="updateIndex"/>;
    /// null for a no-op.
    /// </summary>
    private (ReftableRefRecord Ref, List<ReftableLogRecord> Logs)? WriteRecords(ReftableStack stack, GitReference reference, bool force,
        GitSignature? who, string? message, GitObjectID? expectedId, string? expectedTarget, ulong updateIndex, bool updateReflog,
        IReadOnlySet<string>? deleted = null, IEnumerable<string>? created = null)
    {
        string name = reference.ReferenceName;
        bool symbolic = reference.ReferenceType == GitReferenceType.Symbolic;
        GitObjectID? newId = symbolic ? null : reference.DirectTarget;
        string? newTarget = symbolic ? reference.SymbolicTarget : null;

        // The current state has to match the expected one for non-racy updates
        ThrowIfNotMatch(CheckRef(stack, name, expectedId, expectedTarget), name);

        CheckRefnameAvailable(stack, null, name, force, deleted, created);

        // Skip no-ops entirely, most importantly so they get no reflog entry
        switch (CheckRef(stack, name, newId, newTarget))
        {
            case RefCheck.Match:
                return null;
            case RefCheck.NotFound when newId is { IsZero: true }:
                // Deleting a reference that doesn't exist
                return null;
        }

        var record = new ReftableRefRecord { RefName = name, UpdateIndex = updateIndex };

        if (symbolic)
        {
            record.Kind = ReftableRefValueType.SymRef;
            record.SymbolicTarget = reference.SymbolicTarget;
        }
        else if (this.TryPeelTag(reference.DirectTarget, out var peeled) && !GitObjectID.Equals(peeled, reference.DirectTarget))
        {
            record.Kind = ReftableRefValueType.Val2;
            record.Value = reference.DirectTarget;
            record.TargetValue = peeled;
        }
        else
        {
            record.Kind = ReftableRefValueType.Val1;
            record.Value = reference.DirectTarget;
        }

        var logs = new List<ReftableLogRecord>(2);
        var database = this.repository.ReferenceDatabase;

        if (!updateReflog || !database.ShouldWriteReferenceLog(reference))
        {
            return (record, logs);
        }

        var idType = this.repository.ObjectIdType;

        if (!this.repository.References.TryNameToId(name, out var oldId))
        {
            oldId = new GitObjectID(idType);
        }

        GitObjectID logNewId;
        bool writeReflog = true;

        if (symbolic)
        {
            bool found = this.repository.References.TryNameToId(reference.SymbolicTarget!, out logNewId);

            if (!found)
            {
                logNewId = new GitObjectID(idType);
            }

            // Pointing HEAD at an unborn branch gets no entry, and other symbolic references never do
            if (name != Constants.GitHeadFile || !found)
            {
                writeReflog = false;
            }
        }
        else
        {
            logNewId = reference.DirectTarget;
        }

        if (writeReflog)
        {
            logs.Add(LogRecord(name, updateIndex, who, oldId, logNewId, message));

            if (database.ShouldWriteHeadReferenceLog(reference))
            {
                logs.Add(LogRecord(Constants.GitHeadFile, updateIndex, who, oldId, logNewId, message));
            }
        }

        return (record, logs);
    }

    #endregion

    #region Initialization and lookups

    public void Initialize(string? headTarget, UnixFileMode mode, ReferenceDatabaseBackendInitFlags flags)
    {
        var directoryMode = mode switch
        {
            0 => Constants.FileModeAllPermissions,
            GitRepository.InitSharedGroup => GitRepository.InitSharedGroup,
            GitRepository.InitSharedAll => GitRepository.InitSharedAll,
            _ => mode,
        };

        FileSystemHelpers.CreateDirectory(this.WorktreeDirectory, directoryMode);

        if (headTarget == null)
        {
            return;
        }

        // Without forcing, an existing HEAD stays
        if ((flags & ReferenceDatabaseBackendInitFlags.ForceHead) == 0 && this.Exists(Constants.GitHeadFile))
        {
            return;
        }

        this.AddTable(Constants.GitHeadFile, (stack, writer) =>
        {
            // Writes use update index 1, which fails on a stack with tables
            ulong index = stack.NextUpdateIndex;

            writer.SetLimits(index, index);
            writer.AddRef(new ReftableRefRecord
            {
                RefName = Constants.GitHeadFile,
                UpdateIndex = index,
                Kind = ReftableRefValueType.SymRef,
                SymbolicTarget = headTarget,
            });
        });
    }

    public bool Exists(string referenceName) => this.WithStack(referenceName, stack => TryReadRef(stack, referenceName, out _));

    public GitReference? Lookup(string referenceName) => this.WithStack(referenceName, stack =>
        TryReadRef(stack, referenceName, out var record) ? this.ReferenceFromRecord(record) : null);

    public IEnumerable<GitReference> EnumerateReferences(string? glob)
    {
        foreach (var record in this.EnumerateRecords(glob))
        {
            yield return this.ReferenceFromRecord(record);
        }
    }

    public IEnumerable<string> EnumerateReferenceNames(string? glob)
    {
        foreach (var record in this.EnumerateRecords(glob))
        {
            yield return record.RefName;
        }
    }

    /// <summary>
    /// The references matching <paramref name="glob"/>, by default all under "refs/", merging a worktree's own stack
    /// in.
    /// </summary>
    private IEnumerable<ReftableRefRecord> EnumerateRecords(string? glob)
    {
        string pattern, needle;

        if (glob != null)
        {
            // A glob without a directory part matches below refs/
            int wildcard = glob.AsSpan().IndexOfAny("?*[\\");
            bool separator = (wildcard < 0 ? glob : glob[..wildcard]).Contains('/');

            pattern = separator ? glob : "refs/" + glob;

            // Seek to the pattern's literal prefix
            int literal = pattern.AsSpan().IndexOfAny("?*[\\");
            needle = literal < 0 ? pattern : pattern[..literal];
        }
        else
        {
            pattern = "refs/*";
            needle = "refs/";
        }

        bool isWorktree = this.repository.IsWorktree;
        ReftableStack? main = null, worktree = null;
        ReftableIterator? mainIterator = null, worktreeIterator = null;

        try
        {
            main = this.TakeStack(StackKind.Main);
            mainIterator = main.CreateRefIterator();
            mainIterator.SeekRef(needle);

            if (isWorktree)
            {
                worktree = this.TakeStack(StackKind.Worktree);
                worktreeIterator = worktree.CreateRefIterator();
                worktreeIterator.SeekRef(needle);
            }

            var nextMain = Advance(mainIterator, StackKind.Main);
            var nextWorktree = worktreeIterator == null ? null : Advance(worktreeIterator, StackKind.Worktree);

            while (nextMain != null || nextWorktree != null)
            {
                if (nextWorktree == null || (nextMain != null && ReftableBasics.CompareUtf8(nextMain.RefName, nextWorktree.RefName) < 0))
                {
                    yield return nextMain!;
                    nextMain = Advance(mainIterator, StackKind.Main);
                }
                else
                {
                    yield return nextWorktree;
                    nextWorktree = Advance(worktreeIterator!, StackKind.Worktree);
                }
            }
        }
        finally
        {
            mainIterator?.Dispose();
            worktreeIterator?.Dispose();
            this.ReturnStack(StackKind.Main, main);
            this.ReturnStack(StackKind.Worktree, worktree);
        }

        ReftableRefRecord? Advance(ReftableIterator iterator, StackKind kind)
        {
            try
            {
                while (iterator.NextRef(out var record))
                {
                    bool perWorktree = GitReferenceDatabaseFileSystemBackend.IsPerWorktreeRef(record.RefName);

                    // A worktree's own references come from its stack only
                    if (kind == StackKind.Main ? isWorktree && perWorktree : !perWorktree)
                    {
                        continue;
                    }

                    if (WildMatch.Match(pattern, record.RefName, 0) != WildMatch.Result.Match)
                    {
                        continue;
                    }

                    return record;
                }

                return null;
            }
            catch (ReftableException e)
            {
                throw Translate(e, "failed retrieving next record");
            }
        }
    }

    #endregion

    #region Writes

    public void Write(GitReference reference, bool force, GitSignature who, string? message) =>
        this.WriteReference(reference, force, who, message, null, null);

    public void Write(GitReference reference, bool force, GitSignature who, string? message, string old_target) =>
        this.WriteReference(reference, force, who, message, null, old_target);

    public void Write(GitReference reference, bool force, GitSignature who, string? message, in GitObjectID old_target) =>
        this.WriteReference(reference, force, who, message, old_target, null);

    private void WriteReference(GitReference reference, bool force, GitSignature who, string? message, GitObjectID? expectedId,
        string? expectedTarget)
    {
        this.AddTable(reference.ReferenceName, (stack, writer) =>
        {
            ulong index = stack.NextUpdateIndex;
            var records = this.WriteRecords(stack, reference, force, who, message, expectedId, expectedTarget, index, updateReflog: true);

            writer.SetLimits(index, index);

            if (records is var (record, logs))
            {
                writer.AddRef(record);
                writer.AddLogs(logs);
            }
        });
    }

    public void Delete(string referenceName) => this.DeleteReference(referenceName, null, null);

    public void Delete(string referenceName, string old_target) => this.DeleteReference(referenceName, null, old_target);

    public void Delete(string referenceName, in GitObjectID old_target) => this.DeleteReference(referenceName, old_target, null);

    // Deleting a reference deletes its reflog too, as with the files backend
    private void DeleteReference(string referenceName, GitObjectID? expectedId, string? expectedTarget)
    {
        this.AddTable(referenceName, (stack, writer) =>
        {
            ThrowIfNotMatch(CheckRef(stack, referenceName, expectedId, expectedTarget), referenceName);

            ulong index = stack.NextUpdateIndex;

            writer.SetLimits(index, index);
            writer.AddRef(new ReftableRefRecord { RefName = referenceName, UpdateIndex = index, Kind = ReftableRefValueType.Deletion });
            writer.AddLogs(ReflogDeleteOrRenameUpdates(stack, referenceName, null));
        });
    }

    public GitReference Rename(string old_name, string new_name, bool force, GitSignature who, string? message)
    {
        // Renames across worktree stacks aren't supported
        if (this.repository.IsWorktree
            && GitReferenceDatabaseFileSystemBackend.IsPerWorktreeRef(old_name) != GitReferenceDatabaseFileSystemBackend.IsPerWorktreeRef(new_name))
        {
            throw new GitReferenceException("cannot rename references across worktree stacks");
        }

        // Nor between the named references of different worktrees
        const string WorktreeRefs = "refs/worktree/";

        if (old_name.StartsWith(WorktreeRefs, StringComparison.Ordinal) && new_name.StartsWith(WorktreeRefs, StringComparison.Ordinal))
        {
            int oldEnd = old_name.IndexOf('/', WorktreeRefs.Length);
            int newEnd = new_name.IndexOf('/', WorktreeRefs.Length);

            if (oldEnd < 0 || newEnd < 0 || oldEnd != newEnd || string.CompareOrdinal(old_name, 0, new_name, 0, oldEnd) != 0)
            {
                throw new GitReferenceException("cannot rename references across worktrees");
            }
        }

        GitReference? renamed = null;

        this.AddTable(old_name, (stack, writer) =>
        {
            if (!TryReadRef(stack, old_name, out var existing))
            {
                throw new GitReferenceNotFoundException($"reference '{old_name}' not found");
            }

            CheckRefnameAvailable(stack, old_name, new_name, force);

            ulong index = stack.NextUpdateIndex;
            var logs = ReflogDeleteOrRenameUpdates(stack, old_name, new_name);

            // A reflog moves along, with an entry for the rename
            if (logs.Count > 0)
            {
                GitObjectID id;
                bool log = true;

                if (existing.Kind == ReftableRefValueType.SymRef)
                {
                    log = this.repository.References.TryNameToId(existing.SymbolicTarget!, out id);
                }
                else
                {
                    id = existing.Value;
                }

                if (log)
                {
                    logs.Add(LogRecord(new_name, index, who, id, id, message));
                }
            }

            var newRecord = existing.Clone();
            newRecord.RefName = new_name;
            newRecord.UpdateIndex = index;

            writer.SetLimits(index, index);
            writer.AddRefs([new ReftableRefRecord { RefName = old_name, UpdateIndex = index, Kind = ReftableRefValueType.Deletion }, newRecord]);
            writer.AddLogs(logs);

            renamed = this.ReferenceFromRecord(newRecord);
        });

        return renamed!;
    }

    public void Compress()
    {
        foreach (var kind in this.repository.IsWorktree ? [StackKind.Main, StackKind.Worktree] : (StackKind[])[StackKind.Main])
        {
            var stack = this.TakeStack(kind);

            try
            {
                stack.CompactAll(this.writeOptions);
            }
            catch (ReftableException e)
            {
                throw Translate(e, kind == StackKind.Main ? "could not compact stack" : "could not compact worktree stack");
            }
            finally
            {
                this.ReturnStack(kind, stack);
            }
        }
    }

    #endregion

    #region Reflogs

    public bool HasLog(string referenceName) => this.WithStack(referenceName, stack =>
    {
        try
        {
            return stack.TryReadLog(referenceName, out _);
        }
        catch (ReftableException e)
        {
            throw Translate(e, "failed reading log record");
        }
    });

    // An empty reflog is an entry with zero object IDs, which readers skip
    public void EnsureLog(string referenceName) => this.AddTable(referenceName, (stack, writer) =>
    {
        ulong index = stack.NextUpdateIndex;

        writer.SetLimits(index, index);

        // Write the marker only when no reflog exists yet
        if (stack.TryReadLog(referenceName, out _))
        {
            return;
        }

        var zero = new GitObjectID(this.repository.ObjectIdType);
        writer.AddLog(new ReftableLogRecord
        {
            RefName = referenceName,
            UpdateIndex = index,
            Kind = ReftableLogValueType.Update,
            OldId = zero,
            NewId = zero,
        });
    });

    public GitReferenceLog ReflogRead(string referenceName) => this.WithStack(referenceName, stack =>
    {
        var reflog = new GitReferenceLog(referenceName, this.repository.ObjectIdType);

        try
        {
            using var iterator = stack.CreateLogIterator();
            iterator.SeekLog(referenceName);

            while (iterator.NextLog(out var record) && record.RefName == referenceName)
            {
                // Existence markers aren't entries
                if (record.OldId.IsZero && record.NewId.IsZero)
                {
                    continue;
                }

                GitReferenceLogEntry entry = default;

                // Read the stored signature as it is, like the files backend does
                entry.committer = GitSignature.FromStored(record.Name ?? "", record.Email ?? "", (long)record.Time,
                    OffsetMinutes(record.TimeZoneOffset));
                entry.oldId = record.OldId;
                entry.newId = record.NewId;

                // Compatibility with the files backend: no trailing whitespace, and no message rather than an empty one
                string? message = record.Message?.TrimEnd(' ', '\t', '\n', '\v', '\f', '\r');
                entry.message = string.IsNullOrEmpty(message) ? null : message;

                reflog.Entries.Add(entry);
            }
        }
        catch (ReftableException e)
        {
            throw Translate(e, "could not get reflog entries");
        }

        // Newest first in the table, oldest first in a reflog
        reflog.Entries.Reverse();
        return reflog;
    });

    public void ReflogWrite(GitReferenceLog reflog) => this.AddTable(reflog.ReferenceName, (stack, writer) =>
    {
        var updates = ReflogRewriteUpdates(stack, reflog, out ulong min, out ulong max);

        writer.SetLimits(min, max);
        writer.AddLogs(updates);
    });

    /// <summary>
    /// Replacing a reflog: deletions of the existing entries, then the new entries after them.
    /// The data doesn't tell which entries are new, so all are rewritten.
    /// </summary>
    private static List<ReftableLogRecord> ReflogRewriteUpdates(ReftableStack stack, GitReferenceLog reflog, out ulong min, out ulong max)
    {
        var updates = ReflogDeleteOrRenameUpdates(stack, reflog.ReferenceName, null);
        ulong next = stack.NextUpdateIndex;
        ulong index = updates.Count > 0 ? updates.Max(update => update.UpdateIndex) + 1 : next;

        foreach (var entry in reflog.Entries)
        {
            updates.Add(LogRecord(reflog.ReferenceName, index++, entry.Committer, entry.oldId, entry.newId, entry.Message));
        }

        // The minimum is the next update index; the maximum covers the rewritten entries
        min = next;
        max = Math.Max(next, index);
        return updates;
    }

    public void ReflogRename(string old_name, string new_name)
    {
        if (this.repository.IsWorktree
            && GitReferenceDatabaseFileSystemBackend.IsPerWorktreeRef(old_name) != GitReferenceDatabaseFileSystemBackend.IsPerWorktreeRef(new_name))
        {
            throw new GitReferenceException("cannot rename reflogs across worktree stacks");
        }

        this.AddTable(old_name, (stack, writer) =>
        {
            var updates = ReflogDeleteOrRenameUpdates(stack, old_name, new_name);

            // The table starts at the next update index, like a reference deletion's table: it rewrites old log records too.
            writer.SetLimits(stack.NextUpdateIndex, stack.NextUpdateIndex);
            writer.AddLogs(updates);
        });
    }

    public void ReflogDelete(string name) => this.AddTable(name, (stack, writer) =>
    {
        var deletions = ReflogDeleteOrRenameUpdates(stack, name, null);

        // Same update index range as ReflogRename: the table starts at the next update index
        writer.SetLimits(stack.NextUpdateIndex, stack.NextUpdateIndex);
        writer.AddLogs(deletions);
    });

    #endregion

    #region Transactions

    public IGitReferenceTransaction BeginTransaction() => new Transaction(this);

    /// <summary>The per-reference locking of the backend interface: a transaction of one reference.</summary>
    public object Lock(string referenceName)
    {
        var transaction = new Transaction(this);

        try
        {
            transaction.Lock(referenceName);
        }
        catch
        {
            transaction.Dispose();
            throw;
        }

        return new LockPayload(transaction, referenceName);
    }

    public void Unlock(object payload, int success, bool update_reflog, GitReference? reference, GitSignature signature, string? message)
    {
        var (transaction, name) = (LockPayload)payload;

        try
        {
            switch (success)
            {
                case 0:
                    return;
                case 2:
                    transaction.Commit([new GitReferenceUpdate(name) { Delete = true }]);
                    break;
                default:
                    Debug.Assert(reference != null);
                    transaction.Commit([new GitReferenceUpdate(name)
                    {
                        NewValue = reference,
                        Signature = signature,
                        Message = message,
                        UpdateReflog = update_reflog,
                    }]);
                    break;
            }
        }
        finally
        {
            transaction.Dispose();
        }
    }

    private sealed record LockPayload(Transaction Transaction, string Name);

    /// <summary>
    /// A transaction like git's reftable backend: locking a reference locks its stack (prepare), and committing writes
    /// one table per stack with all updates at the same update index, then releases the locks.
    /// </summary>
    private sealed class Transaction(GitReferenceDatabaseReftableBackend backend) : IGitReferenceTransaction
    {
        private readonly Dictionary<StackKind, (ReftableStack Stack, ReftableAddition Addition)> additions = [];
        private readonly HashSet<string> locked = new(StringComparer.Ordinal);
        private bool done;

        public void Lock(string referenceName)
        {
            ObjectDisposedException.ThrowIf(this.done, this);

            var kind = backend.Effective(KindFor(referenceName));

            if (!this.additions.ContainsKey(kind))
            {
                var stack = backend.TakeStack(kind);

                try
                {
                    // Locks "tables.list" and reloads the stack under the lock
                    this.additions.Add(kind, (stack, stack.NewAddition(backend.writeOptions)));
                }
                catch (ReftableException e)
                {
                    backend.ReturnStack(kind, stack);
                    throw Translate(e, $"cannot lock ref '{referenceName}'");
                }
                catch
                {
                    backend.ReturnStack(kind, stack);
                    throw;
                }
            }

            this.locked.Add(referenceName);
        }

        public void Commit(IReadOnlyList<GitReferenceUpdate> updates)
        {
            ObjectDisposedException.ThrowIf(this.done, this);

            try
            {
                foreach (var update in updates)
                {
                    if (!this.locked.Contains(update.ReferenceName))
                    {
                        throw new GitReferenceException($"the reference '{update.ReferenceName}' was not locked by the transaction");
                    }
                }

                foreach (var group in updates.GroupBy(update => backend.Effective(KindFor(update.ReferenceName))))
                {
                    var (stack, addition) = this.additions[group.Key];
                    var list = group.ToList();

                    try
                    {
                        addition.Add(writer => backend.WriteTransactionTable(stack, writer, list));
                        addition.Commit();
                    }
                    catch (ReftableException e)
                    {
                        throw Translate(e, "failed committing transaction");
                    }
                }
            }
            finally
            {
                this.Dispose();
            }
        }

        // Releases the locks, dropping anything uncommitted
        public void Dispose()
        {
            if (this.done)
            {
                return;
            }

            this.done = true;

            foreach (var (kind, (stack, addition)) in this.additions)
            {
                addition.Dispose();
                backend.ReturnStack(kind, stack);
            }

            this.additions.Clear();
        }
    }

    /// <summary>
    /// Writes a transaction's updates of one stack as one table: refs and their reflog entries at the next update
    /// index.
    /// </summary>
    private void WriteTransactionTable(ReftableStack stack, ReftableWriter writer, List<GitReferenceUpdate> updates)
    {
        ulong index = stack.NextUpdateIndex;
        ulong max = index;
        var refs = new List<ReftableRefRecord>();
        var logs = new List<ReftableLogRecord>();
        var deleted = updates.Where(update => update.Delete).Select(update => update.ReferenceName).ToHashSet(StringComparer.Ordinal);
        var created = updates.Where(update => update.NewValue != null).Select(update => update.ReferenceName).ToList();

        foreach (var update in updates)
        {
            if (update.Reflog != null)
            {
                // A replaced reflog is written separately, before the reference
                logs.AddRange(ReflogRewriteUpdates(stack, update.Reflog, out _, out ulong reflogMax));
                max = Math.Max(max, reflogMax);
            }

            if (update.Delete)
            {
                refs.Add(new ReftableRefRecord { RefName = update.ReferenceName, UpdateIndex = index, Kind = ReftableRefValueType.Deletion });

                // The reflog goes with the reference, like with the files backend
                if (update.Reflog == null)
                {
                    logs.AddRange(ReflogDeleteOrRenameUpdates(stack, update.ReferenceName, null));
                }
            }
            else if (update.NewValue != null)
            {
                var records = this.WriteRecords(stack, update.NewValue, force: true, update.Signature, update.Message, null, null, index,
                    updateReflog: update.UpdateReflog && update.Reflog == null, deleted, created);

                if (records is var (record, recordLogs))
                {
                    refs.Add(record);
                    logs.AddRange(recordLogs);
                }
            }
        }

        // One entry per reflog and update index, e.g. HEAD's when both HEAD and its branch are updated
        var keys = new HashSet<(string, ulong)>();
        logs.RemoveAll(log => !keys.Add((log.RefName, log.UpdateIndex)));

        writer.SetLimits(index, max);
        writer.AddRefs(refs);
        writer.AddLogs(logs);
    }

    #endregion

    public void Dispose()
    {
        this.disposed = true;

        Interlocked.Exchange(ref this.mainStack, null)?.Dispose();
        Interlocked.Exchange(ref this.worktreeStack, null)?.Dispose();
    }
}
