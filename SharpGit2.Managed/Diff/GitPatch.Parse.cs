using System.Text;

using JetBrains.Annotations;

using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Diff;

/// <summary>
/// Options for <see cref="GitDiff.Parse(ReadOnlySpan{byte}, GitDiffParseOptions?)"/>.
/// </summary>
[PublicAPI]
public sealed class GitDiffParseOptions
{
    /// <summary>The type of the object ids in the patches (SHA-1 by default).</summary>
    public GitObjectIDType ObjectIdType { get; set; }
}

/// <summary>
/// Options for parsing one patch.
/// </summary>
internal sealed class GitPatchParseOptions
{
    /// <summary>The number of path components of the prefix of the file names (like <c>a/</c>).</summary>
    public int PrefixLength { get; set; } = 1;

    public GitObjectIDType ObjectIdType { get; set; }
}

/// <summary>
/// A cursor over the lines of a buffer, for parsing patches.
/// </summary>
internal sealed class GitParseContext
{
    public GitParseContext(byte[] content)
    {
        this.Content = content;
        this.RemainLength = content.Length;
        this.Line = 0;
        this.LineLength = LineLengthAt(content, 0, content.Length);
        this.LineNumber = 1;
    }

    public byte[] Content { get; }

    /// <summary>The length of the unparsed rest of the buffer, from <see cref="Line"/>.</summary>
    public int RemainLength { get; private set; }

    /// <summary>The offset of the (rest of the) current line.</summary>
    public int Line { get; private set; }

    /// <summary>The length of the rest of the current line, with its newline.</summary>
    public int LineLength { get; private set; }

    public long LineNumber { get; private set; }

    public ReadOnlySpan<byte> LineSpan => this.Content.AsSpan(this.Line, this.LineLength);

    private static int LineLengthAt(byte[] buffer, int start, int length)
    {
        int newline = buffer.AsSpan(start, length).IndexOf((byte)'\n');
        return newline >= 0 ? newline + 1 : length;
    }

    public static bool IsSpace(byte c) => c is (byte)' ' or (byte)'\t' or (byte)'\n' or (byte)'\f' or (byte)'\r' or (byte)'\v';

    public bool Contains(ReadOnlySpan<byte> text) => this.LineSpan.StartsWith(text);

    public void AdvanceLine()
    {
        this.Line += this.LineLength;
        this.RemainLength -= this.LineLength;
        this.LineLength = LineLengthAt(this.Content, this.Line, this.RemainLength);
        this.LineNumber++;
    }

    public void AdvanceChars(int count)
    {
        this.Line += count;
        this.RemainLength -= count;
        this.LineLength -= count;
    }

    public bool AdvanceExpected(ReadOnlySpan<byte> expected)
    {
        if (!this.LineSpan.StartsWith(expected))
        {
            return false;
        }

        this.AdvanceChars(expected.Length);
        return true;
    }

    public bool AdvanceWhitespace()
    {
        bool advanced = false;

        while (this.LineLength > 0 && this.Content[this.Line] != '\n' && IsSpace(this.Content[this.Line]))
        {
            this.Line++;
            this.LineLength--;
            this.RemainLength--;
            advanced = true;
        }

        return advanced;
    }

    public bool AdvanceNewline()
    {
        if (this.LineLength != 1 || this.Content[this.Line] != '\n')
        {
            return false;
        }

        this.AdvanceLine();
        return true;
    }

    public bool AdvanceDigit(out long value, int numberBase)
    {
        value = 0;

        if (this.LineLength < 1 || !char.IsAsciiDigit((char)this.Content[this.Line]))
        {
            return false;
        }

        if (!TryParseInt64(this.LineSpan, numberBase, out value, out int consumed))
        {
            return false;
        }

        this.AdvanceChars(consumed);
        return true;
    }

    // Peeks at the next byte without skipping whitespace.
    public bool Peek(out byte c)
    {
        if (this.LineLength == 0)
        {
            c = 0;
            return false;
        }

        c = this.Content[this.Line];
        return true;
    }

    /// <summary>
    /// Parses an integer from the start of a span that begins with a digit. Fails without digits or on overflow.
    /// </summary>
    private static bool TryParseInt64(ReadOnlySpan<byte> text, int numberBase, out long result, out int consumed)
    {
        long n = 0;
        bool overflow = false;
        int p = 0;

        // The callers make sure that the text starts with a digit, so there's no whitespace, sign or "0x" here
        for (; p < text.Length; p++)
        {
            int c = text[p];
            int v = numberBase;

            if (c is >= '0' and <= '9')
            {
                v = c - '0';
            }
            else if (c is >= 'a' and <= 'z')
            {
                v = c - 'a' + 10;
            }
            else if (c is >= 'A' and <= 'Z')
            {
                v = c - 'A' + 10;
            }

            if (v >= numberBase)
            {
                break;
            }

            if (!overflow)
            {
                try
                {
                    n = checked((n * numberBase) + v);
                }
                catch (OverflowException)
                {
                    // Keep going until the end of the number
                    overflow = true;
                }
            }
        }

        consumed = p;
        result = n;
        return p > 0 && !overflow;
    }
}

/// <summary>
/// The parsing of patches.
/// </summary>
public sealed partial class GitPatch
{
    // The parsed patch has no file contents, so the generation half stays unset
    private GitPatch(GitDiffDelta delta, GitDiffOptions options)
    {
        this.Delta = delta;
        this.Options = options;
    }

