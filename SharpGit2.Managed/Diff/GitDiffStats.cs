using System.Globalization;
using System.Text;

using JetBrains.Annotations;

using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Diff;

/// <summary>
/// The formats of <see cref="GitDiffStats.ToText"/>.
/// </summary>
[Flags, PublicAPI]
public enum GitDiffStatsFormats
{
    /// <summary>No stats.</summary>
    None = 0,

    /// <summary>Like <c>git diff --stat</c>.</summary>
    Full = 1 << 0,

    /// <summary>Like <c>git diff --shortstat</c>.</summary>
    Short = 1 << 1,

    /// <summary>Like <c>git diff --numstat</c>.</summary>
    Number = 1 << 2,

    /// <summary>The extended header summary (the created, deleted and mode changed files), like <c>git diff --summary</c>.</summary>
    IncludeSummary = 1 << 3
}

/// <summary>
/// The number of changed files and lines of a diff.
/// </summary>
[PublicAPI]
public sealed class GitDiffStats
{
    private const string RenameFileSeparator = " => ";
    private const int StatsFullMinScale = 7;

    private readonly GitDiff diff;
    private readonly (int Insertions, int Deletions)[] fileStats;

    private readonly int maxName;
    private readonly int maxFileStat;
    private readonly int maxDigits;

    internal GitDiffStats(GitDiff diff)
    {
        this.diff = diff;

        int deltas = diff.Count;
        this.fileStats = new (int, int)[deltas];

        for (int i = 0; i < deltas; i++)
        {
            // A delta the options leave out gives an empty patch here
            var patch = diff.GetPatch(i);
            var delta = patch?.Delta ?? diff[i];

            // The length of the name as printed, with the rename and its common directory. A parsed patch can lack one
            // of the paths; the other one is used, like git.
            int nameLength = Utf8Length(delta.NewFile.Path ?? delta.OldFile.Path);

            if (delta.OldFile.Path != null && delta.NewFile.Path != null
                && !string.Equals(delta.OldFile.Path, delta.NewFile.Path, StringComparison.Ordinal))
            {
                int commonDirectory = CommonDirectoryLength(delta.OldFile.Path, delta.NewFile.Path, out _);

                nameLength += commonDirectory != 0
                    ? Utf8Length(delta.OldFile.Path) + 2 + RenameFileSeparator.Length - commonDirectory
                    : Utf8Length(delta.OldFile.Path) + RenameFileSeparator.Length;
            }

            var lineStats = patch?.LineStats ?? default;

            this.fileStats[i] = (lineStats.Additions, lineStats.Deletions);

            this.Insertions += lineStats.Additions;
            this.Deletions += lineStats.Deletions;

            this.maxName = Math.Max(this.maxName, nameLength);
            this.maxFileStat = Math.Max(this.maxFileStat, lineStats.Additions + lineStats.Deletions);
        }

        this.FilesChanged = deltas;
        this.maxDigits = DigitsForValue(this.maxFileStat + 1);
    }

    /// <summary>The number of changed files.</summary>
    public int FilesChanged { get; }

    /// <summary>The number of added lines.</summary>
    public int Insertions { get; }

    /// <summary>The number of deleted lines.</summary>
    public int Deletions { get; }

    // The paths are measured by their UTF-8 length
    private static int Utf8Length(string text) => Encoding.UTF8.GetByteCount(text);

    private static int DigitsForValue(long value)
    {
        int count = 1;

        for (long placeValue = 10; value >= placeValue; placeValue *= 10)
        {
            count++;
        }

        return count;
    }

    // The length of the common directory, in UTF-8 bytes (and in characters)
    private static int CommonDirectoryLength(string one, string two, out int characters)
    {
        characters = GitPath.CommonDirectoryLength(one, two);
        return Encoding.UTF8.GetByteCount(one.AsSpan(0, characters));
    }

    /// <summary>
    /// The stats printed in <paramref name="formats"/>.
    /// </summary>
    /// <param name="formats">What to print.</param>
    /// <param name="width">
    /// The width of the output for <see cref="GitDiffStatsFormats.Full"/>, to scale the graph of changes; 0 to not scale
    /// it.
    /// </param>
    /// <remarks>The names are padded by their length in UTF-8 bytes.</remarks>
    public string ToText(GitDiffStatsFormats formats, int width = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(width);

        var output = new StringBuilder();

        if ((formats & GitDiffStatsFormats.Number) != 0)
        {
            for (int i = 0; i < this.FilesChanged; i++)
            {
                this.FileStatsNumberToText(output, this.diff[i], this.fileStats[i]);
            }
        }

        if ((formats & GitDiffStatsFormats.Full) != 0)
        {
            if (width > 0)
            {
                if (width > this.maxName + this.maxDigits + 5)
                {
                    width -= this.maxName + this.maxDigits + 5;
                }

                if (width < StatsFullMinScale)
                {
                    width = StatsFullMinScale;
                }
            }

            if (width > this.maxFileStat)
            {
                width = 0;
            }

            for (int i = 0; i < this.FilesChanged; i++)
            {
                this.FileStatsFullToText(output, this.diff[i], this.fileStats[i], width);
            }
        }

        if ((formats & (GitDiffStatsFormats.Full | GitDiffStatsFormats.Short)) != 0)
        {
            output.Append(CultureInfo.InvariantCulture, $" {this.FilesChanged} file{(this.FilesChanged != 1 ? "s" : "")} changed");

            if (this.Insertions != 0 || this.Deletions == 0)
            {
                output.Append(CultureInfo.InvariantCulture, $", {this.Insertions} insertion{(this.Insertions != 1 ? "s" : "")}(+)");
            }

            if (this.Deletions != 0 || this.Insertions == 0)
            {
                output.Append(CultureInfo.InvariantCulture, $", {this.Deletions} deletion{(this.Deletions != 1 ? "s" : "")}(-)");
            }

            output.Append('\n');
        }

        if ((formats & GitDiffStatsFormats.IncludeSummary) != 0)
        {
            for (int i = 0; i < this.FilesChanged; i++)
            {
                FileStatsSummaryToText(output, this.diff[i]);
            }
        }

        return output.ToString();
    }

