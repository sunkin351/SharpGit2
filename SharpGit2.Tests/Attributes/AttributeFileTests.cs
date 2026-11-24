using SharpGit2.Managed.Attributes;

namespace SharpGit2.Managed.Tests.Attributes;

/// <summary>
/// The expected value of an attribute.
/// </summary>
public enum AttrExpect
{
    False,
    True,
    Undefined,
    String
}

internal static class AttrAssert
{
    public static void Check(AttrExpect expected, string? expectedString, string name, GitAttributeValue value)
    {
        switch (expected)
        {
            case AttrExpect.True:
                Assert.True(value.IsTrue, $"{name}: expected true, got {value}");
                break;
            case AttrExpect.False:
                Assert.True(value.IsFalse, $"{name}: expected false, got {value}");
                break;
            case AttrExpect.Undefined:
                Assert.True(value.IsUnspecified, $"{name}: expected unspecified, got {value}");
                break;
            case AttrExpect.String:
                Assert.True(value.IsString, $"{name}: expected a string, got {value}");
                Assert.Equal(expectedString, value.String);
                break;
        }
    }

    public static void Check(AttrExpect expected, string? expectedString, string name, string value)
    {
        Check(expected, expectedString, name, GitAttributeAssignment.ToValue(value));
    }
}

/// <summary>
/// Tests reading attributes from .gitattributes files.
/// </summary>
public class AttributeFileTests : SharpGit2BasicTests
{
    [Fact]
    public void SimpleRead()
    {
        var file = GitAttributeFile.LoadStandalone(Fixture("attr/attr0"));

        Assert.Equal(Path.GetFullPath(Fixture("attr/attr0")), file.EntryInstance!.Path);
        Assert.Equal(1, file.Rules.Count);

        var rule = file.Rules[0];
        Assert.Equal("*", rule.Match.Pattern);
        Assert.NotEqual(default, rule.Match.Flags & GitAttributeFNMatchFlags.HasWild);

        var assign = Assert.Single(rule.Assigns!);
        Assert.Equal("binary", assign.Name);
        Assert.True(ReferenceEquals(Constants.attribute_internal_true, assign.Value));
    }

    [Fact]
    public void MatchVariants()
    {
        var file = GitAttributeFile.LoadStandalone(Fixture("attr/attr1"));

        Assert.Equal(10, file.Rules.Count);

        // A thorough check of this rule, then only what's unique for the later ones
        var rule = file.Rules[0];
        Assert.Equal("pat0", rule.Match.Pattern);
        var assign = Assert.Single(rule.Assigns!);
        Assert.Equal("attr0", assign.Name);
        Assert.Equal(GitAttributeAssignment.HashName("attr0"), assign.NameHash);
        Assert.True(assign.ToValue().IsTrue);

        rule = file.Rules[1];
        Assert.Equal("pat1", rule.Match.Pattern);
        Assert.NotEqual(default, rule.Match.Flags & GitAttributeFNMatchFlags.Negate);

        rule = file.Rules[2];
        Assert.Equal("pat2", rule.Match.Pattern);
        Assert.NotEqual(default, rule.Match.Flags & GitAttributeFNMatchFlags.Directory);

        rule = file.Rules[3];
        Assert.Equal("pat3dir/pat3file", rule.Match.Pattern);
        Assert.NotEqual(default, rule.Match.Flags & GitAttributeFNMatchFlags.FullPath);

        rule = file.Rules[4];
        Assert.Equal("pat4.*", rule.Match.Pattern);
        Assert.NotEqual(default, rule.Match.Flags & GitAttributeFNMatchFlags.HasWild);

        rule = file.Rules[5];
        Assert.Equal("*.pat5", rule.Match.Pattern);
        Assert.NotEqual(default, rule.Match.Flags & GitAttributeFNMatchFlags.HasWild);

        rule = file.Rules[7];
        Assert.Equal("pat7[a-e]??[xyz]", rule.Match.Pattern);
        Assert.NotEqual(default, rule.Match.Flags & GitAttributeFNMatchFlags.HasWild);
        assign = Assert.Single(rule.Assigns!);
        Assert.Equal("attr7", assign.Name);
        Assert.True(assign.ToValue().IsTrue);

        rule = file.Rules[8];
        Assert.Equal("pat8 with spaces", rule.Match.Pattern);

        rule = file.Rules[9];
        Assert.Equal("pat9", rule.Match.Pattern);
    }