    /// <summary>
    /// Parses the first patch in <paramref name="content"/>.
    /// </summary>
    /// <exception cref="GitPatchNotFoundException">There's no patch.</exception>
    /// <exception cref="GitPatchException">The patch is invalid.</exception>
    internal static GitPatch Parse(ReadOnlySpan<byte> content, GitPatchParseOptions? options = null)
    {
        var context = new GitParseContext(content.ToArray());

        return Parse(context, options ?? new GitPatchParseOptions());
    }

    /// <summary>
    /// Parses the next patch of the context.
    /// </summary>
    internal static GitPatch Parse(GitParseContext context, GitPatchParseOptions options)
    {
        var parser = new PatchParser(context, options);

        parser.ParsePatchHeader();
        parser.ParsePatchBody();
        parser.CheckPatch();

        return parser.Patch;
    }

    /// <summary>
    /// The state of one patch being parsed.
    /// </summary>
    internal sealed class PatchParser
    {
        private const int HunkHeaderSize = 128;

        // The transitions of the header lines: the line prefix, the state it's expected in, the state after, and the
        // parser of the rest of the line (none for the start of the body or of the next patch)
        private static readonly Transition[] Transitions =
        [
            // Start
            new("diff --git "u8.ToArray(), State.Start, State.Diff, static p => p.ParseHeaderStart()),

            new("deleted file mode "u8.ToArray(), State.Diff, State.FileMode, static p => p.ParseHeaderDeletedFileMode()),
            new("new file mode "u8.ToArray(), State.Diff, State.FileMode, static p => p.ParseHeaderNewFileMode()),
            new("old mode "u8.ToArray(), State.Diff, State.Mode, static p => p.Delta.oldFile.Mode = p.ParseHeaderMode()),
            new("new mode "u8.ToArray(), State.Mode, State.End, static p => p.Delta.newFile.Mode = p.ParseHeaderMode()),

            new("index "u8.ToArray(), State.FileMode, State.Index, static p => p.ParseHeaderIndex()),
            new("index "u8.ToArray(), State.Diff, State.Index, static p => p.ParseHeaderIndex()),
            new("index "u8.ToArray(), State.End, State.Index, static p => p.ParseHeaderIndex()),

            new("--- "u8.ToArray(), State.Diff, State.Path, static p => p.ParseHeaderOldPath()),
            new("--- "u8.ToArray(), State.Index, State.Path, static p => p.ParseHeaderOldPath()),
            new("--- "u8.ToArray(), State.FileMode, State.Path, static p => p.ParseHeaderOldPath()),
            new("+++ "u8.ToArray(), State.Path, State.End, static p => p.ParseHeaderNewPath()),
            new("GIT binary patch"u8.ToArray(), State.Index, State.End, null),
            new("Binary files "u8.ToArray(), State.Index, State.End, null),

            new("similarity index "u8.ToArray(), State.End, State.Similarity, static p => p.ParseHeaderSimilarity()),
            new("similarity index "u8.ToArray(), State.Diff, State.Similarity, static p => p.ParseHeaderSimilarity()),
            new("dissimilarity index "u8.ToArray(), State.Diff, State.Similarity, static p => p.ParseHeaderDissimilarity()),
            new("rename from "u8.ToArray(), State.Similarity, State.Rename, static p => p.ParseHeaderRename(GitDeltaType.Renamed, true)),
            new("rename old "u8.ToArray(), State.Similarity, State.Rename, static p => p.ParseHeaderRename(GitDeltaType.Renamed, true)),
            new("copy from "u8.ToArray(), State.Similarity, State.Copy, static p => p.ParseHeaderRename(GitDeltaType.Copied, true)),
            new("rename to "u8.ToArray(), State.Rename, State.End, static p => p.ParseHeaderRename(GitDeltaType.Renamed, false)),
            new("rename new "u8.ToArray(), State.Rename, State.End, static p => p.ParseHeaderRename(GitDeltaType.Renamed, false)),
            new("copy to "u8.ToArray(), State.Copy, State.End, static p => p.ParseHeaderRename(GitDeltaType.Copied, false)),

            // Next patch
            new("diff --git "u8.ToArray(), State.End, State.Start, null),
            new("diff --git "u8.ToArray(), State.Index, State.Start, null),
            new("@@ -"u8.ToArray(), State.End, State.Start, null),
            new("-- "u8.ToArray(), State.Index, State.Start, null),
            new("-- "u8.ToArray(), State.End, State.Start, null),
        ];

        private readonly GitParseContext ctx;
        private readonly GitPatchParseOptions options;

        // The paths of the `diff --git` header are used when this isn't a rename with its own paths, or when no
        // ---/+++ lines give the paths.
        private byte[]? headerOldPath, headerNewPath;

        // The renamed paths are precise, and not prefixed
        private byte[]? renameOldPath, renameNewPath;

        // The paths of the --- and +++ lines
        private byte[]? oldPath, newPath;

        // The prefixes of the old and new paths
        private string? oldPrefix, newPrefix;

        public PatchParser(GitParseContext context, GitPatchParseOptions options)
        {
            this.ctx = context;
            this.options = options;

            var delta = new GitDiffDelta
            {
                Status = GitDeltaType.Modified,
                FileCount = 2,
                oldFile = { Id = new GitObjectID(options.ObjectIdType) },
                newFile = { Id = new GitObjectID(options.ObjectIdType) }
            };

            this.Patch = new GitPatch(delta, new GitDiffOptions { ObjectIdType = options.ObjectIdType });
        }

