using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

using SharpGit2.Managed.Config;
using SharpGit2.Managed.Filter;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Submodule;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Diff;

// Generating diffs from iterators.
public sealed partial class GitDiff
{
    private const string OldPrefixDefault = "a/";
    private const string NewPrefixDefault = "b/";

    private const uint ModeBitsMask = 0x1FF;

    private const uint ModeTypeMask = 0xF000;

    /// <summary>
    /// What the repository's filesystem can be trusted with.
    /// </summary>
    [Flags]
    private enum DiffCapabilities
    {
        None = 0,
        HasSymlinks = 1 << 0,
        IgnoreStat = 1 << 1,
        TrustModeBits = 1 << 2,
        TrustCTime = 1 << 3,
        UseDev = 1 << 4
    }

    private GitPathspec pathspec = new();
    private DiffCapabilities capabilities;
    private bool indexUpdated;

    // The index that the UpdateIndex option writes the stat data to
    private GitIndex? indexToUpdate;

    /// <summary>
    /// The state of a diff being generated.
    /// </summary>
    private sealed class DiffInProgress(GitIterator oldIterator, GitIterator newIterator)
    {
        public GitIterator OldIterator { get; } = oldIterator;

        public GitIterator NewIterator { get; } = newIterator;

        public GitIndexEntry? OldItem;

        public GitIndexEntry? NewItem;

        // The submodules of the repository, loaded on the first submodule (when the repository has no cache)
        public GitSubmoduleCache? SubmoduleCache;

        public bool SubmoduleCacheInitialized;
    }

    private bool IsSet(GitDiffOptionFlags flag) => (this.options.Flags & flag) != 0;

    private int ComparePaths(string a, string b) => GitIndexPath.Compare(a, b, this.IsSet(GitDiffOptionFlags.IgnoreCase));

    private bool EntryIsPrefixed(GitIndexEntry? item, in GitIndexEntry prefixItem)
    {
        if (item is not { } entry)
        {
            return false;
        }

        string path = entry.Path, prefix = prefixItem.Path;
        bool ignoreCase = this.IsSet(GitDiffOptionFlags.IgnoreCase);

        if (path.Length < prefix.Length
            || GitIndexPath.Compare(path.AsSpan(0, prefix.Length), prefix, ignoreCase) != 0)
        {
            return false;
        }

        return prefix[^1] == '/' || path.Length == prefix.Length || path[prefix.Length] == '/';
    }

    /// <summary>
    /// Allocates a delta.
    /// </summary>
    private GitDiffDelta AllocDelta(GitDeltaType status, string path)
    {
        if (this.IsSet(GitDiffOptionFlags.Reverse))
        {
            status = status switch
            {
                GitDeltaType.Added => GitDeltaType.Deleted,
                GitDeltaType.Deleted => GitDeltaType.Added,
                _ => status
            };
        }

        var type = this.options.ObjectIdType;

        return new GitDiffDelta
        {
            Status = status,
            oldFile = { Path = path, Id = new GitObjectID(type) },
            newFile = { Path = path, Id = new GitObjectID(type) }
        };
    }

    /// <summary>
    /// Adds the delta, unless the notify callback leaves it out.
    /// </summary>
    private void InsertDelta(GitDiffDelta delta, string? matchedPathspec)
    {
        if (this.options.Notify is { } notify && !notify(this, delta, matchedPathspec))
        {
            return;
        }

        this.deltas.Add(delta);
    }

    /// <summary>
    /// Checks a path against the pathspec.
    /// </summary>
    private bool PathspecMatch(out string? matchedPathspec, in GitIndexEntry entry)
    {
        bool disablePathspecMatch = this.IsSet(GitDiffOptionFlags.DisablePathSpecMatch);

        // With fnmatch disabled, the iterator already applied the pathspec to the files. It still includes the
        // directories to recurse into when not expanding them, so those are matched here.
        if (disablePathspecMatch && (GitIndexEntry.IsLinkMode(entry.Mode) || GitIndexEntry.IsRegularMode(entry.Mode)))
        {
            matchedPathspec = entry.Path;
            return true;
        }

        return this.pathspec.Match(
            entry.Path,
            disablePathspecMatch,
            this.IsSet(GitDiffOptionFlags.IgnoreCase),
            out matchedPathspec,
            out _);
    }

    private static void FlagKnownSize(ref GitDiffFile file)
    {
        // An unknown id only comes from the working directory iterator, so the size is known then. Otherwise compare
        // with the empty blob id.
        if (file.Size != 0
            || (file.Flags & GitDiffFlags.ValidID) == 0
            || GitObjectID.Equals(in file.Id, in Constants.EmptyBlobSHA1))
        {
            file.Flags |= GitDiffFlags.ValidSize;
        }
    }

    private static void FlagKnownSizes(GitDiffDelta delta)
    {
        FlagKnownSize(ref delta.oldFile);
        FlagKnownSize(ref delta.newFile);
    }

    /// <summary>
    /// Makes a delta for an item on one side only.
    /// </summary>
    private void DeltaFromOne(GitDeltaType status, GitIndexEntry? oldItem, GitIndexEntry? newItem)
    {
        Debug.Assert(oldItem.HasValue ^ newItem.HasValue);

        bool hasOld = oldItem.HasValue;
        var entry = oldItem ?? newItem!.Value;

        if (this.IsSet(GitDiffOptionFlags.Reverse))
        {
            hasOld = !hasOld;
        }

        if ((entry.Flags & GitIndexEntryFlags.Valid) != 0)
        {
            return;
        }

        if ((status == GitDeltaType.Ignored && !this.IsSet(GitDiffOptionFlags.IncludeIgnored))
            || (status == GitDeltaType.Untracked && !this.IsSet(GitDiffOptionFlags.IncludeUntracked))
            || (status == GitDeltaType.Unreadable && !this.IsSet(GitDiffOptionFlags.IncludeUnreadable)))
        {
            return;
        }

        if (!this.PathspecMatch(out string? matchedPathspec, in entry))
        {
            return;
        }

        var delta = this.AllocDelta(status, entry.Path);

        // This is just for single-sided diffs
        Debug.Assert(status != GitDeltaType.Modified);
        delta.FileCount = 1;

        ushort hexSize = (ushort)this.options.ObjectIdType.HexSize;

        if (hasOld)
        {
            delta.oldFile.Mode = (GitFileMode)entry.Mode;
            delta.oldFile.Size = entry.FileSize;
            delta.oldFile.Flags |= GitDiffFlags.Exists;
            delta.oldFile.Id = entry.Id;
            delta.oldFile.IdAbbreviation = hexSize;
        }
        else
        {
            // Added, ignored, untracked
            delta.newFile.Mode = (GitFileMode)entry.Mode;
            delta.newFile.Size = entry.FileSize;
            delta.newFile.Flags |= GitDiffFlags.Exists;
            delta.newFile.Id = entry.Id;
            delta.newFile.IdAbbreviation = hexSize;
        }

        delta.oldFile.Flags |= GitDiffFlags.ValidID;

        if (hasOld || !delta.newFile.Id.IsZero)
        {
            delta.newFile.Flags |= GitDiffFlags.ValidID;
        }

        FlagKnownSizes(delta);

        this.InsertDelta(delta, matchedPathspec);
    }

