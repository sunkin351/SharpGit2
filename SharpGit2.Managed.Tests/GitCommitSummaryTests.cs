namespace SharpGit2.Managed.Tests;

/// <summary>
/// Tests of the summary and body of a commit message.
/// </summary>
public class GitCommitSummaryTests
{
    [Theory]
    [InlineData("One-liner with no trailing newline", "One-liner with no trailing newline")]
    [InlineData("One-liner with trailing newline", "One-liner with trailing newline\n")]
    [InlineData("One-liner with trailing newline and space", "One-liner with trailing newline and space\n ")]
    [InlineData("Trimmed leading&trailing newlines", "\n\nTrimmed leading&trailing newlines\n\n")]
    [InlineData("First paragraph only", "\nFirst paragraph only\n\n(There are more!)")]
    [InlineData("First paragraph only with space in the next line", "\nFirst paragraph only with space in the next line\n \n(There are more!)")]
    [InlineData("First paragraph only with spaces in the next line", "\nFirst paragraph only with spaces in the next line\n    \n(There are more!)")]
    [InlineData("First paragraph with  unwrapped trailing\tlines", "\nFirst paragraph\nwith  unwrapped\ntrailing\tlines\n\n(Yes, unwrapped!)")]
    [InlineData("\tLeading tabs", "\tLeading\n\ttabs\n\nare preserved")]
    [InlineData(" Leading Spaces", " Leading\n Spaces\n\nare preserved")]
    [InlineData("Trailing tabs\tare removed", "Trailing tabs\tare removed\t\t")]
    [InlineData("Trailing spaces  are removed", "Trailing spaces  are removed  ")]
    [InlineData("Trailing tabs", "Trailing tabs\t\n\nare removed")]
    [InlineData("Trailing spaces", "Trailing spaces \n\nare removed")]
    [InlineData("Newlines are replaced by spaces", "Newlines\nare\nreplaced by spaces\n")]
    [InlineData("  Spaces after newlines are collapsed", "\n  Spaces after newlines\n  are\n  collapsed\n  ")]
    [InlineData(" Spaces before newlines are collapsed", "  \nSpaces before newlines  \nare  \ncollapsed  \n")]
    [InlineData(" Spaces around newlines are collapsed", "  \n  Spaces around newlines  \n  are  \n  collapsed  \n  ")]
    [InlineData(" Trailing newlines are", "  \n  Trailing newlines  \n  are  \n\n  collapsed  \n  ")]
    [InlineData(" Trailing spaces are stripped", "  \n  Trailing spaces \n  are stripped \n\n  \n \t ")]
    [InlineData("", "")]
    [InlineData("", " ")]
    [InlineData("", "\n")]
    [InlineData("", "\n \n")]
    public void Summary(string expected, string message)
    {
        Assert.Equal(expected, GitCommit.GetSummary(message));
    }

    [Theory]
    [InlineData(null, "One-liner with no trailing newline")]
    [InlineData(null, "One-liner with trailing newline\n")]
    [InlineData(null, "\n\nTrimmed leading&trailing newlines\n\n")]
    [InlineData("(There are more!)", "\nFirst paragraph only\n\n(There are more!)")]
    [InlineData("(Yes, unwrapped!)", "\nFirst paragraph\nwith  unwrapped\ntrailing\tlines\n\n(Yes, unwrapped!)")]
    [InlineData("are preserved", "\tLeading\n\ttabs\n\nare preserved")]
    [InlineData("are preserved", " Leading\n Spaces\n\nare preserved")]
    [InlineData(null, "Trailing tabs\tare removed\t\t")]
    [InlineData(null, "Trailing spaces  are removed  ")]
    [InlineData("are removed", "Trailing tabs\t\n\nare removed")]
    [InlineData("are removed", "Trailing spaces \n\nare removed")]
    [InlineData(null, "Newlines\nare\nreplaced by spaces\n")]
    [InlineData(null, "\n  Spaces after newlines\n  are\n  collapsed\n  ")]
    [InlineData(null, "  \nSpaces before newlines  \nare  \ncollapsed  \n")]
    [InlineData(null, "  \n  Spaces around newlines  \n  are  \n  collapsed  \n  ")]
    [InlineData("collapsed", "  \n  Trailing newlines  \n  are  \n\n  collapsed  \n  ")]
    [InlineData(null, "  \n  Trailing spaces \n  are stripped \n\n  \n \t ")]
    [InlineData(null, "")]
    [InlineData(null, " ")]
    [InlineData(null, "\n")]
    [InlineData(null, "\n \n")]
    public void Body(string? expected, string message)
    {
        Assert.Equal(expected, GitCommit.GetBody(message));
    }
}
