namespace SharpGit2.Managed.Tests;

/// <summary>
/// Each case of git's t3070-wildmatch.sh (git 2.22.0) is checked as wildmatch
/// (<see cref="WildMatch.Flags.PathName"/>), iwildmatch (also <see cref="WildMatch.Flags.CaseFold"/>),
/// pathmatch (no flags) and ipathmatch (<see cref="WildMatch.Flags.CaseFold"/>).
/// </summary>
public sealed class WildMatchNativeTests
{
    private readonly List<string> failures = [];

    private void AssertMatches(string input, string pattern, bool wildmatch, bool iwildmatch, bool pathmatch, bool ipathmatch)
    {
        Check("wildmatch", WildMatch.Flags.PathName, wildmatch);
        Check("iwildmatch", WildMatch.Flags.PathName | WildMatch.Flags.CaseFold, iwildmatch);
        Check("pathmatch", 0, pathmatch);
        Check("ipathmatch", WildMatch.Flags.CaseFold, ipathmatch);

        void Check(string mode, WildMatch.Flags flags, bool expected)
        {
            if (Matches(pattern, input, flags) != expected)
            {
                this.failures.Add($"{mode}: '{pattern}' vs '{input}' should {(expected ? "" : "not ")}match");
            }
        }
    }

    private void AssertNoFailures() => Assert.True(this.failures.Count == 0, string.Join("\n", this.failures));

    private static bool Matches(string pattern, string input, WildMatch.Flags flags) => WildMatch.Match(pattern, input, flags) == WildMatch.Result.Match;

    [Fact]
    public void BasicWildmatch()
    {
        this.AssertMatches("foo", "foo", true, true, true, true);
        this.AssertMatches("foo", "bar", false, false, false, false);
        this.AssertMatches("", "", true, true, true, true);
        this.AssertMatches("foo", "???", true, true, true, true);
        this.AssertMatches("foo", "??", false, false, false, false);
        this.AssertMatches("foo", "*", true, true, true, true);
        this.AssertMatches("foo", "f*", true, true, true, true);
        this.AssertMatches("foo", "*f", false, false, false, false);
        this.AssertMatches("foo", "*foo*", true, true, true, true);
        this.AssertMatches("foobar", "*ob*a*r*", true, true, true, true);
        this.AssertMatches("aaaaaaabababab", "*ab", true, true, true, true);
        this.AssertMatches("foo*", "foo\\*", true, true, true, true);
        this.AssertMatches("foobar", "foo\\*bar", false, false, false, false);
        this.AssertMatches("f\\oo", "f\\\\oo", true, true, true, true);
        this.AssertMatches("ball", "*[al]?", true, true, true, true);
        this.AssertMatches("ten", "[ten]", false, false, false, false);
        this.AssertMatches("ten", "**[!te]", true, true, true, true);
        this.AssertMatches("ten", "**[!ten]", false, false, false, false);
        this.AssertMatches("ten", "t[a-g]n", true, true, true, true);
        this.AssertMatches("ten", "t[!a-g]n", false, false, false, false);
        this.AssertMatches("ton", "t[!a-g]n", true, true, true, true);
        this.AssertMatches("ton", "t[^a-g]n", true, true, true, true);
        this.AssertMatches("a]b", "a[]]b", true, true, true, true);
        this.AssertMatches("a-b", "a[]-]b", true, true, true, true);
        this.AssertMatches("a]b", "a[]-]b", true, true, true, true);
        this.AssertMatches("aab", "a[]-]b", false, false, false, false);
        this.AssertMatches("aab", "a[]a-]b", true, true, true, true);
        this.AssertMatches("]", "]", true, true, true, true);

        this.AssertNoFailures();
    }