    /// <summary>
    /// Makes a delta for an item on both sides.
    /// </summary>
    private void DeltaFromTwo(
        GitDeltaType status,
        GitIndexEntry oldEntry,
        uint oldMode,
        GitIndexEntry newEntry,
        uint newMode,
        GitObjectID? newId,
        string? matchedPathspec)
    {
        var oldId = oldEntry.Id;
        string canonicalPath = oldEntry.Path;

        if (status == GitDeltaType.Unmodified && !this.IsSet(GitDiffOptionFlags.IncludeUnmodified))
        {
            return;
        }

        var newIdValue = newId ?? newEntry.Id;

        if (this.IsSet(GitDiffOptionFlags.Reverse))
        {
            (oldEntry, newEntry) = (newEntry, oldEntry);
            (oldMode, newMode) = (newMode, oldMode);
            (oldId, newIdValue) = (newIdValue, oldId);
        }

        var delta = this.AllocDelta(status, canonicalPath);
        delta.FileCount = 2;

        ushort hexSize = (ushort)this.options.ObjectIdType.HexSize;

        if (!oldEntry.IsConflict)
        {
            delta.oldFile.Size = oldEntry.FileSize;
            delta.oldFile.Mode = (GitFileMode)oldMode;
            delta.oldFile.Id = oldId;
            delta.oldFile.IdAbbreviation = hexSize;
            delta.oldFile.Flags |= GitDiffFlags.ValidID | GitDiffFlags.Exists;
        }

        if (!newEntry.IsConflict)
        {
            delta.newFile.Id = newIdValue;
            delta.newFile.IdAbbreviation = hexSize;
            delta.newFile.Size = newEntry.FileSize;
            delta.newFile.Mode = (GitFileMode)newMode;
            delta.oldFile.Flags |= GitDiffFlags.Exists;
            delta.newFile.Flags |= GitDiffFlags.Exists;

            // Checks the entry's id, not the (possibly computed) new id
            if (!newEntry.Id.IsZero)
            {
                delta.newFile.Flags |= GitDiffFlags.ValidID;
            }
        }

        FlagKnownSizes(delta);

        this.InsertDelta(delta, matchedPathspec);
    }

    /// <summary>
    /// The last delta, if it was made for <paramref name="item"/>.
    /// </summary>
    private GitDiffDelta? LastDeltaForItem(in GitIndexEntry item)
    {
        if (this.deltas.Count == 0)
        {
            return null;
        }

        var delta = this.deltas[^1];

        switch (delta.Status)
        {
            case GitDeltaType.Unmodified:
            case GitDeltaType.Deleted:
                if (GitObjectID.Equals(in delta.oldFile.Id, in item.Id))
                {
                    return delta;
                }

                break;
            case GitDeltaType.Added:
                if (GitObjectID.Equals(in delta.newFile.Id, in item.Id))
                {
                    return delta;
                }

                break;
            case GitDeltaType.Unreadable:
            case GitDeltaType.Untracked:
                if (this.ComparePaths(delta.newFile.Path, item.Path) == 0
                    && GitObjectID.Equals(in delta.newFile.Id, in item.Id))
                {
                    return delta;
                }

                break;
            case GitDeltaType.Modified:
                if (GitObjectID.Equals(in delta.oldFile.Id, in item.Id)
                    || ((uint)delta.newFile.Mode == item.Mode && GitObjectID.Equals(in delta.newFile.Id, in item.Id)))
                {
                    return delta;
                }

                break;
        }

        return null;
    }

    private static string MnemonicPrefix(GitIteratorType type, bool leftSide)
    {
        return type switch
        {
            GitIteratorType.Empty or GitIteratorType.Tree => "c",
            GitIteratorType.Index => "i",
            GitIteratorType.WorkDir => "w",
            GitIteratorType.FileSystem => leftSide ? "1" : "2",
            _ => ""
        };
    }

    // A prefix copy, with a '/' at the end if needed
    private static string NormalizePrefix(string prefix)
    {
        return prefix.Length > 0 && prefix[^1] != '/' ? prefix + "/" : prefix;
    }

    /// <summary>
    /// Allocates the generated diff.
    /// </summary>
    private static GitDiff AllocGenerated(GitRepository repository, GitIterator oldIterator, GitIterator newIterator)
    {
        var diff = new GitDiff(repository, GitDiffOrigin.Generated)
        {
            OldSource = oldIterator.Type,
            NewSource = newIterator.Type
        };

        // Case-insensitive if either iterator is
        diff.SetIgnoreCase(oldIterator.IgnoreCase || newIterator.IgnoreCase);

        return diff;
    }

