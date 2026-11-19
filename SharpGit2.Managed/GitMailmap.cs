using System.Text;

using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed;

/// <summary>
/// A mailmap: which real names and emails replace the ones recorded in commits (the <c>.mailmap</c> format of
/// <c>git check-mailmap</c>).
/// </summary>
/// <remarks>
/// A line "Real Name &lt;real@email&gt; Commit Name &lt;commit@email&gt;" maps that name and email; with only one
/// email it maps every name used with it. Where several entries apply, one that names the commit name wins over
/// one that doesn't. Entries added later replace earlier ones for the same commit name and email.
/// </remarks>
public sealed class GitMailmap
{
    private const string MailmapFile = ".mailmap";
    private const string BlobConfig = "mailmap.blob";
    private const string FileConfig = "mailmap.file";
    private const string BlobDefault = "HEAD:" + MailmapFile;

    /// <summary>One mapping.</summary>
    internal sealed record Entry(string? RealName, string? RealEmail, string? ReplaceName, string ReplaceEmail);

    // Sorted by the email to replace, then the name to replace (entries without one first)
    private readonly List<Entry> entries = [];

    /// <summary>The entries, in their sorted order.</summary>
    internal IReadOnlyList<Entry> Entries => this.entries;

    /// <summary>Creates an empty mailmap.</summary>
    public GitMailmap()
    {
    }

    private static int Compare(Entry a, Entry b)
    {
        int cmp = string.CompareOrdinal(a.ReplaceEmail, b.ReplaceEmail);

        if (cmp != 0)
        {
            return cmp;
        }

        // null names are less than non-null ones
        if (a.ReplaceName == null || b.ReplaceName == null)
        {
            return (a.ReplaceName != null ? 1 : 0) - (b.ReplaceName != null ? 1 : 0);
        }

        return string.CompareOrdinal(a.ReplaceName, b.ReplaceName);
    }

    /// <summary>
    /// Adds a mapping, replacing the one for the same <paramref name="replaceName"/> and
    /// <paramref name="replaceEmail"/>.
    /// </summary>
    /// <param name="realName">The name to use, or null to keep the recorded one.</param>
    /// <param name="realEmail">The email to use, or null to keep the recorded one.</param>
    /// <param name="replaceName">The recorded name this applies to, or null for any name.</param>
    /// <param name="replaceEmail">The recorded email this applies to.</param>
    /// <exception cref="ArgumentException"><paramref name="replaceEmail"/> is empty.</exception>
    public void AddEntry(string? realName, string? realEmail, string? replaceName, string replaceEmail)
    {
        ArgumentException.ThrowIfNullOrEmpty(replaceEmail);

        // Empty strings are no value
        var entry = new Entry(NullIfEmpty(realName), NullIfEmpty(realEmail), NullIfEmpty(replaceName), replaceEmail);

        // A duplicate entry replaces the old one
        int index = this.entries.BinarySearch(entry, Comparer<Entry>.Create(Compare));

        if (index >= 0)
        {
            this.entries[index] = entry;
        }
        else
        {
            this.entries.Insert(~index, entry);
        }

        static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;
    }

    /// <summary>Parses a mailmap file.</summary>
    /// <remarks>Lines that aren't valid entries are skipped, as are comments ("#" to the end of the line).</remarks>
    /// <exception cref="ArgumentException">The content has a NUL character.</exception>
    public static GitMailmap FromBuffer(string content)
    {
        ArgumentNullException.ThrowIfNull(content);

        var mailmap = new GitMailmap();
        mailmap.AddBuffer(content);
        return mailmap;
    }

    /// <inheritdoc cref="FromBuffer(string)"/>
    /// <param name="content">The content of the file, in UTF-8.</param>
    public static GitMailmap FromBuffer(ReadOnlySpan<byte> content) => FromBuffer(Encoding.UTF8.GetString(content));

    // Adds the entries of a mailmap's contents
    private void AddBuffer(ReadOnlySpan<char> content)
    {
        // Buffers may not contain '\0's
        if (content.Contains('\0'))
        {
            throw new ArgumentException("the mailmap contains a NUL character", nameof(content));
        }

        foreach (var range in content.Split('\n'))
        {
            if (TryParseEntry(content[range], out var realName, out var realEmail, out var replaceName, out string? replaceEmail))
            {
                this.AddEntry(realName, realEmail, replaceName, replaceEmail);
            }
        }
    }

    // Parses one line: "[name] <email> [[name] <email>]" with an optional comment
    private static bool TryParseEntry(
        ReadOnlySpan<char> line,
        out string? realName,
        out string? realEmail,
        out string? replaceName,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? replaceEmail)
    {
        realName = realEmail = replaceName = replaceEmail = null;
        int pos = 0;

        SkipWhitespace(line, ref pos);

        if (IsEndOfLine(line, pos))
        {
            // blank line
            return false;
        }

        // The real name
        if (!AdvanceUntil(line, ref pos, '<', out var name))
        {
            return false;
        }

        // The last email of the line is the one to replace; an earlier one is the real email
        if (!AdvanceUntil(line, ref pos, '>', out var email))
        {
            return false;
        }

        // Unless the line ends here, a second name and email follow
        if (!IsEndOfLine(line, pos))
        {
            realEmail = ValueOrNull(email);

            SkipWhitespace(line, ref pos);

            if (!AdvanceUntil(line, ref pos, '<', out var secondName))
            {
                return false;
            }

            replaceName = ValueOrNull(secondName.TrimEnd(IsSpaceChars));

            if (!AdvanceUntil(line, ref pos, '>', out email))
            {
                return false;
            }
        }

        if (!IsEndOfLine(line, pos))
        {
            return false;
        }

        // A line with an empty email to replace ("Name <>") is skipped like any other line that isn't an entry
        if (email.IsEmpty)
        {
            return false;
        }

        realName = ValueOrNull(name.TrimEnd(IsSpaceChars));
        replaceEmail = email.ToString();
        return true;

        static string? ValueOrNull(ReadOnlySpan<char> value) => value.IsEmpty ? null : value.ToString();
    }