    [Fact]
    public void SlashMatchingFeatures()
    {
        this.AssertMatches("foo/baz/bar", "foo*bar", false, false, true, true);
        this.AssertMatches("foo/baz/bar", "foo**bar", false, false, true, true);
        this.AssertMatches("foobazbar", "foo**bar", true, true, true, true);
        this.AssertMatches("foo/baz/bar", "foo/**/bar", true, true, true, true);
        this.AssertMatches("foo/baz/bar", "foo/**/**/bar", true, true, false, false);
        this.AssertMatches("foo/b/a/z/bar", "foo/**/bar", true, true, true, true);
        this.AssertMatches("foo/b/a/z/bar", "foo/**/**/bar", true, true, true, true);
        this.AssertMatches("foo/bar", "foo/**/bar", true, true, false, false);
        this.AssertMatches("foo/bar", "foo/**/**/bar", true, true, false, false);
        this.AssertMatches("foo/bar", "foo?bar", false, false, true, true);
        this.AssertMatches("foo/bar", "foo[/]bar", false, false, true, true);
        this.AssertMatches("foo/bar", "foo[^a-z]bar", false, false, true, true);
        this.AssertMatches("foo/bar", "f[^eiu][^eiu][^eiu][^eiu][^eiu]r", false, false, true, true);
        this.AssertMatches("foo-bar", "f[^eiu][^eiu][^eiu][^eiu][^eiu]r", true, true, true, true);
        this.AssertMatches("foo", "**/foo", true, true, false, false);
        this.AssertMatches("XXX/foo", "**/foo", true, true, true, true);
        this.AssertMatches("bar/baz/foo", "**/foo", true, true, true, true);
        this.AssertMatches("bar/baz/foo", "*/foo", false, false, true, true);
        this.AssertMatches("foo/bar/baz", "**/bar*", false, false, true, true);
        this.AssertMatches("deep/foo/bar/baz", "**/bar/*", true, true, true, true);
        this.AssertMatches("deep/foo/bar/baz/", "**/bar/*", false, false, true, true);
        this.AssertMatches("deep/foo/bar/baz/", "**/bar/**", true, true, true, true);
        this.AssertMatches("deep/foo/bar", "**/bar/*", false, false, false, false);
        this.AssertMatches("deep/foo/bar/", "**/bar/**", true, true, true, true);
        this.AssertMatches("foo/bar/baz", "**/bar**", false, false, true, true);
        this.AssertMatches("foo/bar/baz/x", "*/bar/**", true, true, true, true);
        this.AssertMatches("deep/foo/bar/baz/x", "*/bar/**", false, false, true, true);
        this.AssertMatches("deep/foo/bar/baz/x", "**/bar/*/*", true, true, true, true);

        this.AssertNoFailures();
    }

    [Fact]
    public void VariousAdditional()
    {
        this.AssertMatches("acrt", "a[c-c]st", false, false, false, false);
        this.AssertMatches("acrt", "a[c-c]rt", true, true, true, true);
        this.AssertMatches("]", "[!]-]", false, false, false, false);
        this.AssertMatches("a", "[!]-]", true, true, true, true);
        this.AssertMatches("", "\\", false, false, false, false);
        this.AssertMatches("\\", "\\", false, false, false, false);
        this.AssertMatches("XXX/\\", "*/\\", false, false, false, false);
        this.AssertMatches("XXX/\\", "*/\\\\", true, true, true, true);
        this.AssertMatches("foo", "foo", true, true, true, true);
        this.AssertMatches("@foo", "@foo", true, true, true, true);
        this.AssertMatches("foo", "@foo", false, false, false, false);
        this.AssertMatches("[ab]", "\\[ab]", true, true, true, true);
        this.AssertMatches("[ab]", "[[]ab]", true, true, true, true);
        this.AssertMatches("[ab]", "[[:]ab]", true, true, true, true);
        this.AssertMatches("[ab]", "[[::]ab]", false, false, false, false);
        this.AssertMatches("[ab]", "[[:digit]ab]", true, true, true, true);
        this.AssertMatches("[ab]", "[\\[:]ab]", true, true, true, true);
        this.AssertMatches("?a?b", "\\??\\?b", true, true, true, true);
        this.AssertMatches("abc", "\\a\\b\\c", true, true, true, true);
        this.AssertMatches("foo", "", false, false, false, false);
        this.AssertMatches("foo/bar/baz/to", "**/t[o]", true, true, true, true);

        this.AssertNoFailures();
    }

    [Fact]
    public void CharacterClasses()
    {
        this.AssertMatches("a1B", "[[:alpha:]][[:digit:]][[:upper:]]", true, true, true, true);
        this.AssertMatches("a", "[[:digit:][:upper:][:space:]]", false, true, false, true);
        this.AssertMatches("A", "[[:digit:][:upper:][:space:]]", true, true, true, true);
        this.AssertMatches("1", "[[:digit:][:upper:][:space:]]", true, true, true, true);
        this.AssertMatches("1", "[[:digit:][:upper:][:spaci:]]", false, false, false, false);
        this.AssertMatches(" ", "[[:digit:][:upper:][:space:]]", true, true, true, true);
        this.AssertMatches(".", "[[:digit:][:upper:][:space:]]", false, false, false, false);
        this.AssertMatches(".", "[[:digit:][:punct:][:space:]]", true, true, true, true);
        this.AssertMatches("5", "[[:xdigit:]]", true, true, true, true);
        this.AssertMatches("f", "[[:xdigit:]]", true, true, true, true);
        this.AssertMatches("D", "[[:xdigit:]]", true, true, true, true);
        this.AssertMatches("_", "[[:alnum:][:alpha:][:blank:][:cntrl:][:digit:][:graph:][:lower:][:print:][:punct:][:space:][:upper:][:xdigit:]]", true, true, true, true);
        this.AssertMatches(".", "[^[:alnum:][:alpha:][:blank:][:cntrl:][:digit:][:lower:][:space:][:upper:][:xdigit:]]", true, true, true, true);
        this.AssertMatches("5", "[a-c[:digit:]x-z]", true, true, true, true);
        this.AssertMatches("b", "[a-c[:digit:]x-z]", true, true, true, true);
        this.AssertMatches("y", "[a-c[:digit:]x-z]", true, true, true, true);
        this.AssertMatches("q", "[a-c[:digit:]x-z]", false, false, false, false);

        this.AssertNoFailures();
    }

