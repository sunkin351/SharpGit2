using System.Text;

using JetBrains.Annotations;

namespace SharpGit2.Managed.Diff;

/// <summary>
/// One side of the binary data of a patch.
/// </summary>
/// <param name="Type">Whether the data is the whole file or a delta from the other side.</param>
/// <param name="Data">The data, deflated.</param>
/// <param name="InflatedLength">The length of the data once inflated.</param>
[PublicAPI]
public readonly record struct GitDiffBinaryFile(GitDiffBinaryType Type, ReadOnlyMemory<byte> Data, long InflatedLength);

/// <summary>
/// The binary data of a patch between binary files. There is only data with
/// <see cref="GitDiffOptionFlags.ShowBinary"/>, enough for <c>git apply</c>.
/// </summary>
[PublicAPI]
public sealed class GitDiffBinary
{
    internal GitDiffBinary()
    {
    }

    /// <summary>
    /// Whether the binary contents are included. Without them, it's only known that a binary file changed (like
    /// "Binary files a/file and b/file differ").
    /// </summary>
    public bool ContainsData { get; internal set; }

    /// <summary>The data to get the old file from the new one.</summary>
    public GitDiffBinaryFile OldFile { get; internal set; }

    /// <summary>The data to get the new file from the old one.</summary>
    public GitDiffBinaryFile NewFile { get; internal set; }
}

/// <summary>
/// A line of a hunk.
/// </summary>
/// <remarks>
/// The content is the raw bytes of the line, with its newline. The "no newline at end of file" lines
/// (<see cref="GitDiffLineType.ContextEOFNL"/>, <see cref="GitDiffLineType.AddEOFNL"/> and
/// <see cref="GitDiffLineType.DeleteEOFNL"/>) follow the line without a newline.
/// </remarks>
[PublicAPI]
public readonly struct GitDiffLine
{
    internal GitDiffLine(GitDiffLineType origin, int oldLineNumber, int newLineNumber, int lineCount, long contentOffset, ReadOnlyMemory<byte> content)
    {
        this.Origin = origin;
        this.OldLineNumber = oldLineNumber;
        this.NewLineNumber = newLineNumber;
        this.LineCount = lineCount;
        this.ContentOffset = contentOffset;
        this.Content = content;
    }

    /// <summary>The kind of line: context, addition, deletion, or a "no newline at end of file" marker.</summary>
    public GitDiffLineType Origin { get; }

    /// <summary>The line number in the old file, or -1 for an added line.</summary>
    public int OldLineNumber { get; }

    /// <summary>The line number in the new file, or -1 for a deleted line.</summary>
    public int NewLineNumber { get; }

    /// <summary>The number of newlines in the content.</summary>
    public int LineCount { get; }

    /// <summary>The offset of the content in its file (the old one for a deletion, the new one for an addition), or -1.</summary>
    public long ContentOffset { get; }

    /// <summary>The raw bytes of the line.</summary>
    public ReadOnlyMemory<byte> Content { get; }

    /// <summary>The content, decoded as UTF-8.</summary>
    public override string ToString() => Encoding.UTF8.GetString(this.Content.Span);
}

/// <summary>
/// A hunk of a patch: a range of lines of each file, and the lines of the change.
/// </summary>
[PublicAPI]
public sealed class GitDiffHunk
{
    private readonly List<GitDiffLine> lines = [];

    internal GitDiffHunk(int oldStart, int oldLines, int newStart, int newLines, byte[] header)
    {
        this.OldStart = oldStart;
        this.OldLines = oldLines;
        this.NewStart = newStart;
        this.NewLines = newLines;
        this.HeaderBytes = header;
        this.Header = Encoding.UTF8.GetString(header);
    }

    /// <summary>The first line of the hunk in the old file.</summary>
    public int OldStart { get; }

    /// <summary>The number of lines of the hunk in the old file.</summary>
    public int OldLines { get; }

    /// <summary>The first line of the hunk in the new file.</summary>
    public int NewStart { get; }

    /// <summary>The number of lines of the hunk in the new file.</summary>
    public int NewLines { get; }

