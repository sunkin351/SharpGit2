using JetBrains.Annotations;

namespace SharpGit2.Managed.Index;

/// <summary>
/// A timestamp of an index entry, kept exactly as git stores it.
/// </summary>
/// <remarks>
/// <see cref="DateTime"/> is not used, as it can't hold nanoseconds, and racy-git detection compares them exactly.
/// </remarks>
[PublicAPI]
public readonly record struct GitIndexTime(int Seconds, uint Nanoseconds)
{
    public static GitIndexTime FromDateTime(DateTime time)
    {
        long ticks = time.ToUniversalTime().Ticks - DateTime.UnixEpoch.Ticks;

        long seconds = Math.DivRem(ticks, TimeSpan.TicksPerSecond, out long remainder);

        if (remainder < 0)
        {
            seconds -= 1;
            remainder += TimeSpan.TicksPerSecond;
        }

        return new GitIndexTime((int)seconds, (uint)(remainder * 100));
    }

    public DateTime ToDateTime()
    {
        return DateTime.UnixEpoch.AddSeconds(this.Seconds).AddTicks(this.Nanoseconds / 100);
    }
}

/// <summary>
/// The flags of an index entry that are always stored on disk. The low 12 bits hold the path length and the next
/// two bits hold the stage; use <see cref="GitIndexEntry.Stage"/> to read or change the stage.
/// </summary>
[Flags, PublicAPI]
public enum GitIndexEntryFlags : ushort
{
    None = 0,
    NameMask = 0x0FFF,
    StageMask = 0x3000,
    Extended = 0x4000,
    Valid = 0x8000
}

/// <summary>
/// The extended flags of an index entry. Only <see cref="IntentToAdd"/> and <see cref="SkipWorktree"/> are written
/// to disk (see <see cref="OnDiskFlags"/>); the others only live in memory.
/// </summary>
[Flags, PublicAPI]
public enum GitIndexEntryExtendedFlags : ushort
{
    None = 0,

    /// <summary>In memory only: the entry is known to match the working directory.</summary>
    UpToDate = 1 << 2,

    IntentToAdd = 1 << 13,
    SkipWorktree = 1 << 14,

    OnDiskFlags = IntentToAdd | SkipWorktree
}

/// <summary>
/// The stage of an index entry. Stages 1 to 3 only exist while a path is conflicted.
/// </summary>
[PublicAPI]
public enum GitIndexStage
{
    /// <summary>Matches any stage, when searching.</summary>
    Any = -1,
    Normal = 0,
    Ancestor = 1,
    Ours = 2,
    Theirs = 3
}

/// <summary>
/// An entry of the index.
/// </summary>
/// <remarks>
/// Entries are handed out by <see langword="ref readonly"/> from the index, to change one add it again.
/// </remarks>
[PublicAPI]
public struct GitIndexEntry
{
    internal const int StageShift = 12;

    public GitIndexTime ChangeTime;
    public GitIndexTime ModifiedTime;

    public uint Device;
    public uint INode;
    public uint Mode;
    public uint UserId;
    public uint GroupId;
    public uint FileSize;

    public GitObjectID Id;

    public GitIndexEntryFlags Flags;
    public GitIndexEntryExtendedFlags ExtendedFlags;

    /// <summary>
    /// The path of the entry, relative to the working directory, with <c>/</c> separators.
    /// </summary>
    public string Path
    {
        readonly get => this.path;
        set
        {
            this.path = value;

            // The raw bytes belong to the old path.
            this.RawPath = null;
        }
    }

    private string path;

    /// <summary>
    /// The path as it was stored on disk, only kept when it isn't valid UTF-8 (so <see cref="Path"/> can't
    /// represent it). It is written back as-is, so that reading and writing an index never changes a path.
    /// </summary>
    internal byte[]? RawPath;

    public int Stage
    {
        readonly get => ((int)this.Flags & (int)GitIndexEntryFlags.StageMask) >> StageShift;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 3);