    [Fact]
    public void AdditionalWithMalformed()
    {
        this.AssertMatches("]", "[\\\\-^]", true, true, true, true);
        this.AssertMatches("[", "[\\\\-^]", false, false, false, false);
        this.AssertMatches("-", "[\\-_]", true, true, true, true);
        this.AssertMatches("]", "[\\]]", true, true, true, true);
        this.AssertMatches("\\]", "[\\]]", false, false, false, false);
        this.AssertMatches("\\", "[\\]]", false, false, false, false);
        this.AssertMatches("ab", "a[]b", false, false, false, false);
        this.AssertMatches("a[]b", "a[]b", false, false, false, false);
        this.AssertMatches("ab[", "ab[", false, false, false, false);
        this.AssertMatches("ab", "[!", false, false, false, false);
        this.AssertMatches("ab", "[-", false, false, false, false);
        this.AssertMatches("-", "[-]", true, true, true, true);
        this.AssertMatches("-", "[a-", false, false, false, false);
        this.AssertMatches("-", "[!a-", false, false, false, false);
        this.AssertMatches("-", "[--A]", true, true, true, true);
        this.AssertMatches("5", "[--A]", true, true, true, true);
        this.AssertMatches(" ", "[ --]", true, true, true, true);
        this.AssertMatches("$", "[ --]", true, true, true, true);
        this.AssertMatches("-", "[ --]", true, true, true, true);
        this.AssertMatches("0", "[ --]", false, false, false, false);
        this.AssertMatches("-", "[---]", true, true, true, true);
        this.AssertMatches("-", "[------]", true, true, true, true);
        this.AssertMatches("j", "[a-e-n]", false, false, false, false);
        this.AssertMatches("-", "[a-e-n]", true, true, true, true);
        this.AssertMatches("a", "[!------]", true, true, true, true);
        this.AssertMatches("[", "[]-a]", false, false, false, false);
        this.AssertMatches("^", "[]-a]", true, true, true, true);
        this.AssertMatches("^", "[!]-a]", false, false, false, false);
        this.AssertMatches("[", "[!]-a]", true, true, true, true);
        this.AssertMatches("^", "[a^bc]", true, true, true, true);
        this.AssertMatches("-b]", "[a-]b]", true, true, true, true);
        this.AssertMatches("\\", "[\\]", false, false, false, false);
        this.AssertMatches("\\", "[\\\\]", true, true, true, true);
        this.AssertMatches("\\", "[!\\\\]", false, false, false, false);
        this.AssertMatches("G", "[A-\\\\]", true, true, true, true);
        this.AssertMatches("aaabbb", "b*a", false, false, false, false);
        this.AssertMatches("aabcaa", "*ba*", false, false, false, false);
        this.AssertMatches(",", "[,]", true, true, true, true);
        this.AssertMatches(",", "[\\\\,]", true, true, true, true);
        this.AssertMatches("\\", "[\\\\,]", true, true, true, true);
        this.AssertMatches("-", "[,-.]", true, true, true, true);
        this.AssertMatches("+", "[,-.]", false, false, false, false);
        this.AssertMatches("-.]", "[,-.]", false, false, false, false);
        this.AssertMatches("2", "[\\1-\\3]", true, true, true, true);
        this.AssertMatches("3", "[\\1-\\3]", true, true, true, true);
        this.AssertMatches("4", "[\\1-\\3]", false, false, false, false);
        this.AssertMatches("\\", "[[-\\]]", true, true, true, true);
        this.AssertMatches("[", "[[-\\]]", true, true, true, true);
        this.AssertMatches("]", "[[-\\]]", true, true, true, true);
        this.AssertMatches("-", "[[-\\]]", false, false, false, false);

        this.AssertNoFailures();
    }

