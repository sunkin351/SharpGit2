namespace SharpGit2.Managed.Tests.UtilityTests;

/// <summary>
/// Tests of <c>Utilities.TryParseInt32</c> and <c>TryParseInt64</c>. The span's length is the input length.
/// </summary>
public sealed class StrtolTests
{
    private static void AssertL32Parses(string input, int expected, int numberBase)
    {
        Assert.True(Utilities.TryParseInt32(input, out int value, out _, numberBase), input);
        Assert.Equal(expected, value);
    }

    private static void AssertL32Fails(string input, int numberBase) =>
        Assert.False(Utilities.TryParseInt32(input, out _, out _, numberBase), input);

    private static void AssertL64Parses(string input, long expected, int numberBase)
    {
        Assert.True(Utilities.TryParseInt64(input, out long value, out _, numberBase), input);
        Assert.Equal(expected, value);
    }

    private static void AssertL64Fails(string input, int numberBase) =>
        Assert.False(Utilities.TryParseInt64(input, out _, out _, numberBase), input);

    [Fact]
    public void Int32()
    {
        AssertL32Parses("123", 123, 10);
        AssertL32Parses("  +123 ", 123, 10);
        AssertL32Parses("  -123 ", -123, 10);
        AssertL32Parses("  +2147483647 ", 2147483647, 10);
        AssertL32Parses("  -2147483648 ", -2147483648, 10);
        AssertL32Parses("A", 10, 16);
        AssertL32Parses("1x1", 1, 10);

        AssertL32Fails("", 10);
        AssertL32Fails("a", 10);
        AssertL32Fails("x10x", 10);
        AssertL32Fails("  2147483657 ", 10);
        AssertL32Fails("  -2147483657 ", 10);
    }

    [Fact]
    public void Int64()
    {
        AssertL64Parses("123", 123, 10);
        AssertL64Parses("  +123 ", 123, 10);
        AssertL64Parses("  -123 ", -123, 10);
        AssertL64Parses("  +2147483647 ", 2147483647, 10);
        AssertL64Parses("  -2147483648 ", -2147483648, 10);
        AssertL64Parses("  2147483657 ", 2147483657, 10);
        AssertL64Parses("  -2147483657 ", -2147483657, 10);
        AssertL64Parses(" 9223372036854775807  ", long.MaxValue, 10);
        AssertL64Parses("   -9223372036854775808  ", long.MinValue, 10);
        AssertL64Parses("   0x7fffffffffffffff  ", long.MaxValue, 16);
        AssertL64Parses("   -0x8000000000000000   ", long.MinValue, 16);
        AssertL64Parses("1a", 26, 16);
        AssertL64Parses("1A", 26, 16);

        AssertL64Fails("", 10);
        AssertL64Fails("a", 10);
        AssertL64Fails("x10x", 10);
        AssertL64Fails("0x8000000000000000", 16);
        AssertL64Fails("-0x8000000000000001", 16);
    }

    [Fact]
    public void BaseAutodetection()
    {
        AssertL64Parses("0", 0, 0);
        AssertL64Parses("00", 0, 0);
        AssertL64Parses("0x", 0, 0);
        AssertL64Parses("0foobar", 0, 0);
        AssertL64Parses("07", 7, 0);
        AssertL64Parses("017", 15, 0);
        AssertL64Parses("0x8", 8, 0);
        AssertL64Parses("0x18", 24, 0);
    }

    [Fact]
    public void BufferLengthWithAutodetectionTruncates()
    {
        Assert.True(Utilities.TryParseInt64("011".AsSpan(0, 2), out long i64, out _, 0));
        Assert.Equal(1, i64);
        Assert.True(Utilities.TryParseInt64("0x11".AsSpan(0, 3), out i64, out _, 0));
        Assert.Equal(1, i64);
    }

    [Fact]
    public void BufferLengthTruncates()
    {
        Assert.True(Utilities.TryParseInt32("11".AsSpan(0, 1), out int i32, out _, 10));
        Assert.Equal(1, i32);

        Assert.True(Utilities.TryParseInt64("11".AsSpan(0, 1), out long i64, out _, 10));
        Assert.Equal(1, i64);
    }

    [Fact]
    public void BufferLengthWithLeadingWsTruncates()
    {
        Assert.False(Utilities.TryParseInt64(" 1".AsSpan(0, 1), out long i64, out _, 10));

        Assert.True(Utilities.TryParseInt64(" 11".AsSpan(0, 2), out i64, out _, 10));
        Assert.Equal(1, i64);
    }

    [Fact]
    public void BufferLengthWithLeadingSignTruncates()
    {
        Assert.False(Utilities.TryParseInt64("-1".AsSpan(0, 1), out long i64, out _, 10));

        Assert.True(Utilities.TryParseInt64("-11".AsSpan(0, 2), out i64, out _, 10));
        Assert.Equal(-1, i64);
    }

    // The Try methods report failure without a message, so only the failure is
    // left to check
    [Fact]
    public void ErrorMessageCutsOff()
    {
        AssertL32Fails("2147483657foobar", 10);
    }
}
