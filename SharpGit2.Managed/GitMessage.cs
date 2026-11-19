using System.Buffers;
using System.Numerics;

using CommunityToolkit.HighPerformance.Buffers;

namespace SharpGit2.Managed;

/// <summary>
/// A trailer of a commit message ("Key: value" in the message's last paragraph), from
/// <see cref="GitMessage.GetTrailers(string)"/>.
/// </summary>
/// <param name="Key">The trailer's key, e.g. "Signed-off-by".</param>
/// <param name="Value">The trailer's value; a continued value keeps its line breaks and the continuation lines'
/// leading space.</param>
public readonly record struct GitMessageTrailer(string Key, string Value);

/// <summary>
/// Commit message helpers: cleaning up a message, and parsing its trailers.
/// </summary>
public static class GitMessage
{
    private const char CommentLineChar = '#';
    private const char TrailerSeparator = ':';

    private static readonly string[] GitGeneratedPrefixes = ["Signed-off-by: ", "(cherry picked from commit "];

    #region Prettify

    /// <summary>
    /// Cleans up a message like <c>git stripspace</c>: removes trailing whitespace from each line, collapses runs of
    /// blank lines into one, removes leading and trailing blank lines, ends the message with a newline, and
    /// optionally removes the lines that start with <paramref name="commentChar"/>. An empty (or blank) message
    /// becomes empty.
    /// </summary>
    /// <param name="message">The message to clean up.</param>
    /// <param name="stripComments">Whether to remove the comment lines.</param>
    /// <param name="commentChar">The character that starts a comment line.</param>
    public static string Prettify(string message, bool stripComments, char commentChar = CommentLineChar)
    {
        ArgumentNullException.ThrowIfNull(message);

        using var output = new ArrayPoolBufferWriter<char>(message.Length + 1);

        Prettify<char>(message, output, stripComments, commentChar);

        return output.WrittenSpan.ToString();
    }

    /// <inheritdoc cref="Prettify(string, bool, char)"/>
    /// <param name="message">The message to clean up, in any ASCII compatible encoding.</param>
    /// <param name="output">Where the cleaned up message is written.</param>
    /// <param name="stripComments">Whether to remove the comment lines.</param>
    /// <param name="commentChar">The character that starts a comment line; it must be ASCII.</param>
    public static void Prettify(ReadOnlySpan<byte> message, IBufferWriter<byte> output, bool stripComments, char commentChar = CommentLineChar)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(commentChar, '\x7f');

