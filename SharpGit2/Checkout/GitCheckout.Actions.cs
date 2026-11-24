using System.Diagnostics;
using System.Text;

using Mono.Unix.Native;

using SharpGit2.Managed.Config;
using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Filter;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;
using SharpGit2.Managed.Submodule;

namespace SharpGit2.Managed.Checkout;

/// <summary>
/// What a checkout does to a path. The counts are indexed by the value of each single action.
/// </summary>
[Flags]
internal enum CheckoutAction : uint
{
    None = 0,
    Remove = 1,
    UpdateBlob = 2,
    UpdateSubmodule = 4,
    Conflict = 8,
    RemoveConflict = 16,
    UpdateConflict = 32,
    Max = 32,
    RemoveAndUpdate = UpdateBlob | Remove
}

// Working out what to do with each path, and doing it
internal sealed partial class GitCheckout
{
    // Directory creation: a normal one, and one that removes the files and symlinks in the way
    private const DirectoryCreateOptions MkdirNormal = DirectoryCreateOptions.Path | DirectoryCreateOptions.VerifyDirectory;

    private const DirectoryCreateOptions MkdirRemoveExisting =
        MkdirNormal | DirectoryCreateOptions.RemoveFiles | DirectoryCreateOptions.RemoveSymlinks;

    private const uint TreeMode = (uint)GitFileMode.Tree;
    private const uint CommitMode = (uint)GitFileMode.Commit;
    private const uint LinkMode = (uint)GitFileMode.Link;

    /// <summary>
    /// Untracked and ignored paths to remove. Directories end with a separator.
    /// </summary>
    private readonly List<string> removes = [];

    /// <summary>
    /// The paths whose conflicts to remove from the index.
    /// </summary>
    private readonly List<string> removeConflicts = [];

    /// <summary>
    /// The directories made or found so far.
    /// </summary>
    private readonly HashSet<string> mkdirCache = [];

    /// <summary>
    /// The index whose REUC and NAME entries to copy at the end: the target, when it is an index.
    /// </summary>
    private GitIndex? extensionsSource;

    /// <summary>
    /// Thrown when <see cref="GitCheckoutOptions.Notify"/> cancels; caught by <see cref="Run(GitIndex)"/>.
    /// </summary>
    private sealed class CanceledException : Exception;

    private GitDiff Diff => this.diff!;

    private bool IsSet(GitCheckoutStrategy flag) => (this.strategy & flag) != 0;

    // Picks yes when the flag is set, otherwise no
    private CheckoutAction ActionIf(GitCheckoutStrategy flag, CheckoutAction yes, CheckoutAction no)
    {
        return this.IsSet(flag) ? yes : no;
    }

    // diff->strcomp
    private int StrCompare(string a, string b)
    {
        return Math.Sign(GitIndexPath.Compare(a, b, this.Diff.IsSortedIgnoreCase));
    }

    // diff->pfxcomp: 0 when str starts with prefix
    private int PrefixCompare(string str, string prefix)
    {
        bool ignoreCase = this.Diff.IsSortedIgnoreCase;
        var head = str.AsSpan(0, Math.Min(str.Length, prefix.Length));

        return Math.Sign(GitIndexPath.Compare(head, prefix, ignoreCase));
    }

    // Checks the owner execute bit of a mode
    private static bool IsExecutable(uint mode) => (mode & 0x40) != 0;

    /// <summary>
    /// Notifies the callback about a path; cancels the checkout when the callback says so.
    /// </summary>
    private void Notify(GitCheckoutNotifyFlags why, GitDiffDelta? delta, GitIndexEntry? workDirItem)
    {
        if (this.options.Notify is not { } notify || (why & this.options.NotifyFlags) == 0)
        {
            return;
        }

        GitDiffFile? baseline = null, target = null, workDir = null;
        string? path = null;

        if (workDirItem is { } wd)
        {
            workDir = new GitDiffFile
            {
                Id = wd.Id,
                Path = wd.Path,
                Size = wd.FileSize,
                Flags = GitDiffFlags.ValidID,
                Mode = (GitFileMode)wd.Mode
            };

            path = wd.Path;
        }

        if (delta != null)
        {
            switch (delta.Status)
            {
                case GitDeltaType.Added:
                case GitDeltaType.Ignored:
                case GitDeltaType.Untracked:
                case GitDeltaType.Unreadable:
                    target = delta.newFile;
                    break;

                case GitDeltaType.Deleted:
                    baseline = delta.oldFile;
                    break;

                default:
                    baseline = delta.oldFile;
                    target = delta.newFile;
                    break;
            }

            path = delta.oldFile.Path;
        }

        if (!notify(why, path!, baseline, target, workDir))
        {
            throw new CanceledException();
        }
    }

    // Whether the working directory item's id is the id of the base or the new item
    private static bool IsWorkDirBaseOrNew(in GitObjectID workDirId, in GitDiffFile baseItem, in GitDiffFile newItem)
    {
        return GitObjectID.Equals(in baseItem.Id, in workDirId) || GitObjectID.Equals(in newItem.Id, in workDirId);
    }

    /// <summary>
    /// Whether the file mode changed. Without core.filemode, the executable bit is ignored.
    /// </summary>
    private bool IsFileModeChanged(uint a, uint b)
    {
        // With core.filemode false, links in the repository and executable bit changes are ignored
        if (!this.respectFileMode)
        {
            a = a == LinkMode ? (uint)GitFileMode.Blob : a;
            b = b == LinkMode ? (uint)GitFileMode.Blob : b;

            a &= ~0x49u; // ~0111
            b &= ~0x49u;
        }

        // With core.symlinks false, links are written as regular files (see BlobContentToLink), so a link in the
        // index and a regular file in the working directory are not a modification
        if (!this.canSymlink)
        {
            a = a == LinkMode ? (uint)GitFileMode.Blob : a;
            b = b == LinkMode ? (uint)GitFileMode.Blob : b;
        }

        return a != b;
    }

