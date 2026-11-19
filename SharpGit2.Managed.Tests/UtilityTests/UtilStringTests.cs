using System.Text;

using SharpGit2.Managed.Diff;
using SharpGit2.Managed.Index;
using SharpGit2.Managed.Internal;

namespace SharpGit2.Managed.Tests.UtilityTests;

/// <summary>
/// Tests of unquoting, percent decoding, text encodings, UTF-8 and conversions between encodings. Quoting is in
/// DiffPrintTests. Byte inputs are Latin-1 strings here, so that "\377" is one byte.
/// </summary>
public sealed class UtilStringTests
{
    private static string Unquote(string quoted)
    {
        byte[] buffer = Encoding.Latin1.GetBytes(quoted);

        return Encoding.Latin1.GetString(GitPatch.PatchParser.Unquote(buffer));
    }

    [Theory]
    [InlineData("", "\"\"")]
    [InlineData(" ", "\" \"")]
    [InlineData("foo", "\"foo\"")]
    [InlineData("foo bar", "\"foo bar\"")]
    [InlineData("foo\"bar", "\"foo\\\"bar\"")]
    [InlineData("foo\\bar", "\"foo\\\\bar\"")]
    [InlineData("foo\tbar", "\"foo\\tbar\"")]
    [InlineData("\vfoo\tbar\n", "\"\\vfoo\\tbar\\n\"")]
    [InlineData("foo\nbar", "\"foo\\012bar\"")]
    [InlineData("foo\r\nbar", "\"foo\\015\\012bar\"")]
    [InlineData("foo\r\nbar", "\"\\146\\157\\157\\015\\012\\142\\141\\162\"")]
    [InlineData("newline: \n", "\"newline: \\012\"")]
    [InlineData("0xff: \u00ff", "\"0xff: \\377\"")]
    public void UnquoteSucceeds(string expected, string quoted)
    {
        Assert.Equal(expected, Unquote(quoted));
    }

    [Theory]
    [InlineData("no quotes at all")]
    [InlineData("\"no trailing quote")]
    [InlineData("no leading quote\"")]
    [InlineData("\"invalid \\z escape char\"")]
    [InlineData("\"\\q invalid escape char\"")]
    [InlineData("\"invalid escape char \\p\"")]
    [InlineData("\"invalid \\1 escape char \"")]
    [InlineData("\"invalid \\14 escape char \"")]
    [InlineData("\"invalid \\280 escape char\"")]
    [InlineData("\"invalid \\378 escape char\"")]
    [InlineData("\"invalid \\380 escape char\"")]
    [InlineData("\"invalid \\411 escape char\"")]
    [InlineData("\"truncated escape char \\\"")]
    [InlineData("\"truncated escape char \\0\"")]
    [InlineData("\"truncated escape char \\01\"")]
    public void UnquoteFails(string quoted)
    {
        Assert.Throws<GitPatchException>(() => Unquote(quoted));
    }

    [Fact(Skip = "Not ported: git_str_decode_percent (URLs are decoded with System.Uri)")]
    public void PercentDecodeSucceeds()
    {
    }

    [Fact(Skip = "Not ported: git_str_decode_percent (URLs are decoded with System.Uri)")]
    public void PercentIgnoresInvalid()
    {
    }

    [Fact]
    public void Decode()
    {
        Assert.Equal(65UL, GitIndex.DecodeVarint("AB"u8, out int size));
        Assert.Equal(1, size);

        Assert.Equal(267869656UL, GitIndex.DecodeVarint([0xfe, 0xdc, 0xba, (byte)'X', (byte)'Y'], out size));
        Assert.Equal(4, size);

        Assert.Equal(1489279344088UL, GitIndex.DecodeVarint([0xaa, 0xaa, 0xfe, 0xdc, 0xba, (byte)'X', (byte)'Y'], out size));
        Assert.Equal(6, size);

        Assert.Equal(0UL, GitIndex.DecodeVarint([0xaa, 0xaa, 0xaa, 0xaa, 0xaa, 0xaa, 0xaa, 0xfe, 0xdc, 0xba, (byte)'X', (byte)'Y'], out size));
        Assert.Equal(0, size);
    }

    [Fact]
    public void Encode()
    {
        byte[] buf = new byte[100];

        Assert.Equal(1, GitIndex.EncodeVarint(buf, 65));
        Assert.Equal((byte)'A', buf[0]);

        Assert.Equal(1, GitIndex.EncodeVarint(buf.AsSpan(0, 1), 1));
        Assert.Equal(1, buf[0]);

        Assert.Equal(4, GitIndex.EncodeVarint(buf, 267869656));
        Assert.Equal([0xfe, 0xdc, 0xba, (byte)'X'], buf[..4]);

        Assert.Equal(6, GitIndex.EncodeVarint(buf, 1489279344088));
        Assert.Equal([0xaa, 0xaa, 0xfe, 0xdc, 0xba, (byte)'X'], buf[..6]);

        Assert.Equal(-1, GitIndex.EncodeVarint(buf.AsSpan(0, 1), 1489279344088));
    }

    // GitPath.GetUnicodeCharacterLength counts the characters of a UTF-16 string (a surrogate pair is one), so
    // invalid UTF-8 sequences have no counterpart; the valid cases are kept
    [Fact]
    public void CharLength()
    {
        Assert.Equal(0, GitPath.GetUnicodeCharacterLength(""));
        Assert.Equal(1, GitPath.GetUnicodeCharacterLength("$"));
        Assert.Equal(5, GitPath.GetUnicodeCharacterLength("abcde"));
        Assert.Equal(1, GitPath.GetUnicodeCharacterLength("\u00a2"));
        Assert.Equal(2, GitPath.GetUnicodeCharacterLength("$\u00a2"));
        Assert.Equal(1, GitPath.GetUnicodeCharacterLength("\U00010348"));
    }

    private const string Nfc = "\u00c5str\u00f6m";
    private const string Nfd = "A\u030astro\u0308m";

    // There are no high bits set, so the data is left untouched
    [Fact]
    public void Unchanged()
    {
        string data = "Ascii data";

        Assert.Same(data, GitPath.Precompose(data));
    }

    [Fact]
    public void DecomposedToPrecomposed()
    {
        // The converter is used more than once; Precompose has no state to carry between uses
        Assert.Equal(Nfc, GitPath.Precompose(Nfd));
        Assert.Equal(Nfc, GitPath.Precompose(Nfd));
    }

    [Fact]
    public void PrecomposedIsUnmodified()
    {
        Assert.Equal(Nfc, GitPath.Precompose(Nfc));
    }
}