    /// <summary>Returns the short summary of the statistics ("N files changed, N insertions(+), N deletions(-)").</summary>
    public override string ToString() => this.ToText(GitDiffStatsFormats.Short).TrimEnd('\n');

    private void FileStatsFullToText(StringBuilder output, GitDiffDelta delta, (int Insertions, int Deletions) fileStat, int width)
    {
        string? oldPath = delta.OldFile.Path;
        string? newPath = delta.NewFile.Path;

        int padding;

        if (oldPath != null && newPath != null && !string.Equals(oldPath, newPath, StringComparison.Ordinal))
        {
            int commonDirectory = CommonDirectoryLength(oldPath, newPath, out int common);

            if (commonDirectory != 0)
            {
                output.Append(' ').Append(oldPath, 0, common).Append('{')
                    .Append(oldPath, common, oldPath.Length - common)
                    .Append(RenameFileSeparator)
                    .Append(newPath, common, newPath.Length - common)
                    .Append('}');

                padding = this.maxName + commonDirectory - Utf8Length(oldPath) - Utf8Length(newPath) - 2 - RenameFileSeparator.Length;
            }
            else
            {
                output.Append(' ').Append(oldPath).Append(RenameFileSeparator).Append(newPath);

                padding = this.maxName - Utf8Length(oldPath) - Utf8Length(newPath) - RenameFileSeparator.Length;
            }
        }
        else
        {
            string path = newPath ?? oldPath!;

            output.Append(' ').Append(path);

            padding = this.maxName - Utf8Length(path);
        }

        output.Append(' ', Math.Max(padding, 0)).Append(" | ");

        if ((delta.Flags & GitDiffFlags.Binary) != 0)
        {
            output.Append(CultureInfo.InvariantCulture, $"Bin {delta.OldFile.Size} -> {delta.NewFile.Size} bytes");
        }
        else
        {
            int total = fileStat.Insertions + fileStat.Deletions;

            output.Append(total.ToString(CultureInfo.InvariantCulture).PadLeft(this.maxDigits));

            if (total != 0)
            {
                output.Append(' ');

                if (width == 0)
                {
                    output.Append('+', fileStat.Insertions).Append('-', fileStat.Deletions);
                }
                else
                {
                    long full = ((long)total * width + this.maxFileStat / 2) / this.maxFileStat;
                    long plus = full * fileStat.Insertions / total;
                    long minus = full - plus;

                    output.Append('+', (int)Math.Max(plus, 1)).Append('-', (int)Math.Max(minus, 1));
                }
            }
        }

        output.Append('\n');
    }

    private void FileStatsNumberToText(StringBuilder output, GitDiffDelta delta, (int Insertions, int Deletions) fileStat)
    {
        if ((delta.Flags & GitDiffFlags.Binary) != 0)
        {
            output.Append("-       -       ");
        }
        else
        {
            output.Append(fileStat.Insertions.ToString(CultureInfo.InvariantCulture).PadRight(8));
            output.Append(fileStat.Deletions.ToString(CultureInfo.InvariantCulture).PadRight(8));
        }

        // A missing new path (of a parsed patch) is the old one, like git
        output.Append(delta.NewFile.Path ?? delta.OldFile.Path).Append('\n');
    }

    private static void FileStatsSummaryToText(StringBuilder output, GitDiffDelta delta)
    {
        var oldMode = delta.OldFile.Mode;
        var newMode = delta.NewFile.Mode;

        if (oldMode == newMode)
        {
            return;
        }

        if (oldMode == 0)
        {
            output.Append($" create mode {Octal(newMode)} {delta.NewFile.Path}\n");
        }
        else if (newMode == 0)
        {
            output.Append($" delete mode {Octal(oldMode)} {delta.OldFile.Path}\n");
        }
        else
        {
            output.Append($" mode change {Octal(oldMode)} => {Octal(newMode)} {delta.NewFile.Path}\n");
        }

        static string Octal(GitFileMode mode) => Convert.ToString((int)mode, 8).PadLeft(6, '0');
    }
}

public sealed partial class GitDiff
{
    /// <summary>
    /// The stats of the diff. This makes the patch of every delta.
    /// </summary>
    public GitDiffStats GetStats() => new(this);
}