    /// <summary>
    /// Whether the working directory item was modified, relative to the baseline and target items.
    /// </summary>
    private bool IsWorkDirModified(in GitDiffFile baseItem, in GitDiffFile newItem, in GitIndexEntry workDirItem)
    {
        // Handle a "modified" submodule
        if (workDirItem.Mode == CommitMode)
        {
            if (!GitDiff.TryLookupSubmodule(this.repository, workDirItem.Path, out var submodule))
            {
                return true;
            }

            try
            {
                if (GitSubmodules.Status(this.repository, workDirItem.Path, GitSubmoduleIgnoreType.Unspecified)
                    .IsWorkDirDirty)
                {
                    return true;
                }
            }
            catch (Exception e) when (e is GitException or IOException or UnauthorizedAccessException)
            {
                return true;
            }

            if (submodule.WorkDirId is not { } submoduleId)
            {
                return false;
            }

            return !GitObjectID.Equals(in baseItem.Id, in submoduleId);
        }

        // Look at the index to decide if the working directory is modified: if the index matches the working
        // directory, then the index can be examined instead of the disk.
        if (this.index.TryGetByPath(workDirItem.Path, 0, out var indexEntry)
            && !this.index.IsEntryNewerThanIndex(in indexEntry)
            && workDirItem.ModifiedTime == indexEntry.ModifiedTime
            && workDirItem.FileSize == indexEntry.FileSize
            && !this.IsFileModeChanged(workDirItem.Mode, indexEntry.Mode))
        {
            // The working directory is modified iff the index entry is
            return !IsWorkDirBaseOrNew(in indexEntry.Id, in baseItem, in newItem)
                   || this.IsFileModeChanged((uint)baseItem.Mode, indexEntry.Mode);
        }

        // Depending on where the base comes from, its size may not be known, so this shortcut can't always be taken
        if (baseItem.Size != 0 && workDirItem.FileSize != baseItem.Size)
        {
            return true;
        }

        // A directory can't be a modified file
        if (GitIndexEntry.IsDirectoryMode(workDirItem.Mode))
        {
            return false;
        }

        if (this.IsFileModeChanged((uint)baseItem.Mode, workDirItem.Mode))
        {
            return true;
        }

        GitObjectID id;

        try
        {
            id = this.Diff.OidForEntry(in workDirItem, workDirItem.Mode, null);
        }
        catch (Exception e) when (e is GitException or IOException or UnauthorizedAccessException)
        {
            return false;
        }

        // Allow the checkout if the working directory isn't modified *or* if it already has the target's content
        return !IsWorkDirBaseOrNew(in id, in baseItem, in newItem);
    }

    /// <summary>
    /// The action for a delta whose path is also in the working directory: the common handling, which depends on the
    /// working directory item and the strategy.
    /// </summary>
    private CheckoutAction ActionCommon(CheckoutAction action, GitDiffDelta delta, GitIndexEntry? workDirItem)
    {
        var notify = GitCheckoutNotifyFlags.None;

        if (this.IsSet(GitCheckoutStrategy.UpdateOnly))
        {
            action &= ~CheckoutAction.Remove;
        }

        if ((action & CheckoutAction.UpdateBlob) != 0)
        {
            uint newMode = (uint)delta.newFile.Mode;

            if (GitIndexEntry.IsGitLinkMode(newMode))
            {
                action = (action & ~CheckoutAction.UpdateBlob) | CheckoutAction.UpdateSubmodule;
            }

            // To "update" a symbolic link, the old one must be removed first
            if (newMode == LinkMode && workDirItem != null)
            {
                action |= CheckoutAction.Remove;
            }

            // When the file is on disk but doesn't have the right mode, force the update
            if (workDirItem is { } wd && IsExecutable(wd.Mode) != IsExecutable(newMode))
            {
                action |= CheckoutAction.Remove;
            }

            notify = GitCheckoutNotifyFlags.Updated;
        }

        if ((action & CheckoutAction.Conflict) != 0)
        {
            notify = GitCheckoutNotifyFlags.Conflict;
        }

        this.Notify(notify, delta, workDirItem);

        return action;
    }

    /// <summary>
    /// The action for a delta with nothing in the working directory.
    /// </summary>
    private CheckoutAction ActionNoWorkDir(GitDiffDelta delta)
    {
        var action = CheckoutAction.None;

        if (this.IsSet(GitCheckoutStrategy.None))
        {
            return action;
        }

        switch (delta.Status)
        {
            case GitDeltaType.Unmodified: // case 12
                this.Notify(GitCheckoutNotifyFlags.Dirty, delta, null);
                action = this.ActionIf(GitCheckoutStrategy.RecreateMissing, CheckoutAction.UpdateBlob, CheckoutAction.None);
                break;

            case GitDeltaType.Added:
                action = CheckoutAction.UpdateBlob;
                break;

            case GitDeltaType.Modified: // case 13 (and 35 but not really)
                action = this.ActionIf(GitCheckoutStrategy.RecreateMissing, CheckoutAction.UpdateBlob, CheckoutAction.Conflict);
                break;

            case GitDeltaType.TypeChange:
                if (delta.newFile.Mode == GitFileMode.Tree)
                {
                    action = CheckoutAction.UpdateBlob;
                }

                break;

            case GitDeltaType.Deleted: // case 8 or 25
                action = CheckoutAction.Remove;
                break;
        }

        return this.ActionCommon(action, delta, null);
    }