    private static void CheckOneAssign(GitAttributeFile file, int ruleIndex, string pattern, string name, AttrExpect expected, string? expectedString)
    {
        var rule = file.Rules[ruleIndex];

        Assert.Equal(pattern, rule.Match.Pattern);
        var assign = Assert.Single(rule.Assigns!);
        Assert.Equal(name, assign.Name);
        Assert.Equal(GitAttributeAssignment.HashName(name), assign.NameHash);

        AttrAssert.Check(expected, expectedString, name, assign.Value);
    }

    [Fact]
    public void AssignVariants()
    {
        var file = GitAttributeFile.LoadStandalone(Fixture("attr/attr2"));

        Assert.Equal(11, file.Rules.Count);

        CheckOneAssign(file, 0, "pat0", "simple", AttrExpect.True, null);
        CheckOneAssign(file, 1, "pat1", "neg", AttrExpect.False, null);
        CheckOneAssign(file, 2, "*", "notundef", AttrExpect.True, null);
        CheckOneAssign(file, 3, "pat2", "notundef", AttrExpect.Undefined, null);
        CheckOneAssign(file, 4, "pat3", "assigned", AttrExpect.String, "test-value");
        CheckOneAssign(file, 5, "pat4", "rule-with-more-chars", AttrExpect.String, "value-with-more-chars");
        CheckOneAssign(file, 6, "pat5", "empty", AttrExpect.True, null);
        CheckOneAssign(file, 7, "pat6", "negempty", AttrExpect.False, null);

        // Assignments are sorted by hash value, so look them up by name
        var rule = file.Rules[8];
        Assert.Equal("pat7", rule.Match.Pattern);
        Assert.Equal(5, rule.Assigns!.Count);
        Assert.True(rule.LookupAssignment("multiple")!.ToValue().IsTrue);
        Assert.True(rule.LookupAssignment("single")!.ToValue().IsFalse);
        Assert.Equal("1", rule.LookupAssignment("values")!.Value);
        Assert.Equal("a-really-long-value/*", rule.LookupAssignment("also")!.Value);
        Assert.Equal("yes!", rule.LookupAssignment("happy")!.Value);
        Assert.Null(rule.LookupAssignment("other"));

        rule = file.Rules[9];
        Assert.Equal("pat8", rule.Match.Pattern);
        Assert.Equal(2, rule.Assigns!.Count);
        Assert.True(rule.LookupAssignment("again")!.ToValue().IsTrue);
        Assert.Equal("12321", rule.LookupAssignment("another")!.Value);

        CheckOneAssign(file, 10, "pat9", "at-eof", AttrExpect.False, null);
    }

    private static void AssertExamples(GitAttributeFile file)
    {
        var rule = file.Rules[0];
        Assert.Equal("*.java", rule.Match.Pattern);
        Assert.Equal(3, rule.Assigns!.Count);
        Assert.Equal("java", rule.LookupAssignment("diff")!.Value);
        Assert.True(rule.LookupAssignment("crlf")!.ToValue().IsFalse);
        Assert.True(rule.LookupAssignment("myAttr")!.ToValue().IsTrue);
        Assert.Null(rule.LookupAssignment("missing"));

        rule = file.Rules[1];
        Assert.Equal("NoMyAttr.java", rule.Match.Pattern);
        var assign = Assert.Single(rule.Assigns!);
        Assert.Equal("myAttr", assign.Name);
        Assert.True(assign.ToValue().IsUnspecified);

        rule = file.Rules[2];
        Assert.Equal("README", rule.Match.Pattern);
        assign = Assert.Single(rule.Assigns!);
        Assert.Equal("caveat", assign.Name);
        Assert.Equal("unspecified", assign.Value);
    }

