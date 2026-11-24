using System.Buffers;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text;

using CommunityToolkit.HighPerformance.Buffers;

using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Config.Backend;

internal sealed class GitConfigParser : GitParser
{
    internal const string ConfigEscapes = "ntb\"\\";
    internal const string ConfigEscaped = "\n\t\b\"\\";

    public interface ICallbacks
    {
        void OnSection(GitConfigParser parser, string currentSection, ReadOnlySpan<char> line);

        void OnVariable(
            GitConfigParser parser,
            string? currentSection,
            string variableName,
            string? variableValue,
            ReadOnlySpan<char> line);

        void OnComment(GitConfigParser parser, ReadOnlySpan<char> line);

        void OnEndOfFile(GitConfigParser parser, string? currentSection);
    }

    public string Path { get; private set; }

    public GitConfigParser(TextReader reader, string path) : base(reader)
    {
        this.Path = path;
    }

    public void Parse(ICallbacks callbacks)
    {
        string? currentSection = null;

        while (this.AdvanceToNextLine())
        {
        restart:
            var currentLine = this.GetRemainingLine();

            if (!this.TryPeek(true, out char c)
                && !this.TryPeek(false, out c))
            {
                continue;
            }

            switch (c)
            {
                case '[': // section header, new section begins
                    int consumed = this.ParseSectionHeader(out currentSection);

                    Debug.Assert(consumed > 2); // The [ and ] along with at least one name character

                    this.AdvanceCount(consumed);

                    callbacks.OnSection(this, currentSection, currentLine);

                    if (this.TryPeek(true, out c))
                    {
                        goto restart;
                    }

                    break;

                case '\n':
                case '\r':
                case ' ':
                case '\t':
                case ';':
                case '#':
                    callbacks.OnComment(this, currentLine);
                    break;
                default: // assume variable declaration
                {
                    (string name, string? value, string? rawText) = this.ParseVariable(currentLine);

                    // A multiline value invalidates `currentLine` (the buffer is reused for the following lines), so
                    // the parser hands back a copy of every line the variable spans instead.
                    callbacks.OnVariable(this, currentSection, name, value, rawText ?? currentLine);

                    break;
                }
            }
        }

        callbacks.OnEndOfFile(this, currentSection);
    }

    private static bool IsKeyCharacter(char c)
    {
        return char.IsAsciiLetterOrDigit(c) | (c == '-');
    }

    private static int StripComments(ref ReadOnlySpan<char> line, int in_quotes)
    {
        int quote_count = in_quotes, backslash_count = 0;

        var ptr = line;
        var i = 0;

        while (i < ptr.Length)
        {
            if (ptr[i] == '\"')
            {
                if (i == 0 || ((uint)i - 1 < (uint)ptr.Length && ptr[i - 1] != '\\'))
                {
                    quote_count += 1;
                }
            }

            if (ptr[i] is ';' or '#' && quote_count % 2 == 0 && backslash_count % 2 == 0)
            {
                ptr = ptr[..i];
                break;
            }

            backslash_count = ptr[i] == '\\' ? backslash_count + 1 : 0;

            i += 1;
        }

        line = ptr.TrimEnd();
        return quote_count;
    }

    private int ParseSubsectionHeader(ReadOnlySpan<char> line, int pos, StringBuilder name)
    {
        while ((uint)pos < (uint)line.Length && char.IsWhiteSpace(line[pos]))
        {
            pos += 1;
        }

        if ((uint)pos >= (uint)line.Length || line[pos] != '\"')
        {
            this.ThrowError(0, "Missing quotation marks in section header");
        }

        int firstQuote = pos;
        int lastQuote = line.LastIndexOf('\"');

        if (firstQuote == lastQuote)
        {
            this.ThrowError(0, "Missing closing quotation mark in section header");
        }

        int quoteLen = lastQuote - (firstQuote + 1);

        var buffer = name.Append('.');

        pos += 1;

        do
        {
            char c = line[pos];

            if (c == '\"')
            {
                break;
            }
            else if (c == '\\')
            {
                pos += 1;
                if ((uint)pos >= (uint)line.Length)
                {
                    this.ThrowError(pos, "Unexpected end-of-file in section header");
                }

                c = line[pos];
            }

            buffer.Append(c);
            pos += 1;
        }
        while ((uint)pos < (uint)line.Length);

        if (!line[pos..].StartsWith("\"]"))
        {
            this.ThrowError(pos, "Unexpected text after closing quotes");
        }

        return pos + 2;
    }

    private int ParseSectionHeader(out string sectionName)
    {
        this.AdvanceWhitespace();

        var line = this.GetRemainingLine();

        int nameEnd = line.LastIndexOf(']');
        if (nameEnd < 0)
        {
            this.ThrowError(0, "Missing ']' in section header");
        }

        Debug.Assert(line.StartsWith('['));

        var name = line[..(nameEnd + 1)];
        var builder = new StringBuilder(name.Length);
        int i = 1;

        do
        {
            char c = name[i];
            if (char.IsWhiteSpace(c))
            {
                int result = this.ParseSubsectionHeader(name, i, builder);
                sectionName = builder.ToString();
                return result;
            }

            if (!IsKeyCharacter(c) && c != '.')
            {
                this.ThrowError(this.LinePosition + i, "Unexpected character in header");
            }

            // Section names are case-insensitive, so they're stored lowercased (this includes the subsection of the
            // deprecated [section.subsection] syntax). Quoted subsections keep their case.
            builder.Append(char.ToLowerInvariant(c));
            i += 1;
        }
        while ((uint)i < (uint)name.Length && name[i] != ']');

        sectionName = builder.ToString();

        return i + 1;
    }

