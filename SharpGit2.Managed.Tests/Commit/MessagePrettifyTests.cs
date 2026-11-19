using System.Buffers;
using System.Text;

namespace SharpGit2.Managed.Tests.Commit;

/// <summary>
/// Tests <see cref="GitMessage.Prettify(string, bool, char)"/>, with the cases of git's t0030-stripspace.sh. Each case
/// also runs through the UTF-8 overload, which must agree.
/// </summary>
public sealed class MessagePrettifyTests
{
    private const string T40 = "A quick brown fox jumps over the lazy do";
    private const string S40 = "                                        ";
    private static readonly string Ttt = string.Concat(Enumerable.Repeat(T40, 10)); // 400
    private static readonly string Sss = string.Concat(Enumerable.Repeat(S40, 10)); // 400

    private static void AssertMessagePrettifying(string expected, string input, bool stripComments)
    {
        Assert.Equal(expected, GitMessage.Prettify(input, stripComments, '#'));

        var output = new ArrayBufferWriter<byte>();
        GitMessage.Prettify(Encoding.UTF8.GetBytes(input), output, stripComments, '#');
        Assert.Equal(expected, Encoding.UTF8.GetString(output.WrittenSpan));
    }

    [Fact]
    public void LongLinesWithoutSpacesShouldBeUnchanged()
    {
        AssertMessagePrettifying(Ttt + "\n", Ttt, false);
        AssertMessagePrettifying(Ttt + Ttt + "\n", Ttt + Ttt, false);
        AssertMessagePrettifying(Ttt + Ttt + Ttt + "\n", Ttt + Ttt + Ttt, false);
        AssertMessagePrettifying(Ttt + Ttt + Ttt + Ttt + "\n", Ttt + Ttt + Ttt + Ttt, false);
    }

    [Fact]
    public void LinesWithSpacesAtTheBeginningShouldBeUnchanged()
    {
        AssertMessagePrettifying(Sss + Ttt + "\n", Sss + Ttt, false);
        AssertMessagePrettifying(Sss + Sss + Ttt + "\n", Sss + Sss + Ttt, false);
        AssertMessagePrettifying(Sss + Sss + Sss + Ttt + "\n", Sss + Sss + Sss + Ttt, false);
    }

    [Fact]
    public void LinesWithIntermediateSpacesShouldBeUnchanged()
    {
        AssertMessagePrettifying(Ttt + Sss + Ttt + "\n", Ttt + Sss + Ttt, false);
        AssertMessagePrettifying(Ttt + Sss + Sss + Ttt + "\n", Ttt + Sss + Sss + Ttt, false);
    }

    [Fact]
    public void ConsecutiveBlankLinesShouldBeUnified()
    {
        AssertMessagePrettifying(Ttt + "\n\n" + Ttt + "\n", Ttt + "\n\n\n\n\n" + Ttt + "\n", false);
        AssertMessagePrettifying(Ttt + Ttt + "\n\n" + Ttt + "\n", Ttt + Ttt + "\n\n\n\n\n" + Ttt + "\n", false);
        AssertMessagePrettifying(Ttt + Ttt + Ttt + "\n\n" + Ttt + "\n", Ttt + Ttt + Ttt + "\n\n\n\n\n" + Ttt + "\n", false);

        AssertMessagePrettifying(Ttt + "\n\n" + Ttt + Ttt + "\n", Ttt + "\n\n\n\n\n" + Ttt + Ttt + "\n", false);
        AssertMessagePrettifying(Ttt + "\n\n" + Ttt + Ttt + Ttt + "\n", Ttt + "\n\n\n\n\n" + Ttt + Ttt + Ttt + "\n", false);

        AssertMessagePrettifying(Ttt + "\n\n" + Ttt + "\n", Ttt + "\n\t\n \n\n  \t\t\n" + Ttt + "\n", false);
        AssertMessagePrettifying(Ttt + Ttt + "\n\n" + Ttt + "\n", Ttt + Ttt + "\n\t\n \n\n  \t\t\n" + Ttt + "\n", false);
        AssertMessagePrettifying(Ttt + Ttt + Ttt + "\n\n" + Ttt + "\n", Ttt + Ttt + Ttt + "\n\t\n \n\n  \t\t\n" + Ttt + "\n", false);

        AssertMessagePrettifying(Ttt + "\n\n" + Ttt + Ttt + "\n", Ttt + "\n\t\n \n\n  \t\t\n" + Ttt + Ttt + "\n", false);
        AssertMessagePrettifying(Ttt + "\n\n" + Ttt + Ttt + Ttt + "\n", Ttt + "\n\t\n \n\n  \t\t\n" + Ttt + Ttt + Ttt + "\n", false);
    }

    [Fact]
    public void OnlyConsecutiveBlankLinesShouldBeCompletelyRemoved()
    {
        AssertMessagePrettifying("", "\n", false);
        AssertMessagePrettifying("", "\n\n\n", false);
        AssertMessagePrettifying("", Sss + "\n" + Sss + "\n" + Sss + "\n", false);
        AssertMessagePrettifying("", Sss + Sss + "\n" + Sss + "\n\n", false);
    }

