using System.Buffers;
using System.Globalization;
using System.Text;

using JetBrains.Annotations;

using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Diff;

/// <summary>
/// The formats to print a diff in.
/// </summary>
[PublicAPI]
public enum GitDiffFormat
{
    /// <summary>The full patch, like <c>git diff</c>.</summary>
    Patch = 1,

    /// <summary>Only the file headers of the patch.</summary>
    PatchHeader = 2,

    /// <summary>Like <c>git diff --raw</c>.</summary>
    Raw = 3,

    /// <summary>Like <c>git diff --name-only</c>.</summary>
    NameOnly = 4,

    /// <summary>Like <c>git diff --name-status</c>.</summary>
    NameStatus = 5,

    /// <summary>The patch as <c>git patch-id</c> reads it: no index lines and no hunk headers.</summary>
    PatchId = 6
}

/// <summary>
/// A line of printed diff output.
/// </summary>
/// <param name="Delta">The delta the line belongs to.</param>
/// <param name="Hunk">The hunk of the line, or <see langword="null"/> for file headers and binary data.</param>
/// <param name="Line">
/// The line. Its <see cref="GitDiffLine.Origin"/> says what it is; the text of context, added and deleted lines goes
/// after their origin character (see <see cref="GitDiff.ToBytes"/>).
/// </param>
[PublicAPI]
public readonly record struct GitDiffPrintedLine(GitDiffDelta Delta, GitDiffHunk? Hunk, GitDiffLine Line);

public sealed partial class GitDiff
{
    /// <summary>
    /// The status letter of a delta type, like <c>M</c> for modified, or a space
    /// for an unmodified file.
    /// </summary>
    public static char StatusChar(GitDeltaType status) => status switch
    {
        GitDeltaType.Added => 'A',
        GitDeltaType.Deleted => 'D',
        GitDeltaType.Modified => 'M',
        GitDeltaType.Renamed => 'R',
        GitDeltaType.Copied => 'C',
        GitDeltaType.Ignored => 'I',
        GitDeltaType.Untracked => '?',
        GitDeltaType.TypeChange => 'T',
        GitDeltaType.Unreadable => 'X',
        _ => ' '
    };

    /// <summary>
    /// The lines of the diff printed in <paramref name="format"/>, instead of through a callback.
    /// </summary>
    /// <remarks>
    /// This makes the patch of each delta the diff's options include, even for the formats that only list
    /// the files: the contents can turn a modified file into an unmodified one.
    /// </remarks>
    public IEnumerable<GitDiffPrintedLine> Print(GitDiffFormat format)
    {
        if (format is < GitDiffFormat.Patch or > GitDiffFormat.PatchId)
        {
            throw new ArgumentOutOfRangeException(nameof(format), format, $"unknown diff output format ({(int)format})");
        }

        return PrintCore(this, format);

        static IEnumerable<GitDiffPrintedLine> PrintCore(GitDiff diff, GitDiffFormat format)
        {
            var printer = DiffPrinter.FromDiff(diff, format);

            foreach (var patch in diff.EnumeratePatches())
            {
                foreach (var line in printer.InvokeCallbacks(patch))
                {
                    yield return line;
                }
            }
        }
    }

    /// <summary>
    /// The diff printed in <paramref name="format"/>: the content of each printed line,
    /// with the origin character before context, added and deleted lines.
    /// </summary>
    public byte[] ToBytes(GitDiffFormat format = GitDiffFormat.Patch) => DiffPrinter.ToBuffer(this.Print(format));

    /// <summary>
    /// <see cref="ToBytes"/>, decoded as UTF-8.
    /// </summary>
    public string ToText(GitDiffFormat format = GitDiffFormat.Patch) => Encoding.UTF8.GetString(this.ToBytes(format));
}

public sealed partial class GitPatch
{
    /// <summary>
    /// The lines of the patch, printed.
    /// </summary>
    public IEnumerable<GitDiffPrintedLine> Print() => DiffPrinter.FromPatch(this).InvokeCallbacks(this);

    /// <summary>
    /// The text of the patch.
    /// </summary>
    public byte[] ToBytes() => DiffPrinter.ToBuffer(this.Print());