    /// <summary>
    /// Applies the user's options, then the defaults and the configuration.
    /// </summary>
    private void ApplyOptions(GitDiffOptions? userOptions)
    {
        var repo = this.Repository!;

        if (userOptions != null)
        {
            // Copy the user's options, except the case sensitivity that comes from the iterators
            bool ignoreCase = this.IsSet(GitDiffOptionFlags.IgnoreCase);

            this.options = userOptions.Clone();

            if (ignoreCase)
            {
                this.options.Flags |= GitDiffOptionFlags.IgnoreCase;
            }
            else
            {
                this.options.Flags &= ~GitDiffOptionFlags.IgnoreCase;
            }

            this.pathspec = new GitPathspec(userOptions.Pathspec);
        }

        if (this.options.ObjectIdType == default)
        {
            this.options.ObjectIdType = repo.ObjectIdType;
        }
        else if (this.options.ObjectIdType != repo.ObjectIdType)
        {
            throw new ArgumentException("specified object ID type does not match repository object ID type");
        }

        // Including type-changed trees implies including type changes
        if (this.IsSet(GitDiffOptionFlags.IncludeTypeChangeTrees))
        {
            this.options.Flags |= GitDiffOptionFlags.IncludeTypeChange;
        }

        // Showing untracked content implies including untracked files
        if (this.IsSet(GitDiffOptionFlags.ShowUntrackedContent))
        {
            this.options.Flags |= GitDiffOptionFlags.IncludeUntracked;
        }

        // Load the configuration values that affect the diff
        var config = repo.Config.CreateSnapshot();

        if (config.ConfigMapLookup(GitConfigMapItem.Symlinks) != 0)
        {
            this.capabilities |= DiffCapabilities.HasSymlinks;
        }

        if (config.ConfigMapLookup(GitConfigMapItem.IgnoreStat) != 0)
        {
            this.capabilities |= DiffCapabilities.IgnoreStat;
        }

        if (!this.IsSet(GitDiffOptionFlags.IgnoreFileMode) && config.ConfigMapLookup(GitConfigMapItem.FileMode) != 0)
        {
            this.capabilities |= DiffCapabilities.TrustModeBits;
        }

        if (config.ConfigMapLookup(GitConfigMapItem.TrustCTime) != 0)
        {
            this.capabilities |= DiffCapabilities.TrustCTime;
        }

        // Device numbers aren't compared (a compile time option in git)

        // Without explicit options, check the diff.* configuration
        if (userOptions == null)
        {
            int context = config.GetInt32Force("diff.context", 3);
            this.options.ContextLines = context >= 0 ? context : 3;
        }

        // Reverse the sources of a reversed diff
        if (this.IsSet(GitDiffOptionFlags.Reverse))
        {
            (this.OldSource, this.NewSource) = (this.NewSource, this.OldSource);
        }

        // The update-index option only applies to diffs between the workdir and the index
        if (this.IsSet(GitDiffOptionFlags.UpdateIndex)
            && (!(this.OldSource == GitIteratorType.WorkDir || this.NewSource == GitIteratorType.WorkDir)
                || !(this.OldSource == GitIteratorType.Index || this.NewSource == GitIteratorType.Index)))
        {
            this.options.Flags &= ~GitDiffOptionFlags.UpdateIndex;
        }

        // Without an explicit submodule ignore setting, check the configuration. An invalid value gives None.
        if (this.options.IgnoreSubmodules <= 0
            && config.GetStringForce("diff.ignoresubmodules", null) is { } ignoreValue)
        {
            GitSubmodules.TryParseIgnore(ignoreValue, out var ignore);
            this.options.IgnoreSubmodules = ignore;
        }

        // If either prefix isn't set, figure out the right value
        if (this.options.OldPrefix == null || this.options.NewPrefix == null)
        {
            string useOld = OldPrefixDefault, useNew = NewPrefixDefault;

            if (config.GetBoolForce("diff.noprefix", false))
            {
                useOld = useNew = "";
            }
            else if (config.GetBoolForce("diff.mnemonicprefix", false))
            {
                useOld = MnemonicPrefix(this.OldSource, true);
                useNew = MnemonicPrefix(this.NewSource, false);
            }

            this.options.OldPrefix ??= useOld;
            this.options.NewPrefix ??= useNew;
        }

        this.options.OldPrefix = NormalizePrefix(this.options.OldPrefix);
        this.options.NewPrefix = NormalizePrefix(this.options.NewPrefix);

        if (this.IsSet(GitDiffOptionFlags.Reverse))
        {
            (this.options.OldPrefix, this.options.NewPrefix) = (this.options.NewPrefix, this.options.OldPrefix);
        }
    }

    /// <summary>
    /// The id of a file in the working directory, through its filters.
    /// </summary>
    internal GitObjectID OidForFile(string path, uint mode, long size)
    {
        if (size > uint.MaxValue)
        {
            throw new OutOfMemoryException($"file size overflow (for 32-bits) on '{path}'");
        }

        var entry = new GitIndexEntry
        {
            Mode = mode,
            FileSize = (uint)size,
            Path = path,
            Id = new GitObjectID(this.options.ObjectIdType)
        };

        return this.OidForEntry(in entry, mode, null);
    }

    /// <summary>
    /// The id of the entry's file in the working directory. When the id equals <paramref name="updateMatch"/>, the
    /// entry (with its new stat data) is added to the index being compared.
    /// </summary>
    /// <remarks>
    /// The entry is added to the index being compared, which is also the one written.
    /// </remarks>
    internal GitObjectID OidForEntry(in GitIndexEntry source, uint mode, GitObjectID? updateMatch)
    {
        Debug.Assert(this.Origin == GitDiffOrigin.Generated);

        var repo = this.Repository!;
        var entry = source;
        var id = new GitObjectID(this.options.ObjectIdType);

        string fullPath = repo.GetWorkingDirectoryPath(entry.Path);

        if (mode == 0)
        {
            this.statCalls++;

            if (!FileSystemHelpers.p_stat(fullPath, out var stat))
            {
                throw new FileNotFoundException($"could not stat '{entry.Path}'", entry.Path);
            }

            GitIndex.InitFromStat(ref entry, in stat, (this.capabilities & DiffCapabilities.TrustModeBits) != 0);
        }

        // Calculate the id of the file, if possible
        if (GitIndexEntry.IsGitLinkMode(mode))
        {
            // A failed submodule lookup probably means an init hasn't happened yet, so the error is ignored.
            if (TryLookupSubmodule(repo, entry.Path, out var submodule) && submodule.WorkDirId is { } submoduleId)
            {
                id = submoduleId;
            }
        }
        else if (GitIndexEntry.IsLinkMode(mode))
        {
            id = GitObjectDatabase.HashLink(fullPath, this.options.ObjectIdType);
            this.oidCalculations++;
        }
        else
        {
            var filters = GitFilterList.Load(repo, null, entry.Path, GitFilterMode.ToODB, GitFilterFlags.AllowUnsafe);

            using var file = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

            id = GitObjectDatabase.HashFileStream(file, GitObjectType.Blob, this.options.ObjectIdType, filters);
            this.oidCalculations++;
        }

        // Update the index entry, if asked
        if (updateMatch is { } match && GitObjectID.Equals(in id, in match))
        {
            var updated = entry;
            updated.Mode = mode;
            updated.Id = id;

            (this.indexToUpdate ?? repo.Index).Add(in updated);
            this.indexUpdated = true;
        }

        return id;
    }

