using System.Buffers;
using System.Globalization;
using System.Text;

using JetBrains.Annotations;

namespace SharpGit2.Managed.Diff;

/// <summary>
/// Flags for <see cref="GitEmailCreateOptions"/>.
/// </summary>
[Flags, PublicAPI]
public enum GitEmailCreateFlags
{
    /// <summary>A normal patch.</summary>
    Default = 0,

    /// <summary>No patch numbers in the subject prefix.</summary>
    OmitNumbers = 1 << 0,

    /// <summary>Patch numbers in the subject prefix even for a single patch (1/1).</summary>
    AlwaysNumber = 1 << 1,

    /// <summary>No rename (or similarity) detection.</summary>
    NoRenames = 1 << 2
}

/// <summary>
/// Options for the emails of <see cref="GitEmail"/>.
/// </summary>
[PublicAPI]
public sealed class GitEmailCreateOptions
{
    /// <summary>Options for the emails.</summary>
    public GitEmailCreateFlags Flags { get; set; }

    /// <summary>
    /// The options of the diff of a commit. By default, binary files are included (like <c>git format-patch</c>).
    /// </summary>
    public GitDiffOptions DiffOptions { get; set; } = new() { Flags = GitDiffOptionFlags.ShowBinary };

    /// <summary>
    /// The options of the rename detection in the diff of a commit (by default, as the configuration says). Unused
    /// with <see cref="GitEmailCreateFlags.NoRenames"/>.
    /// </summary>
    public GitDiffFindOptions FindOptions { get; set; } = new();

    /// <summary>
    /// The subject prefix, <c>PATCH</c> when <see langword="null"/>. When empty, only the patch numbers are shown, and
    /// the prefix is left out when there are no numbers either.
    /// </summary>
    public string? SubjectPrefix { get; set; }

    /// <summary>The number of the first patch; 0 for 1.</summary>
    public int StartNumber { get; set; }

    /// <summary>The "re-roll" number (the <c>v2</c> of <c>[PATCH v2]</c>); 0 for none.</summary>
    public int RerollNumber { get; set; }
}

/// <summary>
/// Patches as emails in mbox format, like <c>git format-patch</c>.
/// </summary>
/// <remarks>
/// The signature at the end names SharpGit2 and its version.
/// </remarks>
[PublicAPI]
public static class GitEmail
{
    // The "magic" timestamp git uses to mark an email from git format-patch
    private const string EmailTimestamp = "Mon Sep 17 00:00:00 2001";

    /// <summary>The name and version after the <c>--</c> at the end of an email.</summary>
    internal static readonly string Signature = "SharpGit2 " + (typeof(GitEmail).Assembly.GetName().Version?.ToString(3) ?? "0.0.0");

    /// <summary>
    /// The email of a commit: its diff against its parent, as patch 1 of 1.
    /// </summary>
    /// <exception cref="ArgumentException">The commit is a merge.</exception>
    public static byte[] CreateFromCommit(GitCommit commit, GitEmailCreateOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(commit);

        options ??= new GitEmailCreateOptions();

        var diff = GitDiff.FromCommit(commit.Repository, commit, options.DiffOptions);

        if ((options.Flags & GitEmailCreateFlags.NoRenames) == 0)
        {
            diff.FindSimilar(options.FindOptions);
        }

        return CreateFromDiff(diff, 1, 1, in commit.ObjectID, commit.Summary, commit.Body, commit.Author, options);
    }