        private enum State
        {
            Start,
            Diff,
            FileMode,
            Mode,
            Index,
            Path,
            Similarity,
            Rename,
            Copy,
            End
        }

        public GitPatch Patch { get; }

        private GitDiffDelta Delta => this.Patch.Delta;

        private GitPatchException Error(string message) => new(message);

        // The length of the path at the current position: up to a space, or up to the closing quote when quoted.
        private int HeaderPathLength()
        {
            var line = this.ctx.LineSpan;
            bool inQuote = false;
            bool quoted = this.ctx.Contains("\""u8);
            int length;

            for (length = quoted ? 1 : 0; length < line.Length; length++)
            {
                if (!quoted && GitParseContext.IsSpace(line[length]))
                {
                    break;
                }
                else if (quoted && !inQuote && line[length] == '"')
                {
                    length++;
                    break;
                }

                inQuote = !inQuote && line[length] == '\\';
            }

            return length;
        }

        /// <summary>
        /// The next <paramref name="length"/> bytes as a path, trimmed, unquoted and with repeated slashes squashed.
        /// </summary>
        private byte[] ParseHeaderPathBuffer(int length)
        {
            var path = this.ctx.Content.AsSpan(this.ctx.Line, length).ToArray().AsSpan();

            this.ctx.AdvanceChars(length);

            // Trailing whitespace is dropped.
            while (path.Length > 0 && GitParseContext.IsSpace(path[^1]))
            {
                path = path[..^1];
            }

            if (path.Length > 0 && path[0] == '"')
            {
                path = Unquote(path);
            }

            // Only the part before a NUL byte is the path, and repeated slashes are squashed.
            int size = path.Length;
            int nul = path.IndexOf((byte)0);
            var head = nul >= 0 ? path[..nul] : path;
            var squashed = new List<byte>(head.Length);

            for (int q = 0; q < head.Length; q++)
            {
                squashed.Add(head[q]);

                while (head[q] == '/' && q + 1 < head.Length && head[q + 1] == '/')
                {
                    size--;
                    q++;
                }
            }

            if (size == 0)
            {
                throw this.Error($"patch contains empty path at line {this.ctx.LineNumber}");
            }

            return [.. squashed];
        }

        /// <summary>
        /// Unquotes a path that is in double quotes with C-style escapes, in place.
        /// </summary>
        internal static Span<byte> Unquote(Span<byte> buffer)
        {
            // Trailing whitespace is dropped.
            while (buffer.Length > 0 && GitParseContext.IsSpace(buffer[^1]))
            {
                buffer = buffer[..^1];
            }

            if (buffer.Length < 2 || buffer[0] != '"' || buffer[^1] != '"')
            {
                throw new GitPatchException("invalid quoted line");
            }

            int i, j;

            for (i = 0, j = 1; j < buffer.Length - 1; i++, j++)
            {
                byte ch = buffer[j];

                if (ch == '\\')
                {
                    if (j == buffer.Length - 2)
                    {
                        throw new GitPatchException("invalid quoted line");
                    }

                    ch = buffer[++j];

                    switch (ch)
                    {
                        // \" or \\ simply copy the char in
                        case (byte)'"':
                        case (byte)'\\':
                            break;

                        // The escaped characters
                        case (byte)'a': ch = (byte)'\a'; break;
                        case (byte)'b': ch = (byte)'\b'; break;
                        case (byte)'f': ch = (byte)'\f'; break;
                        case (byte)'n': ch = (byte)'\n'; break;
                        case (byte)'r': ch = (byte)'\r'; break;
                        case (byte)'t': ch = (byte)'\t'; break;
                        case (byte)'v': ch = (byte)'\v'; break;

                        // \xyz digits convert to the char
                        case (byte)'0':
                        case (byte)'1':
                        case (byte)'2':
                        case (byte)'3':
                            if (j == buffer.Length - 3)
                            {
                                throw new GitPatchException($"truncated quoted character \\{(char)ch}");
                            }

                            if (buffer[j + 1] is < (byte)'0' or > (byte)'7' || buffer[j + 2] is < (byte)'0' or > (byte)'7')
                            {
                                // (the message shows up to three characters, as many as there are)
                                throw new GitPatchException(
                                    $"truncated quoted character \\{Encoding.Latin1.GetString(buffer[j..Math.Min(j + 3, buffer.Length)])}");
                            }

                            ch = (byte)(((buffer[j] - '0') << 6) | ((buffer[j + 1] - '0') << 3) | (buffer[j + 2] - '0'));
                            j += 2;
                            break;

                        default:
                            throw new GitPatchException($"invalid quoted character \\{(char)ch}");
                    }
                }

                buffer[i] = ch;
            }

            return buffer[..i];
        }

        // The path at the current position of a header line.
        private byte[] ParseHeaderPath() => this.ParseHeaderPathBuffer(this.HeaderPathLength());

        // The path of a --- line.
        private void ParseHeaderOldPath()
        {
            if (this.oldPath != null)
            {
                throw this.Error($"patch contains duplicate old path at line {this.ctx.LineNumber}");
            }

            this.oldPath = this.ParseHeaderPathBuffer(this.ctx.LineLength - 1);
        }

        // The path of a +++ line.
        private void ParseHeaderNewPath()
        {
            if (this.newPath != null)
            {
                throw this.Error($"patch contains duplicate new path at line {this.ctx.LineNumber}");
            }

            this.newPath = this.ParseHeaderPathBuffer(this.ctx.LineLength - 1);
        }