    /// <summary>
    /// Whether <paramref name="path"/> is a submodule. Every error from the lookup is ignored.
    /// </summary>
    internal static bool TryLookupSubmodule(
        GitRepository repository,
        string path,
        [NotNullWhen(true)] out GitSubmodule? submodule)
    {
        try
        {
            return GitSubmodules.TryLookup(repository, path, repository.SubmoduleCache, out submodule)
                == GitSubmoduleLookupError.None;
        }
        catch (Exception e) when (e is GitException or IOException or UnauthorizedAccessException)
        {
            submodule = null;
            return false;
        }
    }

    /// <summary>
    /// Whether a submodule is modified: it has changes, or its checked-out commit differs from the old side's.
    /// </summary>
    private GitDeltaType MaybeModifiedSubmodule(DiffInProgress info, ref GitObjectID foundId)
    {
        var ignore = this.options.IgnoreSubmodules;

        if (this.IsSet(GitDiffOptionFlags.IgnoreSubmodules) || ignore == GitSubmoduleIgnoreType.All)
        {
            return GitDeltaType.Unmodified;
        }

        var repo = this.Repository!;
        var cache = repo.SubmoduleCache;

        if (cache == null)
        {
            if (!info.SubmoduleCacheInitialized)
            {
                info.SubmoduleCacheInitialized = true;

                // Cache the submodule information, so it isn't parsed for every submodule. A failure is fine: the cache stays
                // null and each submodule is looked up on its own.
                try
                {
                    info.SubmoduleCache = GitSubmoduleCache.Create(repo);
                }
                catch (GitException)
                {
                }
            }

            cache = info.SubmoduleCache;
        }

        var error = GitSubmodules.TryLookup(repo, info.NewItem!.Value.Path, cache, out var submodule);

        if (error == GitSubmoduleLookupError.Exists)
        {
            // An "already exists" error means a directory with .git in it was found: ignore it
            return GitDeltaType.Unmodified;
        }

        if (error != GitSubmoduleLookupError.None)
        {
            throw GitSubmodules.LookupException(error, info.NewItem!.Value.Path);
        }

        if (ignore <= 0 && submodule!.Ignore == GitSubmoduleIgnoreType.All)
        {
            // ignore it
            return GitDeltaType.Unmodified;
        }

        var status = GitSubmodules.Status(submodule!, ignore, out _, out _, out foundId);

        // Check IsWorkDirUnmodified: applies only when the new side of the diff is the working directory.
        if (!status.IsWorkDirUnmodified)
        {
            return GitDeltaType.Modified;
        }

        // Now that there's a HEAD id, check whether HEAD moved
        var oldId = info.OldItem!.Value.Id;

        return (status & GitSubmoduleStatus.InWorkDir) != 0 && !GitObjectID.Equals(in oldId, in foundId)
            ? GitDeltaType.Modified
            : GitDeltaType.Unmodified;
    }

    /// <summary>
    /// The delta for an item on both sides.
    /// </summary>
    private void MaybeModified(DiffInProgress info)
    {
        var noid = new GitObjectID(this.options.ObjectIdType);
        var status = GitDeltaType.Modified;
        var oldItem = info.OldItem!.Value;
        var newItem = info.NewItem!.Value;
        uint oldMode = oldItem.Mode;
        uint newMode = newItem.Mode;
        bool newIsWorkDir = info.NewIterator.Type == GitIteratorType.WorkDir;
        bool modifiedUncertain = false;

        if (!this.PathspecMatch(out string? matchedPathspec, in oldItem))
        {
            return;
        }

        // On platforms without symlinks, keep the mode of existing symlinks
        if (GitIndexEntry.IsLinkMode(oldMode) && GitIndexEntry.IsRegularMode(newMode) && newIsWorkDir
            && (this.capabilities & DiffCapabilities.HasSymlinks) == 0)
        {
            newMode = oldMode;
        }

        // On platforms without exec bits, just keep the old mode
        if ((this.capabilities & DiffCapabilities.TrustModeBits) == 0
            && (newMode & ModeBitsMask) != (oldMode & ModeBitsMask)
            && newIsWorkDir)
        {
            newMode = (newMode & ~ModeBitsMask) | (oldMode & ModeBitsMask);
        }

        if (oldItem.IsConflict || newItem.IsConflict)
        {
            // A conflict on either side marks the whole delta as conflicted.
            status = GitDeltaType.Conflicted;
        }
        else if ((oldItem.Flags & GitIndexEntryFlags.Valid) != 0)
        {
            // Support "assume unchanged" (poorly, because everything is still stat'ed)
            status = GitDeltaType.Unmodified;
        }
        else if ((oldItem.ExtendedFlags & GitIndexEntryExtendedFlags.SkipWorktree) != 0)
        {
            // Support the "skip worktree" index bit
            status = GitDeltaType.Unmodified;
        }
        else if ((oldMode & ModeTypeMask) != (newMode & ModeTypeMask))
        {
            // The basic type of the file changed: split it into a delete and an add
            if (this.IsSet(GitDiffOptionFlags.IncludeTypeChange))
            {
                status = GitDeltaType.TypeChange;
            }
            else if (newMode == (uint)GitFileMode.Unreadable)
            {
                this.DeltaFromOne(GitDeltaType.Deleted, oldItem, null);
                this.DeltaFromOne(GitDeltaType.Unreadable, null, newItem);
                return;
            }
            else
            {
                this.DeltaFromOne(GitDeltaType.Deleted, oldItem, null);
                this.DeltaFromOne(GitDeltaType.Added, null, newItem);
                return;
            }
        }
        else if (GitObjectID.Equals(in oldItem.Id, in newItem.Id) && oldMode == newMode && !oldItem.Id.IsZero)
        {
            // The ids and modes match (and are valid): the file is unmodified
            status = GitDeltaType.Unmodified;
        }
        else if (newItem.Id.IsZero && newIsWorkDir)
        {
            // An unknown id from the working directory: some cases can be sped up, or need special handling
            bool useCTime = (this.capabilities & DiffCapabilities.TrustCTime) != 0;
            var index = info.NewIterator.Index;

            status = GitDeltaType.Unmodified;

            if (GitIndexEntry.IsGitLinkMode(newMode))
            {
                status = this.MaybeModifiedSubmodule(info, ref noid);
            }
            else if (oldMode != newMode || oldItem.FileSize != newItem.FileSize)
            {
                // The stat data looks different: modified (the id is recalculated below to confirm it)
                status = GitDeltaType.Modified;
                modifiedUncertain = oldItem.FileSize <= 0 && newItem.FileSize > 0;
            }
            else if (oldItem.ModifiedTime != newItem.ModifiedTime
                || (useCTime && oldItem.ChangeTime != newItem.ChangeTime)
                || oldItem.INode != newItem.INode
                || oldItem.UserId != newItem.UserId
                || oldItem.GroupId != newItem.GroupId
                || (index != null && index.IsEntryNewerThanIndex(in newItem)))
            {
                status = GitDeltaType.Modified;
                modifiedUncertain = true;
            }
        }
        else if (GitIndexEntry.IsGitLinkMode(newMode) && this.IsSet(GitDiffOptionFlags.IgnoreSubmodules))
        {
            // A submodule, and submodules are ignored: skip it
            status = GitDeltaType.Unmodified;
        }

        // Modified, but the id of the new item is unknown: calculate it now
        if (modifiedUncertain && newItem.Id.IsZero)
        {
            GitObjectID? updateCheck = this.IsSet(GitDiffOptionFlags.UpdateIndex) && oldMode == newMode
                ? oldItem.Id
                : null;

            noid = this.OidForEntry(in newItem, newMode, updateCheck);

            // Unmodified if the ids match (except for submodules, where the content may be modified even though the
            // id still matches HEAD in the workdir)
            if (oldMode == newMode && !GitIndexEntry.IsGitLinkMode(oldMode) && GitObjectID.Equals(in oldItem.Id, in noid))
            {
                status = GitDeltaType.Unmodified;
            }
        }

        // With case changes wanted, split this into a delete of the old path and an add of the new one, so callers can
        // act on it (checkout updates the case on disk).
        if (this.IsSet(GitDiffOptionFlags.IgnoreCase)
            && this.IsSet(GitDiffOptionFlags.IncludeCaseChange)
            && !string.Equals(oldItem.Path, newItem.Path, StringComparison.Ordinal))
        {
            this.DeltaFromOne(GitDeltaType.Deleted, oldItem, null);
            this.DeltaFromOne(GitDeltaType.Added, null, newItem);
            return;
        }

        this.DeltaFromTwo(status, oldItem, oldMode, newItem, newMode, noid.IsZero ? null : noid, matchedPathspec);
    }