    /// <summary>
    /// The email of a diff.
    /// </summary>
    /// <param name="diff">The changes.</param>
    /// <param name="patchIndex">The number of the patch in the series (from 1), or 0.</param>
    /// <param name="patchCount">The number of patches in the series.</param>
    /// <param name="commitId">The commit of the changes.</param>
    /// <param name="summary">The subject (only its first line is used).</param>
    /// <param name="body">The body of the message, if any.</param>
    /// <param name="author">The author of the changes.</param>
    /// <param name="options">The options (only the subject ones are used).</param>
    public static byte[] CreateFromDiff(
        GitDiff diff,
        int patchIndex,
        int patchCount,
        in GitObjectID commitId,
        string? summary,
        string? body,
        GitSignature author,
        GitEmailCreateOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(diff);

        if (patchIndex < 0 || patchIndex > patchCount)
        {
            throw new ArgumentOutOfRangeException(nameof(patchIndex), patchIndex, "the patch index must be at most the patch count");
        }

        options ??= new GitEmailCreateOptions();

        var output = new ArrayBufferWriter<byte>();

        var text = new StringBuilder();

        text.Append(CultureInfo.InvariantCulture, $"From {commitId} {EmailTimestamp}\n");
        text.Append(CultureInfo.InvariantCulture, $"From: {author.Name} <{author.Email}>\n");
        text.Append("Date: ").Append(FormatRfc2822(author.When)).Append('\n');
        AppendSubject(text, patchIndex, patchCount, summary, options);
        text.Append('\n');

        if (body != null)
        {
            text.Append(body);

            if (body.Length != 0 && body[^1] != '\n')
            {
                text.Append('\n');
            }
        }

        text.Append("---\n");

        text.Append(diff.GetStats().ToText(GitDiffStatsFormats.Full | GitDiffStatsFormats.IncludeSummary)).Append('\n');

        Write(output, text.ToString());

        // Deltas without a patch (left out by the diff's options) are skipped
        for (int i = 0; i < diff.Count; i++)
        {
            if (diff.GetPatch(i) is { } patch)
            {
                output.Write(patch.ToBytes());
            }
        }

        Write(output, $"--\n{Signature}\n\n");

        return output.WrittenSpan.ToArray();
    }

    private static void Write(ArrayBufferWriter<byte> output, string text)
    {
        int written = Encoding.UTF8.GetBytes(text, output.GetSpan(Encoding.UTF8.GetMaxByteCount(text.Length)));
        output.Advance(written);
    }

    private static bool IncludePrefix(int patchCount, GitEmailCreateOptions options)
        => options.SubjectPrefix is null or { Length: > 0 }
            || (options.Flags & GitEmailCreateFlags.AlwaysNumber) != 0
            || options.RerollNumber != 0
            || (patchCount > 1 && (options.Flags & GitEmailCreateFlags.OmitNumbers) == 0);

    private static void AppendPrefix(StringBuilder output, int patchIndex, int patchCount, GitEmailCreateOptions options)
    {
        string subjectPrefix = options.SubjectPrefix ?? "PATCH";

        output.Append('[').Append(subjectPrefix);

        if (options.RerollNumber != 0)
        {
            if (subjectPrefix.Length != 0)
            {
                output.Append(' ');
            }

            output.Append(CultureInfo.InvariantCulture, $"v{options.RerollNumber}");
        }

        if ((options.Flags & GitEmailCreateFlags.AlwaysNumber) != 0
            || (patchCount > 1 && (options.Flags & GitEmailCreateFlags.OmitNumbers) == 0))
        {
            int startNumber = options.StartNumber != 0 ? options.StartNumber : 1;

            if (subjectPrefix.Length != 0 || options.RerollNumber != 0)
            {
                output.Append(' ');
            }

            output.Append(CultureInfo.InvariantCulture, $"{patchIndex + (startNumber - 1)}/{patchCount + (startNumber - 1)}");
        }

        output.Append(']');
    }

    private static void AppendSubject(StringBuilder output, int patchIndex, int patchCount, string? summary, GitEmailCreateOptions options)
    {
        bool prefix = IncludePrefix(patchCount, options);

        // The first line of the summary
        var line = summary.AsSpan();
        int newline = line.IndexOf('\n');

        if (newline >= 0)
        {
            line = line[..newline];
        }

        output.Append("Subject: ");

        if (prefix)
        {
            AppendPrefix(output, patchIndex, patchCount, options);
        }

        if (prefix && !line.IsEmpty)
        {
            output.Append(' ');
        }

        output.Append(line).Append('\n');
    }

    /// <summary>
    /// Formats a time as RFC 2822, like <c>Wed, 9 Apr 2014 20:57:01 +0200</c>, in the time's own offset.
    /// </summary>
    /// <remarks>
    /// A negative offset that isn't whole hours is printed as <c>-0530</c>, like git.
    /// </remarks>
    internal static string FormatRfc2822(DateTimeOffset when)
    {
        var local = when.DateTime;
        int offset = (int)when.Offset.TotalMinutes;

        char sign = offset < 0 ? '-' : '+';
        offset = Math.Abs(offset);

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{local:ddd}, {local.Day} {local:MMM} {local.Year:D4} {local:HH:mm:ss} {sign}{offset / 60:D2}{offset % 60:D2}");
    }
}
