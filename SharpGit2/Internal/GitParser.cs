using System.Diagnostics;

namespace SharpGit2.Managed.Internal;

internal class GitParser : IDisposable
{
    private TextReader? _contentReader;
    private bool _ownsReader;

    private char[] _buffer = new char[1024]; // Buffer containing buffered text from the stream

    protected ReadOnlySpan<char> RawBuffer => this._buffer;

    /// <summary>
    /// Beginning index of the current line into the buffer, also the start of the presently buffered data
    /// </summary>
    protected int LineStart { get; private set; }

    /// <summary>
    /// Length of the current line
    /// </summary>
    protected int LineLength { get; private set; }

    /// <summary>
    /// Length of the buffered data, starting from <see cref="LineStart"/>
    /// </summary>
    protected int DataLength { get; private set; }

    /// <summary>
    /// 1-based index of the current line (0 means no data has been read yet)
    /// </summary>
    protected int LineNumber { get; private set; }

    /// <summary>
    /// We've reached the end of the stream, but there may still be buffered data
    /// </summary>
    protected bool FinalLine { get; private set; }

    protected int LinePosition { get; private set; }

    public GitParser(TextReader reader)
    {
        this.Reset(reader, true);
    }

    protected void Reset(TextReader reader, bool ownsReader)
    {
        if (this._ownsReader && this._contentReader is { } lastReader)
        {
            lastReader.Dispose();
        }

        this._contentReader = reader;
        this._ownsReader = ownsReader;
        this.LineStart = 0;
        this.LineLength = 0;
        this.DataLength = 0;
        this.LineNumber = 0;
        this.FinalLine = false;
        this.LinePosition = 0;
    }

    public void Dispose()
    {
        if (this._ownsReader)
        {
            this._contentReader?.Dispose();
        }

        this._contentReader = null;
        this._ownsReader = false;
    }

    protected ReadOnlySpan<char> GetCurrentLine()
    {
        if (this.LineLength == 0)
        {
            if (!this.AdvanceToNextLine())
            {
                return default;
            }
        }

        return this._buffer.AsSpan(this.LineStart, this.LineLength);
    }

    public bool AdvanceToNextLine()
    {
        if (this.FinalLine)
        {
            return false;
        }

        int currentLineLen = this.LineLength;

        this.LineStart += currentLineLen;
        this.DataLength -= currentLineLen;

        while (true)
        {
            int newLength = this._buffer.AsSpan(this.LineStart, this.DataLength).IndexOf('\n');

            if (newLength >= 0)
            {
                this.LineLength = newLength + 1;
                this.LineNumber += 1;
                this.LinePosition = 0;

                return true;
            }

            if (this.FinalLine)
            {
                this.LineLength = this.DataLength;
                this.LineNumber += 1;
                this.LinePosition = 0;

                return this.DataLength != 0;
            }

            if (!this.ReadMore())
            {
                this.FinalLine = true;
            }
        }
    }

    private bool ReadMore()
    {
        var reader = this._contentReader ?? throw new InvalidOperationException();
        int dataLen = this.DataLength;

        if (dataLen == 0)
        {
            // Everything was consumed (a line ended at the end of the buffer): read from the beginning again
            this.LineStart = 0;
        }
        else
        {
            if (this.LineStart > 0)
            {
                // Shift the remaining data to the beginning of the buffer
                Array.Copy(this._buffer, this.LineStart, this._buffer, 0, dataLen);
                this.LineStart = 0;
            }
            else if (dataLen == this._buffer.Length)
            {
                // Resize the buffer if there's no more room for new data
                var newBuffer = new char[checked(dataLen * 2)];

                // Assume the remaining data has already been shifted to the beginning of the buffer
                Array.Copy(_buffer, newBuffer, dataLen);

                this._buffer = newBuffer;
            }
        }

        var buffer = this._buffer.AsSpan(dataLen);

        int readChars = reader.Read(buffer);

        if (readChars == 0)
        {
            return false;
        }

        this.DataLength += readChars;
        return true;
    }

    public ReadOnlySpan<char> GetRemainingLine()
    {
        return this.GetCurrentLine().Slice(this.LinePosition);
    }

    public bool AdvanceExpected(ReadOnlySpan<char> expected)
    {
        var currentLine = this.GetRemainingLine();

        if (currentLine.StartsWith(expected))
        {
            this.LinePosition += expected.Length;
            return true;
        }

        return false;
    }

    public bool AdvanceCount(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        Debug.Assert(this.LinePosition >= 0);

        int nextPos = checked(count + this.LinePosition);
        if (nextPos <= this.LineLength)
        {
            this.LinePosition = nextPos;
            return true;
        }

        return false;
    }

    public void AdvanceWhitespace()
    {
        do
        {
            var currentLine = this.GetRemainingLine();

            for (int i = 0; i < currentLine.Length; ++i)
            {
                if (!char.IsWhiteSpace(currentLine[i]))
                {
                    this.LinePosition += i;
                    return;
                }
            }
        }
        while (this.AdvanceToNextLine()); // the entire rest of the line is whitespace, move to the next
    }

    public bool AdvanceDigit(int numberBase, out long result)
    {
        var content = this.GetRemainingLine();

        if (Utilities.TryParseInt64(content, out result, out int consumed, numberBase))
        {
            bool success = this.AdvanceCount(consumed);
            Debug.Assert(success);
            return true;
        }

        result = default;
        return false;
    }

    public bool AdvanceObjectId(GitObjectIDType type, out GitObjectID result)
    {
        int hexSize = type.HashSize * 2; // Extension property!

        var remaining = this.GetRemainingLine();

        // Only the ID itself is parsed; the rest of the line follows it
        if (remaining.Length >= hexSize
            && GitObjectID.TryParsePrefix(remaining[..hexSize], out result, out ushort nibbleLen, type)
            && nibbleLen == hexSize)
        {
            bool success = this.AdvanceCount(hexSize);
            Debug.Assert(success);

            return true;
        }

        result = default;
        return false;
    }

    public bool AdvanceEOL()
    {
        var line = this.GetRemainingLine();

        if (line.Length == 0 || line.SequenceEqual("\n"))
        {
            this.AdvanceToNextLine();
            return true;
        }

        return false;
    }

    public bool TryPeek(bool skipWhitespace, out char ch)
    {
        var remainingLine = this.GetRemainingLine();

        if (remainingLine.Length > 0)
        {
            if (skipWhitespace && char.IsWhiteSpace(remainingLine[0]))
            {
                int position = 1;
                while (position < remainingLine.Length)
                {
                    if (!char.IsWhiteSpace(remainingLine[position]))
                    {
                        break;
                    }

                    position += 1;
                }

                if ((uint)position < (uint)remainingLine.Length)
                {
                    ch = remainingLine[position];
                    return true;
                }
            }
            else
            {
                ch = remainingLine[0];
                return true;
            }
        }

        ch = default;
        return false;
    }
}