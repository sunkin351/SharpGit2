namespace SharpGit2.Managed.Blame;

/// <summary>
/// A group of consecutive lines that were last changed by the same commit.
/// </summary>
public sealed class GitBlameHunk
{
    internal GitBlameHunk(int start, int lines, int origStart, string? path, GitObjectIDType idType)
    {
        this.LinesInHunk = lines;
        this.FinalStartLineNumber = start;
        this.OrigStartLineNumber = origStart;
        this.OrigPath = path;
        this.FinalCommitId = new GitObjectID(idType);
        this.OrigCommitId = new GitObjectID(idType);
    }

    /// <summary>The number of lines in this hunk.</summary>
    public int LinesInHunk { get; internal set; }

    /// <summary>
    /// The commit where these lines were last changed; zero for lines of a buffer blame (see
    /// <see cref="GitBlame.BlameBuffer"/>) that differ from the committed file.
    /// </summary>
    public GitObjectID FinalCommitId { get; internal set; }

    /// <summary>The 1-based line number of the hunk's first line in the final version of the file.</summary>
    public int FinalStartLineNumber { get; internal set; }

    /// <summary>
    /// The author of <see cref="FinalCommitId"/> (mapped through the mailmap with <see cref="GitBlameFlags.UseMailmap"/>);
    /// null for lines of a buffer blame.
    /// </summary>
    public GitSignature? FinalSignature { get; internal set; }

    /// <summary>The committer of <see cref="FinalCommitId"/>, like <see cref="FinalSignature"/>.</summary>
    public GitSignature? FinalCommitter { get; internal set; }

    /// <summary>
    /// The commit where this hunk was found: the same as <see cref="FinalCommitId"/>, as the copy tracking flags aren't
    /// implemented.
    /// </summary>
    public GitObjectID OrigCommitId { get; internal set; }

    /// <summary>Where the hunk came from: the file's path as of <see cref="OrigCommitId"/>.</summary>
    public string? OrigPath { get; internal set; }

    /// <summary>The 1-based line number of the hunk's first line in <see cref="OrigPath"/>
    /// at <see cref="OrigCommitId"/>.</summary>
    public int OrigStartLineNumber { get; internal set; }

    /// <summary>The author of <see cref="OrigCommitId"/>, like <see cref="FinalSignature"/>.</summary>
    public GitSignature? OrigSignature { get; internal set; }

    /// <summary>The committer of <see cref="OrigCommitId"/>, like <see cref="FinalSignature"/>.</summary>
    public GitSignature? OrigCommitter { get; internal set; }

    /// <summary>The summary of the commit; null for lines of a buffer blame.</summary>
    public string? Summary { get; internal set; }

    /// <summary>
    /// Whether the hunk's origin is a boundary commit: the root, or <see cref="GitBlameOptions.OldestCommit"/>.
    /// </summary>
    public bool IsBoundary { get; internal set; }

    internal GitBlameHunk Copy() => (GitBlameHunk)this.MemberwiseClone();

    /// <summary>Returns the line range, commit and original path of the hunk, for debugging.</summary>
    public override string ToString() => $"{this.FinalStartLineNumber}+{this.LinesInHunk} {this.FinalCommitId} {this.OrigPath}";
}