    /// <summary>
    /// The full path of a delta's file in the target directory.
    /// </summary>
    /// <exception cref="GitFileSystemException">The full path is too long.</exception>
    private string TargetFullPath(string? path)
    {
        string fullPath = path == null ? this.targetPath : this.targetPath + path;

        GitPath.ValidatePathLength(this.repository, fullPath);

        return fullPath;
    }

    /// <summary>
    /// Whether a working directory item can be removed. A directory holding a repository can't.
    /// </summary>
    private bool IsWorkDirItemRemovable(in GitIndexEntry workDirItem)
    {
        if (workDirItem.Mode != TreeMode)
        {
            return true;
        }

        string fullPath;

        try
        {
            fullPath = this.TargetFullPath(workDirItem.Path);
        }
        catch (GitFileSystemException)
        {
            return false;
        }

        // Whether one path is inside a directory
        return !Path.Exists(Path.Join(fullPath, Constants.DotGit));
    }

    /// <summary>
    /// The action for a working directory item that has no delta. Moves the iterator past it.
    /// </summary>
    private void ActionWorkDirOnly(GitIterator workDir, ref GitIndexEntry? workDirItem, GitPathspec pathspec)
    {
        var wd = workDirItem!.Value;
        bool remove = false;
        var notify = GitCheckoutNotifyFlags.None;

        if (!pathspec.Match(
                wd.Path,
                this.IsSet(GitCheckoutStrategy.DisablePathspecMatch),
                workDir.IgnoreCase,
                out _,
                out _))
        {
            workDirItem = wd.Mode == TreeMode ? AdvanceInto(workDir) : Advance(workDir);
            return;
        }

        // Check whether the index tracks the item, though the checkout diff doesn't have it
        bool found = this.index.TryFindPosition(wd.Path, (int)GitIndexStage.Any, out int position);

        if (wd.Mode != TreeMode)
        {
            if (found)
            {
                notify = GitCheckoutNotifyFlags.Dirty;
                remove = this.IsSet(GitCheckoutStrategy.Force);
            }
        }
        else if (position < this.index.EntryCount && this.PrefixCompare(this.index[position].Path, wd.Path) == 0)
        {
            // For a tree, see if the index has entries inside it
            workDirItem = AdvanceInto(workDir);
            return;
        }

        if (notify != GitCheckoutNotifyFlags.None)
        {
            // Something was found in the index: notify and advance
            this.Notify(notify, null, wd);

            if (remove && this.IsWorkDirItemRemovable(in wd))
            {
                this.removes.Add(wd.Path);
            }

            workDirItem = Advance(workDir);
        }
        else
        {
            // Untracked or ignored: which one isn't known until the iterator moves past it
            bool removable = this.IsWorkDirItemRemovable(in wd);

            workDirItem = workDir.AdvanceOver(out var next, out var status) ? next : null;

            if (status == GitIteratorStatus.Ignored)
            {
                notify = GitCheckoutNotifyFlags.Ignored;
                remove = this.IsSet(GitCheckoutStrategy.RemoveIgnored);
            }
            else
            {
                notify = GitCheckoutNotifyFlags.Untracked;
                remove = this.IsSet(GitCheckoutStrategy.RemoveUntracked);
            }

            this.Notify(notify, null, wd);

            if (remove && removable)
            {
                this.removes.Add(wd.Path);
            }
        }
    }