        /// <summary>
        /// Parses a file mode, in octal.
        /// </summary>
        /// <remarks>
        /// A mode above 16 bits is reported as an invalid mode.
        /// </remarks>
        private GitFileMode ParseHeaderMode()
        {
            if (!this.ctx.AdvanceDigit(out long mode, 8) || mode > ushort.MaxValue)
            {
                throw this.Error($"invalid file mode at line {this.ctx.LineNumber}");
            }

            return (GitFileMode)(ushort)mode;
        }

        // The object id at the current position of a header line, abbreviated or full.
        private void ParseHeaderOid(ref GitDiffFile file)
        {
            int hexSize = this.options.ObjectIdType.HexSize;
            var line = this.ctx.LineSpan;
            int length;

            for (length = 0; length < line.Length && length < hexSize; length++)
            {
                if (!char.IsAsciiHexDigit((char)line[length]))
                {
                    break;
                }
            }

            if (length < Constants.GitOidMinPrefixLength
                || length > hexSize
                || !GitObjectID.TryParsePrefix(line[..length], out var id, out _, this.options.ObjectIdType))
            {
                throw this.Error($"invalid hex formatted object id at line {this.ctx.LineNumber}");
            }

            this.ctx.AdvanceChars(length);

            file.Id = id;
            file.IdAbbreviation = (ushort)length;
        }

        /// <summary>
        /// Parses the ids of an <c>index</c> line, and the mode after them.
        /// </summary>
        /// <remarks>
        /// A missing ".." between the ids is reported as an invalid index line.
        /// </remarks>
        private void ParseHeaderIndex()
        {
            this.ParseHeaderOid(ref this.Delta.oldFile);

            if (!this.ctx.AdvanceExpected(".."u8))
            {
                throw this.Error($"invalid index line at line {this.ctx.LineNumber}");
            }

            this.ParseHeaderOid(ref this.Delta.newFile);

            if (this.ctx.Peek(out byte c) && c == ' ')
            {
                this.ctx.AdvanceChars(1);

                var mode = this.ParseHeaderMode();

                if (this.Delta.newFile.Mode == 0)
                {
                    this.Delta.newFile.Mode = mode;
                }

                if (this.Delta.oldFile.Mode == 0)
                {
                    this.Delta.oldFile.Mode = mode;
                }
            }
        }

        // The `deleted file mode` line.
        private void ParseHeaderDeletedFileMode()
        {
            this.Delta.newFile.Path = null!;
            this.Delta.Status = GitDeltaType.Deleted;
            this.Delta.FileCount = 1;

            this.Delta.oldFile.Mode = this.ParseHeaderMode();
        }

        // The `new file mode` line.
        private void ParseHeaderNewFileMode()
        {
            this.Delta.oldFile.Path = null!;
            this.Delta.Status = GitDeltaType.Added;
            this.Delta.FileCount = 1;

            this.Delta.newFile.Mode = this.ParseHeaderMode();
        }

        // The `rename from`, `rename to`, `copy from` and `copy to` lines.
        private void ParseHeaderRename(GitDeltaType status, bool from)
        {
            this.Delta.Status = status;

            // The `rename from` and `rename to` lines have the literal file name, without the prefix
            byte[] path = this.ParseHeaderPathBuffer(this.HeaderPathLength());

            if (from)
            {
                this.renameOldPath = path;
            }
            else
            {
                this.renameNewPath = path;
            }
        }

        // A percentage followed by %, like the one of a similarity line.
        private bool TryParseHeaderPercent(out ushort value)
        {
            value = 0;

            if (!this.ctx.AdvanceDigit(out long number, 10) || !this.ctx.AdvanceExpected("%"u8) || number is < 0 or > 100)
            {
                return false;
            }

            value = (ushort)number;
            return true;
        }

        // The `similarity index` line.
        private void ParseHeaderSimilarity()
        {
            if (!this.TryParseHeaderPercent(out ushort similarity))
            {
                throw this.Error($"invalid similarity percentage at line {this.ctx.LineNumber}");
            }

            this.Delta.Similarity = similarity;
        }

        // The `dissimilarity index` line.
        private void ParseHeaderDissimilarity()
        {
            if (!this.TryParseHeaderPercent(out ushort dissimilarity))
            {
                throw this.Error($"invalid similarity percentage at line {this.ctx.LineNumber}");
            }

            this.Delta.Similarity = (ushort)(100 - dissimilarity);
        }

        // The paths of a `diff --git` line. Unquoted names with spaces or custom prefixes can't be told apart here,
        // so when more text follows them, the ---/+++ lines give the paths.
        private void ParseHeaderStart()
        {
            try
            {
                this.headerOldPath = this.ParseHeaderPath();
            }
            catch (GitPatchException)
            {
                throw this.Error($"corrupt old path in git diff header at line {this.ctx.LineNumber}");
            }

            try
            {
                if (!this.ctx.AdvanceWhitespace())
                {
                    throw this.Error("");
                }

                this.headerNewPath = this.ParseHeaderPath();
            }
            catch (GitPatchException)
            {
                throw this.Error($"corrupt new path in git diff header at line {this.ctx.LineNumber}");
            }

            // The paths can't always be parsed here (unquoted names with whitespace, custom prefixes), so they're
            // left to the ---/+++ lines then
            if (!this.ctx.Contains("\n"u8) && !this.ctx.Contains("\r\n"u8))
            {
                this.ctx.AdvanceChars(this.ctx.LineLength - 1);

                this.headerOldPath = null;
                this.headerNewPath = null;
            }
        }

