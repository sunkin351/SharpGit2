namespace SharpGit2.Managed.Internal;

/// <summary>
/// Parses absolute dates and approximate dates ("2 days ago", "noon yesterday", ...), as git does.
/// </summary>
/// <remarks>
/// <para>
/// The input is copied with a terminating NUL and parsed by index. <see cref="Tm"/> mirrors the calendar fields
/// (with the normalizing arithmetic of <see cref="MkTime"/>), and the local time zone and the current time are
/// parameters so tests can pin them.
/// </para>
/// <para>
/// <see cref="MkTime"/> normalizes fields that are out of range, and an <c>IsDst</c> that disagrees with the date's
/// actual DST state shifts the result by the DST delta. Approximate dates rely on this, because they reuse the current
/// time's <c>IsDst</c> for other dates ("2012-05-03" parsed in winter is read as standard time).
/// </para>
/// </remarks>
internal static class GitDate
{
    // Calendar fields: Year is years since 1900, Mon is 0-11
    private struct Tm
    {
        public int Sec, Min, Hour, MDay, Mon, Year, WDay, IsDst;
    }

    private static ReadOnlySpan<int> MonthDays => [0, 31, 59, 90, 120, 151, 181, 212, 243, 273, 304, 334];

    private static readonly string[] MonthNames =
    [
        "January", "February", "March", "April", "May", "June",
        "July", "August", "September", "October", "November", "December"
    ];

    private static readonly string[] WeekdayNames =
    [
        "Sundays", "Mondays", "Tuesdays", "Wednesdays", "Thursdays", "Fridays", "Saturdays"
    ];

    // These names and offsets come from git's table and should be checked. The summer-time conversion is not done here.
    private static readonly (string Name, int Offset, int Dst)[] TimezoneNames =
    [
        ("IDLW", -12, 0),   // International Date Line West
        ("NT", -11, 0),     // Nome
        ("CAT", -10, 0),    // Central Alaska
        ("HST", -10, 0),    // Hawaii Standard
        ("HDT", -10, 1),    // Hawaii Daylight
        ("YST", -9, 0),     // Yukon Standard
        ("YDT", -9, 1),     // Yukon Daylight
        ("PST", -8, 0),     // Pacific Standard
        ("PDT", -8, 1),     // Pacific Daylight
        ("MST", -7, 0),     // Mountain Standard
        ("MDT", -7, 1),     // Mountain Daylight
        ("CST", -6, 0),     // Central Standard
        ("CDT", -6, 1),     // Central Daylight
        ("EST", -5, 0),     // Eastern Standard
        ("EDT", -5, 1),     // Eastern Daylight
        ("AST", -3, 0),     // Atlantic Standard
        ("ADT", -3, 1),     // Atlantic Daylight
        ("WAT", -1, 0),     // West Africa

        ("GMT", 0, 0),      // Greenwich Mean
        ("UTC", 0, 0),      // Universal (Coordinated)
        ("Z", 0, 0),        // Zulu, alias for UTC

        ("WET", 0, 0),      // Western European
        ("BST", 0, 1),      // British Summer
        ("CET", +1, 0),     // Central European
        ("MET", +1, 0),     // Middle European
        ("MEWT", +1, 0),    // Middle European Winter
        ("MEST", +1, 1),    // Middle European Summer
        ("CEST", +1, 1),    // Central European Summer
        ("MESZ", +1, 1),    // Middle European Summer
        ("FWT", +1, 0),     // French Winter
        ("FST", +1, 1),     // French Summer
        ("EET", +2, 0),     // Eastern Europe
        ("EEST", +2, 1),    // Eastern European Daylight
        ("WAST", +7, 0),    // West Australian Standard
        ("WADT", +7, 1),    // West Australian Daylight
        ("CCT", +8, 0),     // China Coast
        ("JST", +9, 0),     // Japan Standard
        ("EAST", +10, 0),   // Eastern Australian Standard
        ("EADT", +10, 1),   // Eastern Australian Daylight
        ("GST", +10, 0),    // Guam Standard
        ("NZT", +12, 0),    // New Zealand
        ("NZST", +12, 0),   // New Zealand Standard
        ("NZDT", +12, 1),   // New Zealand Daylight
        ("IDLE", +12, 0),   // International Date Line East
    ];

    private delegate void SpecialFn(ref Tm tm, ref Tm now, ref int num, Context ctx);

    private static readonly (string Name, SpecialFn Fn)[] Special =
    [
        ("yesterday", DateYesterday),
        ("noon", DateNoon),
        ("midnight", DateMidnight),
        ("tea", DateTea),
        ("PM", DatePm),
        ("AM", DateAm),
        ("never", DateNever),
        ("now", DateNow),
    ];

