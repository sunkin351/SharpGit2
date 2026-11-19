namespace SharpGit2.Managed.Tests.References;

/// <summary>
/// Reference name normalization (<see cref="GitReference.NormalizeReferenceName"/>). An invalid name throws
/// <see cref="GitInvalidReferenceNameException"/>.
/// </summary>
public class RefsNormalizeTests
{
    private static void AssertNormalization(GitReferenceFormat format, string input, string? expected)
    {
        if (expected != null)
        {
            Assert.Equal(expected, GitReference.NormalizeReferenceName(input, format));
        }
        else
        {
            Assert.Throws<GitInvalidReferenceNameException>(() => GitReference.NormalizeReferenceName(input, format));
        }
    }

    [Theory]
    [InlineData(GitReferenceFormat.Normal, "refs/dummy/a", "refs/dummy/a")]
    [InlineData(GitReferenceFormat.Normal, "refs/stash", "refs/stash")]
    [InlineData(GitReferenceFormat.Normal, "refs/tags/a", "refs/tags/a")]
    [InlineData(GitReferenceFormat.Normal, "refs/heads/a/b", "refs/heads/a/b")]
    [InlineData(GitReferenceFormat.Normal, "refs/heads/a./b", "refs/heads/a./b")]
    [InlineData(GitReferenceFormat.Normal, "refs/heads/v@ation", "refs/heads/v@ation")]
    [InlineData(GitReferenceFormat.Normal, "refs///heads///a", "refs/heads/a")]
    public void CanNormalizeADirectReferenceName(GitReferenceFormat format, string input, string? expected) => AssertNormalization(format, input, expected);

    [Theory]
    [InlineData(GitReferenceFormat.Normal, "a", null)]
    [InlineData(GitReferenceFormat.Normal, "/a", null)]
    [InlineData(GitReferenceFormat.Normal, "//a", null)]
    [InlineData(GitReferenceFormat.Normal, "", null)]
    [InlineData(GitReferenceFormat.Normal, "/refs/heads/a/", null)]
    [InlineData(GitReferenceFormat.Normal, "refs/heads/a/", null)]
    [InlineData(GitReferenceFormat.Normal, "refs/heads/a.", null)]
    [InlineData(GitReferenceFormat.Normal, "refs/heads/a.lock", null)]
    [InlineData(GitReferenceFormat.Normal, "refs/heads/foo?bar", null)]
    [InlineData(GitReferenceFormat.Normal, "refs/heads\u000Coo", null)]
    [InlineData(GitReferenceFormat.Normal, "refs/heads/v@ation", "refs/heads/v@ation")]
    [InlineData(GitReferenceFormat.Normal, "refs///heads///a", "refs/heads/a")]
    [InlineData(GitReferenceFormat.Normal, "refs/heads/.a/b", null)]
    [InlineData(GitReferenceFormat.Normal, "refs/heads/foo/../bar", null)]
    [InlineData(GitReferenceFormat.Normal, "refs/heads/foo..bar", null)]
    [InlineData(GitReferenceFormat.Normal, "refs/heads/./foo", null)]
    [InlineData(GitReferenceFormat.Normal, "refs/heads/v@{ation", null)]
    public void CannotNormalizeAnyDirectReferenceName(GitReferenceFormat format, string input, string? expected) => AssertNormalization(format, input, expected);