    /// <summary>
    /// Whether a submodule is known only from the configuration: it is in neither the index nor HEAD.
    /// </summary>
    private bool IsSubmoduleConfigOnly(string path)
    {
        if (!GitDiff.TryLookupSubmodule(this.repository, path, out var submodule))
        {
            return true;
        }

        try
        {
            return submodule.Location == GitSubmoduleStatus.InConfig;
        }
        catch (Exception e) when (e is GitException or IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>
    /// Whether a directory has no entries.
    /// </summary>
    private bool IsEmptyDirectory(string path)
    {
        try
        {
            string fullPath = this.TargetFullPath(path);

            // Whether a directory has no entries
            return Directory.Exists(fullPath) && !Directory.EnumerateFileSystemEntries(fullPath).Any();
        }
        catch (Exception e) when (e is GitException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// The action for a delta whose path also has a working directory item at the same path.
    /// </summary>
    private CheckoutAction ActionWithWorkDir(GitDiffDelta delta, GitIterator workDir, in GitIndexEntry wd)
    {
        var action = CheckoutAction.None;

        if (this.IsSet(GitCheckoutStrategy.None))
        {
            return action;
        }

        switch (delta.Status)
        {
            case GitDeltaType.Unmodified: // case 14/15 or 33
                if (this.IsWorkDirModified(in delta.oldFile, in delta.newFile, in wd))
                {
                    this.Notify(GitCheckoutNotifyFlags.Dirty, delta, wd);
                    action = this.ActionIf(GitCheckoutStrategy.Force, CheckoutAction.UpdateBlob, CheckoutAction.None);
                }

                break;

            case GitDeltaType.Added: // case 3, 4 or 6
                action = CurrentIsIgnored(workDir)
                    ? this.ActionIf(GitCheckoutStrategy.DontOverwriteIgnored, CheckoutAction.Conflict, CheckoutAction.UpdateBlob)
                    : this.ActionIf(GitCheckoutStrategy.Force, CheckoutAction.UpdateBlob, CheckoutAction.Conflict);
                break;

            case GitDeltaType.Deleted:
                action = this.IsWorkDirModified(in delta.oldFile, in delta.newFile, in wd)
                    ? this.ActionIf(GitCheckoutStrategy.Force, CheckoutAction.Remove, CheckoutAction.Conflict)
                    : CheckoutAction.Remove;
                break;

            case GitDeltaType.Modified:
                action = wd.Mode != CommitMode && this.IsWorkDirModified(in delta.oldFile, in delta.newFile, in wd)
                    ? this.ActionIf(GitCheckoutStrategy.Force, CheckoutAction.UpdateBlob, CheckoutAction.Conflict)
                    : CheckoutAction.UpdateBlob;
                break;

            case GitDeltaType.TypeChange: // case 22, 23, 29, 30
                if (delta.oldFile.Mode == GitFileMode.Tree)
                {
                    if (wd.Mode == TreeMode)
                    {
                        // Either deleting the items of the old tree deletes the directory, or the blob update will
                        // conflict...
                        action = CheckoutAction.UpdateBlob;
                    }
                    else if (wd.Mode == CommitMode)
                    {
                        // The working directory is maybe a "phantom" submodule: treat it as a tree if the only
                        // submodule information comes from the configuration
                        action = this.IsSubmoduleConfigOnly(wd.Path)
                            ? CheckoutAction.UpdateBlob
                            : this.ActionIf(GitCheckoutStrategy.Force, CheckoutAction.RemoveAndUpdate, CheckoutAction.Conflict);
                    }
                    else
                    {
                        action = this.ActionIf(GitCheckoutStrategy.Force, CheckoutAction.Remove, CheckoutAction.Conflict);
                    }
                }
                else if (this.IsWorkDirModified(in delta.oldFile, in delta.newFile, in wd))
                {
                    action = this.ActionIf(GitCheckoutStrategy.Force, CheckoutAction.RemoveAndUpdate, CheckoutAction.Conflict);
                }
                else
                {
                    action = CheckoutAction.RemoveAndUpdate;
                }

                // Don't update if the type changes to a tree
                if (delta.newFile.Mode == GitFileMode.Tree)
                {
                    action &= ~CheckoutAction.UpdateBlob;
                }

                break;
        }

        return this.ActionCommon(action, delta, wd);
    }

    /// <summary>
    /// The action for a file in the working directory where the delta needs a directory.
    /// </summary>
    private CheckoutAction ActionWithWorkDirBlocker(GitDiffDelta delta, in GitIndexEntry wd)
    {
        var action = CheckoutAction.None;

        if (this.IsSet(GitCheckoutStrategy.None))
        {
            return action;
        }

        switch (delta.Status)
        {
            case GitDeltaType.Unmodified:
                // Should show the delta as dirty / deleted
                this.Notify(GitCheckoutNotifyFlags.Dirty, delta, wd);
                action = this.ActionIf(GitCheckoutStrategy.Force, CheckoutAction.RemoveAndUpdate, CheckoutAction.None);
                break;

            case GitDeltaType.Added:
            case GitDeltaType.Modified:
                action = this.ActionIf(GitCheckoutStrategy.Force, CheckoutAction.RemoveAndUpdate, CheckoutAction.Conflict);
                break;

            case GitDeltaType.Deleted:
                action = this.ActionIf(GitCheckoutStrategy.Force, CheckoutAction.Remove, CheckoutAction.Conflict);
                break;

            case GitDeltaType.TypeChange:
                // Type changes: removed and updated with Force, otherwise a conflict
                action = this.ActionIf(GitCheckoutStrategy.Force, CheckoutAction.RemoveAndUpdate, CheckoutAction.Conflict);
                break;
        }

        return this.ActionCommon(action, delta, wd);
    }

    /// <summary>
    /// The action for a directory in the working directory where the delta is a file.
    /// </summary>
    private CheckoutAction ActionWithWorkDirDirectory(GitDiffDelta delta, GitIterator workDir, in GitIndexEntry wd)
    {
        var action = CheckoutAction.None;

        if (this.IsSet(GitCheckoutStrategy.None))
        {
            return action;
        }

        switch (delta.Status)
        {
            case GitDeltaType.Unmodified:
                this.Notify(GitCheckoutNotifyFlags.Dirty, delta, null);
                this.Notify(GitCheckoutNotifyFlags.Untracked, null, wd);
                action = this.ActionIf(GitCheckoutStrategy.Force, CheckoutAction.RemoveAndUpdate, CheckoutAction.None);
                break;

            case GitDeltaType.Added: // case 4 (and 7 for dir)
            case GitDeltaType.Modified: // case 20 (or 37 but not really)
                if (delta.oldFile.Mode == GitFileMode.Commit)
                {
                    // Expected a submodule (and maybe found one)
                }
                else if (delta.newFile.Mode != GitFileMode.Tree)
                {
                    action = CurrentIsIgnored(workDir)
                        ? this.ActionIf(GitCheckoutStrategy.DontOverwriteIgnored, CheckoutAction.Conflict, CheckoutAction.RemoveAndUpdate)
                        : this.ActionIf(GitCheckoutStrategy.Force, CheckoutAction.RemoveAndUpdate, CheckoutAction.Conflict);
                }

                break;

            case GitDeltaType.Deleted: // case 11 (and 27 for dir)
                if (delta.oldFile.Mode != GitFileMode.Tree)
                {
                    this.Notify(GitCheckoutNotifyFlags.Untracked, null, wd);
                }

                break;

            case GitDeltaType.TypeChange: // case 24 or 31
                if (delta.oldFile.Mode == GitFileMode.Tree)
                {
                    // For a typechange from a directory, remove the directory and add the blob, but it isn't safe to
                    // remove a directory with modified files. Safely removing the children removes the parent when
                    // it is left empty though, so removing the directory can wait, and works when no children are
                    // left.
                    action = CheckoutAction.UpdateBlob;
                }
                else if (delta.newFile.Mode != GitFileMode.Tree)
                {
                    // For a typechange to a directory, the directory is already there, so nothing to do
                    action = this.ActionIf(GitCheckoutStrategy.Force, CheckoutAction.RemoveAndUpdate, CheckoutAction.Conflict);
                }

                break;
        }

        return this.ActionCommon(action, delta, wd);
    }

    /// <summary>
    /// The action for a delta whose path is an empty directory in the working directory.
    /// </summary>
    private CheckoutAction ActionWithWorkDirEmptyDirectory(GitDiffDelta delta)
    {
        var action = this.ActionNoWorkDir(delta);

        // An empty directory can always be removed safely
        if (action != CheckoutAction.None)
        {
            action |= CheckoutAction.Remove;
        }

        return action;
    }

    /// <summary>
    /// The action for <paramref name="delta"/>, moving the working directory iterator along (handling the items it passes).
    /// </summary>
    private CheckoutAction Action(
        GitDiffDelta delta,
        GitIterator workDir,
        ref GitIndexEntry? workDirItem,
        GitPathspec pathspec)
    {
        string deltaPath = delta.oldFile.Path;

        // Move the working directory iterator to follow along with the deltas
        while (true)
        {
            if (workDirItem is not { } wd)
            {
                return this.ActionNoWorkDir(delta);
            }

            int cmp = this.StrCompare(wd.Path, deltaPath);

            // Placement of the workdir item relative to the delta's path:
            // 1. before it ("a/a" before "a/b")
            // 2. a prefix of it, and expandable ("a/" before "a/b")
            // 3. a prefix of it, and not expandable ("a/b" before "a/b/c")
            // 4. equal to it ("a/b" and "a/b")
            // 5. sorts after it, while the delta is a prefix of it ("a/b/c" follows "a/b/" or "a/b")
            // 6. sorts after it ("a/c" after "a/b")

            if (cmp < 0)
            {
                if (this.PrefixCompare(deltaPath, wd.Path) == 0)
                {
                    if (wd.Mode == TreeMode)
                    {
                        // Case 2: the entry is prefixed by a working directory tree
                        workDirItem = AdvanceInto(workDir);
                        continue;
                    }

                    // Maybe case 3: the working directory has a non-directory where a directory is expected
                    if (deltaPath[wd.Path.Length] == '/')
                    {
                        var blocked = this.ActionWithWorkDirBlocker(delta, in wd);
                        workDirItem = Advance(workDir);
                        return blocked;
                    }
                }

                // Case 1: handle the working directory item (if it matches the pathspec)
                this.ActionWorkDirOnly(workDir, ref workDirItem, pathspec);
                continue;
            }

            if (cmp == 0)
            {
                // Case 4
                var action = this.ActionWithWorkDir(delta, workDir, in wd);
                workDirItem = Advance(workDir);
                return action;
            }

            if (this.PrefixCompare(wd.Path, deltaPath) == 0)
            {
                // Case 5
                if (wd.Path[deltaPath.Length] != '/')
                {
                    return this.ActionNoWorkDir(delta);
                }

                if (delta.Status == GitDeltaType.TypeChange)
                {
                    if (delta.oldFile.Mode == GitFileMode.Tree)
                    {
                        var action = this.ActionWithWorkDir(delta, workDir, in wd);
                        workDirItem = AdvanceInto(workDir);
                        return action;
                    }

                    if (delta.newFile.Mode is GitFileMode.Tree or GitFileMode.Commit
                        || delta.oldFile.Mode == GitFileMode.Commit)
                    {
                        var action = this.ActionWithWorkDir(delta, workDir, in wd);
                        workDirItem = Advance(workDir);
                        return action;
                    }
                }

                return this.IsEmptyDirectory(wd.Path)
                    ? this.ActionWithWorkDirEmptyDirectory(delta)
                    : this.ActionWithWorkDirDirectory(delta, workDir, in wd);
            }

            // Case 6: the working directory item is after the delta
            return this.ActionNoWorkDir(delta);
        }
    }

    // Moves the working directory iterator on
    private static GitIndexEntry? Advance(GitIterator iterator)
    {
        return iterator.Advance(out var entry) ? entry : null;
    }

    // Moves the working directory iterator into a directory; a directory that can't be read fails the checkout
    private static GitIndexEntry? AdvanceInto(GitIterator iterator)
    {
        return iterator.AdvanceInto(out var entry) switch
        {
            GitIteratorResult.Entry => entry,
            GitIteratorResult.Over => null,
            GitIteratorResult.NotADirectory => iterator.TryGetCurrent(out entry) ? entry : null,
            _ => throw new GitOSException("failed to read directory")
        };
    }

    // Whether the working directory iterator's current item is ignored
    private static bool CurrentIsIgnored(GitIterator iterator)
    {
        return iterator is GitFileSystemIterator { Type: GitIteratorType.WorkDir } fileSystem && fileSystem.CurrentIsIgnored;
    }

    /// <summary>
    /// Verifies the paths of an action: they must be valid for the file system.
    /// </summary>
    private void VerifyPaths(CheckoutAction action, GitDiffDelta delta)
    {
        var flags = GitPath.DefaultWorkDirectoryPathValidation;

        if ((action & CheckoutAction.Remove) != 0
            && !GitPath.PathStringIsValid(this.repository, delta.oldFile.Path, (FilePermissions)delta.oldFile.Mode, flags))
        {
            throw new GitException($"cannot remove invalid path '{delta.oldFile.Path}'");
        }

        if ((action & ~CheckoutAction.Remove) != 0
            && !GitPath.PathStringIsValid(this.repository, delta.newFile.Path, (FilePermissions)delta.newFile.Mode, flags))
        {
            throw new GitException($"cannot checkout to invalid path '{delta.newFile.Path}'");
        }
    }

    /// <summary>
    /// The action for every delta of the diff, and how many of each there are.
    /// </summary>
    /// <exception cref="GitCheckoutConflictException">
    /// There are conflicts, and <see cref="GitCheckoutStrategy.AllowConflicts"/> isn't set.
    /// </exception>
    private void GetActions(GitIterator workDir, out CheckoutAction[] actions, out int[] counts)
    {
        var pathspec = new GitPathspec(this.options.Paths);
        var deltas = this.Diff;

        GitIndexEntry? workDirItem = workDir.TryGetCurrent(out var first) ? first : null;

        counts = new int[(int)CheckoutAction.Max + 1];
        actions = new CheckoutAction[deltas.Count];

        for (int i = 0; i < deltas.Count; i++)
        {
            var delta = deltas[i];
            var action = this.Action(delta, workDir, ref workDirItem, pathspec);

            this.VerifyPaths(action, delta);

            actions[i] = action;

            if ((action & CheckoutAction.Remove) != 0)
            {
                counts[(int)CheckoutAction.Remove]++;
            }

            if ((action & CheckoutAction.UpdateBlob) != 0)
            {
                counts[(int)CheckoutAction.UpdateBlob]++;
            }

            if ((action & CheckoutAction.UpdateSubmodule) != 0)
            {
                counts[(int)CheckoutAction.UpdateSubmodule]++;
            }

            if ((action & CheckoutAction.Conflict) != 0)
            {
                counts[(int)CheckoutAction.Conflict]++;
            }
        }

        // Handles the working directory items left after the diff's deltas
        while (workDirItem != null)
        {
            this.ActionWorkDirOnly(workDir, ref workDirItem, pathspec);
        }

        counts[(int)CheckoutAction.Remove] += this.removes.Count;

        int conflicts = counts[(int)CheckoutAction.Conflict];

        if (conflicts > 0 && !this.IsSet(GitCheckoutStrategy.AllowConflicts))
        {
            throw new GitCheckoutConflictException(
                $"{conflicts} {(conflicts == 1 ? "conflict prevents" : "conflicts prevent")} checkout");
        }

        this.GetRemoveConflicts(workDir, pathspec);
        this.GetUpdateConflicts(workDir, pathspec);

        counts[(int)CheckoutAction.RemoveConflict] = this.removeConflicts.Count;
        counts[(int)CheckoutAction.UpdateConflict] = this.updateConflicts.Count;
    }

    /// <summary>
    /// Whether a side of the conflict matches the pathspec.
    /// </summary>
    private bool ConflictPathspecMatch(GitIterator workDir, GitPathspec pathspec, in GitIndexConflict conflict)
    {
        bool disable = this.IsSet(GitCheckoutStrategy.DisablePathspecMatch);

        return (conflict.Ours is { } ours && pathspec.Match(ours.Path, disable, workDir.IgnoreCase, out _, out _))
               || (conflict.Theirs is { } theirs && pathspec.Match(theirs.Path, disable, workDir.IgnoreCase, out _, out _))
               || (conflict.Ancestor is { } ancestor && pathspec.Match(ancestor.Path, disable, workDir.IgnoreCase, out _, out _));
    }

    /// <summary>
    /// The conflicts of the repository's index are removed.
    /// </summary>
    private void GetRemoveConflicts(GitIterator workDir, GitPathspec pathspec)
    {
        if (this.IsSet(GitCheckoutStrategy.DontUpdateIndex))
        {
            return;
        }

        foreach (var conflict in this.index.EnumerateConflicts())
        {
            if (this.ConflictPathspecMatch(workDir, pathspec, in conflict))
            {
                // Appends a conflict's removal, using the path of its first side
                this.removeConflicts.Add(conflict.Path);
            }
        }
    }

    /// <summary>
    /// Whether files in the way should be removed. On a case-insensitive file system, they are.
    /// </summary>
    private bool ShouldRemoveExisting()
    {
        int ignoreCase;

        try
        {
            ignoreCase = this.repository.ConfigMapLookup(GitConfigMapItem.IgnoreCase);
        }
        catch (GitException)
        {
            ignoreCase = 0;
        }

        return ignoreCase != 0 && !this.IsSet(GitCheckoutStrategy.DontRemoveExisting);
    }

    /// <summary>
    /// Makes the directory for a checkout path, with the given options.
    /// </summary>
    private void MakeDirectory(string path, string? basePath, UnixFileMode mode, DirectoryCreateOptions flags)
    {
        FileSystemHelpers.CreateDirectoryRelative(path, basePath, mode, flags, this.mkdirCache);
    }

    /// <summary>
    /// Makes the directories of <paramref name="path"/> (a full path), so its file can be written.
    /// </summary>
    private void MakePathToFile(string path, UnixFileMode mode)
    {
        bool removeExisting = this.ShouldRemoveExisting();
        var flags = (removeExisting ? MkdirRemoveExisting : MkdirNormal) | DirectoryCreateOptions.SkipLast;

        this.MakeDirectory(path, this.options.TargetDirectory, mode, flags);

        if (!removeExisting)
        {
            return;
        }

        var lstat = FileSystemHelpers.LinkStat(path, out _, false);

        if (lstat == FileSystemHelpers.FileSystemResult.Success)
        {
            // Something already has this name: a file, link or directory. Removing the old items normally handles it, except
            // on a case-insensitive file system or when DontRemoveExisting is set. Remove the similarly named file, then write
            // the new one.
            FileSystemHelpers.RemoveDirectoryRecursive(path, null, DirectoryRemoveOptions.RemoveFiles);
        }
        else if (lstat != FileSystemHelpers.FileSystemResult.NotFound)
        {
            throw new GitFileSystemException($"failed to stat '{path}'");
        }
    }

    /// <summary>
    /// Writes the blob, through the filters, to <paramref name="path"/>.
    /// </summary>
    /// <returns>The stat data of the file, with the mode of the entry.</returns>
    private Stat BlobContentToFile(GitBlob blob, string path, string hintPath, uint entryFileMode)
    {
        uint fileMode = this.options.FileMode != 0 ? (uint)this.options.FileMode : entryFileMode;

        this.MakePathToFile(path, this.options.DirectoryMode);

        uint mode = fileMode != 0 ? fileMode : (uint)GitFileMode.Blob;

        var streamOptions = new FileStreamOptions
        {
            Mode = this.options.FileOpenMode,
            Access = FileAccess.Write,
            Share = FileShare.ReadWrite | FileShare.Delete
        };

        if (!OperatingSystem.IsWindows())
        {
            streamOptions.UnixCreateMode = (UnixFileMode)(mode & 0xFFF);
        }

        FileStream file;

        try
        {
            file = new FileStream(path, streamOptions);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new GitOSException($"could not open '{path}' for writing", e);
        }

        using (file)
        {
            GitFilterList? filters = null;

            if (!this.options.DisableFilters)
            {
                var session = new GitFilterSession { AttributeSession = this.attributeSession };

                filters = GitFilterList.Load(this.repository, blob, hintPath, GitFilterMode.ToWorktree, session);
            }

            try
            {
                if (filters != null)
                {
                    filters.StreamFromBlob(blob, file);
                }
                else
                {
                    using var content = blob.GetContentStream();
                    content.CopyTo(file);
                }
            }
            catch (IOException e)
            {
                throw new GitOSException($"could not write to '{path}'", e);
            }
        }

        if (!FileSystemHelpers.p_stat(path, out var st))
        {
            throw new GitOSException($"failed to stat '{path}'");
        }

        st.st_mode = (FilePermissions)entryFileMode;

        return st;
    }

    /// <summary>
    /// Makes a symbolic link to the blob's content (or, without <c>core.symlinks</c>, a file holding it).
    /// </summary>
    private Stat BlobContentToLink(GitBlob blob, string path)
    {
        this.MakePathToFile(path, this.options.DirectoryMode);

        string linkTarget = Encoding.UTF8.GetString(blob.GetRawContent().Span);

        if (this.canSymlink)
        {
            try
            {
                File.CreateSymbolicLink(path, linkTarget);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new GitOSException($"could not create symlink {path}", e);
            }
        }
        else
        {
            FileSystemHelpers.CreateFakeSymlink(linkTarget, path);
        }

        if (!FileSystemHelpers.p_lstat(path, out var st))
        {
            throw new GitException($"could not stat symlink {path}");
        }

        st.st_mode = (FilePermissions)LinkMode;

        return st;
    }

    /// <summary>
    /// Updates the index entry of a written file.
    /// </summary>
    private void UpdateIndex(in GitDiffFile file, in Stat st)
    {
        var entry = new GitIndexEntry { Path = file.Path };

        GitIndex.InitFromStat(ref entry, in st, true);
        entry.Id = file.Id;

        this.index.Add(in entry);
    }

    /// <summary>
    /// Updates the index entry of a submodule in the checkout.
    /// </summary>
    private void SubmoduleUpdateIndex(in GitDiffFile file)
    {
        // Update the index unless prevented
        if (this.IsSet(GitCheckoutStrategy.DontUpdateIndex))
        {
            return;
        }

        string fullPath = this.TargetFullPath(file.Path);

        if (!FileSystemHelpers.p_stat(fullPath, out var st))
        {
            throw new GitException($"could not stat submodule {file.Path}");
        }

        st.st_mode = (FilePermissions)CommitMode;

        this.UpdateIndex(in file, in st);
    }

    /// <summary>
    /// Makes the submodule's directory and updates the index.
    /// </summary>
    /// <remarks>
    /// The submodule itself isn't checked out: the <c>UpdateSubmodules*</c> strategies aren't implemented, so only its
    /// directory is made.
    /// </remarks>
    private void CheckoutSubmodule(in GitDiffFile file)
    {
        // Until submodules are supported, UpdateOnly means do nothing here
        if (this.IsSet(GitCheckoutStrategy.UpdateOnly))
        {
            return;
        }

        this.MakeDirectory(
            file.Path,
            this.options.TargetDirectory,
            this.options.DirectoryMode,
            this.ShouldRemoveExisting() ? MkdirRemoveExisting : MkdirNormal);

        var error = GitSubmodules.TryLookup(this.repository, file.Path, this.repository.SubmoduleCache, out _);

        // Repositories with submodules in the tree that don't have a .gitmodules have been observed: core Git just
        // makes an empty directory
        if (error is not GitSubmoduleLookupError.None and not GitSubmoduleLookupError.NotFound)
        {
            throw GitSubmodules.LookupException(error, file.Path);
        }

        // TODO: checkout strategy options are not applied to submodules yet. Two cases remain:
        // 1 - the submodule is checked out, but HEAD must move to the new OID, or
        // 2 - the submodule is not checked out and should be checked out recursively
        this.SubmoduleUpdateIndex(in file);
    }

    /// <summary>
    /// Whether <paramref name="path"/> exists with the same type.
    /// </summary>
    private static bool IsSafeForUpdateOnly(string path, uint expectedMode)
    {
        var lstat = FileSystemHelpers.LinkStat(path, out var st, false);

        if (lstat != FileSystemHelpers.FileSystemResult.Success)
        {
            // When it doesn't exist, it's no error, and no update
            if (lstat is FileSystemHelpers.FileSystemResult.NotFound or FileSystemHelpers.FileSystemResult.NotDirectory)
            {
                return false;
            }

            throw new GitOSException($"failed to stat '{path}'");
        }

        // Only safe for update when the type of file is the same
        return ((uint)st.st_mode & ~0x1FFu) == (expectedMode & ~0x1FFu);
    }

    /// <summary>
    /// Writes the content of an entry to the working directory.
    /// </summary>
    /// <returns>
    /// The stat data of what was written, or <see langword="null"/> when a directory was in the way and conflicts
    /// are allowed.
    /// </returns>
    private Stat? WriteContent(in GitObjectID id, string fullPath, string hintPath, uint mode)
    {
        var blob = this.repository.Objects.LookupBlob(in id);

        try
        {
            return GitIndexEntry.IsLinkMode(mode)
                ? this.BlobContentToLink(blob, fullPath)
                : this.BlobContentToFile(blob, fullPath, hintPath, mode);
        }
        catch (GitFileSystemException) when (this.IsSet(GitCheckoutStrategy.AllowConflicts))
        {
            // An existing directory blocks writing the blob: a typechange conflict in a parent directory must have caused it.
            // Suppress the error and go on; the index is left alone.
            return null;
        }
    }

    /// <summary>
    /// Writes the blob of an entry to the working directory, as a file or a symbolic link.
    /// </summary>
    private void CheckoutBlob(in GitDiffFile file)
    {
        string fullPath = this.TargetFullPath(file.Path);

        if (this.IsSet(GitCheckoutStrategy.UpdateOnly) && !IsSafeForUpdateOnly(fullPath, (uint)file.Mode))
        {
            return;
        }

        var st = this.WriteContent(in file.Id, fullPath, file.Path, (uint)file.Mode);

        // Update the index unless prevented
        if (st is { } stat && !this.IsSet(GitCheckoutStrategy.DontUpdateIndex))
        {
            this.UpdateIndex(in file, in stat);
        }
    }

    /// <summary>
    /// Removes the working directory items that the checkout replaces.
    /// </summary>
    private void RemoveTheOld(CheckoutAction[] actions)
    {
        var flags = DirectoryRemoveOptions.EmptyParents
                    | DirectoryRemoveOptions.RemoveFiles
                    | DirectoryRemoveOptions.RemoveBlockers;

        if ((this.options.Strategy & GitCheckoutStrategy.SkipLockedDirectories) != 0)
        {
            flags |= DirectoryRemoveOptions.SkipNonEmpty;
        }

        string fullPath = this.TargetFullPath(null);
        var deltas = this.Diff;

        for (int i = 0; i < deltas.Count; i++)
        {
            if ((actions[i] & CheckoutAction.Remove) == 0)
            {
                continue;
            }

            var delta = deltas[i];

            FileSystemHelpers.RemoveDirectoryRecursive(delta.oldFile.Path, fullPath, flags);

            this.completedSteps++;
            this.ReportProgress(delta.oldFile.Path);

            if ((actions[i] & CheckoutAction.UpdateBlob) == 0 && !this.IsSet(GitCheckoutStrategy.DontUpdateIndex))
            {
                this.index.Remove(delta.oldFile.Path, 0);
            }
        }

        foreach (string path in this.removes)
        {
            FileSystemHelpers.RemoveDirectoryRecursive(path, fullPath, flags);

            this.completedSteps++;
            this.ReportProgress(path);

            if (!this.IsSet(GitCheckoutStrategy.DontUpdateIndex))
            {
                if (path.EndsWith('/'))
                {
                    this.index.RemoveDirectory(path, 0);
                }
                else
                {
                    this.index.Remove(path, 0);
                }
            }
        }
    }

    /// <summary>
    /// Creates the new items: the blobs, then the symbolic links.
    /// </summary>
    private void CreateTheNew(CheckoutAction[] actions)
    {
        var deltas = this.Diff;

        for (int pass = 0; pass < 2; pass++)
        {
            bool links = pass == 1;

            for (int i = 0; i < deltas.Count; i++)
            {
                var delta = deltas[i];

                if ((actions[i] & CheckoutAction.UpdateBlob) != 0
                    && GitIndexEntry.IsLinkMode((uint)delta.newFile.Mode) == links)
                {
                    this.CheckoutBlob(in delta.newFile);

                    this.completedSteps++;
                    this.ReportProgress(delta.newFile.Path);
                }
            }
        }
    }

    /// <summary>
    /// Creates the directories of the submodules.
    /// </summary>
    private void CreateSubmodules(CheckoutAction[] actions)
    {
        var deltas = this.Diff;

        for (int i = 0; i < deltas.Count; i++)
        {
            if ((actions[i] & CheckoutAction.UpdateSubmodule) != 0)
            {
                var delta = deltas[i];

                this.CheckoutSubmodule(in delta.newFile);

                this.completedSteps++;
                this.ReportProgress(delta.newFile.Path);
            }
        }
    }

    /// <summary>
    /// Removes the conflicts of the index that the checkout removes.
    /// </summary>
    private void RemoveConflicts()
    {
        foreach (string path in this.removeConflicts)
        {
            bool removed = this.index.RemoveConflict(path);
            Debug.Assert(removed);

            this.completedSteps++;
        }
    }

    /// <summary>
    /// Copies the target index's REUC and NAME entries.
    /// </summary>
    private void ExtensionsUpdateIndex()
    {
        if (this.IsSet(GitCheckoutStrategy.UpdateOnly) || this.extensionsSource is not { } source)
        {
            return;
        }

        for (int i = 0; i < source.ReucEntryCount; i++)
        {
            var reuc = source.GetReucEntry(i);

            this.index.AddReuc(
                reuc.Path,
                reuc.AncestorMode, reuc.AncestorId,
                reuc.OurMode, reuc.OurId,
                reuc.TheirMode, reuc.TheirId);
        }

        for (int i = 0; i < source.NameEntryCount; i++)
        {
            var name = source.GetNameEntry(i);

            this.index.AddName(name.Ancestor, name.Ours, name.Theirs);
        }
    }
}