    private static readonly string[] NumberName =
    [
        "zero", "one", "two", "three", "four",
        "five", "six", "seven", "eight", "nine", "ten",
    ];

    private static readonly (string Type, int Length)[] TypeLen =
    [
        ("seconds", 1),
        ("minutes", 60),
        ("hours", 60 * 60),
        ("days", 24 * 60 * 60),
        ("weeks", 7 * 24 * 60 * 60),
    ];

    // The environment: the current time and the local time zone
    private sealed class Context(long now, TimeZoneInfo timeZone)
    {
        public readonly long Now = now;
        public readonly TimeZoneInfo TimeZone = timeZone;
    }

    /// <summary>
    /// Parses an absolute or approximate date.
    /// </summary>
    internal static bool TryParse(ReadOnlySpan<char> date, out long timestamp)
    {
        return TryOffsetParse(date, out timestamp, out _);
    }

    /// <summary>
    /// Parses an absolute or approximate date, and its UTC offset in minutes (0 for an approximate date).
    /// </summary>
    internal static bool TryOffsetParse(ReadOnlySpan<char> date, out long timestamp, out int offset)
    {
        return TryOffsetParse(date, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), TimeZoneInfo.Local, out timestamp, out offset);
    }

    /// <summary>
    /// Parses an absolute date and its UTC offset in minutes, rejecting approximate dates ("yesterday"). This matches
    /// git's parsing of the dates in <c>GIT_AUTHOR_DATE</c> and <c>GIT_COMMITTER_DATE</c>.
    /// </summary>
    internal static bool TryParseAbsolute(ReadOnlySpan<char> date, out long timestamp, out int offset)
    {
        return TryParseAbsolute(date, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), TimeZoneInfo.Local, out timestamp, out offset);
    }

    /// <summary>
    /// <see cref="TryParseAbsolute(ReadOnlySpan{char}, out long, out int)"/> with a given current time (in seconds
    /// since the epoch) and local time zone.
    /// </summary>
    internal static bool TryParseAbsolute(ReadOnlySpan<char> date, long now, TimeZoneInfo timeZone, out long timestamp, out int offset)
    {
        ArgumentNullException.ThrowIfNull(timeZone);

        var str = new char[date.Length + 1];
        date.CopyTo(str);

        return ParseDateBasic(str, new Context(now, timeZone), out timestamp, out offset);
    }

    /// <summary>
    /// <see cref="TryOffsetParse(ReadOnlySpan{char}, out long, out int)"/> with a given current time (in seconds since
    /// the epoch) and local time zone.
    /// </summary>
    internal static bool TryOffsetParse(ReadOnlySpan<char> date, long now, TimeZoneInfo timeZone, out long timestamp, out int offset)
    {
        ArgumentNullException.ThrowIfNull(timeZone);

        // A copy with a terminating NUL, so the parser can look one past the end
        var str = new char[date.Length + 1];
        date.CopyTo(str);

        var ctx = new Context(now, timeZone);

        if (ParseDateBasic(str, ctx, out timestamp, out offset))
        {
            return true;
        }

        // An approximate date has no UTC offset
        offset = 0;
        timestamp = ApproxidateStr(str, ctx, out bool error);
        return !error;
    }

    #region C library

    private static bool IsAlpha(char c) => char.IsAsciiLetter(c);

    private static bool IsDigit(char c) => char.IsAsciiDigit(c);

    private static bool IsAlnum(char c) => char.IsAsciiLetterOrDigit(c);

    private static char ToUpper(char c) => char.IsAsciiLetterLower(c) ? (char)(c - ('a' - 'A')) : c;

    private static bool IsSpace(char c) => c is ' ' or '\t' or '\n' or '\v' or '\f' or '\r';

    // Parses an unsigned decimal number: leading whitespace, an optional sign (a '-' negates), and clamping to the maximum
    private static ulong StrToUL(char[] s, int start, out int end)
    {
        int i = start;

        while (IsSpace(s[i]))
        {
            i++;
        }

        bool negative = false;

        if (s[i] is '+' or '-')
        {
            negative = s[i] == '-';
            i++;
        }

        if (!IsDigit(s[i]))
        {
            // No conversion: end is the start of the string
            end = start;
            return 0;
        }

        ulong value = 0;
        bool overflow = false;

        for (; IsDigit(s[i]); i++)
        {
            uint digit = (uint)(s[i] - '0');

            if (value > (ulong.MaxValue - digit) / 10)
            {
                overflow = true;
            }
            else
            {
                value = (value * 10) + digit;
            }
        }

        end = i;

        if (overflow)
        {
            return ulong.MaxValue;
        }

        return negative ? unchecked(0 - value) : value;
    }

    // Parses a signed decimal number, clamping to the range of long, with the same rules as above
    private static long StrToL(char[] s, int start, out int end)
    {
        int i = start;

        while (IsSpace(s[i]))
        {
            i++;
        }

        bool negative = false;

        if (s[i] is '+' or '-')
        {
            negative = s[i] == '-';
            i++;
        }

        if (!IsDigit(s[i]))
        {
            end = start;
            return 0;
        }

        // Accumulate the magnitude, which can be one more than long.MaxValue for long.MinValue
        ulong limit = negative ? (ulong)long.MaxValue + 1 : long.MaxValue;
        ulong value = 0;
        bool overflow = false;

        for (; IsDigit(s[i]); i++)
        {
            uint digit = (uint)(s[i] - '0');

            if (value > (limit - digit) / 10)
            {
                overflow = true;
            }
            else
            {
                value = (value * 10) + digit;
            }
        }

        end = i;

        if (overflow)
        {
            return negative ? long.MinValue : long.MaxValue;
        }

        return negative ? unchecked((long)(0 - value)) : (long)value;
    }

    private static int StrLen(string s) => s.Length;

    // Days since 1970-01-01 of a proleptic Gregorian date (month 1-12), from Howard Hinnant's algorithms
    private static long DaysFromCivil(long year, long month, long day)
    {
        year -= month <= 2 ? 1 : 0;
        long era = (year >= 0 ? year : year - 399) / 400;
        long yoe = year - (era * 400);
        long doy = ((153 * (month + (month > 2 ? -3 : 9))) + 2) / 5 + day - 1;
        long doe = (yoe * 365) + (yoe / 4) - (yoe / 100) + doy;

        return (era * 146097) + doe - 719468;
    }

    private static void CivilFromDays(long days, out long year, out int month, out int day)
    {
        days += 719468;
        long era = (days >= 0 ? days : days - 146096) / 146097;
        long doe = days - (era * 146097);
        long yoe = (doe - (doe / 1460) + (doe / 36524) - (doe / 146096)) / 365;
        long doy = doe - ((365 * yoe) + (yoe / 4) - (yoe / 100));
        long mp = ((5 * doy) + 2) / 153;

        day = (int)(doy - (((153 * mp) + 2) / 5) + 1);
        month = (int)(mp < 10 ? mp + 3 : mp - 9);
        year = (yoe + (era * 400)) + (month <= 2 ? 1 : 0);
    }

    // Breaks time into UTC fields; false when the year doesn't fit in Year
    private static bool GmTime(long time, out Tm tm)
    {
        long days = Math.DivRem(time, 86400, out long secs);

        if (secs < 0)
        {
            secs += 86400;
            days--;
        }

        CivilFromDays(days, out long year, out int month, out int day);

        tm = default;

        if (year - 1900 is < int.MinValue or > int.MaxValue)
        {
            return false;
        }

        tm.Year = (int)(year - 1900);
        tm.Mon = month - 1;
        tm.MDay = day;
        tm.Hour = (int)(secs / 3600);
        tm.Min = (int)(secs / 60 % 60);
        tm.Sec = (int)(secs % 60);
        // 1970-01-01 was a Thursday
        tm.WDay = (int)(((days % 7) + 11) % 7);
        tm.IsDst = 0;

        return true;
    }

    // DateTimeOffset's range, a day in from both ends so any offset still fits
    private const long MinDateTimeSeconds = -62135596800 + 86400;
    private const long MaxDateTimeSeconds = 253402300799 - 86400;

    private static bool InDateTimeRange(long time) => time is >= MinDateTimeSeconds and <= MaxDateTimeSeconds;

    // Outside DateTime's range, the offset at the nearest end is used: the zone's first offset (usually local mean time)
    // for the far past, and its last rule for the far future
    private static TimeSpan OutOfRangeOffset(long time, TimeZoneInfo zone)
    {
        var instant = DateTimeOffset.FromUnixTimeSeconds(time < 0 ? MinDateTimeSeconds : MaxDateTimeSeconds);

        return zone.GetUtcOffset(instant);
    }

    // Breaks time into the fields of the local time zone
    private static bool LocalTime(long time, Context ctx, out Tm tm)
    {
        TimeSpan offset;
        bool isDst;

        if (InDateTimeRange(time))
        {
            var instant = DateTimeOffset.FromUnixTimeSeconds(time);

            offset = ctx.TimeZone.GetUtcOffset(instant);
            isDst = ctx.TimeZone.IsDaylightSavingTime(instant);
        }
        else
        {
            offset = OutOfRangeOffset(time, ctx.TimeZone);
            isDst = false;
        }

        if (!GmTime(time + (long)offset.TotalSeconds, out tm))
        {
            return false;
        }

        tm.IsDst = isDst ? 1 : 0;
        return true;
    }

    // Interprets the fields as local time and normalizes out-of-range ones. An IsDst that isn't -1 is honored.
    private static long MkTime(in Tm tm, Context ctx)
    {
        long months = tm.Year + 1900L;
        months = (months * 12) + tm.Mon;

        long year = Math.DivRem(months, 12, out long month);

        if (month < 0)
        {
            month += 12;
            year--;
        }

        long days = DaysFromCivil(year, month + 1, 1) + tm.MDay - 1;
        long wall = (days * 86400) + (tm.Hour * 3600L) + (tm.Min * 60L) + tm.Sec;

        // The wall clock time as if it were UTC
        if (!InDateTimeRange(wall))
        {
            return wall - (long)OutOfRangeOffset(wall, ctx.TimeZone).TotalSeconds;
        }

        var local = DateTime.SpecifyKind(DateTime.UnixEpoch.AddSeconds(wall), DateTimeKind.Unspecified);
        var zone = ctx.TimeZone;
        TimeSpan offset;

        if (zone.IsAmbiguousTime(local))
        {
            var offsets = zone.GetAmbiguousTimeOffsets(local);
            var (standard, daylight) = offsets[0] < offsets[1] ? (offsets[0], offsets[1]) : (offsets[1], offsets[0]);

            offset = tm.IsDst > 0 ? daylight : standard;
        }
        else
        {
            // An invalid (skipped) time gets the standard offset
            offset = zone.GetUtcOffset(local);

            if (tm.IsDst >= 0 && zone.SupportsDaylightSavingTime && !zone.IsInvalidTime(local))
            {
                bool actualDst = zone.IsDaylightSavingTime(local);

                if (tm.IsDst > 0 && !actualDst)
                {
                    offset += DaylightDelta(zone, local);
                }
                else if (tm.IsDst == 0 && actualDst)
                {
                    offset -= DaylightDelta(zone, local);
                }
            }
        }

        return wall - (long)offset.TotalSeconds;

        static TimeSpan DaylightDelta(TimeZoneInfo zone, DateTime local)
        {
            TimeZoneInfo.AdjustmentRule? closest = null;

            foreach (var rule in zone.GetAdjustmentRules())
            {
                if (rule.DaylightDelta == TimeSpan.Zero)
                {
                    continue;
                }

                if (local >= rule.DateStart && local <= rule.DateEnd)
                {
                    return rule.DaylightDelta;
                }

                if (closest == null || Math.Abs((rule.DateStart - local).Ticks) < Math.Abs((closest.DateStart - local).Ticks))
                {
                    closest = rule;
                }
            }

            return closest?.DaylightDelta ?? TimeSpan.Zero;
        }
    }

    #endregion

    // Like MkTime, but without normalizing the week day and the year day
    private static long TmToTimeT(in Tm tm)
    {
        int year = tm.Year - 70;
        int month = tm.Mon;
        int day = tm.MDay;

        if (year < 0 || year > 129) // algo only works for 1970-2099
        {
            return -1;
        }

        if (month < 0 || month > 11) // array bounds
        {
            return -1;
        }

        if (month < 2 || (year + 2) % 4 != 0)
        {
            day--;
        }

        if (tm.Hour < 0 || tm.Min < 0 || tm.Sec < 0)
        {
            return -1;
        }

        // Unsigned long arithmetic in C, which wraps the same way
        return unchecked((((year * 365L) + ((year + 1) / 4) + MonthDays[month] + day) * 24 * 60 * 60)
            + (tm.Hour * 60 * 60) + (tm.Min * 60) + tm.Sec);
    }

    private static int MatchString(char[] date, int pos, string str)
    {
        int i;

        for (i = 0; date[pos + i] != '\0'; i++)
        {
            char d = date[pos + i];
            char s = i < str.Length ? str[i] : '\0';

            if (d == s)
            {
                continue;
            }

            if (ToUpper(d) == ToUpper(s))
            {
                continue;
            }

            if (!IsAlnum(d))
            {
                break;
            }

            return 0;
        }

        return i;
    }

    private static int SkipAlpha(char[] date, int pos)
    {
        int i = 0;

        do
        {
            i++;
        }
        while (IsAlpha(date[pos + i]));

        return i;
    }

    // Parse month, weekday, or timezone name
    private static int MatchAlpha(char[] date, int pos, ref Tm tm, ref int offset)
    {
        for (int i = 0; i < 12; i++)
        {
            int match = MatchString(date, pos, MonthNames[i]);

            if (match >= 3)
            {
                tm.Mon = i;
                return match;
            }
        }

        for (int i = 0; i < 7; i++)
        {
            int match = MatchString(date, pos, WeekdayNames[i]);

            if (match >= 3)
            {
                tm.WDay = i;
                return match;
            }
        }

        foreach (var (name, zoneOffset, dst) in TimezoneNames)
        {
            int match = MatchString(date, pos, name);

            if (match >= 3 || match == StrLen(name))
            {
                int off = zoneOffset;

                // This is bogus, but we like summer
                off += dst;

                // Use the offset from the zone name only when there is no better one
                if (offset == -1)
                {
                    offset = 60 * off;
                }

                return match;
            }
        }

        if (MatchString(date, pos, "PM") == 2)
        {
            tm.Hour = (tm.Hour % 12) + 12;
            return 2;
        }

        if (MatchString(date, pos, "AM") == 2)
        {
            tm.Hour = (tm.Hour % 12) + 0;
            return 2;
        }

        // BAD
        return SkipAlpha(date, pos);
    }

    private static bool IsDate(int year, int month, int day, bool hasNowTm, in Tm nowTm, long now, ref Tm tm)
    {
        if (month > 0 && month < 13 && day > 0 && day < 32)
        {
            Tm check = tm;
            ref Tm r = ref hasNowTm ? ref check : ref tm;

            r.Mon = month - 1;
            r.MDay = day;

            if (year == -1)
            {
                if (!hasNowTm)
                {
                    return true;
                }

                r.Year = nowTm.Year;
            }
            else if (year >= 1970 && year < 2100)
            {
                r.Year = year - 1900;
            }
            else if (year > 70 && year < 100)
            {
                r.Year = year;
            }
            else if (year < 38)
            {
                r.Year = year + 100;
            }
            else
            {
                return false;
            }

            if (!hasNowTm)
            {
                return true;
            }

            long specified = TmToTimeT(in r);

            // Refuse timestamps more than ten days in the future, whether they are commit or author times
            if (now + (10 * 24 * 3600) < specified)
            {
                return false;
            }

            tm.Mon = r.Mon;
            tm.MDay = r.MDay;

            if (year != -1)
            {
                tm.Year = r.Year;
            }

            return true;
        }

        return false;
    }

    private static int MatchMultiNumber(ulong num, char c, char[] date, int pos, int end, ref Tm tm, Context ctx)
    {
        long num2 = StrToL(date, end + 1, out end);
        long num3 = -1;

        if (date[end] == c && IsDigit(date[end + 1]))
        {
            num3 = StrToL(date, end + 1, out end);
        }

        // Time? Date?
        switch (c)
        {
            case ':':
                if (num3 < 0)
                {
                    num3 = 0;
                }

                if (num < 25 && num2 >= 0 && num2 < 60 && num3 >= 0 && num3 <= 60)
                {
                    tm.Hour = (int)num;
                    tm.Min = (int)num2;
                    tm.Sec = (int)num3;
                    break;
                }

                return 0;

            case '-':
            case '/':
            case '.':
            {
                long now = ctx.Now;
                bool refuseFuture = GmTime(now, out var nowTm);

                int n1 = unchecked((int)num), n2 = unchecked((int)num2), n3 = unchecked((int)num3);

                if (num > 70)
                {
                    // yyyy-mm-dd?
                    if (IsDate(n1, n2, n3, refuseFuture, in nowTm, now, ref tm))
                    {
                        break;
                    }

                    // yyyy-dd-mm?
                    if (IsDate(n1, n3, n2, refuseFuture, in nowTm, now, ref tm))
                    {
                        break;
                    }
                }

                // dd.mm.yy[yy] is the usual form in Eastern Europe, so mm/dd/yy[yy] only takes precedence when the separator is not '.'
                if (c != '.' && IsDate(n3, n1, n2, refuseFuture, in nowTm, now, ref tm))
                {
                    break;
                }

                // dd.mm.yy[yy], or the less usual dd/mm/yy[yy]
                if (IsDate(n3, n2, n1, refuseFuture, in nowTm, now, ref tm))
                {
                    break;
                }

                // Funny European mm.dd.yy
                if (c == '.' && IsDate(n3, n1, n2, refuseFuture, in nowTm, now, ref tm))
                {
                    break;
                }

                return 0;
            }
        }

        return end - pos;
    }

    // Has any part of the time or date been filled in yet? Unset parts are negative, so this checks that all of them
    // still are.
    private static bool NoDate(in Tm tm)
    {
        return (tm.Year & tm.Mon & tm.MDay & tm.Hour & tm.Min & tm.Sec) < 0;
    }

    // A digit was seen: a time, a year or a date?
    private static int MatchDigit(char[] date, int pos, ref Tm tm, ref int offset, ref bool tmGmt, Context ctx)
    {
        ulong num = StrToUL(date, pos, out int end);

        // Seconds since 1970? Any number with more than 8 digits is read that way, so that 20070606 can still be a YYYYMMDD date.
        if (num >= 100000000 && NoDate(in tm))
        {
            if (GmTime(unchecked((long)num), out var gm))
            {
                tm = gm;
                tmGmt = true;
                return end - pos;
            }
        }

        // Special formats: num[-.:/]num[same]num
        switch (date[end])
        {
            case ':':
            case '.':
            case '/':
            case '-':
                if (IsDigit(date[end + 1]))
                {
                    int match = MatchMultiNumber(num, date[end], date, pos, end, ref tm, ctx);

                    if (match != 0)
                    {
                        return match;
                    }
                }

                break;
        }

        // No special format matched, so guess what the number means from its digit count.
        int n = 0;

        do
        {
            n++;
        }
        while (IsDigit(date[pos + n]));

        // Four-digit year or a timezone?
        if (n == 4)
        {
            if (num <= 1400 && offset == -1)
            {
                uint minutes = (uint)(num % 100);
                uint hours = (uint)(num / 100);
                offset = (int)((hours * 60) + minutes);
            }
            else if (num > 1900 && num < 2100)
            {
                tm.Year = (int)num - 1900;
            }

            return n;
        }

        // Other numbers are ignored: 4-digit years were handled above, and days and months have one or two digits.
        if (n > 2)
        {
            return n;
        }

        // A number that can be a day of the month is taken as one, unless a day is already set. So 05 is always "mday 5",
        // and 01 Apr 05 parses as "April 1st, 2005".
        if (num > 0 && num < 32 && tm.MDay < 0)
        {
            tm.MDay = (int)num;
            return n;
        }

        // Two-digit year?
        if (n == 2 && tm.Year < 0)
        {
            if (num < 10 && tm.MDay >= 0)
            {
                tm.Year = (int)num + 100;
                return n;
            }

            if (num >= 70)
            {
                tm.Year = (int)num;
                return n;
            }
        }

        if (num > 0 && num < 13 && tm.Mon < 0)
        {
            tm.Mon = (int)num - 1;
        }

        return n;
    }

    private static int MatchTz(char[] date, int pos, ref int offp)
    {
        int hour = unchecked((int)StrToUL(date, pos + 1, out int end));
        int n = end - (pos + 1);
        int min = 0;

        if (n == 4)
        {
            // hhmm
            min = hour % 100;
            hour /= 100;
        }
        else if (n != 2)
        {
            min = 99; // random stuff
        }
        else if (date[end] == ':')
        {
            // hh:mm?
            min = unchecked((int)StrToUL(date, end + 1, out end));

            if (end - (pos + 1) != 5)
            {
                min = 99; // random stuff
            }
        } // otherwise we parsed "hh"

        // Reject implausible values. Some zones are at UTC+14, so the hour only has to be under 24. Offsets are not required
        // to be multiples of 15 minutes (UTC+5:45 exists).
        if (min < 60 && hour < 24)
        {
            int offset = (hour * 60) + min;

            if (date[pos] == '-')
            {
                offset = -offset;
            }

            offp = offset;
        }

        return end - pos;
    }

    // Parses a string like "0 +0000" as a timestamp near the epoch, but only when it isn't part of a longer string.
    private static bool MatchObjectHeaderDate(char[] date, int pos, out long timestamp, out int offset)
    {
        timestamp = 0;
        offset = 0;

        if (date[pos] < '0' || '9' <= date[pos])
        {
            return false;
        }

        ulong stamp = StrToUL(date, pos, out int end);

        if (date[end] != ' ' || stamp == ulong.MaxValue || (date[end + 1] != '+' && date[end + 1] != '-'))
        {
            return false;
        }

        pos = end + 2;
        int ofs = unchecked((int)StrToL(date, pos, out end));

        if ((date[end] != '\0' && date[end] != '\n') || end != pos + 4)
        {
            return false;
        }

        ofs = (ofs / 100 * 60) + (ofs % 100);

        if (date[pos - 1] == '-')
        {
            ofs = -ofs;
        }

        timestamp = unchecked((long)stamp);
        offset = ofs;
        return true;
    }

    private static bool ParseDateBasic(char[] date, Context ctx, out long timestamp, out int offset)
    {
        Tm tm = default;
        tm.Year = -1;
        tm.Mon = -1;
        tm.MDay = -1;
        tm.IsDst = -1;
        tm.Hour = -1;
        tm.Min = -1;
        tm.Sec = -1;
        offset = -1;
        bool tmGmt = false;

        // Only sets the timestamp and offset on success
        if (date[0] == '@' && MatchObjectHeaderDate(date, 1, out long headerTimestamp, out int headerOffset))
        {
            timestamp = headerTimestamp;
            offset = headerOffset;
            return true; // success
        }

        int pos = 0;

        for (;;)
        {
            int match = 0;
            char c = date[pos];

            // Stop at end of string or newline
            if (c is '\0' or '\n')
            {
                break;
            }

            if (IsAlpha(c))
            {
                match = MatchAlpha(date, pos, ref tm, ref offset);
            }
            else if (IsDigit(c))
            {
                match = MatchDigit(date, pos, ref tm, ref offset, ref tmGmt, ctx);
            }
            else if (c is '-' or '+' && IsDigit(date[pos + 1]))
            {
                match = MatchTz(date, pos, ref offset);
            }

            if (match == 0)
            {
                // BAD
                match = 1;
            }

            pos += match;
        }

        // mktime uses local timezone
        timestamp = TmToTimeT(in tm);

        if (offset == -1)
        {
            offset = (int)((timestamp - MkTime(in tm, ctx)) / 60);
        }

        if (timestamp == -1)
        {
            return false;
        }

        if (!tmGmt)
        {
            timestamp -= offset * 60L;
        }

        return true; // success
    }

    // Relative update, like "2 days ago". If the time isn't set yet, it is taken from the current time.
    private static long UpdateTm(ref Tm tm, in Tm now, ulong sec, Context ctx)
    {
        if (tm.MDay < 0)
        {
            tm.MDay = now.MDay;
        }

        if (tm.Mon < 0)
        {
            tm.Mon = now.Mon;
        }

        if (tm.Year < 0)
        {
            tm.Year = now.Year;

            if (tm.Mon > now.Mon)
            {
                tm.Year--;
            }
        }

        // Unsigned arithmetic, which wraps around on overflow
        long n = unchecked(MkTime(in tm, ctx) - (long)sec);

        LocalTime(n, ctx, out tm);
        return n;
    }

    private static void DateNow(ref Tm tm, ref Tm now, ref int num, Context ctx)
    {
        UpdateTm(ref tm, in now, 0, ctx);
    }

    private static void DateYesterday(ref Tm tm, ref Tm now, ref int num, Context ctx)
    {
        UpdateTm(ref tm, in now, 24 * 60 * 60, ctx);
    }

    private static void DateAtHour(ref Tm tm, ref Tm now, int hour, Context ctx)
    {
        if (tm.Hour < hour)
        {
            int unused = 0;
            DateYesterday(ref tm, ref now, ref unused, ctx);
        }

        tm.Hour = hour;
        tm.Min = 0;
        tm.Sec = 0;
    }

    private static void DateMidnight(ref Tm tm, ref Tm now, ref int num, Context ctx)
    {
        DateAtHour(ref tm, ref now, 0, ctx);
    }

    private static void DateNoon(ref Tm tm, ref Tm now, ref int num, Context ctx)
    {
        DateAtHour(ref tm, ref now, 12, ctx);
    }

    private static void DateTea(ref Tm tm, ref Tm now, ref int num, Context ctx)
    {
        DateAtHour(ref tm, ref now, 17, ctx);
    }

    private static void DatePm(ref Tm tm, ref Tm now, ref int num, Context ctx)
    {
        int n = num;
        num = 0;

        int hour = tm.Hour;

        if (n != 0)
        {
            hour = n;
            tm.Min = 0;
            tm.Sec = 0;
        }

        tm.Hour = (hour % 12) + 12;
    }

    private static void DateAm(ref Tm tm, ref Tm now, ref int num, Context ctx)
    {
        int n = num;
        num = 0;

        int hour = tm.Hour;

        if (n != 0)
        {
            hour = n;
            tm.Min = 0;
            tm.Sec = 0;
        }

        tm.Hour = hour % 12;
    }

    private static void DateNever(ref Tm tm, ref Tm now, ref int num, Context ctx)
    {
        LocalTime(0, ctx, out tm);
    }

    private static int ApproxidateAlpha(char[] date, int pos, ref Tm tm, ref Tm now, ref int num, ref bool touched, Context ctx)
    {
        int end = pos;

        while (IsAlpha(date[++end]))
        {
            // scan to non-alpha
        }

        for (int i = 0; i < 12; i++)
        {
            int match = MatchString(date, pos, MonthNames[i]);

            if (match >= 3)
            {
                tm.Mon = i;
                touched = true;
                return end;
            }
        }

        foreach (var (name, fn) in Special)
        {
            if (MatchString(date, pos, name) == StrLen(name))
            {
                fn(ref tm, ref now, ref num, ctx);
                touched = true;
                return end;
            }
        }

        if (num == 0)
        {
            for (int i = 1; i < 11; i++)
            {
                if (MatchString(date, pos, NumberName[i]) == StrLen(NumberName[i]))
                {
                    num = i;
                    touched = true;
                    return end;
                }
            }

            if (MatchString(date, pos, "last") == 4)
            {
                num = 1;
                touched = true;
            }

            return end;
        }

        foreach (var (type, length) in TypeLen)
        {
            if (MatchString(date, pos, type) >= StrLen(type) - 1)
            {
                UpdateTm(ref tm, in now, unchecked((ulong)length * (ulong)(long)num), ctx);
                num = 0;
                touched = true;
                return end;
            }
        }

        for (int i = 0; i < 7; i++)
        {
            int match = MatchString(date, pos, WeekdayNames[i]);

            if (match >= 3)
            {
                int n = num - 1;
                num = 0;

                int diff = tm.WDay - i;

                if (diff <= 0)
                {
                    n++;
                }

                diff = unchecked(diff + (7 * n));

                UpdateTm(ref tm, in now, unchecked((ulong)(long)(diff * 24 * 60 * 60)), ctx);
                touched = true;
                return end;
            }
        }

        if (MatchString(date, pos, "months") >= 5)
        {
            UpdateTm(ref tm, in now, 0, ctx); // fill in date fields if needed

            int n = tm.Mon - num;
            num = 0;

            while (n < 0)
            {
                n += 12;
                tm.Year--;
            }

            tm.Mon = n;
            touched = true;
            return end;
        }

        if (MatchString(date, pos, "years") >= 4)
        {
            UpdateTm(ref tm, in now, 0, ctx); // fill in date fields if needed
            tm.Year -= num;
            num = 0;
            touched = true;
            return end;
        }

        return end;
    }

    private static int ApproxidateDigit(char[] date, int pos, ref Tm tm, ref int num, Context ctx)
    {
        ulong number = StrToUL(date, pos, out int end);

        switch (date[end])
        {
            case ':':
            case '.':
            case '/':
            case '-':
                if (IsDigit(date[end + 1]))
                {
                    int match = MatchMultiNumber(number, date[end], date, pos, end, ref tm, ctx);

                    if (match != 0)
                    {
                        return pos + match;
                    }
                }

                break;
        }

        // Zero padding is accepted only for short numbers ("Dec 02", not "Dec 0002").
        if (date[pos] != '0' || end - pos <= 2)
        {
            num = unchecked((int)number);
        }

        return end;
    }

    // Is a number pending at the end, or does a new one start? Assume a day of the month, as in "Dec 6, 1992".
    private static void PendingNumber(ref Tm tm, ref int num)
    {
        int number = num;

        if (number != 0)
        {
            num = 0;

            if (tm.MDay < 0 && number < 32)
            {
                tm.MDay = number;
            }
            else if (tm.Mon < 0 && number < 13)
            {
                tm.Mon = number - 1;
            }
            else if (tm.Year < 0)
            {
                if (number > 1969 && number < 2100)
                {
                    tm.Year = number - 1900;
                }
                else if (number > 69 && number < 100)
                {
                    tm.Year = number;
                }
                else if (number < 38)
                {
                    tm.Year = 100 + number;
                }
                // We mess up for number = 00 ?
            }
        }
    }

    private static long ApproxidateStr(char[] date, Context ctx, out bool error)
    {
        int number = 0;
        bool touched = false;

        LocalTime(ctx.Now, ctx, out var tm);
        var now = tm;

        tm.Year = -1;
        tm.Mon = -1;
        tm.MDay = -1;

        int pos = 0;

        for (;;)
        {
            char c = date[pos];

            if (c == '\0')
            {
                break;
            }

            pos++;

            if (IsDigit(c))
            {
                PendingNumber(ref tm, ref number);
                pos = ApproxidateDigit(date, pos - 1, ref tm, ref number, ctx);
                touched = true;
                continue;
            }

            if (IsAlpha(c))
            {
                pos = ApproxidateAlpha(date, pos - 1, ref tm, ref now, ref number, ref touched, ctx);
            }
        }

        PendingNumber(ref tm, ref number);

        error = !touched;
        return UpdateTm(ref tm, in now, 0, ctx);
    }
}