    private static GitIndexEntry? IteratorCurrent(GitIterator iterator)
    {
        return iterator.TryGetCurrent(out var entry) ? entry : null;
    }

    /// <summary>
    /// With conflicts, only one of the stages of each conflicted path is reported.
    /// </summary>
    private static GitIndexEntry? IteratorAdvance(GitIterator iterator, GitIndexEntry? previous)
    {
        while (iterator.Advance(out var entry))
        {
            if ((iterator.Flags & GitIteratorFlags.IncludeConflicts) == 0
                || previous is not { IsConflict: true } previousEntry
                || !entry.IsConflict)
            {
                return entry;
            }

            if (GitIndexPath.Compare(previousEntry.Path, entry.Path, iterator.IgnoreCase) != 0)
            {
                return entry;
            }
        }

        return null;
    }

    /// <summary>
    /// Advances the iterator into the directory at its current entry.
    /// </summary>
    /// <returns><see langword="false"/> if the directory couldn't be read.</returns>
    private static bool IteratorAdvanceInto(GitIterator iterator, out GitIndexEntry? item)
    {
        var result = iterator.AdvanceInto(out var entry);

        item = result == GitIteratorResult.Entry ? entry : null;

        if (result == GitIteratorResult.NotADirectory)
        {
            // The iterator didn't move: stay on its entry, since returning no entry would end the walk
            item = IteratorCurrent(iterator);
        }

        return result != GitIteratorResult.NotFound;
    }

