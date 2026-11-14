using System.Diagnostics;
using System.IO.Enumeration;

using Mono.Unix.Native;

using SharpGit2.Managed.Attributes;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.ObjectDB;
using SharpGit2.Managed.Tree;

namespace SharpGit2.Managed.Internal;

/// <summary>
/// The filesystem and working directory iterators.
/// </summary>
/// <remarks>
/// <para>
/// Directories are read a level at a time, sorted with a trailing '/' (index order). A directory that is a submodule
/// in the tree or index is returned as a commit entry.
/// </para>
/// <para>
/// The working directory iterator also honors the ignore rules and skips <c>.git</c>. File names that aren't valid
/// UTF-8 are decoded lossily by .NET.
/// </para>
/// </remarks>
internal sealed class GitFileSystemIterator : GitIterator
{
    private const int MaxDepth = 100;
    private const uint ModeUnreadable = 0;

    // A file or directory found in a directory listing
    private sealed class Entry
    {
        public Stat Stat;

        /// <summary>The path relative to the root, with a trailing '/' for a directory.</summary>
        public string Path = "";

        public PathListMatch Match;

        public GitObjectID Id;

        public uint Mode => (uint)this.Stat.st_mode;
    }

    // A directory being read: its entries and the position of the next one
    private sealed class Frame
    {
        public readonly List<Entry> Entries = [];

        public int NextIndex;

        /// <summary>The length of the path of the directory (with its '/').</summary>
        public int PathLength;

        public GitIgnoreStatus IsIgnored;

        public Entry? Current => this.NextIndex == 0 ? null : this.Entries[this.NextIndex - 1];
    }

    private readonly string root;
    private readonly GitTree? tree;
    private readonly GitIndexSnapshot? indexSnapshot;
    private readonly GitObjectIDType objectIdType;
    private readonly List<Frame> frames = [];
    private GitIgnores? ignores;

    private GitIndexEntry entry;
    private GitIgnoreStatus currentIsIgnored;

    public GitFileSystemIterator(
        GitIteratorType type,
        GitRepository? repository,
        string root,
        GitIndex? index,
        GitTree? tree,
        in GitIteratorOptions options)
        : base(type)
    {
        this.root = root.Length == 0 || root[^1] != '/' ? root + "/" : root;

        this.InitCommon(repository, index, in options);

        this.tree = tree;

        if (index != null)
        {
            this.indexSnapshot = index.GetSnapshot();
        }

        this.objectIdType = options.ObjectIdType == default ? GitObjectIDType.Default : options.ObjectIdType;

        this.Init();
    }

    private bool HonorIgnores => (this.Flags & GitIteratorFlags.HonorIgnores) != 0;

    private Frame? CurrentFrame => this.frames.Count > 0 ? this.frames[^1] : null;

    private Frame? ParentFrame => this.frames.Count > 1 ? this.frames[^2] : null;

    private static bool IsDirectory(uint mode) => (mode & 0xF000) == 0x4000;

    private static bool IsRegular(uint mode) => (mode & 0xF000) == 0x8000;

    private static bool IsLink(uint mode) => (mode & 0xF000) == 0xA000;

    /// <summary>
    /// The mode that git stores for a file with the raw mode <paramref name="rawMode"/>.
    /// </summary>
    internal static uint CanonicalMode(uint rawMode)
    {
        if (IsRegular(rawMode))
        {
            return 0x8000 | ((rawMode & 0x40) != 0 ? 0x1EDu : 0x1A4u);
        }

        if (IsLink(rawMode))
        {
            return 0xA000;
        }

        if ((rawMode & 0xF000) == 0xE000)
        {
            return 0xE000;
        }

        return IsDirectory(rawMode) ? 0x4000u : 0;
    }

