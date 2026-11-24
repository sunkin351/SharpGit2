namespace SharpGit2.Managed.Blame;

/// <summary>
/// How to blame.
/// </summary>
[Flags]
public enum GitBlameFlags : uint
{
    /// <summary>Normal blame, the default.</summary>
    Normal = 0,

    /// <summary>Track lines that have moved within a file (like <c>git blame -M</c>). Not implemented yet.</summary>
    TrackCopiesSameFile = 1 << 0,

    /// <summary>
    /// Tracks lines moved between files in the same commit, as <c>git blame -C</c> does. Not implemented yet.
    /// </summary>
    TrackCopiesSameCommitMoves = 1 << 1,

    /// <summary>
    /// Tracks lines copied from another file that exists in the same commit, as <c>git blame -CC</c> does.
    /// Implies <see cref="TrackCopiesSameFile"/>. Not implemented yet.
    /// </summary>
    TrackCopiesSameCommitCopies = 1 << 2,

    /// <summary>
    /// Tracks lines copied from another file that exists in any commit, as <c>git blame -CCC</c> does.
    /// Implies <see cref="TrackCopiesSameCommitCopies"/>. Not implemented yet.
    /// </summary>
    TrackCopiesAnyCommitCopies = 1 << 3,

    /// <summary>Follow only the first parent of merge commits when looking for the commits that changed lines.</summary>
    FirstParent = 1 << 4,

    /// <summary>
    /// Map the author and committer names and emails through the repository's mailmap (see
    /// <see cref="GitRepository.GetMailmap"/>).
    /// </summary>
    UseMailmap = 1 << 5,

    /// <summary>Ignore whitespace differences.</summary>
    IgnoreWhitespace = 1 << 6
}

/// <summary>
/// Options for <see cref="GitRepository.BlameFile"/>; a new instance has the default options.
/// </summary>
public sealed class GitBlameOptions
{
    /// <summary>A combination of <see cref="GitBlameFlags"/>.</summary>
    public GitBlameFlags Flags { get; set; }

    /// <summary>
    /// The minimum number of alphanumeric characters that must be detected as moved or copied within a file
    /// before lines are attributed to the parent commit. Copy tracking flags are not implemented, so this has
    /// no effect yet.
    /// </summary>
    public ushort MinMatchCharacters { get; set; }

    /// <summary>The newest commit to consider, or null for HEAD.</summary>
    public GitObjectID? NewestCommit { get; set; }

    /// <summary>The oldest commit to consider, or null for the first commit without a parent.</summary>
    public GitObjectID? OldestCommit { get; set; }

    /// <summary>The first line to blame (1-based), or 0 for the first line.</summary>
    public int MinLine { get; set; }

    /// <summary>The last line to blame (1-based), or 0 for the last line.</summary>
    public int MaxLine { get; set; }

    internal GitBlameOptions Copy() => (GitBlameOptions)this.MemberwiseClone();
}
