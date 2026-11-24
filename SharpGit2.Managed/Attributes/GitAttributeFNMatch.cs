using System.Text;

namespace SharpGit2.Managed.Attributes;

internal struct GitAttributeFNMatch
{
    public string Pattern;
    public string? ContainingDir;
    public GitAttributeFNMatchFlags Flags;

    /// <summary>
    /// Parses the pattern at the start of <paramref name="input"/>.
    /// </summary>
    /// <param name="input">
    /// The text to parse. Moved past the pattern (not past the end of the line, callers skip the rest of the line);
    /// moved to the next line for a blank line or a comment.
    /// </param>
    /// <param name="flags">The incoming flags: whether spaces, negation and macros are allowed.</param>
    /// <param name="context">The path of the file the pattern comes from, which limits it to that directory.</param>
    /// <returns><see langword="false"/> if there is no pattern.</returns>
    /// <param name="match">The parsed pattern.</param>
    public static bool TryParse(
        ref ReadOnlySpan<char> input,
        GitAttributeFNMatchFlags flags,
        string? context,
        out GitAttributeFNMatch match)
    {
        match = default;

        // Shortcut for input that is entirely "*" or "."
        if (input.Length == 1 && input[0] is '*' or '.')
        {
            match.Flags = GitAttributeFNMatchFlags.MatchAll;
            match.Pattern = input[0] == '*' ? "*" : ".";
            input = input[1..];
            return true;
        }

        flags &= GitAttributeFNMatchFlags._IncomingMask;
        bool allowSpace = (flags & GitAttributeFNMatchFlags.AllowSpace) != 0;

        int position = 0;

        while (!allowSpace && position < input.Length && Utilities.IsSpace(input[position]))
        {
            position++;
        }

        if (position == input.Length || input[position] is '#' or '\n'
            || (input[position] == '\r' && position + 1 < input.Length && input[position + 1] == '\n'))
        {
            input = NextLine(input[position..]);
            return false;
        }

        if (input[position] == '[' && (flags & GitAttributeFNMatchFlags.AllowMacro) != 0
            && input[position..].StartsWith("[attr]", StringComparison.Ordinal))
        {
            flags |= GitAttributeFNMatchFlags.Macro;
            position += 6;
        }

        if (position < input.Length && input[position] == '!' && (flags & GitAttributeFNMatchFlags.AllowNegation) != 0)
        {
            flags |= GitAttributeFNMatchFlags.Negate;
            position++;
        }

        int patternStart = position, slashCount = 0, scan;
        bool escaped = false;

        // Scan until a non-escaped whitespace
        for (scan = position; scan < input.Length; scan++)
        {
            char c = input[scan];

            if (c == '\\' && !escaped)
            {
                escaped = true;
                continue;
            }
            else if (Utilities.IsSpace(c) && !escaped)
            {
                if (!allowSpace || c is not ' ' and not '\t' and not '\r')
                {
                    break;
                }
            }
            else if (c == '/')
            {
                flags |= GitAttributeFNMatchFlags.FullPath;
                slashCount++;

                if (slashCount == 1 && patternStart == scan)
                {
                    patternStart++;
                }
            }
            else if (Utilities.IsWildcard(c) && !escaped)
            {
                // Remember an unescaped wildcard in the pattern
                flags |= GitAttributeFNMatchFlags.HasWild;
            }

            escaped = false;
        }

        var pattern = input[patternStart..scan];
        input = input[scan..];

        if (pattern.IsEmpty)
        {
            return false;
        }

        // Remove one trailing CR, in case the file has CRLF line ends. With "Icon" followed by CR CR LF, the first CR
        // stays to be matched against.
        if (pattern[^1] == '\r')
        {
            pattern = pattern[..^1];

            if (pattern.IsEmpty)
            {
                return false;
            }
        }

        pattern = pattern[..^TrailingSpaceLength(pattern)];

        if (pattern.IsEmpty)
        {
            return false;
        }

        if (pattern[^1] == '/')
        {
            pattern = pattern[..^1];
            flags |= GitAttributeFNMatchFlags.Directory;

            if (--slashCount <= 0)
            {
                flags &= ~GitAttributeFNMatchFlags.FullPath;
            }
        }

        if (context != null)
        {
            int slash = context.LastIndexOf('/');

            if (slash >= 0)
            {
                // Include the slash for easier matching
                match.ContainingDir = context[..(slash + 1)];
            }
        }

        // Strip the backslashes used to escape whitespace
        match.Pattern = UnescapeSpaces(pattern);
        match.Flags = flags;

        return true;
    }