    /// <summary>
    /// Whether a directory is listed as a submodule in the tree or the index.
    /// </summary>
    private bool IsSubmodule(string path)
    {
        // First, a submodule in HEAD?
        if (this.tree != null)
        {
            try
            {
                if (this.tree.GetEntryByPath(path).FileModeRaw == (FilePermissions)GitFileMode.Commit)
                {
                    return true;
                }
            }
            catch (GitTreeException)
            {
                // Not in the tree
            }
        }

        if (this.indexSnapshot is { } snapshot && snapshot.TryFind(path, 0, out int position))
        {
            return snapshot[position].Mode == (uint)GitFileMode.Commit;
        }

        return false;
    }

    // Pushes the ignore rules that apply to a new directory frame
    private void PushIgnores(Entry? frameEntry, Frame newFrame)
    {
        if (!this.HonorIgnores)
        {
            return;
        }

        newFrame.IsIgnored = this.ignores!.Lookup(frameEntry?.Path ?? "", true);

        // Not the top-level directory
        if (frameEntry != null)
        {
            var previousFrame = this.ParentFrame!;

            // Inherit from the parent when no rule says
            if (newFrame.IsIgnored <= GitIgnoreStatus.NotFound)
            {
                newFrame.IsIgnored = previousFrame.IsIgnored;
            }

            // Push the ignore files of this directory
            this.ignores.PushDirectory(frameEntry.Path[previousFrame.PathLength..]);
        }
    }

    /// <summary>
    /// Whether a path (not stat'ed yet) is in the range and path list.
    /// </summary>
    private bool ExaminePath(Entry? frameEntry, string path, out bool directoryExpected, out PathListMatch match)
    {
        directoryExpected = false;
        match = PathListMatch.None;

        bool isDirectory = false;
        var pathMatch = PathListMatch.Full;

        if (this.Start is { } start)
        {
            int cmp = this.StrNCompare(path, start, path.Length);

            // Not stat'ed yet, so it may be a directory matching the start prefix
            if (cmp == 0)
            {
                char next = path.Length < start.Length ? start[path.Length] : '\0';

                if (next == '/')
                {
                    isDirectory = true;
                }
                else if (next != '\0')
                {
                    cmp = -1;
                }
            }

            if (cmp < 0)
            {
                return false;
            }
        }

        if (this.End is { } end && this.StrNCompare(path, end, end.Length) > 0)
        {
            return false;
        }

        // With a path list, look now to save a stat
        if (this.PathListCount > 0)
        {
            // If the parent was included explicitly, so is this
            pathMatch = frameEntry != null && frameEntry.Match != PathListMatch.IsParent
                ? PathListMatch.Full
                : this.PathListSearch(path);

            if (pathMatch == PathListMatch.None)
            {
                return false;
            }

            // The path list entry tells what to expect
            if (pathMatch is PathListMatch.IsDirectory or PathListMatch.IsParent)
            {
                isDirectory = true;
            }
        }

        directoryExpected = isDirectory;
        match = pathMatch;
        return true;
    }