        // The `diff --git` header: its lines, up to the body or the next patch.
        private void ParseHeaderGit()
        {
            var state = State.Start;

            // Parse the header lines
            for (; this.ctx.RemainLength > 0; this.ctx.AdvanceLine())
            {
                bool found = false;

                if (this.ctx.LineLength == 0 || this.ctx.Content[this.ctx.Line + this.ctx.LineLength - 1] != '\n')
                {
                    break;
                }

                foreach (var transition in Transitions)
                {
                    if (transition.ExpectedState != state || !this.ctx.Contains(transition.Text))
                    {
                        continue;
                    }

                    state = transition.NextState;

                    // Don't advance over the start of the body or of the next patch
                    if (transition.Parse == null)
                    {
                        return;
                    }

                    this.ctx.AdvanceChars(transition.Text.Length);

                    transition.Parse(this);

                    this.ctx.AdvanceWhitespace();

                    if (!this.ctx.AdvanceExpected("\n"u8) || this.ctx.LineLength > 0)
                    {
                        throw this.Error($"trailing data at line {this.ctx.LineNumber}");
                    }

                    found = true;
                    break;
                }

                if (!found)
                {
                    throw this.Error($"invalid patch header at line {this.ctx.LineNumber}");
                }
            }

            if (state != State.End && state != State.Index)
            {
                throw this.Error($"unexpected header line {this.ctx.LineNumber}");
            }
        }

        // A decimal integer at the current position.
        private bool TryParseInt(out int value)
        {
            value = 0;

            if (!this.ctx.AdvanceDigit(out long number, 10) || number is < int.MinValue or > int.MaxValue)
            {
                return false;
            }

            value = (int)number;
            return true;
        }

        /// <summary>
        /// Parses a hunk header, like <c>@@ -1,3 +1,4 @@</c>.
        /// </summary>
        private GitDiffHunk? TryParseHunkHeader(out string? error)
        {
            int headerStart = this.ctx.Line;
            int oldStart, newStart, oldLines = 1, newLines = 1;

            error = null;

            if (!this.ctx.AdvanceExpected("@@ -"u8) || !this.TryParseInt(out oldStart))
            {
                goto Fail;
            }

            if (this.ctx.Peek(out byte c) && c == ',' && (!this.ctx.AdvanceExpected(","u8) || !this.TryParseInt(out oldLines)))
            {
                goto Fail;
            }

            if (!this.ctx.AdvanceExpected(" +"u8) || !this.TryParseInt(out newStart))
            {
                goto Fail;
            }

            if (this.ctx.Peek(out c) && c == ',' && (!this.ctx.AdvanceExpected(","u8) || !this.TryParseInt(out newLines)))
            {
                goto Fail;
            }

            if (!this.ctx.AdvanceExpected(" @@"u8))
            {
                goto Fail;
            }

            this.ctx.AdvanceLine();

            if (oldLines == 0 && newLines == 0)
            {
                goto Fail;
            }

            int headerLength = this.ctx.Line - headerStart;

            if (headerLength > HunkHeaderSize - 1)
            {
                throw this.Error($"oversized patch hunk header at line {this.ctx.LineNumber}");
            }

            return new GitDiffHunk(oldStart, oldLines, newStart, newLines, this.ctx.Content.AsSpan(headerStart, headerLength).ToArray());

        Fail:
            error = $"invalid patch hunk header at line {this.ctx.LineNumber}";
            return null;
        }

        // The "no newline at end of file" mark that follows a line of the given origin.
        private static GitDiffLineType EofForOrigin(GitDiffLineType origin) => origin switch
        {
            GitDiffLineType.Addition => GitDiffLineType.DeleteEOFNL,
            GitDiffLineType.Deletion => GitDiffLineType.AddEOFNL,
            _ => GitDiffLineType.ContextEOFNL
        };

        // A line of the patch (the content shares the copy of the parsed buffer)
        private GitDiffLine MakeLine(GitDiffLineType origin, int prefix, int oldLineNumber, int newLineNumber)
        {
            int length = this.ctx.LineLength - prefix;
            long offset = this.ctx.Content.Length - this.ctx.RemainLength;

            return new GitDiffLine(origin, oldLineNumber, newLineNumber, 1, offset, this.ctx.Content.AsMemory(this.ctx.Line + prefix, length));
        }