    [Fact]
    public void ConsecutiveBlankLinesAtTheBeginningShouldBeRemoved()
    {
        AssertMessagePrettifying(Ttt + "\n", "\n" + Ttt + "\n", false);
        AssertMessagePrettifying(Ttt + "\n", "\n\n\n" + Ttt + "\n", false);
        AssertMessagePrettifying(Ttt + Ttt + "\n", "\n\n\n" + Ttt + Ttt + "\n", false);
        AssertMessagePrettifying(Ttt + Ttt + Ttt + "\n", "\n\n\n" + Ttt + Ttt + Ttt + "\n", false);
        AssertMessagePrettifying(Ttt + Ttt + Ttt + Ttt + "\n", "\n\n\n" + Ttt + Ttt + Ttt + Ttt + "\n", false);
        AssertMessagePrettifying(Ttt + "\n", Sss + "\n" + Sss + "\n" + Sss + "\n" + Ttt + "\n", false);
        AssertMessagePrettifying(Ttt + "\n", "\n" + Sss + "\n" + Sss + Sss + "\n" + Ttt + "\n", false);
        AssertMessagePrettifying(Ttt + "\n", Sss + Sss + "\n" + Sss + "\n\n" + Ttt + "\n", false);
        AssertMessagePrettifying(Ttt + "\n", Sss + Sss + Sss + "\n\n\n" + Ttt + "\n", false);
        AssertMessagePrettifying(Ttt + "\n", "\n" + Sss + Sss + Sss + "\n\n" + Ttt + "\n", false);
        AssertMessagePrettifying(Ttt + "\n", "\n\n" + Sss + Sss + Sss + "\n" + Ttt + "\n", false);
    }

    [Fact]
    public void ConsecutiveBlankLinesAtTheEndShouldBeRemoved()
    {
        AssertMessagePrettifying(Ttt + "\n", Ttt + "\n\n", false);
        AssertMessagePrettifying(Ttt + "\n", Ttt + "\n\n\n\n", false);
        AssertMessagePrettifying(Ttt + Ttt + "\n", Ttt + Ttt + "\n\n\n\n", false);
        AssertMessagePrettifying(Ttt + Ttt + Ttt + "\n", Ttt + Ttt + Ttt + "\n\n\n\n", false);
        AssertMessagePrettifying(Ttt + Ttt + Ttt + Ttt + "\n", Ttt + Ttt + Ttt + Ttt + "\n\n\n\n", false);
        AssertMessagePrettifying(Ttt + "\n", Ttt + "\n" + Sss + "\n" + Sss + "\n" + Sss + "\n", false);
        AssertMessagePrettifying(Ttt + "\n", Ttt + "\n\n" + Sss + "\n" + Sss + Sss + "\n", false);
        AssertMessagePrettifying(Ttt + "\n", Ttt + "\n" + Sss + Sss + "\n" + Sss + "\n\n", false);
        AssertMessagePrettifying(Ttt + "\n", Ttt + "\n" + Sss + Sss + Sss + "\n\n\n", false);
        AssertMessagePrettifying(Ttt + "\n", Ttt + "\n\n" + Sss + Sss + Sss + "\n\n", false);
        AssertMessagePrettifying(Ttt + "\n", Ttt + "\n\n\n" + Sss + Sss + Sss + "\n\n", false);
    }

    [Fact]
    public void TextWithoutNewlineAtEndShouldEndWithNewline()
    {
        AssertMessagePrettifying(Ttt + "\n", Ttt, false);
        AssertMessagePrettifying(Ttt + Ttt + "\n", Ttt + Ttt, false);
        AssertMessagePrettifying(Ttt + Ttt + Ttt + "\n", Ttt + Ttt + Ttt, false);
        AssertMessagePrettifying(Ttt + Ttt + Ttt + Ttt + "\n", Ttt + Ttt + Ttt + Ttt, false);
    }

    [Fact]
    public void TextPlusSpacesWithoutNewlineShouldNotShowSpacesAndEndWithNewline()
    {
        AssertMessagePrettifying(Ttt + "\n", Ttt + Sss, false);
        AssertMessagePrettifying(Ttt + Ttt + "\n", Ttt + Ttt + Sss, false);
        AssertMessagePrettifying(Ttt + Ttt + Ttt + "\n", Ttt + Ttt + Ttt + Sss, false);
        AssertMessagePrettifying(Ttt + "\n", Ttt + Sss + Sss, false);
        AssertMessagePrettifying(Ttt + Ttt + "\n", Ttt + Ttt + Sss + Sss, false);
        AssertMessagePrettifying(Ttt + "\n", Ttt + Sss + Sss + Sss, false);
    }