    private void UnescapeLine(
        ReadOnlySpan<char> source,
        ref int quote_count,
        IBufferWriter<char> bufferWriter,
        out bool is_multi)
    {
        is_multi = false;

        var buffer = bufferWriter.GetSpan(source.Length);

        Debug.Assert(buffer.Length >= source.Length);

        int outputIdx = 0;

        for (int sourceIdx = 0; sourceIdx < source.Length; ++sourceIdx)
        {
            if (source[sourceIdx] != '\\')
            {
                if (source[sourceIdx] != '\"')
                {
                    buffer[outputIdx++] = source[sourceIdx];
                    continue;
                }
                else
                {
                    quote_count += 1;
                    continue;
                }
            }

            sourceIdx += 1;
            if ((uint)sourceIdx >= (uint)source.Length)
            {
                is_multi = true;
                break;
            }

            int idx = ConfigEscapes.IndexOf(source[sourceIdx]);
            if (idx < 0)
            {
                this.ThrowError(0, $"Invalid escape sequence \\{source[sourceIdx]}");
            }

            Debug.Assert(ConfigEscapes.Length == ConfigEscaped.Length);
            buffer[outputIdx++] = ConfigEscaped[idx];
        }

        bufferWriter.Advance(outputIdx);
    }

    private void ParseMultilineVariable(IBufferWriter<char> bufferWriter, int in_quotes, StringBuilder rawText)
    {
        Debug.Assert(in_quotes >= 0);

        bool multline = true;
        while (multline)
        {
            if (!this.AdvanceToNextLine())
            {
                break; // EOF
            }

            var line = this.GetCurrentLine();

            rawText.Append(line);

            int quoteCount = StripComments(ref line, in_quotes);
            if (line.IsEmpty)
            {
                continue;
            }

            this.UnescapeLine(line, ref quoteCount, bufferWriter, out multline);

            in_quotes = quoteCount;
        }
    }

    private static bool IsNameCharacter(char c)
    {
        return char.IsAsciiLetterOrDigit(c) || c == '-';
    }

    /// <returns>
    /// True when the name is followed by '=', in which case <paramref name="value"/> is the (possibly empty) rest of the line.
    /// </returns>
    private bool ParseName(ReadOnlySpan<char> line, out ReadOnlySpan<char> name, out ReadOnlySpan<char> value)
    {
        name = default;
        value = default;
        bool hasValue = false;

        int name_end = 0;
        while ((uint)name_end < (uint)line.Length && IsNameCharacter(line[name_end]))
        {
            name_end += 1;
        }

        if (name_end == 0)
        {
            this.ThrowError(0, "Invalid configuration key");
        }

        int value_start = name_end;

        while ((uint)value_start < (uint)line.Length && char.IsWhiteSpace(line[value_start]))
        {
            value_start += 1;
        }

        if ((uint)value_start < (uint)line.Length)
        {
            if (line[value_start] == '=')
            {
                value = line.Slice(value_start + 1);
                hasValue = true;
            }
            else
            {
                this.ThrowError(0, "Invalid configuration key");
            }
        }

        name = line.Slice(0, name_end);
        return hasValue;
    }

    /// <param name="currentLine">The text the variable starts on, used to build <c>rawText</c>.</param>
    /// <returns>
    /// <c>rawText</c> is every line the variable spans, when its value continues onto more lines; otherwise null, and
    /// <paramref name="currentLine"/> is still the variable's whole text.
    /// </returns>
    private (string name, string? value, string? rawText) ParseVariable(ReadOnlySpan<char> currentLine)
    {
        this.AdvanceWhitespace();

        var line = this.GetRemainingLine();

        int quote_count = StripComments(ref line, 0);

        // A variable without '=' has no value (null, which is "true" as a boolean), unlike "key =" which is empty
        bool hasValue = this.ParseName(line, out var name, out var value_start);

        string? value = null;
        if (hasValue)
        {
            value_start = value_start.TrimStart();

            using var valueTextBuffer = new ArrayPoolBufferWriter<char>();

            int _throwAway = default;
            this.UnescapeLine(value_start, ref _throwAway, valueTextBuffer, out bool multiline);

            Debug.Assert(quote_count == _throwAway); // theory

            if (multiline)
            {
                // Copy the name before the buffer it points into is reused for the next lines
                string nameText = name.ToString();
                var rawBuilder = new StringBuilder().Append(currentLine);

                this.ParseMultilineVariable(valueTextBuffer, quote_count % 2, rawBuilder);

                return (nameText, valueTextBuffer.WrittenSpan.ToString(), rawBuilder.ToString());
            }

            value = valueTextBuffer.WrittenSpan.ToString();
        }

        return (name.ToString(), value, null);
    }

    [DoesNotReturn]
    private void ThrowError(int col, string errorMessage)
    {
        string finalMessage = col != 0
            ? $"Failed to parse config file: {errorMessage} (in {this.Path}:{this.LineNumber}, column {col})"
            : $"Failed to parse config file: {errorMessage} (in {this.Path}:{this.LineNumber})";

        throw new GitConfigParseException(finalMessage);
    }
}

/// <summary>
/// A configuration file could not be parsed. The message includes the file path, line and (when known) column.
/// </summary>
public sealed class GitConfigParseException : GitConfigException
{
    /// <summary>Initializes a new instance of the <see cref="GitConfigParseException"/> class with a specified error message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public GitConfigParseException(string message) : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitConfigParseException"/> class with a specified error message and the exception that caused it.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that is the cause of the current exception.</param>
    public GitConfigParseException(string message, Exception innerException) : base(message, innerException)
    {
    }
}