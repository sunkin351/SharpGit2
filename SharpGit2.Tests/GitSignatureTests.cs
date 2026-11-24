using System.Text;

namespace SharpGit2.Managed.Tests;

public class GitSignatureTests
{
    [Fact]
    public void SignatureParse()
    {
        Assert.True(GitSignature.TryParse("X <xyz@gmail.com>", out GitSignature sig1));
        Assert.Equal("X", sig1.Name);
        Assert.Equal("xyz@gmail.com", sig1.Email);
        Assert.Equal(DateTimeOffset.UnixEpoch, sig1.When); // no time is time 0

        Assert.False(GitSignature.TryParse("X<xyz@gmail.com>", out _));
        Assert.False(GitSignature.TryParse("X <xyz@gmail.com>5000000", out _));
        Assert.False(GitSignature.TryParse("X <xyz@gmail.com>5000000+0700", out _));
        Assert.False(GitSignature.TryParse("X <xyz@gmail.com> 5000000+0700", out _));
        Assert.False(GitSignature.TryParse("X <xyz@gmail.com>5000000 +0700", out _));

        sig1 = GitSignature.Now(sig1.Name, sig1.Email);

        string? sigString = sig1.ToString();
        Assert.Matches(@"[^<>]+<[^<>]+>(\s+\d+(\s+[+-]\d{4})?)?", sigString);

        Assert.True(GitSignature.TryParse(sigString, out GitSignature sig2));
        Assert.Equal(sig1.Name, sig2.Name);
        Assert.Equal(sig1.Email, sig2.Email);
        Assert.Equal(sig1.When.ToUnixTimeSeconds(), sig2.When.ToUnixTimeSeconds());
        Assert.Equal(sig1.When.TotalOffsetMinutes, sig2.When.TotalOffsetMinutes);

        Assert.True(GitSignature.TryParse("X <xyz@gmail.com> 5000000", out sig1));
        Assert.Equal(5000000, sig1.When.ToUnixTimeSeconds());
        Assert.Equal(0, sig1.When.TotalOffsetMinutes);
    }
    
    [Fact]
    public void MaxDateTimeOffsetTest()
    {
        var sig = new GitSignature("John Doe", "john_doe@unknown.net", DateTimeOffset.MaxValue);

        string sigStr = sig.ToString();
        
        Assert.True(GitSignature.TryParse(sigStr, out GitSignature sig2));
        
        Assert.Equal(sig.Name, sig2.Name);
        Assert.Equal(sig.Email, sig2.Email);
        Assert.Equal(sig.When.ToUnixTimeSeconds(), sig2.When.ToUnixTimeSeconds());
    }

    // ---- Lenient parsing of stored signatures ----