    /// <summary>
    /// The header line, like <c>@@ -1,3 +1,4 @@ function name</c>, with its newline. It's at most 127 bytes
    /// and cut to valid UTF-8.
    /// </summary>
    public string Header { get; }

    internal byte[] HeaderBytes { get; }

    /// <summary>The lines of the hunk.</summary>
    public IReadOnlyList<GitDiffLine> Lines => this.lines;

    internal void AddLine(in GitDiffLine line) => this.lines.Add(line);

    /// <summary>Returns the header of the hunk, for debugging.</summary>
    public override string ToString() => this.Header.TrimEnd('\n');
}

/// <summary>
/// The number of lines of each kind in a patch. The "no newline at end of file"
/// marks aren't counted, like <c>diff --stat</c>.
/// </summary>
[PublicAPI]
public readonly record struct GitPatchLineStats(int Context, int Additions, int Deletions);

/// <summary>
/// The text (or binary) changes of one delta: its hunks and their lines.
/// </summary>
/// <remarks>
/// Get one from a diff (<see cref="GitDiff.GetPatch"/>, <see cref="GitDiff.EnumeratePatches"/>), or between blobs or
/// buffers (<see cref="FromBlobs"/>, <see cref="FromBlobAndBuffer"/>, <see cref="FromBuffers"/>). Making a patch from a
/// diff loads the contents, which can update the diff's delta: it gets flagged binary or not, and a modified file
/// whose contents turn out to be the same becomes unmodified.
/// </remarks>
[PublicAPI]
public sealed partial class GitPatch
{
    private readonly List<GitDiffHunk> hunks = [];

    /// <summary>The repository of the patch, if any.</summary>
    public GitRepository? Repository { get; }

    /// <summary>The delta of the patch.</summary>
    public GitDiffDelta Delta { get; }

    /// <summary>The binary data, for a binary file.</summary>
    public GitDiffBinary Binary { get; } = new();

    /// <summary>The hunks.</summary>
    public IReadOnlyList<GitDiffHunk> Hunks => this.hunks;

    /// <summary>The options the patch was made with (with the prefixes filled in).</summary>
    internal GitDiffOptions Options { get; }

    // The sizes of the header, of the content and of the context (for the size of the patch).
    internal long HeaderSize { get; private set; }

    internal long ContentSize { get; private set; }

    internal long ContextSize { get; private set; }

    /// <summary>The number of context, added and deleted lines.</summary>
    public GitPatchLineStats LineStats
    {
        get
        {
            int context = 0, additions = 0, deletions = 0;

            foreach (var hunk in this.hunks)
            {
                foreach (var line in hunk.Lines)
                {
                    switch (line.Origin)
                    {
                        case GitDiffLineType.Context:
                            context++;
                            break;
                        case GitDiffLineType.Addition:
                            additions++;
                            break;
                        case GitDiffLineType.Deletion:
                            deletions++;
                            break;
                    }
                }
            }

            return new GitPatchLineStats(context, additions, deletions);
        }
    }

    /// <summary>All the lines of all the hunks, in order.</summary>
    public IEnumerable<GitDiffLine> EnumerateLines() => this.hunks.SelectMany(static h => h.Lines);

    /// <summary>Returns the delta and the number of hunks, for debugging.</summary>
    public override string ToString() => $"{this.Delta} ({this.hunks.Count} hunks)";
}

// The patches of a diff.
public sealed partial class GitDiff
{
    /// <summary>
    /// The patch of the delta at <paramref name="index"/>, or
    /// <see langword="null"/> when the diff's options leave the delta out (like an unmodified file). The patches of a
    /// parsed diff are the ones parsed.
    /// </summary>
    public GitPatch? GetPatch(int index) => GitPatch.FromDiff(this, index);

    /// <summary>
    /// The patches of the deltas the diff's options include.
    /// </summary>
    public IEnumerable<GitPatch> EnumeratePatches()
    {
        for (int i = 0; i < this.Count; i++)
        {
            // The deltas the options leave out are skipped before their patch is made.
            if (ShouldSkip(this.options, this.deltas[i]))
            {
                continue;
            }

            if (GitPatch.FromDiff(this, i) is { } patch)
            {
                yield return patch;
            }
        }
    }
}