    /// <summary>
    /// <see cref="ToBytes"/>, decoded as UTF-8.
    /// </summary>
    public string ToText() => Encoding.UTF8.GetString(this.ToBytes());

    /// <summary>
    /// The number of bytes of the patch's text: its lines, optionally with the context
    /// lines, the hunk headers and the file headers (with the default prefixes and id length).
    /// </summary>
    /// <remarks>The origin characters of the lines aren't counted.</remarks>
    public long GetSize(bool includeContext, bool includeHunkHeaders, bool includeFileHeaders)
    {
        long size = this.ContentSize;

        if (!includeContext)
        {
            size -= this.ContextSize;
        }

        if (includeHunkHeaders)
        {
            size += this.HeaderSize;
        }

        if (includeFileHeaders)
        {
            var header = new ArrayBufferWriter<byte>();

            // A header that can't be made is ignored
            if (DiffPrinter.TryFormatFileHeader(header, this.Delta, null, null, 0, true, out _))
            {
                size += header.WrittenCount;
            }
        }

        return size;
    }
}

/// <summary>
/// The state used while printing a diff, shared by the format callbacks.
/// </summary>
internal sealed class DiffPrinter
{
    private const string OldPrefixDefault = "a/";
    private const string NewPrefixDefault = "b/";

    private readonly ArrayBufferWriter<byte> buffer = new();

    private readonly GitDiffFormat format;
    private readonly GitDiffOptionFlags flags;
    private readonly int idLength;
    private readonly string? oldPrefix;
    private readonly string? newPrefix;
    private readonly bool ignoreCase;

    // The line reused for every callback: its line count carries over (binary output adds to it)
    private int lineCount = 1;
    private bool sentFileHeader;

    private DiffPrinter(GitDiffFormat format, GitDiffOptions? options, GitRepository? repository, bool ignoreCase)
    {
        this.format = format;
        this.ignoreCase = ignoreCase;

        if (options != null)
        {
            this.flags = options.Flags;
            this.idLength = options.IdAbbreviation;
            this.oldPrefix = options.OldPrefix;
            this.newPrefix = options.NewPrefix;
        }

        if (this.idLength == 0)
        {
            this.idLength = repository?.AbbreviationLength() ?? Constants.GitAbbrevDefault;
        }
    }

    public static DiffPrinter FromDiff(GitDiff diff, GitDiffFormat format)
        => new(format, diff.Options, diff.Repository, diff.IsSortedIgnoreCase);

    public static DiffPrinter FromPatch(GitPatch patch)
        => new(GitDiffFormat.Patch, patch.Options, patch.Repository, false);

    /// <summary>
    /// Prints all the lines of a diff to a buffer.
    /// </summary>
    public static byte[] ToBuffer(IEnumerable<GitDiffPrintedLine> lines)
    {
        var output = new ArrayBufferWriter<byte>();

        foreach (var printed in lines)
        {
            AppendLine(output, printed.Line);
        }

        return output.WrittenSpan.ToArray();
    }

    internal static void AppendLine(ArrayBufferWriter<byte> output, in GitDiffLine line)
    {
        if (line.Origin is GitDiffLineType.Addition or GitDiffLineType.Deletion or GitDiffLineType.Context)
        {
            Put(output, (byte)line.Origin);
        }

        output.Write(line.Content.Span);
    }

    /// <summary>
    /// Invokes the callbacks of the format for the lines of <paramref name="patch"/>.
    /// </summary>
    public IEnumerable<GitDiffPrintedLine> InvokeCallbacks(GitPatch patch)
    {
        var delta = patch.Delta;

        bool isPatch = this.format is GitDiffFormat.Patch or GitDiffFormat.PatchId or GitDiffFormat.PatchHeader;
        bool hasHunkCallback = this.format is GitDiffFormat.Patch or GitDiffFormat.PatchHeader;
        bool hasLineCallback = this.format is GitDiffFormat.Patch or GitDiffFormat.PatchId;

        if ((isPatch ? this.PrintPatchFile(delta) : this.PrintOneFile(delta)) is { } fileLine)
        {
            yield return fileLine;
        }

        if (!isPatch)
        {
            yield break;
        }

        if ((delta.Flags & GitDiffFlags.Binary) != 0)
        {
            foreach (var line in this.PrintPatchBinary(delta, patch.Binary))
            {
                yield return line;
            }

            yield break;
        }

        foreach (var hunk in patch.Hunks)
        {
            if (hasHunkCallback)
            {
                foreach (var line in this.PrintPatchHunk(delta, hunk))
                {
                    yield return line;
                }
            }

            if (!hasLineCallback)
            {
                continue;
            }

            foreach (var line in hunk.Lines)
            {
                if (IsDirectory(delta.newFile.Mode))
                {
                    continue;
                }

                if (this.FlushFileHeader(delta) is { } header)
                {
                    yield return header;
                }

                yield return new GitDiffPrintedLine(delta, hunk, line);
            }
        }
    }