    [Theory(DisplayName = "Stored signatures: parsed as leniently as libgit2 does")]
    [InlineData("Vicent Marti <tanoku@gmail.com> 12345 ", "Vicent Marti", "tanoku@gmail.com", 12345, 0)]
    [InlineData("Vicent Marti <> 12345 ", "Vicent Marti", "", 12345, 0)]
    [InlineData("Vicent Marti <tanoku@gmail.com> 231301 +1020", "Vicent Marti", "tanoku@gmail.com", 231301, 620)]
    [InlineData("Vicent Marti with an outrageously long name which will probably overflow the buffer <tanoku@gmail.com> 12345 ", "Vicent Marti with an outrageously long name which will probably overflow the buffer", "tanoku@gmail.com", 12345, 0)]
    [InlineData("Vicent Marti <tanoku@gmail.com> 123456 +0000 ", "Vicent Marti", "tanoku@gmail.com", 123456, 0)]
    [InlineData("Vicent Marti <tanoku@gmail.com> 123456 +0100 ", "Vicent Marti", "tanoku@gmail.com", 123456, 60)]
    [InlineData("Vicent Marti <tanoku@gmail.com> 123456 -0100 ", "Vicent Marti", "tanoku@gmail.com", 123456, -60)]
    [InlineData("<tanoku@gmail.com> 123456 -0100 ", "", "tanoku@gmail.com", 123456, -60)]
    [InlineData(" <tanoku@gmail.com> 123456 -0100 ", "", "tanoku@gmail.com", 123456, -60)]
    [InlineData("  <tanoku@gmail.com> 123456 -0100 ", "", "tanoku@gmail.com", 123456, -60)]
    [InlineData("Vicent Marti <> 123456 -0100 ", "Vicent Marti", "", 123456, -60)]
    [InlineData("Vicent Marti < > 123456 -0100 ", "Vicent Marti", "", 123456, -60)]
    [InlineData("<> 123456 -0100 ", "", "", 123456, -60)]
    [InlineData(" <> 123456 -0100 ", "", "", 123456, -60)]
    [InlineData(" < > 123456 -0100 ", "", "", 123456, -60)]
    [InlineData("foo<@bar> 123456 -0100 ", "foo", "@bar", 123456, -60)]
    [InlineData("   foo<@bar> 123456 -0100 ", "foo", "@bar", 123456, -60)]
    [InlineData("<>", "", "", 0, 0)]
    [InlineData("Vicent Marti <tanoku@gmail.com> 123456 -1500 ", "Vicent Marti", "tanoku@gmail.com", 123456, 0)]
    [InlineData("Vicent Marti <tanoku@gmail.com> 123456 +0163 ", "Vicent Marti", "tanoku@gmail.com", 123456, 0)]
    [InlineData("Vicent Marti <tanoku@gmail.com>", "Vicent Marti", "tanoku@gmail.com", 0, 0)]
    [InlineData("Vicent Marti <tanoku@gmail.com> 0 ", "Vicent Marti", "tanoku@gmail.com", 0, 0)]
    [InlineData("Vicent Marti <tanoku@gmail.com> 1234567890 ", "Vicent Marti", "tanoku@gmail.com", 1234567890, 0)]
    [InlineData("Vicent Marti <tanoku@gmail.com> 2147483647 ", "Vicent Marti", "tanoku@gmail.com", 2147483647, 0)]
    [InlineData("Vicent Marti <tanoku@gmail.com> 4294967295 ", "Vicent Marti", "tanoku@gmail.com", 4294967295, 0)]
    [InlineData("Vicent Marti <tanoku@gmail.com> 4294967296 ", "Vicent Marti", "tanoku@gmail.com", 4294967296, 0)]
    [InlineData("Vicent Marti <tanoku@gmail.com> 8589934592 ", "Vicent Marti", "tanoku@gmail.com", 8589934592, 0)]
    // Angle brackets in the name.
    [InlineData("<Yu V. Bin Haacked> <foo@example.com> 1323847743 +0100", "Yu V. Bin Haacked", "foo@example.com", 1323847743, 60)]
    // A truncated timezone, which must not be read past the end of the buffer.
    [InlineData("A <a@example.com> 1461698487 +12", "A", "a@example.com", 1461698487, 12)]
    // Not representable by DateTimeOffset, so shown as the epoch (as git does for overflowing dates).
    [InlineData("A <a@example.com> 99999999999999 +0100", "A", "a@example.com", 0, 0)]
    public void StoredSignaturesParse(string value, string name, string email, long time, int offset)
    {
        Assert.True(GitSignature.TryParseStored(value, out var signature));
        Assert.Equal(name, signature.Name);
        Assert.Equal(email, signature.Email);
        Assert.Equal(time, signature.When.ToUnixTimeSeconds());
        Assert.Equal(offset, signature.When.TotalOffsetMinutes);

        // The UTF-8 path and the allocation-free check agree with the char path.
        byte[] utf8 = Encoding.UTF8.GetBytes(value);
        Assert.True(GitSignature.TryParseStored(utf8, out var fromBytes));
        Assert.Equal(signature, fromBytes);
        Assert.True(GitSignature.CanParseStored(utf8));
    }

    [Theory(DisplayName = "Stored signatures: rejected when libgit2 rejects them")]
    [InlineData("Vicent Marti tanoku@gmail.com> 123456 -0100 ")]
    [InlineData("Vicent Marti 12345 ")]
    [InlineData("Vicent Marti <broken@email 12345 ")]
    [InlineData("Vicent Marti ><")]
    [InlineData("")]
    [InlineData("Vicent Marti <tanoku@gmail.com> garbage")] // invalid Unix timestamp
    [InlineData("Vicent Marti <tanoku@gmail.com> 99999999999999999999")] // overflows a 64-bit integer
    public void StoredSignaturesFail(string value)
    {
        Assert.False(GitSignature.TryParseStored(value, out _));
        Assert.False(GitSignature.CanParseStored(Encoding.UTF8.GetBytes(value)));
    }

    // ---- Strict creation ----