    [Fact]
    public void Recursion()
    {
        this.AssertMatches("-adobe-courier-bold-o-normal--12-120-75-75-m-70-iso8859-1", "-*-*-*-*-*-*-12-*-*-*-m-*-*-*", true, true, true, true);
        this.AssertMatches("-adobe-courier-bold-o-normal--12-120-75-75-X-70-iso8859-1", "-*-*-*-*-*-*-12-*-*-*-m-*-*-*", false, false, false, false);
        this.AssertMatches("-adobe-courier-bold-o-normal--12-120-75-75-/-70-iso8859-1", "-*-*-*-*-*-*-12-*-*-*-m-*-*-*", false, false, false, false);
        this.AssertMatches("XXX/adobe/courier/bold/o/normal//12/120/75/75/m/70/iso8859/1", "XXX/*/*/*/*/*/*/12/*/*/*/m/*/*/*", true, true, true, true);
        this.AssertMatches("XXX/adobe/courier/bold/o/normal//12/120/75/75/X/70/iso8859/1", "XXX/*/*/*/*/*/*/12/*/*/*/m/*/*/*", false, false, false, false);
        this.AssertMatches("abcd/abcdefg/abcdefghijk/abcdefghijklmnop.txt", "**/*a*b*g*n*t", true, true, true, true);
        this.AssertMatches("abcd/abcdefg/abcdefghijk/abcdefghijklmnop.txtz", "**/*a*b*g*n*t", false, false, false, false);
        this.AssertMatches("foo", "*/*/*", false, false, false, false);
        this.AssertMatches("foo/bar", "*/*/*", false, false, false, false);
        this.AssertMatches("foo/bba/arr", "*/*/*", true, true, true, true);
        this.AssertMatches("foo/bb/aa/rr", "*/*/*", false, false, true, true);
        this.AssertMatches("foo/bb/aa/rr", "**/**/**", true, true, true, true);
        this.AssertMatches("abcXdefXghi", "*X*i", true, true, true, true);
        this.AssertMatches("ab/cXd/efXg/hi", "*X*i", false, false, true, true);
        this.AssertMatches("ab/cXd/efXg/hi", "*/*X*/*/*i", true, true, true, true);
        this.AssertMatches("ab/cXd/efXg/hi", "**/*X*/**/*i", true, true, true, true);

        this.AssertNoFailures();
    }

    [Fact]
    public void Pathmatch()
    {
        this.AssertMatches("foo", "fo", false, false, false, false);
        this.AssertMatches("foo/bar", "foo/bar", true, true, true, true);
        this.AssertMatches("foo/bar", "foo/*", true, true, true, true);
        this.AssertMatches("foo/bba/arr", "foo/*", false, false, true, true);
        this.AssertMatches("foo/bba/arr", "foo/**", true, true, true, true);
        this.AssertMatches("foo/bba/arr", "foo*", false, false, true, true);
        this.AssertMatches("foo/bba/arr", "foo**", false, false, true, true);
        this.AssertMatches("foo/bba/arr", "foo/*arr", false, false, true, true);
        this.AssertMatches("foo/bba/arr", "foo/**arr", false, false, true, true);
        this.AssertMatches("foo/bba/arr", "foo/*z", false, false, false, false);
        this.AssertMatches("foo/bba/arr", "foo/**z", false, false, false, false);
        this.AssertMatches("foo/bar", "foo?bar", false, false, true, true);
        this.AssertMatches("foo/bar", "foo[/]bar", false, false, true, true);
        this.AssertMatches("foo/bar", "foo[^a-z]bar", false, false, true, true);
        this.AssertMatches("ab/cXd/efXg/hi", "*Xg*i", false, false, true, true);

        this.AssertNoFailures();
    }

    [Fact]
    public void CaseSensitivity()
    {
        this.AssertMatches("a", "[A-Z]", false, true, false, true);
        this.AssertMatches("A", "[A-Z]", true, true, true, true);
        this.AssertMatches("A", "[a-z]", false, true, false, true);
        this.AssertMatches("a", "[a-z]", true, true, true, true);
        this.AssertMatches("a", "[[:upper:]]", false, true, false, true);
        this.AssertMatches("A", "[[:upper:]]", true, true, true, true);
        this.AssertMatches("A", "[[:lower:]]", false, true, false, true);
        this.AssertMatches("a", "[[:lower:]]", true, true, true, true);
        this.AssertMatches("A", "[B-Za]", false, true, false, true);
        this.AssertMatches("a", "[B-Za]", true, true, true, true);
        this.AssertMatches("A", "[B-a]", false, true, false, true);
        this.AssertMatches("a", "[B-a]", true, true, true, true);
        this.AssertMatches("z", "[Z-y]", false, true, false, true);
        this.AssertMatches("Z", "[Z-y]", true, true, true, true);

        this.AssertNoFailures();
    }
}