    /// <summary>
    /// Handles an item only on the new side, or a directory to look into.
    /// </summary>
    private void HandleUnmatchedNewItem(DiffInProgress info)
    {
        var newItem = info.NewItem!.Value;
        var newIterator = info.NewIterator;
        var deltaType = GitDeltaType.Untracked;

        // Is this a prefix of the other side?
        bool containsOldItem = this.EntryIsPrefixed(info.OldItem, in newItem);

        if (newItem.IsConflict)
        {
            deltaType = GitDeltaType.Conflicted;
        }
        else if (newIterator is GitFileSystemIterator { CurrentIsIgnored: true })
        {
            deltaType = GitDeltaType.Ignored;
        }

        if (newItem.Mode == (uint)GitFileMode.Tree)
        {
            // Does the user want recursion into this kind of directory?
            bool recurseIntoDirectory = containsOldItem
                || (deltaType == GitDeltaType.Untracked && this.IsSet(GitDiffOptionFlags.RecurseUntrackedDirectories))
                || (deltaType == GitDeltaType.Ignored && this.IsSet(GitDiffOptionFlags.RecurseIgnoredDirectories));

            // Directories that contain a .git file aren't advanced into.
            if (recurseIntoDirectory && !containsOldItem
                && newIterator is GitFileSystemIterator { CurrentWorkDirPath: { } fullPath }
                && Path.Exists(Path.Combine(fullPath, Constants.DotGit)))
            {
                recurseIntoDirectory = false;
            }

            // Untracked directories still have to be looked into to match core git: without untracked files, the
            // directory is treated as ignored
            if (!recurseIntoDirectory
                && deltaType == GitDeltaType.Untracked
                && !this.IsSet(GitDiffOptionFlags.EnableFastUntrackedDirectories))
            {
                // Try to add a record for this directory
                this.DeltaFromOne(deltaType, null, newItem);

                // If no delta was made (because of the rules), just skip ahead
                var last = this.LastDeltaForItem(in newItem);

                if (last == null)
                {
                    info.NewItem = IteratorAdvance(newIterator, info.NewItem);
                    return;
                }

                // Look into the directory for an actual untracked file
                info.NewItem = newIterator.AdvanceOver(out var next, out var untrackedState) ? next : null;

                // If nothing matched the path list, leave it out
                if (untrackedState == GitIteratorStatus.Filtered)
                {
                    this.deltas.RemoveAt(this.deltas.Count - 1);
                }

                // If nothing or only ignored items were found, update the record
                if (untrackedState is GitIteratorStatus.Ignored or GitIteratorStatus.Empty)
                {
                    last.Status = GitDeltaType.Ignored;

                    // Remove the record if ignored records aren't wanted
                    if (!this.IsSet(GitDiffOptionFlags.IncludeIgnored))
                    {
                        this.deltas.RemoveAt(this.deltas.Count - 1);
                    }
                }

                return;
            }

            // Advance into the directory, if needed
            if (recurseIntoDirectory)
            {
                // An empty directory can't be advanced into: skip it
                if (!IteratorAdvanceInto(newIterator, out info.NewItem))
                {
                    info.NewItem = IteratorAdvance(newIterator, info.NewItem);
                }

                return;
            }
        }
        else if (deltaType == GitDeltaType.Ignored
            && !this.IsSet(GitDiffOptionFlags.RecurseIgnoredDirectories)
            && newIterator is GitFileSystemIterator { CurrentTreeIsIgnored: true })
        {
            // An item in an ignored directory: skip over it
            info.NewItem = IteratorAdvance(newIterator, info.NewItem);
            return;
        }
        else if (newIterator.Type != GitIteratorType.WorkDir)
        {
            if (deltaType != GitDeltaType.Conflicted)
            {
                deltaType = GitDeltaType.Added;
            }
        }
        else if (newItem.Mode == (uint)GitFileMode.Commit)
        {
            // Ignore things that aren't actual submodules
            if (!TryLookupSubmodule(this.Repository!, newItem.Path, out _))
            {
                deltaType = GitDeltaType.Ignored;

                // If this contains a tracked item, treat it as a normal tree
                if (containsOldItem)
                {
                    if (!IteratorAdvanceInto(newIterator, out info.NewItem))
                    {
                        info.NewItem = IteratorAdvance(newIterator, info.NewItem);
                    }

                    return;
                }
            }
        }
        else if (newItem.Mode == (uint)GitFileMode.Unreadable)
        {
            deltaType = this.IsSet(GitDiffOptionFlags.IncludeUnreadableAsUntracked)
                ? GitDeltaType.Untracked
                : GitDeltaType.Unreadable;
        }

        // Create the record for this item, if needed
        this.DeltaFromOne(deltaType, null, newItem);

        // With TYPECHANGE records wanted, check for that instead of just an ADDED/UNTRACKED record
        if (deltaType != GitDeltaType.Ignored && this.IsSet(GitDiffOptionFlags.IncludeTypeChangeTrees) && containsOldItem)
        {
            // This entry was prefixed by a tree, so it becomes a TYPECHANGE.
            if (this.LastDeltaForItem(in newItem) is { } last)
            {
                last.Status = GitDeltaType.TypeChange;
                last.oldFile.Mode = GitFileMode.Tree;
            }
        }

        info.NewItem = IteratorAdvance(newIterator, info.NewItem);
    }

    /// <summary>
    /// Handles an item only on the old side.
    /// </summary>
    private void HandleUnmatchedOldItem(DiffInProgress info)
    {
        var oldItem = info.OldItem!.Value;
        var deltaType = oldItem.IsConflict ? GitDeltaType.Conflicted : GitDeltaType.Deleted;

        this.DeltaFromOne(deltaType, oldItem, null);

        // With TYPECHANGE records wanted, check for that instead of just a DELETE record
        if (this.IsSet(GitDiffOptionFlags.IncludeTypeChangeTrees) && this.EntryIsPrefixed(info.NewItem, in oldItem))
        {
            // This entry has become a tree: make it a TYPECHANGE
            if (this.LastDeltaForItem(in oldItem) is { } last)
            {
                last.Status = GitDeltaType.TypeChange;
                last.newFile.Mode = GitFileMode.Tree;
            }

            // The working directory iterator now gives a series of untracked items; unless the option to recurse into
            // untracked directories is set, skip over them.
            if (GitIndexEntry.IsDirectoryMode(info.NewItem!.Value.Mode)
                && !this.IsSet(GitDiffOptionFlags.RecurseUntrackedDirectories))
            {
                info.NewItem = IteratorAdvance(info.NewIterator, info.NewItem);
                return;
            }
        }

        info.OldItem = IteratorAdvance(info.OldIterator, info.OldItem);
    }

    /// <summary>
    /// Handles an item on both sides.
    /// </summary>
    private void HandleMatchedItem(DiffInProgress info)
    {
        this.MaybeModified(info);

        info.OldItem = IteratorAdvance(info.OldIterator, info.OldItem);
        info.NewItem = IteratorAdvance(info.NewIterator, info.NewItem);
    }

    /// <summary>
    /// Walks two iterators side by side, making the deltas.
    /// </summary>
    internal static GitDiff FromIterators(
        GitRepository repository,
        GitIterator oldIterator,
        GitIterator newIterator,
        GitDiffOptions? options)
    {
        var diff = AllocGenerated(repository, oldIterator, newIterator);
        var info = new DiffInProgress(oldIterator, newIterator);

        // Make the iterators agree on the case
        if (diff.IsSet(GitDiffOptionFlags.IgnoreCase))
        {
            oldIterator.SetIgnoreCase(true);
            newIterator.SetIgnoreCase(true);
        }

        diff.ApplyOptions(options);

        // The working directory iterator has the index being compared
        diff.indexToUpdate = newIterator.Type == GitIteratorType.WorkDir ? newIterator.Index
            : oldIterator.Type == GitIteratorType.WorkDir ? oldIterator.Index
            : null;

        info.OldItem = IteratorCurrent(oldIterator);
        info.NewItem = IteratorCurrent(newIterator);

        // Run the iterators, building the deltas
        var stopAfter = diff.options.StopAfter;
        int stopChecked = 0;

        while (info.OldItem != null || info.NewItem != null)
        {
            options?.Progress?.Invoke(diff, info.OldItem?.Path, info.NewItem?.Path);

            int cmp = info.OldItem is { } oldItem
                ? (info.NewItem is { } newItem ? diff.ComparePaths(oldItem.Path, newItem.Path) : -1)
                : 1;

            if (cmp < 0)
            {
                // DELETED records for old items not in new
                diff.HandleUnmatchedOldItem(info);
            }
            else if (cmp > 0)
            {
                // ADDED, UNTRACKED or IGNORED records for new items not in old (or a directory to look into)
                diff.HandleUnmatchedNewItem(info);
            }
            else
            {
                // The paths match: a MODIFIED record (or an ADDED and DELETED pair if the type changed)
                diff.HandleMatchedItem(info);
            }

            // Stop once a wanted delta is made. The deltas are checked after each step, as a step can still change or remove
            // the delta it added (like an untracked directory found to hold only ignored files).
            if (stopAfter != null && StopRequested(diff.deltas, ref stopChecked, stopAfter))
            {
                break;
            }
        }

        diff.statCalls += oldIterator.StatCalls + newIterator.StatCalls;

        return diff;
    }