    private GitDiffPrintedLine? PrintOneFile(GitDiffDelta delta) => this.format switch
    {
        GitDiffFormat.Raw => this.PrintOneRaw(delta),
        GitDiffFormat.NameOnly => this.PrintOneNameOnly(delta),
        GitDiffFormat.NameStatus => this.PrintOneNameStatus(delta),
        _ => null
    };

    // The line reused for every callback has no line numbers, and a content offset of 0
    private GitDiffPrintedLine MakeLine(GitDiffDelta delta, GitDiffHunk? hunk, GitDiffLineType origin)
        => new(delta, hunk, new GitDiffLine(origin, -1, -1, this.lineCount, 0, this.buffer.WrittenSpan.ToArray()));

    private static bool IsDirectory(GitFileMode mode) => ((int)mode & 0xF000) == 0x4000;

    private static char PickSuffix(GitFileMode mode)
    {
        if (IsDirectory(mode))
        {
            return '/';
        }

        // Whether a mode is executable. In git, modes are very regular, so this is 0100755.
        return ((int)mode & 0x40) != 0 ? '*' : ' ';
    }

    private GitDiffPrintedLine? PrintOneNameOnly(GitDiffDelta delta)
    {
        if ((this.flags & GitDiffOptionFlags.ShowUnmodified) == 0 && delta.Status == GitDeltaType.Unmodified)
        {
            return null;
        }

        this.buffer.Clear();

        // A missing path (of a parsed patch) is the other one, like git
        Puts(this.buffer, delta.newFile.Path ?? delta.oldFile.Path);

        Put(this.buffer, (byte)'\n');

        return this.MakeLine(delta, null, GitDiffLineType.FileHDR);
    }

    private GitDiffPrintedLine? PrintOneNameStatus(GitDiffDelta delta)
    {
        char code = GitDiff.StatusChar(delta.Status);

        if ((this.flags & GitDiffOptionFlags.ShowUnmodified) == 0 && code == ' ')
        {
            return null;
        }

        char oldSuffix = PickSuffix(delta.oldFile.Mode);
        char newSuffix = PickSuffix(delta.newFile.Mode);

        // A missing path (of a parsed patch) is the other one, like git
        string oldPath = delta.oldFile.Path ?? delta.newFile.Path;
        string newPath = delta.newFile.Path ?? delta.oldFile.Path;

        var comparison = this.ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        string text;

        if (!string.Equals(oldPath, newPath, comparison))
        {
            text = $"{code}\t{oldPath}{oldSuffix} {newPath}{newSuffix}\n";
        }
        else if (delta.oldFile.Mode != delta.newFile.Mode && delta.oldFile.Mode != 0 && delta.newFile.Mode != 0)
        {
            text = $"{code}\t{oldPath}{oldSuffix} {newPath}{newSuffix}\n";
        }
        else if (oldSuffix != ' ')
        {
            text = $"{code}\t{oldPath}{oldSuffix}\n";
        }
        else
        {
            text = $"{code}\t{oldPath}\n";
        }

        this.buffer.Clear();
        Puts(this.buffer, text);

        return this.MakeLine(delta, null, GitDiffLineType.FileHDR);
    }

