using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Tests.Date;

/// <summary>
/// Date parsing tests: git's t0006-date.sh cases and others, in several time zones, at a fixed "now",
/// compared against recorded expectations (see <see cref="GitDateNativeExpectations"/>).
/// </summary>
public class GitDateTests
{
    [Fact]
    public void Overflow()
    {
        Assert.True(GitDate.TryParse("2038-1-1", out long d2038));
        Assert.True(GitDate.TryParse("2039-1-1", out long d2039));
        Assert.True(d2038 < d2039);
    }

    [Fact]
    public void InvalidDate()
    {
        Assert.False(GitDate.TryParse("", out _));
        Assert.False(GitDate.TryParse("NEITHER_INTEGER_NOR_DATETIME", out _));
    }

    [Fact]
    public void Offset()
    {
        Assert.True(GitDate.TryOffsetParse("1970-1-1 01:00:00+03", out _, out int offset));
        Assert.Equal(3 * 60, offset);
    }

    public static TheoryData<string, long> Environments()
    {
        var data = new TheoryData<string, long>();

        foreach (var (zone, now) in GitDateNativeExpectations.Cases.Select(c => (c.TimeZone, c.Now)).Distinct())
        {
            data.Add(zone, now);
        }

        return data;
    }

    // Known difference: instants before a zone's first transition use its local mean time offset. The expected
    // results keep that offset to the second (America/Los_Angeles is -7:52:58), but TimeZoneInfo rounds it to
    // whole minutes. Only dates before about 1900 are affected; this input lands millions of years in the past.
    private static readonly HashSet<string> SubMinuteLocalMeanTime = ["100000000000 days ago"];

    [Theory]
    [MemberData(nameof(Environments))]
    public void MatchesNative(string timeZone, long now)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZone);
        var mismatches = new List<string>();

        foreach (var c in GitDateNativeExpectations.Cases.Where(c => c.TimeZone == timeZone && c.Now == now))
        {
            bool success = GitDate.TryOffsetParse(c.Input, now, zone, out long timestamp, out int offset);

            if (timeZone != "UTC" && SubMinuteLocalMeanTime.Contains(c.Input))
            {
                Assert.Equal(c.ReturnCode == 0, success);
                Assert.InRange(timestamp, c.Timestamp - 60, c.Timestamp + 60);
                continue;
            }

            if (success != (c.ReturnCode == 0) || timestamp != c.Timestamp || offset != c.Offset)
            {
                mismatches.Add($"'{c.Input}': expected ({c.ReturnCode == 0}, {c.Timestamp}, {c.Offset}), got ({success}, {timestamp}, {offset})");
            }
        }

        Assert.True(mismatches.Count == 0, string.Join('\n', mismatches));
    }
}