        /// <summary>
        /// Parses the lines of a hunk, until it has the number of old and new lines its header gives.
        /// </summary>
        private void ParseHunkBody(GitDiffHunk hunk)
        {
            int oldLines = hunk.OldLines;
            int newLines = hunk.NewLines;
            var lastOrigin = (GitDiffLineType)0;

            for (; this.ctx.RemainLength > 1 && (oldLines != 0 || newLines != 0) && !this.ctx.Contains("@@ -"u8); this.ctx.AdvanceLine())
            {
                int prefix = 1;
                int oldLineNumber, newLineNumber;
                GitDiffLineType origin;

                try
                {
                    oldLineNumber = checked(hunk.OldStart + hunk.OldLines - oldLines);
                    newLineNumber = checked(hunk.NewStart + hunk.NewLines - newLines);
                }
                catch (OverflowException)
                {
                    throw this.Error($"unrepresentable line count at line {this.ctx.LineNumber}");
                }

                if (this.ctx.LineLength == 0 || this.ctx.Content[this.ctx.Line + this.ctx.LineLength - 1] != '\n')
                {
                    throw this.Error($"invalid patch instruction at line {this.ctx.LineNumber}");
                }

                this.ctx.Peek(out byte c);

                switch (c)
                {
                    case (byte)'\n':
                    case (byte)' ':
                        if (c == '\n')
                        {
                            prefix = 0;
                        }

                        origin = GitDiffLineType.Context;
                        oldLines--;
                        newLines--;
                        break;

                    case (byte)'-':
                        origin = GitDiffLineType.Deletion;
                        oldLines--;
                        newLineNumber = -1;
                        break;

                    case (byte)'+':
                        origin = GitDiffLineType.Addition;
                        newLines--;
                        oldLineNumber = -1;
                        break;

                    // With no old lines left, a backslash is probably the "no newline at end of file" mark. Its text isn't
                    // checked, since it can be translated.
                    case (byte)'\\' when oldLines == 0:
                        prefix = 0;
                        origin = EofForOrigin(lastOrigin);
                        oldLineNumber = -1;
                        newLineNumber = -1;
                        break;

                    default:
                        throw this.Error($"invalid patch hunk at line {this.ctx.LineNumber}");
                }

                hunk.AddLine(this.MakeLine(origin, prefix, oldLineNumber, newLineNumber));

                lastOrigin = origin;
            }

            if (oldLines != 0 || newLines != 0)
            {
                throw this.Error($"invalid patch hunk, expected {hunk.OldLines} old lines and {hunk.NewLines} new lines");
            }

            // The "\ No newline at end of file" mark: only its leading backslash is expected, since the rest can be
            // localized
            if (this.ctx.Contains("\\ "u8) && this.LastLine() is { } last)
            {
                if (last.Content.Length < 1)
                {
                    throw this.Error("last line has no trailing newline");
                }

                hunk.AddLine(this.MakeLine(EofForOrigin(lastOrigin), 0, -1, -1));

                this.ctx.AdvanceLine();
            }
        }

        // The last line of the patch so far, in its hunks.
        private GitDiffLine? LastLine()
        {
            for (int i = this.Patch.hunks.Count - 1; i >= 0; i--)
            {
                var lines = this.Patch.hunks[i].Lines;

                if (lines.Count > 0)
                {
                    return lines[^1];
                }
            }

            return null;
        }

        /// <summary>
        /// Skips to the next <c>diff --git</c> header, and parses it.
        /// </summary>
        public void ParsePatchHeader()
        {
            for (; this.ctx.RemainLength > 0; this.ctx.AdvanceLine())
            {
                // Too short to be a patch header line.
                if (this.ctx.LineLength < 6)
                {
                    continue;
                }

                // A hunk header without a patch header before it. If it parses as one, the error says so.
                if (this.ctx.Contains("@@ -"u8))
                {
                    long lineNumber = this.ctx.LineNumber;

                    // If it isn't a valid hunk header, it's just leading text.
                    if (this.TryParseHunkHeader(out _) == null)
                    {
                        continue;
                    }

                    throw this.Error($"invalid hunk header outside patch at line {lineNumber}");
                }

                // Not enough text is left for a patch.
                if (this.ctx.RemainLength < this.ctx.LineLength + 6)
                {
                    break;
                }

                // A proper git patch
                if (this.ctx.Contains("diff --git "u8))
                {
                    this.ParseHeaderGit();
                    return;
                }
            }

            throw new GitPatchNotFoundException();
        }

        // One side of a binary patch: literal or delta data, base85 encoded and deflated.
        private GitDiffBinaryFile ParsePatchBinarySide()
        {
            GitDiffBinaryType type;

            if (this.ctx.Contains("literal "u8))
            {
                type = GitDiffBinaryType.Literal;
                this.ctx.AdvanceChars(8);
            }
            else if (this.ctx.Contains("delta "u8))
            {
                type = GitDiffBinaryType.Delta;
                this.ctx.AdvanceChars(6);
            }
            else
            {
                throw this.Error($"unknown binary delta type at line {this.ctx.LineNumber}");
            }

            if (!this.ctx.AdvanceDigit(out long length, 10) || !this.ctx.AdvanceNewline() || length < 0)
            {
                throw this.Error($"invalid binary size at line {this.ctx.LineNumber}");
            }

            var decoded = new List<byte>();

            while (this.ctx.LineLength > 0)
            {
                int decodedLength = 0;

                this.ctx.Peek(out byte c);

                if (c == '\n')
                {
                    break;
                }
                else if (c is >= (byte)'A' and <= (byte)'Z')
                {
                    decodedLength = c - 'A' + 1;
                }
                else if (c is >= (byte)'a' and <= (byte)'z')
                {
                    decodedLength = c - 'a' + ('z' - 'a' + 1) + 1;
                }

                if (decodedLength == 0)
                {
                    throw this.Error($"invalid binary length at line {this.ctx.LineNumber}");
                }

                this.ctx.AdvanceChars(1);

                int encodedLength = ((decodedLength / 4) + (decodedLength % 4 != 0 ? 1 : 0)) * 5;

                if (encodedLength == 0 || this.ctx.LineLength == 0 || encodedLength > this.ctx.LineLength - 1)
                {
                    throw this.Error($"truncated binary data at line {this.ctx.LineNumber}");
                }

                int before = decoded.Count;

                if (!GitBase85.TryDecode(this.ctx.Content.AsSpan(this.ctx.Line, encodedLength), decodedLength, decoded))
                {
                    throw new GitPatchException("invalid base85 input");
                }

                if (decoded.Count - before != decodedLength)
                {
                    throw this.Error($"truncated binary data at line {this.ctx.LineNumber}");
                }

                this.ctx.AdvanceChars(encodedLength);

                if (!this.ctx.AdvanceNewline())
                {
                    throw this.Error($"trailing data at line {this.ctx.LineNumber}");
                }
            }

            return new GitDiffBinaryFile(type, decoded.ToArray(), length);
        }