    [Fact]
    public void CheckAttrExamples()
    {
        var file = GitAttributeFile.LoadStandalone(Fixture("attr/attr3"));

        Assert.Equal(3, file.Rules.Count);
        AssertExamples(file);
    }

    [Fact]
    public void Whitespace()
    {
        var file = GitAttributeFile.LoadStandalone(Fixture("attr/attr4"));

        Assert.Equal(3, file.Rules.Count);
        AssertExamples(file);
    }
}

/// <summary>
/// Tests attribute lookups.
/// </summary>
public class AttributeLookupTests : SharpGit2BasicTests
{
    [Fact]
    public void Simple()
    {
        var file = GitAttributeFile.LoadStandalone(Fixture("attr/attr0"));
        Assert.Equal(1, file.Rules.Count);

        var path = new GitAttributePath("test", null, null);
        Assert.Equal("test", path.RelativePath.ToString());
        Assert.Equal("test", path.Basename.ToString());
        Assert.False(path.IsDirectory);

        Assert.True(file.TryLookupOne(in path, "binary", out var value));
        Assert.True(value.IsTrue);

        Assert.False(file.TryLookupOne(in path, "missing", out _));
    }

    private static void RunCases(GitAttributeFile file, (string Path, string Attr, AttrExpect Expected, string? Str)[] cases, bool forceDirectory)
    {
        foreach (var (pathName, attr, expected, str) in cases)
        {
            var path = new GitAttributePath(pathName, null, null);

            if (forceDirectory)
            {
                path.IsDirectory = true;
            }

            file.TryLookupOne(in path, attr, out var value);

            AttrAssert.Check(expected, str, $"{pathName} {attr}", value);
        }
    }