    // Whether the path is the .git directory
    private bool IsDotGit(string path)
    {
        if ((this.Flags & GitIteratorFlags.IgnoreDotGit) == 0)
        {
            return false;
        }

        var name = path.AsSpan();

        if (name.Length > 0 && name[^1] == '/')
        {
            name = name[..^1];
        }

        if (name.Length < 4 || !name[^4..].Equals(".git", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return name.Length == 4 || name[^5] == '/';
    }

    // The id of a file entry; a directory gets an empty id
    private GitObjectID HashEntry(Entry entry)
    {
        if (IsDirectory(entry.Mode))
        {
            return new GitObjectID(this.objectIdType);
        }

        if (this.Type == GitIteratorType.WorkDir)
        {
            return this.Repository!.HashFile(entry.Path, GitObjectType.Blob);
        }

        string fullPath = this.root + entry.Path;
        GitPath.ValidatePathLength(this.Repository, fullPath);

        return GitObjectDatabase.Hash(fullPath, GitObjectType.Blob, this.objectIdType);
    }

    /// <summary>
    /// Reads a directory into a new frame.
    /// </summary>
    /// <returns><see langword="false"/> if the directory couldn't be read.</returns>
    private bool PushFrame(Entry? frameEntry)
    {
        if (this.frames.Count == MaxDepth)
        {
            throw new GitException($"directory nesting too deep ({this.frames.Count})");
        }

        string directory = frameEntry != null ? this.root + frameEntry.Path : this.root;
        GitPath.ValidatePathLength(this.Repository, directory);

        // Any error here is the same as the directory not existing
        List<string> names;

        try
        {
            names = [.. new FileSystemEnumerable<string>(
                directory,
                static (ref FileSystemEntry e) => e.FileName.ToString(),
                new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false, RecurseSubdirectories = false })];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        var frame = new Frame { PathLength = frameEntry?.Path.Length ?? 0 };
        this.frames.Add(frame);

        // Is this directory ignored?
        this.PushIgnores(frameEntry, frame);

        // Precomposing only happens on macOS, as in git; elsewhere it is a no-op
        bool precompose = (this.Flags & GitIteratorFlags.PrecomposeUnicode) != 0 && GitPath.PrecomposeUnicodeSupported;
        string prefix = frameEntry?.Path ?? "";

        foreach (string rawName in names)
        {
            string name = precompose ? GitPath.Precompose(rawName) : rawName;
            string path = prefix + name;
            string fullPath = this.root + path;

            GitPath.ValidatePathLength(this.Repository, fullPath);

            // The range and path list, before the stat: this can tell the expected type
            if (!this.ExaminePath(frameEntry, path, out bool directoryExpected, out var match))
            {
                continue;
            }

            Stat stat;

            try
            {
                FileSystemHelpers.p_lstat(fullPath, out stat, throwOnError: true);
            }
            catch (Exception e)
            {
                if (e is FileNotFoundException or DirectoryNotFoundException)
                {
                    // Removed between the read and the lstat
                    continue;
                }
                else if (e is IOException or UnauthorizedAccessException)
                {
                    // Treat the file as unreadable
                    stat = default;
                    stat.st_mode = (FilePermissions)ModeUnreadable;
                }
                else
                {
                    throw;
                }
            }

            this.StatCalls++;

            uint mode = (uint)stat.st_mode;

            // Ignore wacky things in the filesystem
            if (!IsDirectory(mode) && !IsRegular(mode) && !IsLink(mode) && mode != ModeUnreadable)
            {
                continue;
            }

            if (this.IsDotGit(path))
            {
                continue;
            }

            if (IsDirectory(mode))
            {
                // Submodules become commit entries (without the trailing slash)
                if (this.IsSubmodule(path))
                {
                    stat.st_mode = (FilePermissions)GitFileMode.Commit;
                }
            }
            else if (directoryExpected)
            {
                // Not what the path list entry expected
                continue;
            }

            var newEntry = new Entry { Stat = stat, Match = match };

            // Suffix directory paths with a '/'
            newEntry.Path = IsDirectory(newEntry.Mode) ? path + "/" : path;

            if ((this.Flags & GitIteratorFlags.IncludeHash) != 0)
            {
                newEntry.Id = this.HashEntry(newEntry);
            }

            frame.Entries.Add(newEntry);
        }

        // Sort now that the directory suffixes are added
        bool ignoreCase = this.IgnoreCase;
        frame.Entries.Sort((a, b) => GitIndexPath.Compare(a.Path, b.Path, ignoreCase));

        return true;
    }

    // Pops the current frame
    private void PopFrame()
    {
        Debug.Assert(this.frames.Count > 0);

        this.frames.RemoveAt(this.frames.Count - 1);

        if (this.HonorIgnores)
        {
            this.ignores!.PopDirectory();
        }
    }

    // Sets the current entry
    private void SetCurrent(Entry current)
    {
        // Index entries only have 32-bit times and sizes; any mismatch only costs a hash.
        this.entry = new GitIndexEntry
        {
            ChangeTime = new GitIndexTime((int)current.Stat.st_ctime, (uint)current.Stat.st_ctime_nsec),
            ModifiedTime = new GitIndexTime((int)current.Stat.st_mtime, (uint)current.Stat.st_mtime_nsec),
            Device = (uint)current.Stat.st_dev,
            INode = (uint)current.Stat.st_ino,
            Mode = CanonicalMode(current.Mode),
            UserId = current.Stat.st_uid,
            GroupId = current.Stat.st_gid,
            FileSize = (uint)current.Stat.st_size,
            Id = (this.Flags & GitIteratorFlags.IncludeHash) != 0 ? current.Id : new GitObjectID(this.objectIdType),
            Path = current.Path
        };

        this.currentIsIgnored = GitIgnoreStatus.Unchecked;
    }

    public override bool TryGetCurrent(out GitIndexEntry entry)
    {
        if (!this.HasBeenAccessed)
        {
            return this.Advance(out entry);
        }

        if (this.frames.Count == 0)
        {
            entry = default;
            return false;
        }

        entry = this.entry;
        return true;
    }

    // Whether the current entry is a directory: a directory, or a symlink to one when descending symlinks
    private bool IsDirectoryEntry(Entry candidate)
    {
        if (IsDirectory(candidate.Mode))
        {
            return true;
        }

        if ((this.Flags & GitIteratorFlags.DescendSymlinks) == 0 || !IsLink(candidate.Mode))
        {
            return false;
        }

        string fullPath = this.root + candidate.Path;
        GitPath.ValidatePathLength(this.Repository, fullPath);

        return FileSystemHelpers.p_stat(fullPath, out var stat, throwOnError: true) && IsDirectory((uint)stat.st_mode);
    }

    public override bool Advance(out GitIndexEntry entry)
    {
        this.Flags |= GitIteratorFlags.FirstAccess;

        // Examine the filesystem entries until finding the next one to return
        while (true)
        {
            var frame = this.CurrentFrame;

            if (frame == null)
            {
                entry = default;
                return false;
            }

            // No more entries in this frame: pop it
            if (frame.NextIndex == frame.Entries.Count)
            {
                this.PopFrame();
                continue;
            }

            var candidate = frame.Entries[frame.NextIndex];
            frame.NextIndex++;

            if (this.IsDirectoryEntry(candidate))
            {
                // A directory that disappeared (or can't be read) is quietly skipped
                if (this.AutoExpand && !this.PushFrame(candidate))
                {
                    continue;
                }

                if (!this.IncludeTrees)
                {
                    continue;
                }
            }

            this.SetCurrent(candidate);

            entry = this.entry;
            return true;
        }
    }

    public override GitIteratorResult AdvanceInto(out GitIndexEntry entry)
    {
        entry = default;

        var frame = this.CurrentFrame;

        if (frame == null)
        {
            return GitIteratorResult.Over;
        }

        var previous = frame.Current;

        // With auto-expansion, the directory's frame was pushed already (and has no current entry yet)
        Debug.Assert(this.AutoExpand ^ (previous != null));

        if (previous != null)
        {
            if (previous.Mode != (uint)GitFileMode.Commit && !IsDirectory(previous.Mode))
            {
                return GitIteratorResult.NotADirectory;
            }

            if (!this.PushFrame(previous))
            {
                return GitIteratorResult.NotFound;
            }
        }

        // Inside the directory, advance finds the first entry
        return this.Advance(out entry) ? GitIteratorResult.Entry : GitIteratorResult.Over;
    }

    /// <summary>
    /// The full path of the current entry.
    /// </summary>
    public string? CurrentWorkDirPath => this.TryGetCurrent(out var current) ? this.root + current.Path : null;

    // Updates whether the current entry is ignored
    private void UpdateIgnored()
    {
        // Only Windows (not MinGW) tells a directory from the mode alone
        bool? isDirectory = OperatingSystem.IsWindows() && this.entry.Mode != 0
            ? IsDirectory(this.entry.Mode)
            : null;

        this.currentIsIgnored = this.ignores!.Lookup(this.entry.Path, isDirectory);

        // Use the ignore of the containing frames
        if (this.currentIsIgnored <= GitIgnoreStatus.NotFound)
        {
            this.currentIsIgnored = this.CurrentFrame!.IsIgnored;
        }
    }

    /// <summary>
    /// Whether the current entry is ignored. Always <see langword="false"/> outside the working directory.
    /// </summary>
    public bool CurrentIsIgnored
    {
        get
        {
            if (this.Type != GitIteratorType.WorkDir)
            {
                return false;
            }

            if (this.currentIsIgnored == GitIgnoreStatus.Unchecked)
            {
                this.UpdateIgnored();
            }

            return this.currentIsIgnored == GitIgnoreStatus.True;
        }
    }

    /// <summary>
    /// Whether the current tree entry is ignored.
    /// </summary>
    public bool CurrentTreeIsIgnored => this.Type == GitIteratorType.WorkDir && this.CurrentFrame!.IsIgnored == GitIgnoreStatus.True;

    public override bool AdvanceOver(out GitIndexEntry entry, out GitIteratorStatus status)
    {
        status = GitIteratorStatus.Normal;

        Debug.Assert(this.HasBeenAccessed);

        var currentFrame = this.CurrentFrame;
        Debug.Assert(currentFrame != null);

        var currentEntry = currentFrame.Current;
        Debug.Assert(currentEntry != null);

        if (!this.TryGetCurrent(out var current))
        {
            entry = default;
            return false;
        }

        if (!IsDirectory(current.Mode))
        {
            if (this.CurrentIsIgnored)
            {
                status = GitIteratorStatus.Ignored;
            }

            return this.Advance(out entry);
        }

        string directory = current.Path;

        // Scan inside the directory for files. Nothing found: EMPTY; only ignored items: IGNORED; a real item:
        // NORMAL, and stop. When only here for a path list item (and not in the list), start at FILTERED: callers
        // then know that the path wasn't asked about.
        status = currentEntry.Match == PathListMatch.IsParent ? GitIteratorStatus.Filtered : GitIteratorStatus.Empty;

        bool hasEntry = true;

        while (hasEntry && this.PrefixCompare(current.Path, directory) == 0)
        {
            if (this.CurrentIsIgnored)
            {
                // An explicitly ignored item: from EMPTY to IGNORED
                status = GitIteratorStatus.Ignored;
            }
            else if (IsDirectory(current.Mode))
            {
                var result = this.AdvanceInto(out current);

                if (result == GitIteratorResult.Entry)
                {
                    continue;
                }

                if (result == GitIteratorResult.Over)
                {
                    hasEntry = false;
                    break;
                }

                // NotFound: this directory disappeared, ignore it
            }
            else
            {
                // A non-ignored item: the parent is untracked
                status = GitIteratorStatus.Normal;
                break;
            }

            hasEntry = this.Advance(out current);
        }

        // Wrap up the scan, back past the base directory
        while (hasEntry && this.PrefixCompare(current.Path, directory) == 0)
        {
            hasEntry = this.Advance(out current);
        }

        entry = hasEntry ? current : default;
        return hasEntry;
    }

    public override void Reset()
    {
        while (this.frames.Count > 0)
        {
            this.PopFrame();
        }

        this.ignores = null;
        this.ClearCommon();
        this.Init();
    }

    // Initializes the iterator
    private void Init()
    {
        if (this.HonorIgnores)
        {
            this.ignores = GitIgnores.ForPath(this.Repository!, ".gitignore");
        }

        if (!this.PushFrame(null))
        {
            throw new DirectoryNotFoundException($"failed to read directory '{this.root}'");
        }

        this.Flags &= ~GitIteratorFlags.FirstAccess;
    }
}