    [Theory(DisplayName = "New signatures: leading and trailing whitespace and crud are trimmed")]
    [InlineData("nulltoken", "emeric.fermas@gmail.com", "  nulltoken ", "   emeric.fermas@gmail.com     ")]
    [InlineData("nulltoken", "emeric.fermas@gmail.com", " \t nulltoken ", "   emeric.fermas@gmail.com  ")]
    [InlineData(".nulltoken", ".emeric.fermas@gmail.com", ".nulltoken", ".emeric.fermas@gmail.com")]
    [InlineData("nulltoken.", "emeric.fermas@gmail.com.", "nulltoken.", "emeric.fermas@gmail.com.")]
    [InlineData("nulltoken", "emeric.fermas@gmail.com", "\"nulltoken\"", "\"emeric.fermas@gmail.com\"")]
    [InlineData("nulltoken w", "emeric.fermas@gmail.com", "nulltoken w;", "emeric.fermas@gmail.com")]
    [InlineData("nulltoken \u263A", "emeric.fermas@gmail.com", "nulltoken \u263A", "emeric.fermas@gmail.com")]
    [InlineData("x", "foo@bar.baz", "x", "foo@bar.baz")]
    [InlineData("xx", "foo@bar.baz", "xx", "foo@bar.baz")]
    public void NewSignaturesAreTrimmed(string expectedName, string expectedEmail, string name, string email)
    {
        var signature = new GitSignature(name, email, DateTimeOffset.FromUnixTimeSeconds(1234567890));

        Assert.Equal(expectedName, signature.Name);
        Assert.Equal(expectedEmail, signature.Email);
    }

    [Theory(DisplayName = "New signatures: angle brackets, newlines, NULs and empty parts are rejected")]
    [InlineData("<Phil Haack", "phil@haack")]
    [InlineData("Phil>Haack", "phil@haack")]
    [InlineData("<Phil Haack>", "phil@haack")]
    [InlineData("Phil Haack", ">phil@haack")]
    [InlineData("Phil Haack", "phil@>haack")]
    [InlineData("Phil Haack", "<phil@haack>")]
    [InlineData("", "emeric.fermas@gmail.com")]
    [InlineData("   ", "emeric.fermas@gmail.com")]
    [InlineData("nulltoken", "")]
    [InlineData("nulltoken", "  ")]
    [InlineData("Phil\nHaack", "phil@haack")]
    [InlineData("Phil Haack", "phil@haack\0")]
    public void InvalidNewSignaturesAreRejected(string name, string email)
    {
        Assert.Throws<ArgumentException>(() => new GitSignature(name, email, DateTimeOffset.FromUnixTimeSeconds(1234567890)));
    }

    // ---- Strict parsing of user input (git fsck rules) ----

    [Theory(DisplayName = "TryParse: rejects signatures that git fsck would reject, without throwing")]
    [InlineData("<Yu V. Bin Haacked> <foo@example.com> 1323847743 +0100")] // missingNameBeforeEmail
    [InlineData("Na>me <a@b.c> 1 +0000")] // badName
    [InlineData("Name <a<b.c> 1 +0000")] // badEmail
    [InlineData("Name <> 1 +0000")] // empty email
    [InlineData("Name <a@b.c> 01 +0000")] // zeroPaddedDate
    [InlineData("Name <a@b.c> 1 +00000")] // badTimezone
    [InlineData("Name <a@b.c> 1 +1500")] // an impossible timezone
    [InlineData("Name <a@b.c> 1 0000")]
    [InlineData("Name <a@b.c> 99999999999999999999")] // overflows
    [InlineData("Name <a@b.c> 253402300799 +0100")] // the local time is not representable
    [InlineData("Name\nInjected <a@b.c>")]
    public void StrictParseRejects(string value)
    {
        Assert.False(GitSignature.TryParse(value, out _));
        Assert.False(GitSignature.TryParse(Encoding.UTF8.GetBytes(value), out _));
    }

    [Fact(DisplayName = "TryParse: accepts and trims well-formed signatures")]
    public void StrictParseAccepts()
    {
        Assert.True(GitSignature.TryParse("  Jane Doe;  <jane@example.com> 0 -0130", out var signature));
        Assert.Equal("Jane Doe", signature.Name);
        Assert.Equal("jane@example.com", signature.Email);
        Assert.Equal(0, signature.When.ToUnixTimeSeconds());
        Assert.Equal(-90, signature.When.TotalOffsetMinutes);
    }

    // ---- What may be written into new objects ----