    private GitDiffPrintedLine? PrintOneRaw(GitDiffDelta delta)
    {
        char code = GitDiff.StatusChar(delta.Status);

        if ((this.flags & GitDiffOptionFlags.ShowUnmodified) == 0 && code == ' ')
        {
            return null;
        }

        this.buffer.Clear();

        int idAbbreviation = delta.oldFile.Mode != 0 ? delta.oldFile.IdAbbreviation : delta.newFile.IdAbbreviation;

        if (this.idLength > idAbbreviation)
        {
            throw new GitException($"the patch input contains {idAbbreviation} id characters (cannot print {this.idLength})");
        }

        int hexSize = HexSize(in delta.oldFile.Id, in delta.newFile.Id);
        bool idIsAbbreviated = this.idLength > 0 && this.idLength <= hexSize;

        string oldId = Hex(in delta.oldFile.Id, this.idLength, hexSize);
        string newId = Hex(in delta.newFile.Id, this.idLength, hexSize);
        string dots = idIsAbbreviated ? "..." : "";

        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $":{Octal(delta.oldFile.Mode, 6)} {Octal(delta.newFile.Mode, 6)} {oldId}{dots} {newId}{dots} {code}");

        if (delta.Similarity > 0)
        {
            text.Append(delta.Similarity.ToString("D3", CultureInfo.InvariantCulture));
        }

        // The paths are compared by reference: they're the same object unless the delta was paired up (or parsed). A
        // missing path (of a parsed patch) leaves the other one, like git.
        if (!ReferenceEquals(delta.oldFile.Path, delta.newFile.Path) && delta.oldFile.Path != null && delta.newFile.Path != null)
        {
            text.Append('\t').Append(delta.oldFile.Path).Append(' ').Append(delta.newFile.Path).Append('\n');
        }
        else
        {
            text.Append('\t').Append(delta.oldFile.Path ?? delta.newFile.Path).Append('\n');
        }

        Puts(this.buffer, text.ToString());