        Prettify<byte>(message, output, stripComments, commentChar);
    }

    // Greatly inspired by git's "stripspace"
    private static void Prettify<T>(ReadOnlySpan<T> message, IBufferWriter<T> output, bool stripComments, char commentChar)
        where T : unmanaged, IBinaryInteger<T>
    {
        var newline = T.CreateTruncating('\n');
        var comment = T.CreateTruncating(commentChar);

        int consecutiveEmptyLines = 0;
        bool written = false;
        int lineLength;

        for (int i = 0; i < message.Length; i += lineLength)
        {
            int nextNewline = message[i..].IndexOf(newline);
            lineLength = nextNewline >= 0 ? nextNewline + 1 : message.Length - i;

            if (stripComments && message[i] == comment)
            {
                continue;
            }

            // The length of a line, without its trailing spaces
            var line = message.Slice(i, lineLength);
            int trimmedLength = line.Length;

            while (trimmedLength > 0 && IsSpace(line[trimmedLength - 1]))
            {
                trimmedLength--;
            }

            if (trimmedLength == 0)
            {
                consecutiveEmptyLines++;
                continue;
            }

            if (consecutiveEmptyLines > 0 && written)
            {
                output.Write([newline]);
            }

            consecutiveEmptyLines = 0;
            output.Write(line[..trimmedLength]);
            output.Write([newline]);
            written = true;
        }
    }

    #endregion

    #region Trailers

    /// <summary>
    /// Parses the trailers ("Key: value" lines) of a message: like git, the last paragraph is the trailer block if
    /// all of its lines are trailers, or if it has a git generated one ("Signed-off-by: ", "(cherry picked from
    /// commit ") and at least a quarter of its lines are trailers. The title can't be a trailer block, and comment
    /// lines, a trailing "Conflicts:" block and a patch after a "---" line are ignored.
    /// </summary>
    /// <param name="message">The message to parse.</param>
    /// <returns>The trailers, in their order in the message.</returns>
    public static IReadOnlyList<GitMessageTrailer> GetTrailers(string message)
    {
        ArgumentNullException.ThrowIfNull(message);

        var trailers = new List<GitMessageTrailer>();
        var block = ExtractTrailerBlock(message);

        var state = TrailerState.Start;
        int ptr = 0, keyStart = 0, keyEnd = 0, valueStart = 0, valueEnd = 0;

        // The state machine that finds the trailers, reading up to the end of the message
        while (true)
        {
            bool end = ptr >= block.Length;
            char c = end ? '\0' : block[ptr];

            switch (state)
            {
                case TrailerState.Start:
                    if (end)
                    {
                        return trailers;
                    }

                    keyStart = ptr;
                    state = TrailerState.Key;
                    continue;

                case TrailerState.Key:
                    if (end)
                    {
                        return trailers;
                    }

                    if (char.IsAsciiLetterOrDigit(c) || c == '-')
                    {
                        // legal key character
                        ptr++;
                        continue;
                    }

                    if (c is ' ' or '\t')
                    {
                        // optional whitespace before separator
                        keyEnd = ptr++;
                        state = TrailerState.KeyWhitespace;
                        continue;
                    }

                    if (c == TrailerSeparator)
                    {
                        keyEnd = ptr++;
                        state = TrailerState.SeparatorWhitespace;
                        continue;
                    }

                    // illegal character
                    state = TrailerState.Ignore;
                    continue;

                case TrailerState.KeyWhitespace:
                    if (end)
                    {
                        return trailers;
                    }

                    if (c is ' ' or '\t')
                    {
                        ptr++;
                        continue;
                    }

                    if (c == TrailerSeparator)
                    {
                        ptr++;
                        state = TrailerState.SeparatorWhitespace;
                        continue;
                    }

                    // illegal character
                    state = TrailerState.Ignore;
                    continue;

                case TrailerState.SeparatorWhitespace:
                    if (end)
                    {
                        return trailers;
                    }

                    if (c is ' ' or '\t')
                    {
                        ptr++;
                        continue;
                    }

                    valueStart = ptr++;
                    state = TrailerState.Value;
                    continue;

                case TrailerState.Value:
                    if (end)
                    {
                        valueEnd = ptr;
                        state = TrailerState.ValueEnd;
                        continue;
                    }

                    if (c == '\n')
                    {
                        ptr++;
                        state = TrailerState.ValueNewline;
                        continue;
                    }

                    ptr++;
                    continue;

                case TrailerState.ValueNewline:
                    if (c == ' ')
                    {
                        // continuation
                        ptr++;
                        state = TrailerState.Value;
                        continue;
                    }

                    // the value ends before the newline
                    valueEnd = ptr - 1;
                    state = TrailerState.ValueEnd;
                    continue;

                case TrailerState.ValueEnd:
                    trailers.Add(new GitMessageTrailer(block[keyStart..keyEnd].ToString(), block[valueStart..valueEnd].ToString()));
                    state = TrailerState.Start;
                    continue;

                case TrailerState.Ignore:
                    if (end)
                    {
                        return trailers;
                    }

                    ptr++;

                    if (c == '\n')
                    {
                        state = TrailerState.Start;
                    }

                    continue;
            }
        }
    }

    private enum TrailerState
    {
        Start,
        Key,
        KeyWhitespace,
        SeparatorWhitespace,
        Value,
        ValueNewline,
        ValueEnd,
        Ignore
    }

    // Extracts the trailer block of the message
    private static ReadOnlySpan<char> ExtractTrailerBlock(ReadOnlySpan<char> message)
    {
        int patchStart = FindPatchStart(message);
        int trailerEnd = patchStart - IgnoreNonTrailer(message, patchStart);
        int trailerStart = FindTrailerStart(message, trailerEnd);

        return message[trailerStart..trailerEnd];
    }

    // These scan the whole message, not just the first len characters

    private static bool IsSpace(char c) => c is ' ' or '\t' or '\n' or '\f' or '\r' or '\v';

    private static bool IsSpace<T>(T c) where T : unmanaged, IBinaryInteger<T> =>
        int.CreateTruncating(c) is ' ' or '\t' or '\n' or '\f' or '\r' or '\v';

    // Whether a line is blank
    private static bool IsBlankLine(ReadOnlySpan<char> s)
    {
        int i = 0;

        while (i < s.Length && s[i] != '\n' && IsSpace(s[i]))
        {
            i++;
        }

        return i >= s.Length || s[i] == '\n';
    }

    // The start of the next line, or the end of the message
    private static int NextLine(ReadOnlySpan<char> message, int position)
    {
        int newline = message[position..].IndexOf('\n');

        return newline >= 0 ? position + newline + 1 : message.Length;
    }

    // The start of the last line within the first len characters
    private static bool LastLine(out int start, ReadOnlySpan<char> buffer, int length)
    {
        start = 0;

        if (length == 0)
        {
            return false;
        }

        if (length == 1)
        {
            return true;
        }

        // Skip the last character: if it's a newline, it's part of the last line anyway
        for (int i = length - 2; i > 0; i--)
        {
            if (buffer[i] == '\n')
            {
                start = i + 1;
                return true;
            }
        }

        return true;
    }

    // The position of the separator in "<token><optional whitespace><separator>..." or "<separator>...", or -1 when
    // the line isn't like that
    private static int FindSeparator(ReadOnlySpan<char> line)
    {
        bool whitespaceFound = false;

        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];

            if (c == TrailerSeparator)
            {
                return i;
            }

            if (!whitespaceFound && (char.IsAsciiLetterOrDigit(c) || c == '-'))
            {
                continue;
            }

            if (i != 0 && c is ' ' or '\t')
            {
                whitespaceFound = true;
                continue;
            }

            break;
        }

        return -1;
    }

    // The number of characters at the end to ignore: trailing comments, blank lines and an old "Conflicts:" block
    private static int IgnoreNonTrailer(ReadOnlySpan<char> buffer, int length)
    {
        int boc = 0, bol = 0;
        bool inOldConflictsBlock = false;

        while (bol < length)
        {
            int newline = buffer[bol..length].IndexOf('\n');
            int nextLine = newline < 0 ? length : bol + newline + 1;

            if (buffer[bol] is CommentLineChar or '\n')
            {
                // Is this the first comment of a run of comments? If not, it just continues the run
                if (boc == 0)
                {
                    boc = bol;
                }
            }
            else if (buffer[bol..].StartsWith("Conflicts:\n"))
            {
                inOldConflictsBlock = true;

                if (boc == 0)
                {
                    boc = bol;
                }
            }
            else if (inOldConflictsBlock && buffer[bol] == '\t')
            {
                // a pathname in the conflicts block
            }
            else if (boc != 0)
            {
                // the previous was not trailing comment
                boc = 0;
                inOldConflictsBlock = false;
            }

            bol = nextLine;
        }

        return boc != 0 ? length - boc : 0;
    }

    // The start of a "---" line, or the end of the message
    private static int FindPatchStart(ReadOnlySpan<char> message)
    {
        int s = 0;

        for (; s < message.Length; s = NextLine(message, s))
        {
            if (message[s..].StartsWith("---") && s + 3 < message.Length && IsSpace(message[s + 3]))
            {
                return s;
            }
        }

        return s;
    }

    // The start of the trailer block, or len when there is none
    private static int FindTrailerStart(ReadOnlySpan<char> message, int length)
    {
        bool onlySpaces = true;
        bool recognizedPrefix = false;
        int trailerLines = 0, nonTrailerLines = 0;

        // Possible continuation lines: reset when a trailer is found (they continue it), added to the non-trailer
        // lines when a non-trailer is found
        int possibleContinuationLines = 0;

        // The first paragraph is the title, so it is never a trailer block
        int s = 0;

        for (; s < length; s = NextLine(message, s))
        {
            if (message[s] == CommentLineChar)
            {
                continue;
            }

            if (IsBlankLine(message[s..]))
            {
                break;
            }
        }

        int endOfTitle = s;

        // Scanning backwards, find a blank line that precedes a block of non-blank lines. The block counts as trailers when
        // every line is one, or when it has a git generated trailer and at least a quarter of its lines are trailers.
        int l = length;

        while (LastLine(out l, message, l) && l >= endOfTitle)
        {
            var bol = message[l..];

            if (bol.Length > 0 && bol[0] == CommentLineChar)
            {
                nonTrailerLines += possibleContinuationLines;
                possibleContinuationLines = 0;
                continue;
            }

            if (IsBlankLine(bol))
            {
                if (onlySpaces)
                {
                    continue;
                }

                nonTrailerLines += possibleContinuationLines;

                if ((recognizedPrefix && trailerLines * 3 >= nonTrailerLines) || (trailerLines > 0 && nonTrailerLines == 0))
                {
                    return NextLine(message, l);
                }

                return length;
            }

            onlySpaces = false;

            bool generated = false;

            foreach (string prefix in GitGeneratedPrefixes)
            {
                if (bol.StartsWith(prefix))
                {
                    generated = true;
                    break;
                }
            }

            if (generated)
            {
                trailerLines++;
                possibleContinuationLines = 0;
                recognizedPrefix = true;
                continue;
            }

            int separator = FindSeparator(bol);

            if (separator >= 1 && !IsSpace(bol[0]))
            {
                trailerLines++;
                possibleContinuationLines = 0;
            }
            else if (IsSpace(bol[0]))
            {
                possibleContinuationLines++;
            }
            else
            {
                nonTrailerLines++;
                nonTrailerLines += possibleContinuationLines;
                possibleContinuationLines = 0;
            }
        }

        return length;
    }

    #endregion
}