        // The `GIT binary patch` section: the new side, then the old side.
        private void ParsePatchBinary()
        {
            if (!this.ctx.AdvanceExpected("GIT binary patch"u8) || !this.ctx.AdvanceNewline())
            {
                throw this.Error($"corrupt git binary header at line {this.ctx.LineNumber}");
            }

            // The old->new binary diff
            this.Patch.Binary.NewFile = this.ParsePatchBinarySide();

            if (!this.ctx.AdvanceNewline())
            {
                throw this.Error($"corrupt git binary separator at line {this.ctx.LineNumber}");
            }

            // The new->old binary diff
            this.Patch.Binary.OldFile = this.ParsePatchBinarySide();

            if (!this.ctx.AdvanceNewline())
            {
                throw this.Error($"corrupt git binary patch separator at line {this.ctx.LineNumber}");
            }

            this.Patch.Binary.ContainsData = true;
            this.Delta.Flags |= GitDiffFlags.Binary;
        }

        // A `Binary files ... differ` line, which has no data.
        private void ParsePatchBinaryNoData()
        {
            byte[]? old = this.oldPath ?? this.headerOldPath;
            byte[]? @new = this.newPath ?? this.headerNewPath;

            if (old == null || @new == null)
            {
                throw this.Error($"corrupt binary data without paths at line {this.ctx.LineNumber}");
            }

            if (this.Delta.Status == GitDeltaType.Added)
            {
                old = "/dev/null"u8.ToArray();
            }
            else if (this.Delta.Status == GitDeltaType.Deleted)
            {
                @new = "/dev/null"u8.ToArray();
            }

            if (!this.ctx.AdvanceExpected("Binary files "u8)
                || !this.ctx.AdvanceExpected(old)
                || !this.ctx.AdvanceExpected(" and "u8)
                || !this.ctx.AdvanceExpected(@new)
                || !this.ctx.AdvanceExpected(" differ"u8)
                || !this.ctx.AdvanceNewline())
            {
                throw this.Error($"corrupt git binary header at line {this.ctx.LineNumber}");
            }

            this.Patch.Binary.ContainsData = false;
            this.Delta.Flags |= GitDiffFlags.Binary;
        }

        // The hunks of a text patch.
        private void ParsePatchHunks()
        {
            while (this.ctx.Contains("@@ -"u8))
            {
                var hunk = this.TryParseHunkHeader(out string? error) ?? throw this.Error(error!);

                this.Patch.AddParsedHunk(hunk);

                this.ParseHunkBody(hunk);
            }

            this.Delta.Flags |= GitDiffFlags.NotBinary;
        }

        // The body of a patch: binary data, a binary notice, or hunks.
        public void ParsePatchBody()
        {
            if (this.ctx.Contains("GIT binary patch"u8))
            {
                this.ParsePatchBinary();
            }
            else if (this.ctx.Contains("Binary files "u8))
            {
                this.ParsePatchBinaryNoData();
            }
            else
            {
                this.ParsePatchHunks();
            }
        }

        // The names of the old or new side must agree with the names of the other lines.
        private void CheckHeaderNames(byte[]? one, byte[]? two, string oldOrNew, bool twoNull)
        {
            if (one == null || two == null)
            {
                return;
            }

            if (twoNull && !two.AsSpan().SequenceEqual("/dev/null"u8))
            {
                throw this.Error($"expected {oldOrNew} path of '/dev/null'");
            }
            else if (!twoNull && !one.AsSpan().SequenceEqual(two))
            {
                throw this.Error($"mismatched {oldOrNew} path names");
            }
        }

        // The length of the prefix of a path, which has the number of components the options give.
        private int CheckPrefix(byte[] path)
        {
            int prefixLength = this.options.PrefixLength;
            int remaining = prefixLength;
            int p = 0;

            if (prefixLength == 0)
            {
                return 0;
            }

            // Leading slashes don't count toward the prefix, like git apply.
            while (p < path.Length && path[p] == '/')
            {
                p++;
            }

            while (p < path.Length && remaining > 0)
            {
                if (path[p] == '/')
                {
                    remaining--;
                }

                p++;
            }

            if (remaining > 0 || p >= path.Length)
            {
                throw this.Error($"header filename does not contain {prefixLength} path components");
            }

            return p;
        }