    [Fact]
    public void MatchVariants()
    {
        (string, string, AttrExpect, string?)[] directoryCases =
        [
            ("pat2", "attr2", AttrExpect.True, null),
            ("/testing/for/pat2", "attr2", AttrExpect.True, null),
            ("/not/pat2/yousee", "attr2", AttrExpect.Undefined, null),
            ("/fun/fun/fun/pat4.dir", "attr4", AttrExpect.True, null),
            ("foo.pat5", "attr5", AttrExpect.True, null),
        ];

        (string, string, AttrExpect, string?)[] cases =
        [
            // pat0 -> simple match
            ("pat0", "attr0", AttrExpect.True, null),
            ("/testing/for/pat0", "attr0", AttrExpect.True, null),
            ("relative/to/pat0", "attr0", AttrExpect.True, null),
            ("this-contains-pat0-inside", "attr0", AttrExpect.Undefined, null),
            ("this-aint-right", "attr0", AttrExpect.Undefined, null),
            ("/this/pat0/dont/match", "attr0", AttrExpect.Undefined, null),
            // negative match
            ("pat0", "attr1", AttrExpect.True, null),
            ("pat1", "attr1", AttrExpect.Undefined, null),
            ("/testing/for/pat1", "attr1", AttrExpect.Undefined, null),
            ("/testing/for/pat0", "attr1", AttrExpect.True, null),
            ("/testing/for/pat1/inside", "attr1", AttrExpect.True, null),
            ("misc", "attr1", AttrExpect.True, null),
            // dir match
            ("pat2", "attr2", AttrExpect.Undefined, null),
            ("/testing/for/pat2", "attr2", AttrExpect.Undefined, null),
            ("/not/pat2/yousee", "attr2", AttrExpect.Undefined, null),
            // path match
            ("pat3file", "attr3", AttrExpect.Undefined, null),
            ("/pat3dir/pat3file", "attr3", AttrExpect.True, null),
            ("pat3dir/pat3file", "attr3", AttrExpect.True, null),
            // pattern* match
            ("pat4.txt", "attr4", AttrExpect.True, null),
            ("/fun/fun/fun/pat4.c", "attr4", AttrExpect.True, null),
            ("pat4.", "attr4", AttrExpect.True, null),
            ("pat4", "attr4", AttrExpect.Undefined, null),
            // *pattern match
            ("foo.pat5", "attr5", AttrExpect.True, null),
            ("/this/is/ok.pat5", "attr5", AttrExpect.True, null),
            ("/this/is/bad.pat5/yousee.txt", "attr5", AttrExpect.Undefined, null),
            ("foo.pat5", "attr100", AttrExpect.Undefined, null),
            // glob match with slashes
            ("foo.pat6", "attr6", AttrExpect.Undefined, null),
            ("pat6/pat6/foobar.pat6", "attr6", AttrExpect.True, null),
            ("pat6/pat6/.pat6", "attr6", AttrExpect.True, null),
            ("pat6/pat6/extra/foobar.pat6", "attr6", AttrExpect.Undefined, null),
            ("/prefix/pat6/pat6/foobar.pat6", "attr6", AttrExpect.Undefined, null),
            ("/pat6/pat6/foobar.pat6", "attr6", AttrExpect.True, null),
            // complex pattern
            ("pat7a12z", "attr7", AttrExpect.True, null),
            ("pat7e__x", "attr7", AttrExpect.True, null),
            ("pat7b/1y", "attr7", AttrExpect.Undefined, null), // ? does not match /
            ("pat7e_x", "attr7", AttrExpect.Undefined, null),
            ("pat7aaaa", "attr7", AttrExpect.Undefined, null),
            ("pat7zzzz", "attr7", AttrExpect.Undefined, null),
            ("/this/can/be/anything/pat7a12z", "attr7", AttrExpect.True, null),
            ("but/it/still/must/match/pat7aaaa", "attr7", AttrExpect.Undefined, null),
            ("pat7aaay.fail", "attr7", AttrExpect.Undefined, null),
            // pattern with spaces
            ("pat8 with spaces", "attr8", AttrExpect.True, null),
            ("/gotta love/pat8 with spaces", "attr8", AttrExpect.True, null),
            ("failing pat8 with spaces", "attr8", AttrExpect.Undefined, null),
            ("spaces", "attr8", AttrExpect.Undefined, null),
            // pattern at eof
            ("pat9", "attr9", AttrExpect.True, null),
            ("/eof/pat9", "attr9", AttrExpect.True, null),
            ("pat", "attr9", AttrExpect.Undefined, null),
            ("at9", "attr9", AttrExpect.Undefined, null),
            ("pat9.fail", "attr9", AttrExpect.Undefined, null),
        ];

        var file = GitAttributeFile.LoadStandalone(Fixture("attr/attr1"));
        Assert.Equal(10, file.Rules.Count);

        var path = new GitAttributePath("/testing/for/pat0", null, null);
        Assert.Equal("pat0", path.Basename.ToString());

        RunCases(file, cases, false);
        RunCases(file, directoryCases, true);
    }

