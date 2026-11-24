using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Unicode;

namespace SharpGit2.Managed;

/// <summary>
/// An identity and time, as recorded for the author and committer of a commit, the tagger of a tag and reflog entries.
/// </summary>
/// <remarks>
/// Formatting with the <c>"tc"</c> format adds the time as git stores it (<c>&lt;seconds&gt; ±hhmm</c>).
/// </remarks>
public readonly partial struct GitSignature : IEquatable<GitSignature>, ISpanFormattable, IUtf8SpanFormattable
{
    /// <summary>The name.</summary>
    public string Name { get; }

    /// <summary>The email address, without the angle brackets.</summary>
    public string Email { get; }

    /// <summary>
    /// The time of the signature, with the UTC offset it was made in.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The offset is stored in minutes, so <c>+0000</c> and <c>-0000</c> are the same value here, and a signature
    /// read with <c>-0000</c> is written back as <c>+0000</c>. Git records <c>-0000</c> to mean "the offset is
    /// unknown", but this library doesn't keep the sign, as both mean UTC.
    /// This only changes the bytes of an object that is written again, never the instant it denotes.
    /// </para>
    /// </remarks>
    public DateTimeOffset When { get; }

    /// <summary>
    /// Characters that can never be part of a name or email in a new signature: <c>&lt;</c> and <c>&gt;</c> delimit
    /// the email, and a newline or NUL would end the header line early.
    /// </summary>
    private static readonly SearchValues<char> ForbiddenCharacters = SearchValues.Create("<>\n\0");

    // The largest offset DateTimeOffset can represent, which is also the largest real-world UTC offset.
    private const int MaxOffsetMinutes = 14 * 60;

    /// <summary>Creates a signature with the Unix epoch as its time, for uses where the time doesn't matter.</summary>
    /// <param name="name">The name.</param>
    /// <param name="email">The email address.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="name"/> or <paramref name="email"/> contains <c>&lt;</c>, <c>&gt;</c>, a newline or a NUL,
    /// or is empty once trimmed.
    /// </exception>
    public GitSignature(string name, string email) : this(name, email, DateTimeOffset.UnixEpoch)
    {
    }

    /// <summary>
    /// Creates a signature for use in new objects.
    /// </summary>
    /// <remarks>
    /// Leading and trailing whitespace and punctuation ("crud") is trimmed from <paramref name="name"/> and
    /// <paramref name="email"/>, and neither may then be empty.
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// <paramref name="name"/> or <paramref name="email"/> contains <c>&lt;</c>, <c>&gt;</c>, a newline or a NUL,
    /// or is empty once trimmed.
    /// </exception>
    public GitSignature(string name, string email, DateTimeOffset when)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(email);

        this.Name = Normalize(name, nameof(name));
        this.Email = Normalize(email, nameof(email));

        if (when < DateTimeOffset.UnixEpoch)
        {
            throw new ArgumentOutOfRangeException(nameof(when), when, CreateBeforeEpochMessage());
        }

        this.When = when;

        static string Normalize(string value, string paramName)
        {
            if (!TryNormalizePart(value, out var normalized))
            {
                throw new ArgumentException(
                    "A signature's name and email may not contain '<', '>', newlines or NUL characters, and may not be empty.",
                    paramName);
            }

            return normalized.Length == value.Length ? value : normalized.ToString();
        }
    }

    /// <summary>
    /// Creates a signature from stored data without the checks that apply to new signatures.
    /// </summary>
    private GitSignature(string name, string email, DateTimeOffset when, bool _)
    {
        this.Name = name;
        this.Email = email;
        this.When = when;
    }

    /// <summary>
    /// The signature with another name and email and the same time, without the checks for new signatures (for a
    /// mailmap's resolution of a signature read from an object).
    /// </summary>
    internal static GitSignature WithIdentity(GitSignature signature, string name, string email) =>
        new(name, email, signature.When, true);

    /// <summary>
    /// Parses a signature given by user code, in the form <c>Name &lt;email&gt; [seconds [+hhmm]]</c>.
    /// </summary>
    /// <remarks>
    /// This is strict, as the result may end up in new objects: it follows the rules of <c>git fsck</c> and of the
    /// <see cref="GitSignature(string, string, DateTimeOffset)"/> constructor. Signatures read from existing objects
    /// are parsed leniently instead, as git does.
    /// </remarks>
    public static bool TryParse(ReadOnlySpan<char> value, out GitSignature signature)
    {
        if (!TryParseStrictCore(value, out var nameSpan, out var emailSpan, out var time)
            || !TryNormalizePart(nameSpan, out nameSpan)
            || !TryNormalizePart(emailSpan, out emailSpan))
        {
            signature = default;
            return false;
        }

        signature = new GitSignature(Utilities.GetPooledString(nameSpan), Utilities.GetPooledString(emailSpan), time, true);
        return true;
    }

    /// <inheritdoc cref="TryParse(ReadOnlySpan{char}, out GitSignature)"/>
    public static bool TryParse(ReadOnlySpan<byte> utf8Value, out GitSignature signature)
    {
        using var chars = new DecodedChars(utf8Value, stackalloc char[DecodedChars.StackLimit]);

        return TryParse(chars.Span, out signature);
    }

    /// <summary>
    /// Parses a signature stored in an existing object or reflog, leniently, so history that git can read is
    /// readable here too.
    /// </summary>
    /// <remarks>
    /// The email is taken from between the last <c>&lt;</c> and the last <c>&gt;</c>, and crud is trimmed from the name
    /// and email, which may be empty. A missing time is the Unix epoch. A malformed or impossible timezone is
    /// treated as <c>+0000</c>, and a time outside of what <see cref="DateTimeOffset"/> can hold as the Unix epoch.
    /// </remarks>
    internal static bool TryParseStored(ReadOnlySpan<char> value, out GitSignature signature)
    {
        if (!TryParseStoredCore(value, out var nameSpan, out var emailSpan, out var time))
        {
            signature = default;
            return false;
        }

        signature = new GitSignature(Utilities.GetPooledString(nameSpan), Utilities.GetPooledString(emailSpan), time, true);
        return true;
    }

    /// <inheritdoc cref="TryParseStored(ReadOnlySpan{char}, out GitSignature)"/>
    internal static bool TryParseStored(ReadOnlySpan<byte> utf8Value, out GitSignature signature)
    {
        using var chars = new DecodedChars(utf8Value, stackalloc char[DecodedChars.StackLimit]);

        return TryParseStored(chars.Span, out signature);
    }

    /// <summary>
    /// Checks whether <see cref="TryParseStored(ReadOnlySpan{byte}, out GitSignature)"/> would succeed, without
    /// creating any strings.
    /// </summary>
    internal static bool CanParseStored(ReadOnlySpan<byte> utf8Value)
    {
        using var chars = new DecodedChars(utf8Value, stackalloc char[DecodedChars.StackLimit]);

        return TryParseStoredCore(chars.Span, out _, out _, out _);
    }

    /// <summary>
    /// Throws if this signature may not be written into a new object, as it would not pass <c>git fsck</c>.
    /// Signatures created by user code always pass, but ones read leniently from existing objects might not.
    /// </summary>
    internal void ThrowIfNotWritable(string paramName)
    {
        if (this.Name is null || this.Email is null)
        {
            throw new ArgumentException("The signature was not initialized.", paramName);
        }

        if (!TryNormalizePart(this.Name, out _) || !TryNormalizePart(this.Email, out _))
        {
            throw new ArgumentException(
                $"The signature '{this.Name} <{this.Email}>' can not be written to a new object, as its name or email is empty or contains '<', '>', newlines or NUL characters.",
                paramName);
        }

        if (this.When.ToUnixTimeSeconds() < 0)
        {
            throw new ArgumentException(CreateBeforeEpochMessage(), paramName);
        }
    }

    /// <summary>
    /// An upper bound, in characters, on the length of the <c>"tc"</c> format of this signature, so callers can
    /// reserve a buffer that <see cref="TryFormat(Span{char}, out int, ReadOnlySpan{char}, IFormatProvider?)"/> cannot
    /// overflow. Covers the delimiters, a 64-bit time and the timezone.
    /// </summary>
    internal int MaxFormattedLength => (this.Name?.Length ?? 0) + (this.Email?.Length ?? 0) + 48;

    private static string CreateBeforeEpochMessage()
    {
        return string.Create(
            CultureInfo.CurrentCulture,
            $"A signature's time cannot be before {DateTimeOffset.UnixEpoch.UtcDateTime:G} UTC (the Unix epoch), because git stores times as seconds since then.");
    }

    /// <summary>
    /// Whether <paramref name="value"/> can be a name or email of a new signature: once crud is trimmed it is not
    /// empty, and it contains no <c>&lt;</c>, <c>&gt;</c>, newline or NUL.
    /// </summary>
    internal static bool IsValidPart(ReadOnlySpan<char> value) => TryNormalizePart(value, out _);

    private static bool TryNormalizePart(ReadOnlySpan<char> value, out ReadOnlySpan<char> normalized)
    {
        // Angle brackets are rejected before trimming, so "<name>" is invalid rather than becoming "name".
        if (value.ContainsAny(ForbiddenCharacters))
        {
            normalized = default;
            return false;
        }

        normalized = TrimCrud(value);
        return !normalized.IsEmpty;
    }

    /// <summary>
    /// Characters that git strips from the ends of names and emails.
    /// </summary>
    private static bool IsCrud(char c) => c <= ' ' || c is ',' or ':' or ';' or '<' or '>' or '"' or '\\' or '\'';

    private static ReadOnlySpan<char> TrimCrud(ReadOnlySpan<char> value)
    {
        int start = 0, end = value.Length;

        while (start < end && IsCrud(value[start]))
        {
            start++;
        }

        while (end > start && IsCrud(value[end - 1]))
        {
            end--;
        }

        return value[start..end];
    }

    private static bool TryParseStoredCore(
        ReadOnlySpan<char> value,
        out ReadOnlySpan<char> nameSpan,
        out ReadOnlySpan<char> emailSpan,
        out DateTimeOffset time)
    {
        int emailStart = value.LastIndexOf('<');
        int emailEnd = value.LastIndexOf('>');

        if (emailStart < 0 || emailEnd < 0 || emailEnd <= emailStart)
        {
            nameSpan = default;
            emailSpan = default;
            time = default;
            return false;
        }

        nameSpan = TrimCrud(value[..emailStart]);
        emailSpan = TrimCrud(value[(emailStart + 1)..emailEnd]);
        time = DateTimeOffset.UnixEpoch;

        // Is there a time after the email? A space after '>' is assumed to come before it.
        if (emailEnd + 2 < value.Length)
        {
            var timeSpan = value[(emailEnd + 2)..];

            if (!TryParseLeadingInteger(timeSpan, out long seconds, out int timeEnd))
            {
                nameSpan = default;
                emailSpan = default;
                time = default;
                return false; // Invalid Unix timestamp
            }

            int offsetMinutes = 0;

            // Do we have a timezone?
            if (timeEnd + 1 < timeSpan.Length)
            {
                var tz = timeSpan[(timeEnd + 1)..];

                if (tz[0] is '+' or '-'
                    && TryParseLeadingInteger(tz[1..], out long offset, out _)
                    && offset is >= int.MinValue and <= int.MaxValue)
                {
                    // Integer division and remainder truncate towards zero here, as they do in C.
                    long hours = offset / 100, minutes = offset % 100;

                    // Only store the timezone if it isn't overflowing, otherwise it is assumed to be zero.
                    if (hours <= 14 && minutes <= 59)
                    {
                        offsetMinutes = (int)(hours * 60 + minutes);

                        if (tz[0] == '-')
                        {
                            offsetMinutes = -offsetMinutes;
                        }

                        if (Math.Abs(offsetMinutes) > MaxOffsetMinutes)
                        {
                            offsetMinutes = 0;
                        }
                    }
                }
            }

            time = ToDateTimeOffset(seconds, offsetMinutes);
        }

        return true;
    }

    /// <summary>
    /// Parses a base 10 integer: optional leading whitespace, an optional sign, then at least one digit.
    /// Fails on overflow.
    /// </summary>
    private static bool TryParseLeadingInteger(ReadOnlySpan<char> value, out long result, out int end)
    {
        int i = 0;

        while (i < value.Length && IsAsciiSpace(value[i]))
        {
            i++;
        }

        bool negative = false;
        if (i < value.Length && value[i] is '+' or '-')
        {
            negative = value[i] == '-';
            i++;
        }

        int digitsStart = i;
        long n = 0;
        bool overflow = false;

        for (; i < value.Length && char.IsAsciiDigit(value[i]); ++i)
        {
            int digit = value[i] - '0';

            // Keep on going until the end of the number after an overflow.
            if (overflow)
            {
                continue;
            }

            if (negative ? n < (long.MinValue + digit) / 10 : n > (long.MaxValue - digit) / 10)
            {
                overflow = true;
            }
            else
            {
                n = n * 10 + (negative ? -digit : digit);
            }
        }

        result = n;
        end = i;
        return i > digitsStart && !overflow;

        static bool IsAsciiSpace(char c) => c is ' ' or '\t' or '\n' or '\v' or '\f' or '\r';
    }

    /// <summary>
    /// A signature from stored parts without the checks for new signatures, like <see cref="TryParseStored(ReadOnlySpan{char}, out GitSignature)"/>: an
    /// offset beyond what <see cref="DateTimeOffset"/> holds is treated as <c>+0000</c>.
    /// </summary>
    internal static GitSignature FromStored(string name, string email, long seconds, int offsetMinutes)
    {
        if (Math.Abs(offsetMinutes) > MaxOffsetMinutes)
        {
            offsetMinutes = 0;
        }

        return new GitSignature(name, email, ToDateTimeOffset(seconds, offsetMinutes), false);
    }

    private static DateTimeOffset ToDateTimeOffset(long seconds, int offsetMinutes)
    {
        const long MinSeconds = -62_135_596_800; // 0001-01-01T00:00:00Z
        const long MaxSeconds = 253_402_300_799; // 9999-12-31T23:59:59Z
        const long OffsetMargin = MaxOffsetMinutes * 60L;

        // Like git, a time that can't be represented is shown as the epoch.
        if (seconds is < MinSeconds or > MaxSeconds)
        {
            return DateTimeOffset.UnixEpoch;
        }

        var utc = DateTimeOffset.FromUnixTimeSeconds(seconds);

        // Near the ends of the range, the local time could fall outside of what DateTimeOffset can hold.
        if (offsetMinutes == 0 || seconds < MinSeconds + OffsetMargin || seconds > MaxSeconds - OffsetMargin)
        {
            return utc;
        }

        return utc.ToOffset(TimeSpan.FromMinutes(offsetMinutes));
    }

    /// <summary>
    /// The structure of a signature as <c>git fsck</c> expects it: <c>Name &lt;email&gt;</c>, with a space before the
    /// email, then optionally the time in seconds (without leading zeroes) and optionally a <c>+hhmm</c> timezone.
    /// </summary>
    private static bool TryParseStrictCore(
        ReadOnlySpan<char> value,
        out ReadOnlySpan<char> nameSpan,
        out ReadOnlySpan<char> emailSpan,
        out DateTimeOffset time)
    {
        value = value.Trim();

        int emailStart = value.IndexOf('<');

        if (emailStart <= 1 || value[emailStart - 1] != ' ')
        {
            goto Fail; // Missing name, or missing space before the email
        }

        int emailEnd = value.Slice(emailStart).IndexOf('>');

        if (emailEnd < 0)
        {
            goto Fail; // Missing end of email
        }

        emailEnd += emailStart;

        nameSpan = value[..(emailStart - 1)].TrimEnd();
        emailSpan = value.Slice(emailStart + 1, emailEnd - emailStart - 1).Trim();

        if (nameSpan.Contains('>') || emailSpan.Contains('<'))
        {
            goto Fail; // A bad name or email
        }

        // A missing time is the epoch (time 0)
        time = DateTimeOffset.UnixEpoch;

        if (emailEnd + 1 < value.Length)
        {
            if (value[emailEnd + 1] != ' ')
            {
                goto Fail;
            }

            var timeSpan = value[(emailEnd + 2)..];

            int end = timeSpan.IndexOfAnyExceptInRange('0', '9');
            var digits = end < 0 ? timeSpan : timeSpan[..end];

            if (digits.IsEmpty
                || (digits.Length > 1 && digits[0] == '0') // zero-padded
                || !long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out long unixTimeSeconds)
                || unixTimeSeconds > DateTimeOffset.MaxValue.ToUnixTimeSeconds())
            {
                goto Fail;
            }

            time = DateTimeOffset.FromUnixTimeSeconds(unixTimeSeconds);

            if (end >= 0)
            {
                if (timeSpan[end] != ' ')
                {
                    goto Fail;
                }

                timeSpan = timeSpan[(end + 1)..];

                if (timeSpan.Length != 5
                    || timeSpan[0] is not '-' and not '+'
                    || timeSpan[1..].IndexOfAnyExceptInRange('0', '9') >= 0)
                {
                    goto Fail;
                }

                int offset = int.Parse(timeSpan[1..], NumberStyles.None, CultureInfo.InvariantCulture);
                (int hours, int minutes) = Math.DivRem(offset, 100);

                if (hours > 14 || minutes > 59 || hours * 60 + minutes > MaxOffsetMinutes)
                {
                    goto Fail;
                }

                int offsetMinutes = hours * 60 + minutes;

                // The local time must also be representable.
                long localSeconds = unixTimeSeconds + (timeSpan[0] == '-' ? -offsetMinutes : offsetMinutes) * 60L;
                if (localSeconds > DateTimeOffset.MaxValue.ToUnixTimeSeconds())
                {
                    goto Fail;
                }

                time = time.ToOffset(TimeSpan.FromMinutes(timeSpan[0] == '-' ? -offsetMinutes : offsetMinutes));
            }
        }

        return true;

    Fail:
        nameSpan = default;
        emailSpan = default;
        time = default;
        return false;
    }

    /// <summary>
    /// UTF-8 decoded into a stack buffer when small, or into a pooled array otherwise, so parsing doesn't allocate.
    /// </summary>
    private ref struct DecodedChars
    {
        public const int StackLimit = 256;

        private char[]? rented;

        public DecodedChars(ReadOnlySpan<byte> utf8, Span<char> stackBuffer)
        {
            int maxChars = Encoding.UTF8.GetMaxCharCount(utf8.Length);

            Span<char> buffer = maxChars <= stackBuffer.Length
                ? stackBuffer
                : (this.rented = ArrayPool<char>.Shared.Rent(maxChars));

            this.Span = buffer.Slice(0, Encoding.UTF8.GetChars(utf8, buffer));
        }

        public ReadOnlySpan<char> Span { get; }

        public void Dispose()
        {
            if (this.rented != null)
            {
                ArrayPool<char>.Shared.Return(this.rented);
                this.rented = null;
            }
        }
    }

    [GeneratedRegex("^[^<>]+<[^<>]+>( ?[0-9]+( +[+-][0-9]{4})?)?$")]
    private static partial Regex GetSignatureRegex();

    /// <summary>
    /// Creates a signature with the current local time.
    /// </summary>
    /// <remarks>
    /// The time is truncated to whole seconds, so the signature equals the one read back from the object it is
    /// written to.
    /// </remarks>
    /// <inheritdoc cref="GitSignature(string, string, DateTimeOffset)" path="/exception"/>
    public static GitSignature Now(string name, string email)
    {
        return new GitSignature(name, email, CurrentTime());
    }

    /// <summary>
    /// The current local time, truncated to whole seconds.
    /// </summary>
    internal static DateTimeOffset CurrentTime()
    {
        var now = DateTimeOffset.Now;

        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));
    }

    /// <summary>Formats the signature as git stores it: <c>Name &lt;email&gt; &lt;seconds&gt; ±hhmm</c>.</summary>
    /// <returns>The formatted signature, or <c>Invalid Signature</c> if the name or email is empty.</returns>
    public override string ToString()
    {
        return this.ToString(true);
    }

    /// <summary>Formats the signature as <c>Name &lt;email&gt;</c>, followed by the time with the <c>"tc"</c> format.</summary>
    /// <param name="format"><c>"tc"</c> to include the time, anything else to leave it out.</param>
    /// <param name="formatProvider">Ignored; the invariant culture is used.</param>
    /// <returns>The formatted signature, or <c>Invalid Signature</c> if the name or email is empty.</returns>
    public string ToString(string? format, IFormatProvider? formatProvider)
    {
        return this.ToString(format == "tc");
    }

    /// <summary>
    /// Formats the signature as <c>Name &lt;email&gt;</c>. When <paramref name="format"/> is <c>"tc"</c>, the time
    /// and timezone follow as <c>&lt;seconds&gt; ±hhmm</c>, the form git stores in objects and reflogs. The timezone
    /// is always written, including <c>+0000</c>.
    /// </summary>
    public bool TryFormat(
        Span<char> destination,
        out int charsWritten,
        ReadOnlySpan<char> format = default,
        IFormatProvider? provider = null)
    {
        bool success;

        if (format is "tc")
        {
            var (seconds, sign, hours, minutes) = this.GetTimecode();

            success = destination.TryWrite(
                CultureInfo.InvariantCulture,
                $"{this.Name} <{this.Email}> {seconds} {sign}{hours:00}{minutes:00}",
                out charsWritten);
        }
        else
        {
            success = destination.TryWrite(
                CultureInfo.InvariantCulture,
                $"{this.Name} <{this.Email}>",
                out charsWritten);
        }

        if (!success)
        {
            charsWritten = 0;
        }

        return success;
    }

    /// <summary>
    /// Formats the signature as UTF-8. Produces the same text as
    /// <see cref="TryFormat(Span{char}, out int, ReadOnlySpan{char}, IFormatProvider?)"/>.
    /// </summary>
    public bool TryFormat(
        Span<byte> utf8Destination,
        out int charsWritten,
        ReadOnlySpan<char> format = default,
        IFormatProvider? provider = null)
    {
        bool success;

        if (format is "tc")
        {
            var (seconds, sign, hours, minutes) = this.GetTimecode();

            success = Utf8.TryWrite(
                utf8Destination,
                CultureInfo.InvariantCulture,
                $"{this.Name} <{this.Email}> {seconds} {sign}{hours:00}{minutes:00}",
                out charsWritten);
        }
        else
        {
            success = Utf8.TryWrite(
                utf8Destination,
                CultureInfo.InvariantCulture,
                $"{this.Name} <{this.Email}>",
                out charsWritten);
        }

        if (!success)
        {
            charsWritten = 0;
        }

        return success;
    }

    /// <summary>Formats the signature as <c>Name &lt;email&gt;</c>, optionally followed by the time.</summary>
    /// <param name="includeTimecode">Whether to add the time as git stores it (<c>&lt;seconds&gt; ±hhmm</c>).</param>
    /// <returns>The formatted signature, or <c>Invalid Signature</c> if the name or email is empty.</returns>
    public string ToString(bool includeTimecode)
    {
        if (!this.IsValid)
        {
            return "Invalid Signature";
        }

        if (!includeTimecode)
        {
            return $"{this.Name} <{this.Email}>";
        }

        var (seconds, sign, hours, minutes) = this.GetTimecode();

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{this.Name} <{this.Email}> {seconds} {sign}{hours:00}{minutes:00}");
    }

    /// <summary>
    /// The parts of git's <c>&lt;seconds&gt; ±hhmm</c> time format.
    /// </summary>
    private (long Seconds, char Sign, int Hours, int Minutes) GetTimecode()
    {
        int offset = this.When.TotalOffsetMinutes;
        (int hours, int minutes) = Math.DivRem(Math.Abs(offset), 60);

        return (this.When.ToUnixTimeSeconds(), offset < 0 ? '-' : '+', hours, minutes);
    }

    /// <summary>Whether the name and the email are not empty or whitespace.</summary>
    public bool IsValid => !string.IsNullOrWhiteSpace(this.Name) && !string.IsNullOrWhiteSpace(this.Email);

    /// <summary>Checks whether two signatures have the same name, email and time (and offset).</summary>
    /// <param name="other">The signature to compare with.</param>
    /// <returns><see langword="true"/> if the signatures are equal.</returns>
    public bool Equals(GitSignature other)
    {
        return this.Name == other.Name && this.Email == other.Email && this.When.Equals(other.When);
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj)
    {
        return obj is GitSignature other && this.Equals(other);
    }

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        return HashCode.Combine(this.Name, this.Email, this.When);
    }

    internal void WriteToBuffer(ReadOnlySpan<byte> header, IBufferWriter<byte> destination)
    {
        destination.Write(header);

        Encoding.UTF8.GetBytes(this.Name, destination);
        " <"u8.CopyTo(destination.GetSpan(2));
        destination.Advance(2);

        Encoding.UTF8.GetBytes(this.Email, destination);
        "> "u8.CopyTo(destination.GetSpan(2));
        destination.Advance(2);

        int offset = this.When.TotalOffsetMinutes;
        bool negative = false;

        if (offset < 0)
        {
            negative = true;
            offset = -offset;
        }

        (int hours, int minutes) = Math.DivRem(offset, 60);

        Debug.Assert((uint)hours < 100 && (uint)minutes < 100);

        var span = destination.GetSpan(32);
        bool success = this.When.ToUnixTimeSeconds().TryFormat(span, out int written);
        Debug.Assert(success);

        span[written++] = (byte)' ';
        destination.Advance(written);

        span = destination.GetSpan(6);

        span[0] = negative ? (byte)'-' : (byte)'+';
        success = hours.TryFormat(span[1..], out written, "00");
        Debug.Assert(success && written == 2);

        success = minutes.TryFormat(span[3..], out written, "00");
        Debug.Assert(success && written == 2);

        span[5] = (byte)'\n';

        destination.Advance(6);
    }
}