            this.Flags = (GitIndexEntryFlags)(((int)this.Flags & ~(int)GitIndexEntryFlags.StageMask)
                | (value << StageShift));
        }
    }

    public readonly bool IsConflict => this.Stage > 0;

    internal const uint ModeTypeMask = 0xF000;
    internal const uint ModeRegular = 0x8000;
    internal const uint ModeDirectory = 0x4000;
    internal const uint ModeLink = 0xA000;
    internal const uint ModeGitLink = 0xE000;

    internal static bool IsRegularMode(uint mode) => (mode & ModeTypeMask) == ModeRegular;

    internal static bool IsLinkMode(uint mode) => (mode & ModeTypeMask) == ModeLink;

    internal static bool IsGitLinkMode(uint mode) => (mode & ModeTypeMask) == ModeGitLink;

    internal static bool IsDirectoryMode(uint mode) => (mode & ModeTypeMask) == ModeDirectory;

    /// <summary>
    /// The mode that git stores for a file with <paramref name="mode"/>.
    /// </summary>
    internal static uint CreateMode(uint mode)
    {
        if (IsLinkMode(mode))
        {
            return ModeLink;
        }

        if ((mode & ModeTypeMask) == ModeDirectory || IsGitLinkMode(mode))
        {
            return ModeGitLink;
        }

        // The canonical permissions: 0755 when executable, otherwise 0644
        return ModeRegular | ((mode & 0x40) != 0 ? 0x1EDu : 0x1A4u);
    }

    /// <summary>
    /// Whether a mode is valid for an index entry: a blob, an executable blob, a symlink or a submodule.
    /// </summary>
    internal static bool IsValidMode(uint mode)
    {
        return IsFileOrLinkMode(mode) || mode == (uint)GitFileMode.Commit;
    }

    /// <summary>
    /// Whether a mode is a blob (executable or not) or a symlink.
    /// </summary>
    internal static bool IsFileOrLinkMode(uint mode)
    {
        return mode is (uint)GitFileMode.Blob or (uint)GitFileMode.BlobExecutable or (uint)GitFileMode.Link;
    }
}

/// <summary>
/// A resolve-undo entry, which remembers the conflicting sides of a path after it was resolved.
/// A mode of 0 means that side didn't exist.
/// </summary>
[PublicAPI]
public sealed class GitIndexReucEntry
{
    public string Path { get; }

    public uint AncestorMode { get; }
    public uint OurMode { get; }
    public uint TheirMode { get; }

    public GitObjectID AncestorId { get; }
    public GitObjectID OurId { get; }
    public GitObjectID TheirId { get; }

    internal byte[]? RawPath;

    internal GitIndexReucEntry(
        string path,
        byte[]? rawPath,
        uint ancestorMode, in GitObjectID ancestorId,
        uint ourMode, in GitObjectID ourId,
        uint theirMode, in GitObjectID theirId)
    {
        this.Path = path;
        this.RawPath = rawPath;
        this.AncestorMode = ancestorMode;
        this.AncestorId = ancestorMode > 0 ? ancestorId : default;
        this.OurMode = ourMode;
        this.OurId = ourMode > 0 ? ourId : default;
        this.TheirMode = theirMode;
        this.TheirId = theirMode > 0 ? theirId : default;
    }

    internal uint GetMode(int side) => side switch
    {
        0 => this.AncestorMode,
        1 => this.OurMode,
        _ => this.TheirMode
    };

    internal GitObjectID GetId(int side) => side switch
    {
        0 => this.AncestorId,
        1 => this.OurId,
        _ => this.TheirId
    };
}

/// <summary>
/// The original paths of a conflict that involved a rename.
/// </summary>
[PublicAPI]
public sealed class GitIndexNameEntry
{
    public string? Ancestor { get; }
    public string? Ours { get; }
    public string? Theirs { get; }

    // Raw on-disk paths, only when they aren't valid UTF-8 (see GitIndexEntry.RawPath)
    internal readonly byte[]? RawAncestor, RawOurs, RawTheirs;

    internal GitIndexNameEntry(
        string? ancestor, byte[]? rawAncestor,
        string? ours, byte[]? rawOurs,
        string? theirs, byte[]? rawTheirs)
    {
        this.Ancestor = ancestor;
        this.Ours = ours;
        this.Theirs = theirs;
        this.RawAncestor = rawAncestor;
        this.RawOurs = rawOurs;
        this.RawTheirs = rawTheirs;
    }
}