    [Fact(DisplayName = "Writing: signatures read leniently must still pass the strict rules to be written")]
    public void LenientSignaturesAreNotWritable()
    {
        Assert.True(GitSignature.TryParseStored("a<b <c@d> 1 +0000", out var withBracket));
        Assert.Equal("a<b", withBracket.Name);
        Assert.Throws<ArgumentException>(() => withBracket.ThrowIfNotWritable("signature"));

        Assert.True(GitSignature.TryParseStored("<> 1 +0000", out var empty));
        Assert.Throws<ArgumentException>(() => empty.ThrowIfNotWritable("signature"));

        // A leniently read signature that is fine on its own terms can be reused.
        Assert.True(GitSignature.TryParseStored("<Yu V. Bin Haacked> <foo@example.com> 1323847743 +0100", out var haacked));
        haacked.ThrowIfNotWritable("signature");
    }

    [Fact(DisplayName = "Writing: uninitialized signatures are rejected")]
    public void UninitializedSignaturesAreNotWritable()
    {
        Assert.Throws<ArgumentException>(() => default(GitSignature).ThrowIfNotWritable("signature"));
    }

    [Fact(DisplayName = "Constructor: times before 1970 are rejected, and the default time is the Unix epoch")]
    public void TimesBeforeEpochAreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new GitSignature("Name", "a@b.c", new DateTimeOffset(1969, 12, 31, 0, 0, 0, TimeSpan.Zero)));

        var defaulted = new GitSignature("Name", "a@b.c");
        Assert.Equal(DateTimeOffset.UnixEpoch, defaulted.When);
        defaulted.ThrowIfNotWritable("signature");
    }

    // ---- Formatting ----

    [Theory(DisplayName = "TryFormat: the UTF-8 overload produces the same text as the char overload")]
    [InlineData("", 0)]
    [InlineData("tc", 0)]
    [InlineData("tc", 90)]
    [InlineData("tc", -330)]
    public void Utf8FormatMatchesCharFormat(string format, int offsetMinutes)
    {
        var signature = new GitSignature(
            "Jöhn \u263A Doe",
            "john@example.com",
            DateTimeOffset.FromUnixTimeSeconds(1700000000).ToOffset(TimeSpan.FromMinutes(offsetMinutes)));

        Span<char> chars = stackalloc char[128];
        Assert.True(signature.TryFormat(chars, out int charsWritten, format));

        Span<byte> bytes = stackalloc byte[128];
        Assert.True(signature.TryFormat(bytes, out int bytesWritten, format));

        Assert.Equal(chars[..charsWritten].ToString(), Encoding.UTF8.GetString(bytes[..bytesWritten]));
    }

    [Theory(DisplayName = "Formatting with \"tc\" always writes the timezone, including +0000")]
    [InlineData(0, "+0000")]
    [InlineData(90, "+0130")]
    [InlineData(-330, "-0530")]
    [InlineData(-30, "-0030")]
    public void TimecodeFormatAlwaysIncludesTimezone(int offsetMinutes, string timezone)
    {
        var signature = new GitSignature(
            "John Doe",
            "john@example.com",
            DateTimeOffset.FromUnixTimeSeconds(1700000000).ToOffset(TimeSpan.FromMinutes(offsetMinutes)));

        string expected = $"John Doe <john@example.com> 1700000000 {timezone}";

        Span<char> chars = stackalloc char[128];
        Assert.True(signature.TryFormat(chars, out int charsWritten, "tc"));
        Assert.Equal(expected, chars[..charsWritten].ToString());

        Span<byte> bytes = stackalloc byte[128];
        Assert.True(signature.TryFormat(bytes, out int bytesWritten, "tc"));
        Assert.Equal(expected, Encoding.UTF8.GetString(bytes[..bytesWritten]));

        Assert.Equal(expected, signature.ToString());
        Assert.Equal(expected, signature.ToString("tc", null));
        Assert.Equal("John Doe <john@example.com>", signature.ToString(false));
    }

    [Fact(DisplayName = "TryFormat: the UTF-8 overload reports a buffer that is too small")]
    public void Utf8FormatBufferTooSmall()
    {
        var signature = new GitSignature("John Doe", "john@example.com", DateTimeOffset.FromUnixTimeSeconds(1700000000));

        Span<byte> bytes = stackalloc byte[10];
        Assert.False(signature.TryFormat(bytes, out int written, "tc"));
        Assert.Equal(0, written);
    }
}