        return this.MakeLine(delta, null, GitDiffLineType.FileHDR);
    }

    private static int HexSize(in GitObjectID one, in GitObjectID two)
    {
        var type = one.Type != default ? one.Type : two.Type;

        return type != default ? type.HexSize : GitObjectID.SHA1HexSize;
    }

    private static string Hex(in GitObjectID id, int length, int hexSize)
    {
        ReadOnlySpan<byte> bytes = id.Id;
        string hex = Convert.ToHexStringLower(bytes[..(hexSize / 2)]);

        return length < hex.Length ? hex[..length] : hex;
    }

    private static string Octal(GitFileMode mode, int width = 0)
        => Convert.ToString((int)mode, 8).PadLeft(width, '0');

    private static void PrintModes(ArrayBufferWriter<byte> output, GitDiffDelta delta)
    {
        Puts(output, $"old mode {Octal(delta.oldFile.Mode)}\n");
        Puts(output, $"new mode {Octal(delta.newFile.Mode)}\n");
    }

    private static bool TryPrintIdRange(ArrayBufferWriter<byte> output, GitDiffDelta delta, int idLength, bool printIndex, out string? error)
    {
        if (delta.oldFile.Mode != 0 && idLength > delta.oldFile.IdAbbreviation)
        {
            error = $"the patch input contains {delta.oldFile.IdAbbreviation} id characters (cannot print {idLength})";
            return false;
        }

        if (delta.newFile.Mode != 0 && idLength > delta.newFile.IdAbbreviation)
        {
            error = $"the patch input contains {delta.newFile.IdAbbreviation} id characters (cannot print {idLength})";
            return false;
        }

        int hexSize = HexSize(in delta.oldFile.Id, in delta.newFile.Id);
        string oldId = Hex(in delta.oldFile.Id, idLength, hexSize);
        string newId = Hex(in delta.newFile.Id, idLength, hexSize);

        if (delta.oldFile.Mode == delta.newFile.Mode)
        {
            if (printIndex)
            {
                Puts(output, $"index {oldId}..{newId} {Octal(delta.oldFile.Mode)}\n");
            }
        }
        else
        {
            if (delta.oldFile.Mode == 0)
            {
                Puts(output, $"new file mode {Octal(delta.newFile.Mode)}\n");
            }
            else if (delta.newFile.Mode == 0)
            {
                Puts(output, $"deleted file mode {Octal(delta.oldFile.Mode)}\n");
            }
            else
            {
                PrintModes(output, delta);
            }

            if (printIndex)
            {
                Puts(output, $"index {oldId}..{newId}\n");
            }
        }

        error = null;
        return true;
    }

    // The prefixed and quoted path, or /dev/null for no path
    private static byte[] FormatPath(string? prefix, string? fileName)
    {
        if (fileName is null)
        {
            return "/dev/null"u8.ToArray();
        }

        return Quote(JoinPath(prefix, fileName));
    }

    private static byte[] JoinPath(string? prefix, string fileName)
    {
        if (string.IsNullOrEmpty(prefix))
        {
            return Encoding.UTF8.GetBytes(fileName);
        }

        string trimmed = fileName.TrimStart('/');

        return Encoding.UTF8.GetBytes(prefix[^1] == '/' ? prefix + trimmed : prefix + "/" + trimmed);
    }

    /// <summary>
    /// The path in double quotes, with C escapes, when it has characters that need them
    /// (or starts with <c>!</c>); otherwise unchanged.
    /// </summary>
    internal static byte[] Quote(byte[] path)
    {
        // The bytes from 0x80 are below ' ', as they are for signed chars
        static bool IsUnusual(byte c) => c == '"' || c == '\\' || c < ' ' || c > '~';

        int i = 0;
        bool quote = path.Length > 0 && path[0] == '!';

        for (; !quote && i < path.Length; i++)
        {
            if (IsUnusual(path[i]))
            {
                quote = true;
                break;
            }
        }

        if (!quote)
        {
            return path;
        }

        // The map of the whitespace characters, ordered by ascii value from '\a'
        ReadOnlySpan<byte> whitespace = "abtnvfr"u8;

        var quoted = new ArrayBufferWriter<byte>(path.Length + 2);

        Put(quoted, (byte)'"');
        quoted.Write(path.AsSpan(0, i));

        for (; i < path.Length; i++)
        {
            byte c = path[i];

            if (c is >= (byte)'\a' and <= (byte)'\r')
            {
                Put(quoted, (byte)'\\');
                Put(quoted, whitespace[c - '\a']);
            }
            else if (c is (byte)'"' or (byte)'\\')
            {
                Put(quoted, (byte)'\\');
                Put(quoted, c);
            }
            else if (c != ' ' && (c < '!' || c > '~'))
            {
                // Unprintable: octal
                Puts(quoted, "\\" + Convert.ToString(c, 8).PadLeft(3, '0'));
            }
            else
            {
                Put(quoted, c);
            }
        }

        Put(quoted, (byte)'"');

        return quoted.WrittenSpan.ToArray();
    }

    // The template with /dev/null for an absent side
    private static void FormatWithPaths(ArrayBufferWriter<byte> output, GitDiffDelta delta, string template, byte[] oldPath, byte[] newPath)
    {
        ReadOnlySpan<byte> devNull = "/dev/null"u8;

        ReadOnlySpan<byte> oldSpan = delta.oldFile.Id.IsZero ? devNull : oldPath;
        ReadOnlySpan<byte> newSpan = delta.newFile.Id.IsZero ? devNull : newPath;

        // The templates have two %s
        int first = template.IndexOf("%s", StringComparison.Ordinal);
        int second = template.IndexOf("%s", first + 2, StringComparison.Ordinal);

        Puts(output, template[..first]);
        output.Write(oldSpan);
        Puts(output, template[(first + 2)..second]);
        output.Write(newSpan);
        Puts(output, template[(second + 2)..]);
    }

    private static bool TryFormatSimilarityHeader(ArrayBufferWriter<byte> output, GitDiffDelta delta, out string? error)
    {
        if (delta.Similarity > 100)
        {
            error = $"invalid similarity {delta.Similarity}";
            return false;
        }

        string type = delta.Status == GitDeltaType.Renamed ? "rename" : "copy";

        byte[] oldPath = Quote(Encoding.UTF8.GetBytes(delta.oldFile.Path));
        byte[] newPath = Quote(Encoding.UTF8.GetBytes(delta.newFile.Path));

        Puts(output, $"similarity index {delta.Similarity}%\n{type} from ");
        output.Write(oldPath);
        Puts(output, $"\n{type} to ");
        output.Write(newPath);
        Put(output, (byte)'\n');

        error = null;
        return true;
    }

    private static bool IsUnchanged(GitDiffDelta delta)
    {
        if (delta.oldFile.Id.IsZero && delta.newFile.Id.IsZero)
        {
            return true;
        }

        if (delta.oldFile.Mode == GitFileMode.Commit || delta.newFile.Mode == GitFileMode.Commit)
        {
            return false;
        }

        return delta.oldFile.Id == delta.newFile.Id;
    }

    /// <summary>
    /// Writes the <c>diff --git</c> header of a delta, replacing the
    /// contents of <paramref name="output"/>.
    /// </summary>
    internal static bool TryFormatFileHeader(
        ArrayBufferWriter<byte> output,
        GitDiffDelta delta,
        string? oldPrefix,
        string? newPrefix,
        int idLength,
        bool printIndex,
        out string? error)
    {
        bool unchanged = IsUnchanged(delta);

        oldPrefix ??= OldPrefixDefault;
        newPrefix ??= NewPrefixDefault;

        if (idLength == 0)
        {
            idLength = Constants.GitAbbrevDefault;
        }

        byte[] oldPath = FormatPath(oldPrefix, delta.oldFile.Path);
        byte[] newPath = FormatPath(newPrefix, delta.newFile.Path);

        output.Clear();

        Puts(output, "diff --git ");
        output.Write(oldPath);
        Put(output, (byte)' ');
        output.Write(newPath);
        Put(output, (byte)'\n');

        if (unchanged && delta.oldFile.Mode != delta.newFile.Mode)
        {
            PrintModes(output, delta);
        }

        if (delta.Status == GitDeltaType.Renamed || (delta.Status == GitDeltaType.Copied && unchanged))
        {
            if (!TryFormatSimilarityHeader(output, delta, out error))
            {
                return false;
            }
        }

        if (!unchanged)
        {
            if (!TryPrintIdRange(output, delta, idLength, printIndex, out error))
            {
                return false;
            }

            if ((delta.Flags & GitDiffFlags.Binary) == 0)
            {
                FormatWithPaths(output, delta, "--- %s\n+++ %s\n", oldPath, newPath);
            }
        }

        error = null;
        return true;
    }

    private void FormatBinary(GitDiffBinaryType type, ReadOnlySpan<byte> data, long inflatedLength)
    {
        string typeName = type == GitDiffBinaryType.Delta ? "delta" : "literal";

        Puts(this.buffer, $"{typeName} {inflatedLength.ToString(CultureInfo.InvariantCulture)}\n");
        this.lineCount++;

        var encoded = new StringBuilder();

        while (!data.IsEmpty)
        {
            int chunkLength = Math.Min(data.Length, 52);

            // The length of the line's data: A-Z for 1-26, a-z for 27-52
            Put(this.buffer, chunkLength <= 26 ? (byte)(chunkLength + 'A' - 1) : (byte)(chunkLength - 26 + 'a' - 1));

            encoded.Clear();
            GitBase85.Encode(encoded, data[..chunkLength]);
            Puts(this.buffer, encoded.ToString());
            Put(this.buffer, (byte)'\n');

            data = data[chunkLength..];
            this.lineCount++;
        }

        Put(this.buffer, (byte)'\n');
    }

    private void PrintPatchFileBinaryNoShow(GitDiffDelta delta, string oldPrefix, string newPrefix)
    {
        byte[] oldPath = FormatPath(oldPrefix, delta.oldFile.Path);
        byte[] newPath = FormatPath(newPrefix, delta.newFile.Path);

        FormatWithPaths(this.buffer, delta, "Binary files %s and %s differ\n", oldPath, newPath);

        this.lineCount = 1;
    }

    private void PrintPatchFileBinary(GitDiffDelta delta, string oldPrefix, string newPrefix, GitDiffBinary binary)
    {
        if (delta.Status == GitDeltaType.Unmodified)
        {
            return;
        }

        if ((this.flags & GitDiffOptionFlags.ShowBinary) == 0 || !binary.ContainsData)
        {
            this.PrintPatchFileBinaryNoShow(delta, oldPrefix, newPrefix);
            return;
        }

        Puts(this.buffer, "GIT binary patch\n");
        this.lineCount++;

        // The "Binary files ... differ" fallback for data that is too large can't happen here: the data
        // is made before
        this.FormatBinary(binary.NewFile.Type, binary.NewFile.Data.Span, binary.NewFile.InflatedLength);
        this.FormatBinary(binary.OldFile.Type, binary.OldFile.Data.Span, binary.OldFile.InflatedLength);

        this.lineCount++;
    }

    private static bool ShouldForceHeader(GitDiffDelta delta)
        => delta.oldFile.Mode != delta.newFile.Mode || delta.Status is GitDeltaType.Renamed or GitDeltaType.Copied;

    private GitDiffPrintedLine? FlushFileHeader(GitDiffDelta delta)
    {
        if (this.sentFileHeader)
        {
            return null;
        }

        this.sentFileHeader = true;

        return this.MakeLine(delta, null, GitDiffLineType.FileHDR);
    }

    private GitDiffPrintedLine? PrintPatchFile(GitDiffDelta delta)
    {
        string oldPrefix = this.oldPrefix ?? OldPrefixDefault;
        string newPrefix = this.newPrefix ?? NewPrefixDefault;

        bool binary = (delta.Flags & GitDiffFlags.Binary) != 0 || (this.flags & GitDiffOptionFlags.ForceBinary) != 0;
        bool showBinary = (this.flags & GitDiffOptionFlags.ShowBinary) != 0;
        int idLength = this.idLength;
        bool printIndex = this.format != GitDiffFormat.PatchId;

        if (binary && showBinary)
        {
            idLength = delta.oldFile.IdAbbreviation != 0 ? delta.oldFile.IdAbbreviation : delta.newFile.IdAbbreviation;
        }

        if (IsDirectory(delta.newFile.Mode)
            || delta.Status is GitDeltaType.Unmodified or GitDeltaType.Ignored or GitDeltaType.Unreadable
            || (delta.Status == GitDeltaType.Untracked && (this.flags & GitDiffOptionFlags.ShowUntrackedContent) == 0))
        {
            // The previous header stays in the buffer, along with its "sent" flag, here
            return null;
        }

        this.sentFileHeader = false;

        if (!TryFormatFileHeader(this.buffer, delta, oldPrefix, newPrefix, idLength, printIndex, out string? error))
        {
            throw new GitException(error!);
        }

        // Send the header now if it has useful data, like the similarity; otherwise wait for the first hunk, so that
        // there's no header when all the hunks were ignored
        return ShouldForceHeader(delta) ? this.FlushFileHeader(delta) : null;
    }

    private IEnumerable<GitDiffPrintedLine> PrintPatchBinary(GitDiffDelta delta, GitDiffBinary binary)
    {
        string oldPrefix = this.oldPrefix ?? OldPrefixDefault;
        string newPrefix = this.newPrefix ?? NewPrefixDefault;

        if (this.FlushFileHeader(delta) is { } header)
        {
            yield return header;
        }

        // Only the header is wanted
        if (this.format == GitDiffFormat.PatchHeader)
        {
            yield break;
        }

        this.buffer.Clear();

        this.PrintPatchFileBinary(delta, oldPrefix, newPrefix, binary);

        yield return this.MakeLine(delta, null, GitDiffLineType.Binary);
    }

    private IEnumerable<GitDiffPrintedLine> PrintPatchHunk(GitDiffDelta delta, GitDiffHunk hunk)
    {
        if (IsDirectory(delta.newFile.Mode))
        {
            yield break;
        }

        if (this.FlushFileHeader(delta) is { } header)
        {
            yield return header;
        }

        // Only the header is wanted
        if (this.format == GitDiffFormat.PatchHeader)
        {
            yield break;
        }

        yield return new GitDiffPrintedLine(delta, hunk, new GitDiffLine(GitDiffLineType.HunkHDR, -1, -1, this.lineCount, 0, hunk.HeaderBytes));
    }

    private static void Put(ArrayBufferWriter<byte> output, byte value)
    {
        output.GetSpan(1)[0] = value;
        output.Advance(1);
    }

    private static void Puts(ArrayBufferWriter<byte> output, string text)
    {
        int written = Encoding.UTF8.GetBytes(text, output.GetSpan(Encoding.UTF8.GetMaxByteCount(text.Length)));
        output.Advance(written);
    }
}