    [Fact]
    public void TextPlusSpacesEndingWithNewlineShouldBeCleanedAndNewlineMustRemain()
    {
        AssertMessagePrettifying(Ttt + "\n", Ttt + Sss + "\n", false);
        AssertMessagePrettifying(Ttt + "\n", Ttt + Sss + Sss + "\n", false);
        AssertMessagePrettifying(Ttt + "\n", Ttt + Sss + Sss + Sss + "\n", false);
        AssertMessagePrettifying(Ttt + Ttt + "\n", Ttt + Ttt + Sss + "\n", false);
        AssertMessagePrettifying(Ttt + Ttt + "\n", Ttt + Ttt + Sss + Sss + "\n", false);
        AssertMessagePrettifying(Ttt + Ttt + Ttt + "\n", Ttt + Ttt + Ttt + Sss + "\n", false);
    }

    [Fact]
    public void SpacesWithNewlineAtEndShouldBeReplacedWithEmptyString()
    {
        AssertMessagePrettifying("", Sss + "\n", false);
        AssertMessagePrettifying("", Sss + Sss + "\n", false);
        AssertMessagePrettifying("", Sss + Sss + Sss + "\n", false);
        AssertMessagePrettifying("", Sss + Sss + Sss + Sss + "\n", false);
    }

    [Fact]
    public void SpacesWithoutNewlineAtEndShouldBeReplacedWithEmptyString()
    {
        AssertMessagePrettifying("", "", false);
        AssertMessagePrettifying("", Sss + Sss, false);
        AssertMessagePrettifying("", Sss + Sss + Sss, false);
        AssertMessagePrettifying("", Sss + Sss + Sss + Sss, false);
    }

    [Fact]
    public void ConsecutiveTextLinesShouldBeUnchanged()
    {
        AssertMessagePrettifying(Ttt + Ttt + "\n" + Ttt + "\n", Ttt + Ttt + "\n" + Ttt + "\n", false);
        AssertMessagePrettifying(Ttt + "\n" + Ttt + Ttt + "\n" + Ttt + "\n", Ttt + "\n" + Ttt + Ttt + "\n" + Ttt + "\n", false);
        AssertMessagePrettifying(Ttt + "\n" + Ttt + "\n" + Ttt + "\n" + Ttt + Ttt + "\n", Ttt + "\n" + Ttt + "\n" + Ttt + "\n" + Ttt + Ttt + "\n", false);
        AssertMessagePrettifying(Ttt + "\n" + Ttt + "\n\n" + Ttt + Ttt + "\n" + Ttt + "\n", Ttt + "\n" + Ttt + "\n\n" + Ttt + Ttt + "\n" + Ttt + "\n", false);
        AssertMessagePrettifying(Ttt + Ttt + "\n\n" + Ttt + "\n" + Ttt + Ttt + "\n", Ttt + Ttt + "\n\n" + Ttt + "\n" + Ttt + Ttt + "\n", false);
        AssertMessagePrettifying(Ttt + "\n" + Ttt + Ttt + "\n\n" + Ttt + "\n", Ttt + "\n" + Ttt + Ttt + "\n\n" + Ttt + "\n", false);
    }

    [Fact]
    public void StripComments()
    {
        AssertMessagePrettifying("", "# comment", true);
        AssertMessagePrettifying("", "# comment\n", true);
        AssertMessagePrettifying("", "# comment    \n", true);

        AssertMessagePrettifying(Ttt + "\n", Ttt + "\n" + "# comment\n", true);
        AssertMessagePrettifying(Ttt + "\n", "# comment\n" + Ttt + "\n", true);
        AssertMessagePrettifying(Ttt + "\n" + Ttt + "\n", Ttt + "\n" + "# comment\n" + Ttt + "\n", true);
    }

    [Fact]
    public void KeepComments()
    {
        AssertMessagePrettifying("# comment\n", "# comment", false);
        AssertMessagePrettifying("# comment\n", "# comment\n", false);
        AssertMessagePrettifying("# comment\n", "# comment    \n", false);

        AssertMessagePrettifying(Ttt + "\n" + "# comment\n", Ttt + "\n" + "# comment\n", false);
        AssertMessagePrettifying("# comment\n" + Ttt + "\n", "# comment\n" + Ttt + "\n", false);
        AssertMessagePrettifying(Ttt + "\n" + "# comment\n" + Ttt + "\n", Ttt + "\n" + "# comment\n" + Ttt + "\n", false);
    }

    [Fact]
    public void MessagePrettify()
    {
        AssertMessagePrettifying("", "", false);
        AssertMessagePrettifying("", "", true);

        AssertMessagePrettifying("Short\n", "Short", false);
        AssertMessagePrettifying("Short\n", "Short", true);

        AssertMessagePrettifying("This is longer\nAnd multiline\n# with some comments still in\n", "This is longer\nAnd multiline\n# with some comments still in\n", false);
        AssertMessagePrettifying("This is longer\nAnd multiline\n", "This is longer\nAnd multiline\n# with some comments still in\n", true);
    }
}