    [Fact]
    public void AssignVariants()
    {
        (string, string, AttrExpect, string?)[] cases =
        [
            // pat0 -> simple assign
            ("pat0", "simple", AttrExpect.True, null),
            ("/testing/pat0", "simple", AttrExpect.True, null),
            ("pat0", "fail", AttrExpect.Undefined, null),
            ("/testing/pat0", "fail", AttrExpect.Undefined, null),
            // negative assign
            ("pat1", "neg", AttrExpect.False, null),
            ("/testing/pat1", "neg", AttrExpect.False, null),
            ("pat1", "fail", AttrExpect.Undefined, null),
            ("/testing/pat1", "fail", AttrExpect.Undefined, null),
            // forced undef
            ("pat1", "notundef", AttrExpect.True, null),
            ("pat2", "notundef", AttrExpect.Undefined, null),
            ("/lead/in/pat1", "notundef", AttrExpect.True, null),
            ("/lead/in/pat2", "notundef", AttrExpect.Undefined, null),
            // assign value
            ("pat3", "assigned", AttrExpect.String, "test-value"),
            ("pat3", "notassigned", AttrExpect.Undefined, null),
            // assign value
            ("pat4", "rule-with-more-chars", AttrExpect.String, "value-with-more-chars"),
            ("pat4", "notassigned-rule-with-more-chars", AttrExpect.Undefined, null),
            // empty assignments
            ("pat5", "empty", AttrExpect.True, null),
            ("pat6", "negempty", AttrExpect.False, null),
            // multiple assignment
            ("pat7", "multiple", AttrExpect.True, null),
            ("pat7", "single", AttrExpect.False, null),
            ("pat7", "values", AttrExpect.String, "1"),
            ("pat7", "also", AttrExpect.String, "a-really-long-value/*"),
            ("pat7", "happy", AttrExpect.String, "yes!"),
            ("pat8", "again", AttrExpect.True, null),
            ("pat8", "another", AttrExpect.String, "12321"),
            // bad assignment
            ("patbad0", "simple", AttrExpect.Undefined, null),
            ("patbad0", "notundef", AttrExpect.True, null),
            ("patbad1", "simple", AttrExpect.Undefined, null),
            // eof assignment
            ("pat9", "at-eof", AttrExpect.False, null),
        ];

        var file = GitAttributeFile.LoadStandalone(Fixture("attr/attr2"));
        Assert.Equal(11, file.Rules.Count);

        RunCases(file, cases, false);
    }

    [Fact]
    public void CheckAttrExamples()
    {
        (string, string, AttrExpect, string?)[] cases =
        [
            ("foo.java", "diff", AttrExpect.String, "java"),
            ("foo.java", "crlf", AttrExpect.False, null),
            ("foo.java", "myAttr", AttrExpect.True, null),
            ("foo.java", "other", AttrExpect.Undefined, null),
            ("/prefix/dir/foo.java", "diff", AttrExpect.String, "java"),
            ("/prefix/dir/foo.java", "crlf", AttrExpect.False, null),
            ("/prefix/dir/foo.java", "myAttr", AttrExpect.True, null),
            ("/prefix/dir/foo.java", "other", AttrExpect.Undefined, null),
            ("NoMyAttr.java", "crlf", AttrExpect.False, null),
            ("NoMyAttr.java", "myAttr", AttrExpect.Undefined, null),
            ("NoMyAttr.java", "other", AttrExpect.Undefined, null),
            ("/prefix/dir/NoMyAttr.java", "crlf", AttrExpect.False, null),
            ("/prefix/dir/NoMyAttr.java", "myAttr", AttrExpect.Undefined, null),
            ("/prefix/dir/NoMyAttr.java", "other", AttrExpect.Undefined, null),
            ("README", "caveat", AttrExpect.String, "unspecified"),
            ("/specific/path/README", "caveat", AttrExpect.String, "unspecified"),
            ("README", "missing", AttrExpect.Undefined, null),
            ("/specific/path/README", "missing", AttrExpect.Undefined, null),
        ];

        var file = GitAttributeFile.LoadStandalone(Fixture("attr/attr3"));
        Assert.Equal(3, file.Rules.Count);

        RunCases(file, cases, false);
    }

    [Fact]
    public void FromBuffer()
    {
        (string, string, AttrExpect, string?)[] cases =
        [
            ("abc", "foo", AttrExpect.True, null),
            ("abc", "bar", AttrExpect.True, null),
            ("abc", "baz", AttrExpect.True, null),
            ("aaa", "foo", AttrExpect.True, null),
            ("aaa", "bar", AttrExpect.Undefined, null),
            ("aaa", "baz", AttrExpect.True, null),
            ("qqq", "foo", AttrExpect.Undefined, null),
            ("qqq", "bar", AttrExpect.Undefined, null),
            ("qqq", "baz", AttrExpect.True, null),
        ];

        var file = new GitAttributeFile(null, default);

        GitAttributeFile.ParseBuffer(null, file, "a* foo\nabc bar\n* baz", true);

        Assert.Equal(3, file.Rules.Count);

        RunCases(file, cases, false);
    }
}
