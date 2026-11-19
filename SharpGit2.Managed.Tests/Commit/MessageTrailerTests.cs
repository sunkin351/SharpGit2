namespace SharpGit2.Managed.Tests.Commit;

/// <summary>
/// Tests <see cref="GitMessage.GetTrailers(string)"/>.
/// </summary>
public sealed class MessageTrailerTests
{
    private static void AssertTrailers(string message, params (string Key, string Value)[] expected)
    {
        Assert.Equal(expected.Select(t => new GitMessageTrailer(t.Key, t.Value)), GitMessage.GetTrailers(message));
    }

    [Fact]
    public void Simple()
    {
        AssertTrailers(
            "Message\n" +
            "\n" +
            "Signed-off-by: foo@bar.com\n" +
            "Signed-off-by: someone@else.com\n",
            ("Signed-off-by", "foo@bar.com"),
            ("Signed-off-by", "someone@else.com"));
    }

    [Fact]
    public void NoWhitespace()
    {
        AssertTrailers("Message\n\nKey:value\n", ("Key", "value"));
    }

    [Fact]
    public void ExtraWhitespace()
    {
        AssertTrailers("Message\n\nKey   :   value\n", ("Key", "value"));
    }

    [Fact]
    public void NoNewline()
    {
        AssertTrailers("Message\n\nKey: value", ("Key", "value"));
    }

    [Fact]
    public void NotLastParagraph()
    {
        AssertTrailers(
            "Message\n" +
            "\n" +
            "Key: value\n" +
            "\n" +
            "More stuff\n");
    }

    [Fact]
    public void Conflicts()
    {
        AssertTrailers(
            "Message\n" +
            "\n" +
            "Key: value\n" +
            "\n" +
            "Conflicts:\n" +
            "\tfoo.c\n",
            ("Key", "value"));
    }

    [Fact]
    public void Patch()
    {
        AssertTrailers(
            "Message\n" +
            "\n" +
            "Key: value\n" +
            "\n" +
            "---\n" +
            "More: stuff\n",
            ("Key", "value"));
    }

    [Fact]
    public void Continuation()
    {
        AssertTrailers(
            "Message\n" +
            "\n" +
            "A: b\n" +
            " c\n" +
            "D: e\n" +
            " f: g h\n" +
            "I: j\n",
            ("A", "b\n c"),
            ("D", "e\n f: g h"),
            ("I", "j"));
    }

    [Fact]
    public void Invalid()
    {
        AssertTrailers(
            "Message\n" +
            "\n" +
            "Signed-off-by: some@one.com\n" +
            "Not a trailer\n" +
            "Another: trailer\n",
            ("Signed-off-by", "some@one.com"),
            ("Another", "trailer"));
    }

    [Fact]
    public void IgnoresDashes()
    {
        AssertTrailers(
            "Message\n" +
            "\n" +
            "Markdown header\n" +
            "---------------\n" +
            "Lorem ipsum\n" +
            "\n" +
            "Signed-off-by: some@one.com\n" +
            "Another: trailer\n",
            ("Signed-off-by", "some@one.com"),
            ("Another", "trailer"));
    }
}