    /// <summary>
    /// The text after the next newline (empty if there is none).
    /// </summary>
    public static ReadOnlySpan<char> NextLine(ReadOnlySpan<char> text)
    {
        int newline = text.IndexOf('\n');

        return newline < 0 ? [] : text[(newline + 1)..];
    }

    // The spaces and tabs at the end, unless escaped by an odd number of backslashes
    private static int TrailingSpaceLength(ReadOnlySpan<char> pattern)
    {
        int n;

        for (n = pattern.Length; n > 0; n--)
        {
            if (pattern[n - 1] is not ' ' and not '\t')
            {
                break;
            }

            int i = n;

            while (i > 1 && pattern[i - 2] == '\\')
            {
                i--;
            }

            if ((n - i) % 2 != 0)
            {
                break;
            }
        }

        return pattern.Length - n;
    }

    // Drops the backslash before whitespace, and keeps it before anything else
    private static string UnescapeSpaces(ReadOnlySpan<char> pattern)
    {
        if (!pattern.Contains('\\'))
        {
            return pattern.ToString();
        }

        var result = new StringBuilder(pattern.Length);
        bool escaped = false;

        foreach (char c in pattern)
        {
            if (!escaped && c == '\\')
            {
                escaped = true;
                continue;
            }

            // Only keep the escape character for escaped non-spaces
            if (escaped && !Utilities.IsSpace(c))
            {
                result.Append('\\');
            }

            result.Append(c);
            escaped = false;
        }

        // A trailing lone backslash is dropped.
        return result.ToString();
    }

    public bool IsMatch(in GitAttributePath path)
    {
        var relpath = path.RelativePath;

        ReadOnlySpan<char> filename;
        WildMatch.Flags flags = 0;

        if (this.ContainingDir is not null)
        {
            if (!Utilities.StartsWithGit(relpath, this.ContainingDir, (this.Flags & GitAttributeFNMatchFlags.IgnoreCase) != 0))
            {
                return false;
            }

            relpath = relpath.Slice(this.ContainingDir.Length);
        }

        if ((this.Flags & GitAttributeFNMatchFlags.IgnoreCase) != 0)
        {
            flags |= WildMatch.Flags.CaseFold;
        }

        if ((this.Flags & GitAttributeFNMatchFlags.FullPath) != 0)
        {
            filename = relpath;
            flags |= WildMatch.Flags.PathName;
        }
        else
        {
            filename = path.Basename;
        }

        if ((this.Flags & GitAttributeFNMatchFlags.Directory) != 0 && !path.IsDirectory)
        {
            if ((this.Flags & GitAttributeFNMatchFlags.Ignore) == 0 || path.Basename == relpath)
            {
                return false;
            }

            if (relpath.Length == this.Pattern.Length
                && Utilities.StartsWithGit(relpath, this.Pattern, (this.Flags & GitAttributeFNMatchFlags.IgnoreCase) != 0))
            {
                return false;
            }

            return WildMatch.Match(this.Pattern, relpath, flags) == WildMatch.Result.Match;
        }
        else
        {
            return WildMatch.Match(this.Pattern, filename, flags) == WildMatch.Result.Match;
        }
    }
}