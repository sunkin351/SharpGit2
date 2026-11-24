using System.Text;

namespace SharpGit2.Managed.Tests.UtilityTests;

/// <summary>
/// <c>Utilities.TryParseInt64</c> / <c>TryParseInt32</c>. Every case runs against both the UTF-16 and the UTF-8
/// overload, which must agree.
/// </summary>
public class UtilityTests_TryParseInt64
{
    [Theory]
    [InlineData("0", 0, 0, 1)]
    [InlineData("42", 0, 42, 2)]
    [InlineData("+42", 0, 42, 3)]
    [InlineData("-42", 0, -42, 3)]
    [InlineData("  \t-7 rest", 0, -7, 5)]
    [InlineData("-1", 10, -1, 2)]
    [InlineData("0x1F", 0, 31, 4)]
    [InlineData("-0x10", 0, -16, 5)]
    [InlineData("0777", 0, 511, 4)]
    [InlineData("-0777", 8, -511, 5)]
    [InlineData("ff", 16, 255, 2)]
    [InlineData("12abc", 10, 12, 2)]
    [InlineData("9223372036854775807", 10, long.MaxValue, 19)]
    [InlineData("-9223372036854775808", 10, long.MinValue, 20)]
    [InlineData("-0x8000000000000000", 0, long.MinValue, 19)]
    public void Parses(string input, int numberBase, long expected, int expectedConsumed)
    {
        Assert.True(Utilities.TryParseInt64(input, out long value, out int consumed, numberBase));
        Assert.Equal(expected, value);
        Assert.Equal(expectedConsumed, consumed);

        Assert.True(Utilities.TryParseInt64(Encoding.UTF8.GetBytes(input), out value, out consumed, numberBase));
        Assert.Equal(expected, value);
        Assert.Equal(expectedConsumed, consumed);
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("   ", 0)]
    [InlineData("-", 0)]
    [InlineData("+", 0)]
    [InlineData("- 1", 0)]
    [InlineData("abc", 10)]
    [InlineData("9223372036854775808", 10)]
    [InlineData("-9223372036854775809", 10)]
    [InlineData("99999999999999999999", 10)]
    [InlineData("0x8000000000000000", 0)]
    public void Rejects(string input, int numberBase)
    {
        Assert.False(Utilities.TryParseInt64(input, out long value, out int consumed, numberBase));
        Assert.Equal(0, value);
        Assert.Equal(0, consumed);

        Assert.False(Utilities.TryParseInt64(Encoding.UTF8.GetBytes(input), out value, out consumed, numberBase));
        Assert.Equal(0, value);
        Assert.Equal(0, consumed);
    }

    [Theory]
    [InlineData("-1", -1)]
    [InlineData("2147483647", int.MaxValue)]
    [InlineData("-2147483648", int.MinValue)]
    public void Int32Parses(string input, int expected)
    {
        // The index TREE extension stores "-1" as the entry count of an invalidated tree
        Assert.True(Utilities.TryParseInt32(Encoding.UTF8.GetBytes(input), out int value, out _, 10));
        Assert.Equal(expected, value);

        Assert.True(Utilities.TryParseInt32(input, out value, out _, 10));
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData("2147483648")]
    [InlineData("-2147483649")]
    public void Int32RejectsOutOfRange(string input)
    {
        Assert.False(Utilities.TryParseInt32(Encoding.UTF8.GetBytes(input), out _, out _, 10));
        Assert.False(Utilities.TryParseInt32(input, out _, out _, 10));
    }
}
