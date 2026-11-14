namespace SharpGit2.Managed.Tests.References;

public class GitReferenceNameTests
{
    [Theory]
    [InlineData(null, GitReferenceFormat.Normal)]
    [InlineData("", GitReferenceFormat.Normal)]
    [InlineData("master", GitReferenceFormat.Normal)]
    [InlineData("FOO_", GitReferenceFormat.AllowOneLevel)]
    [InlineData("@/foo", GitReferenceFormat.AllowOneLevel)]
    public void InvalidNamesShouldThrow(string? referenceName, GitReferenceFormat formatFlags)
    {
        Assert.Throws<GitInvalidReferenceNameException>(() => GitReference.ThrowIfInvalidReferenceName(referenceName, formatFlags));
    }

    // Expectations for one-level names:
    // "@" is an abbreviation for HEAD, and a leading '^' (negative refspec) is allowed in a one-level name.
    [Theory]
    [InlineData("@", "HEAD")]
    [InlineData("^", "^")]
    [InlineData("^FOO", "^FOO")]
    [InlineData("^_FOO", "^_FOO")]
    [InlineData("HEAD", "HEAD")]
    public void OneLevelNamesNormalize(string referenceName, string expected)
    {
        Assert.Equal(expected, GitReference.NormalizeReferenceName(referenceName, GitReferenceFormat.AllowOneLevel));
    }
}