        // The old and new file names: the ones the type of change needs must be present.
        private void CheckFilenames()
        {
            bool added = this.Delta.Status == GitDeltaType.Added;
            bool deleted = this.Delta.Status == GitDeltaType.Deleted;

            if (this.oldPath != null && this.newPath == null)
            {
                throw this.Error("missing new path");
            }

            if (this.oldPath == null && this.newPath != null)
            {
                throw this.Error("missing old path");
            }

            // Make sure that the (non-renamed) paths match
            this.CheckHeaderNames(this.headerOldPath, this.oldPath, "old", added);
            this.CheckHeaderNames(this.headerNewPath, this.newPath, "new", deleted);

            byte[]? prefixedOld = !added && this.oldPath != null ? this.oldPath : this.headerOldPath;
            byte[]? prefixedNew = !deleted && this.newPath != null ? this.newPath : this.headerNewPath;

            int oldPrefixLength = 0, newPrefixLength = 0;

            if (prefixedOld != null)
            {
                oldPrefixLength = this.CheckPrefix(prefixedOld);
                this.oldPrefix = Encoding.UTF8.GetString(prefixedOld, 0, oldPrefixLength);
            }

            if (prefixedNew != null)
            {
                newPrefixLength = this.CheckPrefix(prefixedNew);
                this.newPrefix = Encoding.UTF8.GetString(prefixedNew, 0, newPrefixLength);
            }

            // The rename file names are preferred, since they're unambiguous and unprefixed
            this.Delta.oldFile.Path = this.renameOldPath != null
                ? Encoding.UTF8.GetString(this.renameOldPath)
                : prefixedOld != null ? Encoding.UTF8.GetString(prefixedOld, oldPrefixLength, prefixedOld.Length - oldPrefixLength) : null!;

            this.Delta.newFile.Path = this.renameNewPath != null
                ? Encoding.UTF8.GetString(this.renameNewPath)
                : prefixedNew != null ? Encoding.UTF8.GetString(prefixedNew, newPrefixLength, prefixedNew.Length - newPrefixLength) : null!;

            if (this.Delta.oldFile.Path == null && this.Delta.newFile.Path == null)
            {
                throw this.Error("git diff header lacks old / new paths");
            }
        }

        // Checks the parsed patch (names, modes and hunks), and sets the prefixes it came with.
        public void CheckPatch()
        {
            var delta = this.Delta;

            this.CheckFilenames();

            if (delta.oldFile.Path != null && delta.Status != GitDeltaType.Deleted && delta.newFile.Mode == 0)
            {
                delta.newFile.Mode = delta.oldFile.Mode;
            }

            if (delta.Status == GitDeltaType.Modified
                && (delta.Flags & GitDiffFlags.Binary) == 0
                && delta.newFile.Mode == delta.oldFile.Mode
                && this.Patch.hunks.Count == 0)
            {
                throw this.Error("patch with no hunks");
            }

            if (delta.Status == GitDeltaType.Added)
            {
                delta.oldFile.Id = new GitObjectID(this.options.ObjectIdType);
                delta.oldFile.IdAbbreviation = 0;
            }

            if (delta.Status == GitDeltaType.Deleted)
            {
                delta.newFile.Id = new GitObjectID(this.options.ObjectIdType);
                delta.newFile.IdAbbreviation = 0;
            }

            this.Patch.Options.OldPrefix = this.oldPrefix;
            this.Patch.Options.NewPrefix = this.newPrefix;
            this.Patch.Options.Flags |= GitDiffOptionFlags.ShowBinary;
        }

        private sealed record Transition(byte[] Text, State ExpectedState, State NextState, Action<PatchParser>? Parse);
    }

    private void AddParsedHunk(GitDiffHunk hunk) => this.hunks.Add(hunk);
}

/// <summary>
/// The parsing of diffs.
/// </summary>
public sealed partial class GitDiff
{
    // The patches of a parsed diff, by the index of their delta as parsed.
    private List<GitPatch>? parsedPatches;

    /// <summary>
    /// Parses the patches in <paramref name="content"/>, like the output of <c>git diff</c> or
    /// <c>git format-patch</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The text around the patches (like email headers, or the signature) is skipped. The diff has no repository, and
    /// its files have only what the patches say: the (often abbreviated) ids, the modes and the paths.
    /// </para>
    /// <para>
    /// The deltas are in the order of the patches. The patches stay with the index of their delta when parsed,
    /// even when <see cref="FindSimilar"/> later changes the deltas.
    /// </para>
    /// </remarks>
    /// <exception cref="GitPatchNotFoundException">There's text but no patch in it.</exception>
    /// <exception cref="GitPatchException">A patch is invalid.</exception>
    public static GitDiff Parse(ReadOnlySpan<byte> content, GitDiffParseOptions? options = null)
    {
        var oidType = options?.ObjectIdType ?? default;

        // A diff with no repository, to which the parsed patches are added.
        var diff = new GitDiff(null, GitDiffOrigin.Parsed)
        {
            parsedPatches = []
        };

        diff.options.Flags &= ~GitDiffOptionFlags.IgnoreCase;
        diff.options.Flags |= GitDiffOptionFlags.ShowBinary;
        diff.options.ObjectIdType = oidType;

        var context = new GitParseContext(content.ToArray());
        var patchOptions = new GitPatchParseOptions { ObjectIdType = oidType };

        while (context.RemainLength > 0)
        {
            GitPatch patch;

            try
            {
                patch = GitPatch.Parse(context, patchOptions);
            }
            catch (GitPatchNotFoundException) when (diff.parsedPatches.Count > 0)
            {
                break;
            }

            diff.parsedPatches.Add(patch);
            diff.deltas.Add(patch.Delta);
        }

        return diff;
    }

    /// <summary>
    /// Parses the patches in <paramref name="content"/> (in UTF-8; see <see cref="Parse(ReadOnlySpan{byte}, GitDiffParseOptions?)"/>).
    /// </summary>
    public static GitDiff Parse(string content, GitDiffParseOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(content);

        return Parse(Encoding.UTF8.GetBytes(content), options);
    }

    /// <summary>
    /// The parsed patch at <paramref name="index"/>.
    /// </summary>
    internal GitPatch GetParsedPatch(int index)
    {
        if ((uint)index >= (uint)this.parsedPatches!.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, "there is no parsed patch at this index");
        }

        return this.parsedPatches[index];
    }
}