    private static bool StopRequested(List<GitDiffDelta> deltas, ref int checkedCount, Predicate<GitDiffDelta> stopAfter)
    {
        for (; checkedCount < deltas.Count; checkedCount++)
        {
            if (stopAfter(deltas[checkedCount]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Prepares the iterator options for the diff.
    /// </summary>
    private static void PrepareIteratorOptions(
        GitDiffOptions? options,
        GitIteratorFlags oldFlags,
        GitIteratorFlags newFlags,
        out GitIteratorOptions oldOptions,
        out GitIteratorOptions newOptions)
    {
        oldOptions = new GitIteratorOptions { Flags = oldFlags };
        newOptions = new GitIteratorOptions { Flags = newFlags };

        if (options == null)
        {
            return;
        }

        if ((options.Flags & GitDiffOptionFlags.DisablePathSpecMatch) != 0)
        {
            oldOptions.PathList = options.Pathspec;
            newOptions.PathList = options.Pathspec;
        }
        else
        {
            string? prefix = new GitPathspec(options.Pathspec).Prefix;

            oldOptions.Start = oldOptions.End = prefix;
            newOptions.Start = newOptions.End = prefix;
        }
    }

    /// <summary>
    /// The changes from <paramref name="oldTree"/> to <paramref name="newTree"/>, like <c>git diff-tree</c>.
    /// </summary>
    /// <param name="oldTree">The old tree, or <see langword="null"/> for an empty tree.</param>
    /// <param name="newTree">The new tree, or <see langword="null"/> for an empty tree.</param>
    /// <remarks>
    /// The comparison is case-sensitive, even when the index isn't, unless <see cref="GitDiffOptionFlags.IgnoreCase"/>
    /// is set.
    /// </remarks>
    /// <param name="repository">The repository the trees belong to.</param>
    /// <param name="options">Options for the diff, or <see langword="null"/> for the defaults.</param>
    /// <returns>The diff.</returns>
    public static GitDiff TreeToTree(GitRepository repository, GitTree? oldTree, GitTree? newTree, GitDiffOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(repository);

        var flags = options != null && (options.Flags & GitDiffOptionFlags.IgnoreCase) != 0
            ? GitIteratorFlags.IgnoreCase
            : GitIteratorFlags.DontIgnoreCase;

        PrepareIteratorOptions(options, flags, flags, out var oldOptions, out var newOptions);

        var a = GitIterator.ForTree(oldTree, in oldOptions);
        var b = GitIterator.ForTree(newTree, in newOptions);

        return FromIterators(repository, a, b, options);
    }

    // The repository's index, read again from disk (when the caller didn't pass one in)
    private static GitIndex LoadIndex(GitRepository repository)
    {
        var index = repository.Index;

        try
        {
            index.Read(false);
        }
        catch (GitException)
        {
            // Errors reading the index are ignored here
        }

        return index;
    }

    /// <summary>
    /// The changes from <paramref name="oldTree"/> to <paramref name="index"/>, like <c>git diff --cached</c>.
    /// Conflicted paths get one <see cref="GitDeltaType.Conflicted"/> delta.
    /// </summary>
    /// <param name="oldTree">The tree, or <see langword="null"/> for an empty tree.</param>
    /// <param name="index">The index, or <see langword="null"/> for the repository's (read again from disk).</param>
    /// <param name="repository">The repository the tree belongs to.</param>
    /// <param name="options">Options for the diff, or <see langword="null"/> for the defaults.</param>
    /// <returns>The diff.</returns>
    public static GitDiff TreeToIndex(GitRepository repository, GitTree? oldTree, GitIndex? index = null, GitDiffOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(repository);

        index ??= LoadIndex(repository);

        const GitIteratorFlags flags = GitIteratorFlags.DontIgnoreCase | GitIteratorFlags.IncludeConflicts;

        PrepareIteratorOptions(options, flags, flags, out var oldOptions, out var newOptions);

        var a = GitIterator.ForTree(oldTree, in oldOptions);
        var b = GitIterator.ForIndex(repository, index, in newOptions);

        var diff = FromIterators(repository, a, b, options);

        // If the index is in case-insensitive order, sort the deltas to match
        if (index.IgnoreCase)
        {
            diff.SetIgnoreCase(true);
        }

        return diff;
    }

    /// <summary>
    /// The changes from <paramref name="index"/> to the working directory, like <c>git diff</c>.
    /// </summary>
    /// <param name="index">The index, or <see langword="null"/> for the repository's (read again from disk).</param>
    /// <remarks>
    /// With <see cref="GitDiffOptionFlags.UpdateIndex"/>, the stat data of files whose contents didn't change is
    /// written to the index.
    /// </remarks>
    /// <exception cref="GitBareRepositoryException">The repository is bare.</exception>
    /// <param name="repository">The repository.</param>
    /// <param name="options">Options for the diff, or <see langword="null"/> for the defaults.</param>
    /// <returns>The diff.</returns>
    public static GitDiff IndexToWorkDir(GitRepository repository, GitIndex? index = null, GitDiffOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(repository);

        index ??= LoadIndex(repository);

        PrepareIteratorOptions(
            options,
            GitIteratorFlags.IncludeConflicts,
            GitIteratorFlags.DontAutoExpand,
            out var oldOptions,
            out var newOptions);

        var a = GitIterator.ForIndex(repository, index, in oldOptions);
        var b = GitIterator.ForWorkDir(repository, index, null, in newOptions);

        var diff = FromIterators(repository, a, b, options);

        if (diff.IsSet(GitDiffOptionFlags.UpdateIndex) && diff.indexUpdated)
        {
            index.Write();
        }

        return diff;
    }

    /// <summary>
    /// The changes from <paramref name="oldTree"/> to the working directory, ignoring the index.
    /// </summary>
    /// <remarks>
    /// This is not <c>git diff &lt;tree&gt;</c>, which uses the index to tell which files are tracked: use
    /// <see cref="TreeToWorkDirWithIndex"/> for that.
    /// </remarks>
    /// <param name="oldTree">The tree, or <see langword="null"/> for an empty tree.</param>
    /// <exception cref="GitBareRepositoryException">The repository is bare.</exception>
    /// <param name="repository">The repository.</param>
    /// <param name="options">Options for the diff, or <see langword="null"/> for the defaults.</param>
    /// <returns>The diff.</returns>
    public static GitDiff TreeToWorkDir(GitRepository repository, GitTree? oldTree, GitDiffOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(repository);

        PrepareIteratorOptions(options, 0, GitIteratorFlags.DontAutoExpand, out var oldOptions, out var newOptions);

        var index = repository.Index;
        var a = GitIterator.ForTree(oldTree, in oldOptions);
        var b = GitIterator.ForWorkDir(repository, index, oldTree, in newOptions);

        return FromIterators(repository, a, b, options);
    }

    /// <summary>
    /// The changes from <paramref name="tree"/> to the working directory, using the index for the tracked files,
    /// like <c>git diff &lt;tree&gt;</c>.
    /// </summary>
    /// <param name="tree">The tree, or <see langword="null"/> for an empty tree.</param>
    /// <exception cref="GitBareRepositoryException">The repository is bare.</exception>
    /// <param name="repository">The repository.</param>
    /// <param name="options">Options for the diff, or <see langword="null"/> for the defaults.</param>
    /// <returns>The diff.</returns>
    public static GitDiff TreeToWorkDirWithIndex(GitRepository repository, GitTree? tree, GitDiffOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(repository);

        var index = LoadIndex(repository);

        var d1 = TreeToIndex(repository, tree, index, options);
        var d2 = IndexToWorkDir(repository, index, options);

        d1.Merge(d2);

        return d1;
    }

    /// <summary>
    /// The changes from <paramref name="oldIndex"/> to <paramref name="newIndex"/>.
    /// </summary>
    public static GitDiff IndexToIndex(GitRepository repository, GitIndex oldIndex, GitIndex newIndex, GitDiffOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(oldIndex);
        ArgumentNullException.ThrowIfNull(newIndex);

        PrepareIteratorOptions(
            options,
            GitIteratorFlags.DontIgnoreCase,
            GitIteratorFlags.DontIgnoreCase,
            out var oldOptions,
            out var newOptions);

        var a = GitIterator.ForIndex(repository, oldIndex, in oldOptions);
        var b = GitIterator.ForIndex(repository, newIndex, in newOptions);

        var diff = FromIterators(repository, a, b, options);

        // If an index is in case-insensitive order, sort the deltas to match
        if (oldIndex.IgnoreCase || newIndex.IgnoreCase)
        {
            diff.SetIgnoreCase(true);
        }

        return diff;
    }

    /// <summary>
    /// The changes made by <paramref name="commit"/>, against its parent.
    /// </summary>
    /// <exception cref="ArgumentException">The commit is a merge.</exception>
    internal static GitDiff FromCommit(GitRepository repository, GitCommit commit, GitDiffOptions? options)
    {
        if (commit.Parents.Length > 1)
        {
            throw new ArgumentException($"commit {commit.ObjectID} is a merge commit", nameof(commit));
        }

        GitTree? oldTree = commit.Parents.Length > 0 ? commit.GetParent(0).GetTree() : null;

        return TreeToTree(repository, oldTree, commit.GetTree(), options);
    }

    /// <summary>
    /// Walks a HEAD-to-index and an index-to-workdir diff together, by the index path. Each pair has the delta of each
    /// diff for a path, or <see langword="null"/> for a diff without one.
    /// </summary>
    internal static IEnumerable<(GitDiffDelta? HeadToIndex, GitDiffDelta? IndexToWorkDir)> PairedEnumerate(
        GitDiff? headToIndex,
        GitDiff? indexToWorkDir)
    {
        int iMax = headToIndex?.deltas.Count ?? 0;
        int jMax = indexToWorkDir?.deltas.Count ?? 0;

        if (iMax == 0 && jMax == 0)
        {
            yield break;
        }

        // Tree-to-index diffs may ignore case or not, index-to-workdir diffs too, but the index file name of the
        // index-to-workdir diff should still be the canonical case-preserving name. So the diffs are walked in a
        // compatible order, re-sorting a mismatched diff for the walk. To follow renames in the index-to-workdir diff,
        // it's always sorted by the old (index) name.
        bool headToIndexIgnoreCase = headToIndex != null && headToIndex.IsSortedIgnoreCase;
        bool indexToWorkDirIgnoreCase = indexToWorkDir != null && indexToWorkDir.IsSortedIgnoreCase;
        bool ignoreCaseMismatch = headToIndex != null && indexToWorkDir != null && headToIndexIgnoreCase != indexToWorkDirIgnoreCase;
        bool ignoreCase = false;

        if (ignoreCaseMismatch && headToIndexIgnoreCase)
        {
            headToIndex!.SortDeltas(GitDiffDelta.Comparer.CaseSensitive);
        }

        if (indexToWorkDirIgnoreCase && !ignoreCaseMismatch)
        {
            ignoreCase = true;
            indexToWorkDir!.SortDeltas(GitDiffDelta.IndexToWorkDirComparer.CaseInsensitive);
        }
        else
        {
            indexToWorkDir?.SortDeltas(GitDiffDelta.IndexToWorkDirComparer.CaseSensitive);
        }

        try
        {
            for (int i = 0, j = 0; i < iMax || j < jMax;)
            {
                var h2i = i < iMax ? headToIndex!.deltas[i] : null;
                var i2w = j < jMax ? indexToWorkDir!.deltas[j] : null;

                int cmp = i2w == null ? -1 : h2i == null ? 1 : GitIndexPath.Compare(h2i.newFile.Path, i2w.oldFile.Path, ignoreCase);

                if (cmp < 0)
                {
                    i++;
                    i2w = null;
                }
                else if (cmp > 0)
                {
                    j++;
                    h2i = null;
                }
                else
                {
                    i++;
                    j++;
                }

                yield return (h2i, i2w);
            }
        }
        finally
        {
            // Restore the case-insensitive delta sort
            if (ignoreCaseMismatch && headToIndexIgnoreCase)
            {
                headToIndex!.SortDeltas(GitDiffDelta.Comparer.CaseInsensitive);
            }

            // Restore the index-to-workdir sort by the new path
            indexToWorkDir?.SortDeltas(indexToWorkDirIgnoreCase ? GitDiffDelta.Comparer.CaseInsensitive : GitDiffDelta.Comparer.CaseSensitive);
        }
    }
}