    [Theory]
    [InlineData(GitReferenceFormat.AllowOneLevel, "", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "heads\u000Coo", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "/", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "///", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "ALL_CAPS_AND_UNDERSCORES", "ALL_CAPS_AND_UNDERSCORES")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/MixedCasing", "refs/MixedCasing")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs///heads///a", "refs/heads/a")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "HEAD", "HEAD")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "MERGE_HEAD", "MERGE_HEAD")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "FETCH_HEAD", "FETCH_HEAD")]
    public void Symbolic(GitReferenceFormat format, string input, string? expected) => AssertNormalization(format, input, expected);

    [Theory]
    [InlineData(GitReferenceFormat.AllowOneLevel, "", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "/", null)]
    [InlineData(GitReferenceFormat.Normal, "master", null)]
    [InlineData(GitReferenceFormat.Normal, "heads/master", "heads/master")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/master", "refs/heads/master")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/pu", "refs/heads/pu")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/z", "refs/heads/z")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/FoO", "refs/heads/FoO")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/tags/v1.0", "refs/tags/v1.0")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/master.lock", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/master/", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/i haz space", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/.", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/..", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/./master", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/../master", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, ".", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/.bar", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/..bar", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/bar.", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/m.a.s.t.e.r", "refs/heads/m.a.s.t.e.r")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/master..pu", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/master^", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/^master", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/master~", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/~master", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "~refs/heads/master", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/master:", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/:master", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, ":refs/heads/master", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/master?", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/?master", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "?refs/heads/master", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/master[", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/[master", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "[refs/heads/master", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/master*", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/*master", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "*refs/heads/master", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/!", "refs/heads/!")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/\"", "refs/heads/\"")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/#", "refs/heads/#")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/$", "refs/heads/$")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/%", "refs/heads/%")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/&", "refs/heads/&")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/'", "refs/heads/'")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/(", "refs/heads/(")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/)", "refs/heads/)")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/+", "refs/heads/+")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/,", "refs/heads/,")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/-", "refs/heads/-")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/;", "refs/heads/;")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/<", "refs/heads/<")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/=", "refs/heads/=")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/>", "refs/heads/>")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/@", "refs/heads/@")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/]", "refs/heads/]")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/_", "refs/heads/_")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/`", "refs/heads/`")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/{", "refs/heads/{")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/|", "refs/heads/|")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/}", "refs/heads/}")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/\\", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/master@{1}", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "refs/heads/master@{1.hour.ago}", null)]
    public void JgitSuite(GitReferenceFormat format, string input, string? expected) => AssertNormalization(format, input, expected);

    [Theory]
    [InlineData(GitReferenceFormat.RefSpecPattern, "heads/*foo/bar", "heads/*foo/bar")]
    [InlineData(GitReferenceFormat.RefSpecPattern, "heads/foo*/bar", "heads/foo*/bar")]
    [InlineData(GitReferenceFormat.RefSpecPattern, "heads/f*o/bar", "heads/f*o/bar")]
    [InlineData(GitReferenceFormat.RefSpecPattern, "foo", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel | GitReferenceFormat.RefSpecPattern, "FOO", "FOO")]
    [InlineData(GitReferenceFormat.RefSpecPattern, "foo/bar", "foo/bar")]
    [InlineData(GitReferenceFormat.AllowOneLevel | GitReferenceFormat.RefSpecPattern, "foo/bar", "foo/bar")]
    [InlineData(GitReferenceFormat.RefSpecPattern, "*/foo", "*/foo")]
    [InlineData(GitReferenceFormat.AllowOneLevel | GitReferenceFormat.RefSpecPattern, "*/foo", "*/foo")]
    [InlineData(GitReferenceFormat.RefSpecPattern, "foo/*/bar", "foo/*/bar")]
    [InlineData(GitReferenceFormat.AllowOneLevel | GitReferenceFormat.RefSpecPattern, "foo/*/bar", "foo/*/bar")]
    [InlineData(GitReferenceFormat.RefSpecPattern, "*", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel | GitReferenceFormat.RefSpecPattern, "*", "*")]
    [InlineData(GitReferenceFormat.RefSpecPattern, "foo/*/*", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel | GitReferenceFormat.RefSpecPattern, "foo/*/*", null)]
    [InlineData(GitReferenceFormat.RefSpecPattern, "*/foo/*", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel | GitReferenceFormat.RefSpecPattern, "*/foo/*", null)]
    [InlineData(GitReferenceFormat.RefSpecPattern, "*/*/foo", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel | GitReferenceFormat.RefSpecPattern, "*/*/foo", null)]
    public void RefspecPattern(GitReferenceFormat format, string input, string? expected) => AssertNormalization(format, input, expected);

    [Theory]
    [InlineData(GitReferenceFormat.RefSpecPattern, "^foo/bar", "^foo/bar")]
    [InlineData(GitReferenceFormat.RefSpecPattern, "^foo/bar/*", "^foo/bar/*")]
    [InlineData(GitReferenceFormat.RefSpecPattern, "foo/^bar", null)]
    public void NegativeRefspecPattern(GitReferenceFormat format, string input, string? expected) => AssertNormalization(format, input, expected);

    [Theory]
    [InlineData(GitReferenceFormat.AllowOneLevel, "A/b", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "FOO/BAR/BAZ", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "HEAD_TRACKER/foo", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "HEAD/feature", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "FETCH_HEAD/branch", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel, "MERGE_HEAD/test", null)]
    [InlineData(GitReferenceFormat.AllowOneLevel | GitReferenceFormat.RefSpecShorthand, "A/b", "A/b")]
    [InlineData(GitReferenceFormat.AllowOneLevel | GitReferenceFormat.RefSpecShorthand, "FOO/BAR/BAZ", "FOO/BAR/BAZ")]
    [InlineData(GitReferenceFormat.AllowOneLevel | GitReferenceFormat.RefSpecShorthand, "HEAD_TRACKER/foo", "HEAD_TRACKER/foo")]
    [InlineData(GitReferenceFormat.AllowOneLevel | GitReferenceFormat.RefSpecShorthand, "HEAD/feature", "HEAD/feature")]
    [InlineData(GitReferenceFormat.AllowOneLevel | GitReferenceFormat.RefSpecShorthand, "FETCH_HEAD/branch", "FETCH_HEAD/branch")]
    [InlineData(GitReferenceFormat.AllowOneLevel | GitReferenceFormat.RefSpecShorthand, "MERGE_HEAD/test", "MERGE_HEAD/test")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "AaA/b", "AaA/b")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "Head/feature", "Head/feature")]
    [InlineData(GitReferenceFormat.AllowOneLevel, "merge_head/test", "merge_head/test")]
    [InlineData(GitReferenceFormat.Normal, "refs/heads/A/b", "refs/heads/A/b")]
    [InlineData(GitReferenceFormat.Normal, "refs/heads/FOO/BAR", "refs/heads/FOO/BAR")]
    [InlineData(GitReferenceFormat.Normal, "refs/heads/HEAD/feature", "refs/heads/HEAD/feature")]
    public void RefspecShorthandAllowsUppercaseSegments(GitReferenceFormat format, string input, string? expected) => AssertNormalization(format, input, expected);

    // NoAsciiControlCharacters
    [Fact]
    public void JgitSuiteNoAsciiControlCharacters()
    {
        for (char c = '\u0001'; c < ' '; c++)
        {
            AssertNormalization(GitReferenceFormat.AllowOneLevel, $"refs/heads/mast{c}er", null);
        }
    }

    // Normalizing returns a string, so no buffer has to be large enough. The normalized name is 20 characters.
    [Fact]
    public void BufferHasToBeBigEnoughToHoldTheNormalizedVersion()
    {
        Assert.Equal("refs/heads/long/name", GitReference.NormalizeReferenceName("refs//heads///long///name", GitReferenceFormat.Normal));
    }
}