    private const string IsSpaceChars = " \t\n\v\f\r";

    private static void SkipWhitespace(ReadOnlySpan<char> line, ref int pos)
    {
        while (pos < line.Length && IsSpaceChars.Contains(line[pos]))
        {
            pos++;
        }
    }

    // Whether the rest of the line is whitespace or a comment
    private static bool IsEndOfLine(ReadOnlySpan<char> line, int pos)
    {
        SkipWhitespace(line, ref pos);
        return pos >= line.Length || line[pos] == '#';
    }

    // Advances past the text up to the needle. Returns false at the end of the line or a comment.
    private static bool AdvanceUntil(ReadOnlySpan<char> line, ref int pos, char needle, out ReadOnlySpan<char> text)
    {
        int start = pos;

        while (pos < line.Length && line[pos] != '#' && line[pos] != needle)
        {
            pos++;
        }

        if (pos >= line.Length || line[pos] == '#')
        {
            text = default;
            return false;
        }

        text = line[start..pos];
        pos++;
        return true;
    }

    /// <summary>
    /// Loads the repository's mailmap (through <see cref="GitRepository.GetMailmap"/>).
    /// </summary>
    internal static GitMailmap FromRepository(GitRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);

        var mailmap = new GitMailmap();

        // In a bare repository, the mailmap defaults to the blob HEAD:.mailmap
        string? rev = repository.IsBare ? BlobDefault : null;
        string? path = null;

        // Try to load the 'mailmap.file' and 'mailmap.blob' settings
        using (var config = repository.GetConfigSnapshot())
        {
            if (config != null)
            {
                rev = config.GetString(BlobConfig) ?? rev;
                path = config.GetPath(FileConfig);
            }
        }

        // Load in order, later entries replacing earlier ones:
        //  1. the '.mailmap' file in the working directory's root,
        //  2. the blob of 'mailmap.blob' (default HEAD:.mailmap in a bare repository),
        //  3. the file of 'mailmap.file'.
        // Errors are ignored, as these may not exist or may be invalid.
        if (!repository.IsBare)
        {
            mailmap.TryAddFile(MailmapFile, repository);
        }

        if (rev != null)
        {
            mailmap.TryAddBlob(repository, rev);
        }

        if (path != null)
        {
            mailmap.TryAddFile(path, repository);
        }

        return mailmap;
    }

    private static bool IsIgnoredLoadError(Exception e) =>
        e is GitException or IOException or UnauthorizedAccessException or ArgumentException;

    // Adds the entries of the mailmap blob at a revision
    private void TryAddBlob(GitRepository repository, string rev)
    {
        try
        {
            var blob = (GitBlob)(repository.RevParseSingle(rev) ?? throw new GitObjectNotFoundException($"'{rev}' not found")).Peel(GitObjectType.Blob);

            using var stream = blob.GetContentStream();
            using var reader = new StreamReader(stream, Encoding.UTF8);
            this.AddBuffer(reader.ReadToEnd());
        }
        catch (Exception e) when (IsIgnoredLoadError(e))
        {
        }
    }

    // Adds the entries of a mailmap file on disk
    private void TryAddFile(string path, GitRepository repository)
    {
        try
        {
            string fullPath = PathUtilities.JoinUnrooted(path, repository.WorkingDirectory, out _);
            GitPath.ValidatePathLength(repository, fullPath);

            this.AddBuffer(File.ReadAllText(fullPath, Encoding.UTF8));
        }
        catch (Exception e) when (IsIgnoredLoadError(e))
        {
        }
    }

    /// <summary>
    /// The entry for a recorded name and email: one for the name, else one for any name with the email.
    /// </summary>
    internal Entry? Lookup(string? name, string email)
    {
        ArgumentNullException.ThrowIfNull(email);

        // Find the place to start looking: the "fallback" entry without a name, if there's one
        var needle = new Entry(null, null, null, email);
        int index = this.entries.BinarySearch(needle, Comparer<Entry>.Create(Compare));
        int fallback = -1;

        if (index >= 0)
        {
            fallback = index++;
        }
        else
        {
            index = ~index;
        }

        // A linear search for an exact match
        for (; index < this.entries.Count; ++index)
        {
            var entry = this.entries[index];

            if (!string.Equals(entry.ReplaceEmail, email, StringComparison.Ordinal))
            {
                // The email differs, so the search is over
                break;
            }

            if (name == null || string.Equals(entry.ReplaceName, name, StringComparison.Ordinal))
            {
                return entry;
            }
        }

        return fallback < 0 ? null : this.entries[fallback];
    }

    /// <summary>The real name and email for a recorded name and email.</summary>
    /// <returns>The mapped name and email; the given ones where the mailmap has nothing.</returns>
    public (string Name, string Email) Resolve(string name, string email)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(email);

        var entry = this.Lookup(name, email);

        return (entry?.RealName ?? name, entry?.RealEmail ?? email);
    }

    /// <summary>
    /// The signature with its name and email resolved, and the same time.
    /// </summary>
    public GitSignature ResolveSignature(GitSignature signature)
    {
        var (name, email) = this.Resolve(signature.Name, signature.Email);

        return ReferenceEquals(name, signature.Name) && ReferenceEquals(email, signature.Email)
            ? signature
            : GitSignature.WithIdentity(signature, name, email);
    }
}
