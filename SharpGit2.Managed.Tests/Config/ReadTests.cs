using System.Text;

using SharpGit2.Managed.Config;

namespace SharpGit2.Managed.Tests.Config;

/// <summary>
/// Tests for reading config files.
/// </summary>
public class ReadTests : ConfigTestBase
{
    private static void AssertOpenFails(string path)
    {
        Assert.ThrowsAny<GitConfigException>(() => GitConfig.OpenOnDisk(path).Dispose());
    }

    [Theory]
    [InlineData(1024)]
    [InlineData(2048)]
    public void LineEndingAtTheParserBufferEnd(int boundary)
    {
        // A line that ends exactly where the parser's buffer (1024 characters) ends, which used to
        // crash the parser when it read more
        var builder = new StringBuilder("[core]\n");
        int count = 0;

        while (builder.Length < boundary - 32)
        {
            builder.Append($"\tkey{count++} = value\n");
        }

        string last = $"\tkey{count} = ";
        int valueLength = boundary - builder.Length - last.Length - 1;
        builder.Append(last).Append('x', valueLength).Append('\n');
        Assert.Equal(boundary, builder.Length);

        builder.Append("[after]\n\tkey = 1\n");

        this.MakeFile("boundary", builder.ToString());

        using var cfg = this.Open("boundary");
        Assert.Equal(1, cfg.GetInt32("after.key"));
        Assert.Equal(new string('x', valueLength), cfg.GetString($"core.key{count}"));
    }

    [Fact]
    public void SimpleRead()
    {
        using var cfg = GitConfig.OpenOnDisk(Fixture("config/config0"));

        Assert.Equal(0, cfg.GetInt32("core.repositoryformatversion"));
        Assert.True(cfg.GetBoolean("core.filemode"));
        Assert.False(cfg.GetBoolean("core.bare"));
        Assert.True(cfg.GetBoolean("core.logallrefupdates"));
    }

    [Fact]
    public void CaseSensitive()
    {
        using var cfg = GitConfig.OpenOnDisk(Fixture("config/config1"));

        Assert.Equal("true", cfg.GetString("this.that.other"));
        Assert.Equal("yes", cfg.GetString("this.That.other"));

        Assert.True(cfg.GetBoolean("this.that.other"));
        Assert.True(cfg.GetBoolean("this.That.other"));

        // This one doesn't exist
        Assert.Null(cfg.GetBoolean("this.thaT.other"));
    }

    /// <summary>
    /// A backslash as the last non-space character on a line continues the value on the next line; the
    /// lines are joined with a space.
    /// </summary>
    [Fact]
    public void MultilineValue()
    {
        using var cfg = GitConfig.OpenOnDisk(Fixture("config/config2"));

        Assert.Equal("one one one two two three three", cfg.GetString("this.That.and"));
    }

    [Fact]
    public void MultilineValueAndEof()
    {
        string path = this.MakeFile("testconfig", "[header]\n  key1 = foo\\\n");

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.Equal("foo", cfg.GetString("header.key1"));
    }

    [Fact]
    public void MultilineEof()
    {
        string path = this.MakeFile("testconfig", "[header]\n  key1 = \\\n");

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.Equal("", cfg.GetString("header.key1"));
    }

    /// <summary>
    /// Subsection names in this declaration form are case-insensitive.
    /// </summary>
    [Fact]
    public void SubsectionHeader()
    {
        using var cfg = GitConfig.OpenOnDisk(Fixture("config/config3"));

        Assert.Equal("hello", cfg.GetString("section.subsection.var"));

        // The subsection is transformed to lower-case
        Assert.Null(cfg.GetString("section.subSectIon.var"));
    }

    /// <summary>
    /// A variable without a value is a boolean "true" (git semantics) and has an empty string value.
    /// </summary>
    [Fact]
    public void LoneVariableIsTrue()
    {
        using var cfg = GitConfig.OpenOnDisk(Fixture("config/config4"));

        Assert.True(cfg.GetBoolean("some.section.variable"));
    }

    [Fact]
    public void LoneVariableIsNotAnInteger()
    {
        using var cfg = GitConfig.OpenOnDisk(Fixture("config/config4"));

        Assert.ThrowsAny<GitException>(() => cfg.GetInt32("some.section.variable"));
    }

    [Fact]
    public void LoneVariableHasEmptyStringValue()
    {
        using var cfg = GitConfig.OpenOnDisk(Fixture("config/config4"));

        Assert.Equal("", cfg.GetString("some.section.variable"));
    }

    /// <summary>
    /// A variable followed by '=' is accepted, but it's not considered true.
    /// </summary>
    [Fact]
    public void LoneVariableWithEqualsIsFalse()
    {
        using var cfg = GitConfig.OpenOnDisk(Fixture("config/config4"));

        Assert.Equal("", cfg.GetString("some.section.variableeq"));
        Assert.False(cfg.GetBoolean("some.section.variableeq"));
    }

    [Fact]
    public void NumberSuffixes()
    {
        using var cfg = GitConfig.OpenOnDisk(Fixture("config/config5"));

        Assert.Equal(1, cfg.GetInt64("number.simple"));
        Assert.Equal(1 * 1024, cfg.GetInt64("number.k"));
        Assert.Equal(1 * 1024, cfg.GetInt64("number.kk"));
        Assert.Equal(1 * 1024 * 1024, cfg.GetInt64("number.m"));
        Assert.Equal(1 * 1024 * 1024, cfg.GetInt64("number.mm"));
        Assert.Equal(1 * 1024 * 1024 * 1024, cfg.GetInt64("number.g"));
        Assert.Equal(1 * 1024 * 1024 * 1024, cfg.GetInt64("number.gg"));
    }

    [Fact]
    public void BlankLines()
    {
        using var cfg = GitConfig.OpenOnDisk(Fixture("config/config6"));

        Assert.True(cfg.GetBoolean("valid.subsection.something"));
        Assert.False(cfg.GetBoolean("something.else.something"));
    }

    [Fact]
    public void InvalidExtHeaders()
    {
        AssertOpenFails(Fixture("config/config7"));
    }

    [Fact]
    public void EmptyFiles()
    {
        using var cfg = GitConfig.OpenOnDisk(Fixture("config/config8"));
    }

    [Fact]
    public void SymbolHeaders()
    {
        using var cfg = GitConfig.OpenOnDisk(Fixture("config/config20"));

        Assert.Equal("a", cfg.GetString("valid.[subsection].something"));
        Assert.Equal("grand", cfg.GetString("sec.[subsec]/child.parent"));
        Assert.Equal("dvcs", cfg.GetString("sec2.[subsec2]/child2.type"));
        Assert.Equal("git", cfg.GetString("sec3.escape\"quote.vcs"));
        Assert.Equal("git2", cfg.GetString("sec4.escaping\\slash.lib"));
    }

    [Fact]
    public void MultilineMultipleQuotedCommentChars()
    {
        using var cfg = GitConfig.OpenOnDisk(Fixture("config/config21"));
    }

    [Fact]
    public void MultilineMultipleQuotedQuoteAtBeginningOfLine()
    {
        using var cfg = GitConfig.OpenOnDisk(Fixture("config/config22"));

        Assert.Equal("cmd ;; ;; bar", cfg.GetString("alias.m"));
        Assert.Equal("'; ; something '", cfg.GetString("alias.m2"));
    }

    [Fact]
    public void HeaderInLastLine()
    {
        using var cfg = GitConfig.OpenOnDisk(Fixture("config/config10"));
    }

    [Fact]
    public void Prefixes()
    {
        using var cfg = GitConfig.OpenOnDisk(Fixture("config/config9"));

        Assert.Equal("http://example.com/git/ab", cfg.GetString("remote.ab.url"));
        Assert.Equal("http://example.com/git/abba", cfg.GetString("remote.abba.url"));
    }

    [Fact]
    public void EscapingQuotes()
    {
        using var cfg = GitConfig.OpenOnDisk(Fixture("config/config13"));

        Assert.Equal("\"C:/Program Files/Nonsense/bah.exe\" \"--some option\"", cfg.GetString("core.editor"));
    }

    [Fact]
    public void InvalidEscapeSequence()
    {
        string path = this.MakeFile("testconfig", "[header]\n  key1 = \\\\\\;\n  key2 = value2\n");

        AssertOpenFails(path);
    }

    [Fact]
    public void Foreach()
    {
        using var cfg = WithFiles(
            (Fixture("config/config9"), GitConfigLevel.System),
            (Fixture("config/config15"), GitConfigLevel.Global));

        int count = 0;
        foreach (var entry in cfg)
        {
            if (entry.Value is "7" or "17")
            {
                Assert.Equal(GitConfigLevel.Global, entry.Level);
            }
            else
            {
                Assert.Equal(GitConfigLevel.System, entry.Level);
            }

            count++;
        }

        Assert.Equal(7, count);
    }

    /// <summary>
    /// Entries are enumerated from the lowest priority level to the highest.
    /// </summary>
    [Fact]
    public void IteratorOrder()
    {
        string[] keys =
        [
            "core.dummy2",
            "core.verylong",
            "core.dummy",
            "remote.ab.url",
            "remote.abba.url",
            "core.dummy2",
            "core.global"
        ];

        using var cfg = WithFiles(
            (Fixture("config/config9"), GitConfigLevel.System),
            (Fixture("config/config15"), GitConfigLevel.Global));

        Assert.Equal(keys, cfg.Select(x => x.Name));
    }

    [Fact]
    public void IteratorCanBeStoppedEarly()
    {
        using var cfg = WithFiles(
            (Fixture("config/config9"), GitConfigLevel.System),
            (Fixture("config/config15"), GitConfigLevel.Global));

        Assert.Equal(3, cfg.Take(3).Count());
    }

    [Theory]
    [InlineData("core.*", 3)]
    [InlineData("remote\\.ab.*", 2)]
    [InlineData(".*url$", 2)]
    [InlineData(".*dummy.*", 2)]
    [InlineData(".*nomatch.*", 0)]
    public void ForeachMatch(string pattern, int expected)
    {
        using var cfg = GitConfig.OpenOnDisk(Fixture("config/config9"));

        Assert.Equal(expected, cfg.EnumerateRegex(pattern).Count());
    }

    [Fact]
    public void IteratorInvalidGlob()
    {
        using var cfg = GitConfig.OpenOnDisk(Fixture("config/config9"));

        Assert.ThrowsAny<ArgumentException>(() => cfg.EnumerateRegex("*"));
    }

    [Fact]
    public void WhitespaceNotRequiredAroundAssignment()
    {
        using var cfg = GitConfig.OpenOnDisk(Fixture("config/config14"));

        Assert.Equal("c", cfg.GetString("a.b"));
        Assert.Equal("f", cfg.GetString("d.e"));
    }

    [Fact]
    public void ReadGitConfigEntry()
    {
        string path = Fixture("config/config9");

        using var cfg = WithFiles((path, GitConfigLevel.System));

        var entry = cfg.GetEntry("core.dummy2");

        Assert.Equal("core.dummy2", entry.Name);
        Assert.Equal("42", entry.Value);
        Assert.Equal(GitConfigLevel.System, entry.Level);
        Assert.Equal("file", entry.BackendType);
        Assert.Equal(path, entry.OriginPath);
    }

    /// <summary>
    /// <list type="bullet">
    /// <item>config9 has: core.dummy2=42</item>
    /// <item>config15 has: core.dummy2=7</item>
    /// <item>config16 has: core.dummy2=28</item>
    /// </list>
    /// </summary>
    [Fact]
    public void LocalConfigOverridesGlobalConfigOverridesSystemConfig()
    {
        using (var cfg = WithFiles(
                   (Fixture("config/config9"), GitConfigLevel.System),
                   (Fixture("config/config15"), GitConfigLevel.Global),
                   (Fixture("config/config16"), GitConfigLevel.Local)))
        {
            Assert.Equal(28, cfg.GetInt32("core.dummy2"));
        }

        using (var cfg = WithFiles(
                   (Fixture("config/config9"), GitConfigLevel.System),
                   (Fixture("config/config15"), GitConfigLevel.Global)))
        {
            Assert.Equal(7, cfg.GetInt32("core.dummy2"));
        }
    }

    /// <summary>
    /// <list type="bullet">
    /// <item>config9 has no core.global, config15 has core.global=17, config16 has core.global=29</item>
    /// <item>config9 and config15 have no core.system, config16 has core.system=11</item>
    /// </list>
    /// </summary>
    [Fact]
    public void FallbackFromLocalToGlobalAndFromGlobalToSystem()
    {
        using var cfg = WithFiles(
            (Fixture("config/config9"), GitConfigLevel.System),
            (Fixture("config/config15"), GitConfigLevel.Global),
            (Fixture("config/config16"), GitConfigLevel.Local));

        Assert.Equal(17, cfg.GetInt32("core.global"));
        Assert.Equal(11, cfg.GetInt32("core.system"));
    }

    [FactOnUnix]
    public void ParentDirIsFile()
    {
        using var cfg = new GitConfig();

        // Adding a file must still work when its parent path is not a directory.
        cfg.AddFileOnDisk(Path.Combine(this.MakeFile("not-a-directory", ""), ".gitconfig"), GitConfigLevel.System, null, false);

        Assert.Empty(cfg);
    }

    /// <summary>
    /// <para>config18: int32global = 28, int64global = 9223372036854775803, boolglobal = true,
    /// stringglobal = I'm a global config value!</para>
    /// <para>config19: int32global = -1, int64global = -2, boolglobal = false, stringglobal = don't find me!</para>
    /// </summary>
    [Fact]
    public void SimpleReadFromSpecificLevel()
    {
        const long expected = +9223372036854775803;

        using var cfg = WithFiles(
            (Fixture("config/config18"), GitConfigLevel.Global),
            (Fixture("config/config19"), GitConfigLevel.System));

        using var specific = cfg.OpenLevel(GitConfigLevel.Global);

        Assert.Equal(28, specific.GetInt32("core.int32global"));
        Assert.Equal(expected, specific.GetInt64("core.int64global"));
        Assert.True(specific.GetBoolean("core.boolglobal"));
        Assert.Equal("I'm a global config value!", specific.GetString("core.stringglobal"));
    }

    [Fact]
    public void CanLoadAndParseAnEmptyConfigFile()
    {
        string path = this.MakeFile("testconfig", "");

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.Null(cfg.GetInt32("nope.neither"));
        Assert.False(cfg.TryGetEntry("nope.neither", out _));
        Assert.Throws<KeyNotFoundException>(() => cfg.GetEntry("nope.neither"));
    }

    [Fact]
    public void CorruptHeader()
    {
        AssertOpenFails(this.MakeFile("testconfig", "[sneaky ] \"quoted closing quote mark\\\""));
    }

    [Fact]
    public void CorruptHeader2()
    {
        AssertOpenFails(this.MakeFile("testconfig", "[unclosed \"bracket\"\n    lib = git2\n"));
    }

    [Fact]
    public void CorruptHeader3()
    {
        AssertOpenFails(this.MakeFile("testconfig", "[unclosed \"slash\\\"]\n    lib = git2\n"));
    }

    [Theory]
    [InlineData("[foo]\n    has_underscore = git2\n")]
    [InlineData("[foo]\n  has/slash = git2\n")]
    [InlineData("[foo]\n  has+plus = git2\n")]
    [InlineData("[no_key]\n  = git2\n")]
    public void InvalidKeyChars(string content)
    {
        AssertOpenFails(this.MakeFile("testconfig", content));
    }

    [Fact]
    public void LoneVariableWithTrailingWhitespace()
    {
        string path = this.MakeFile("testconfig", "[foo]\n    lonevariable   \n");

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.True(cfg.GetBoolean("foo.lonevariable"));
    }

    [Fact]
    public void OverrideVariable()
    {
        string path = this.MakeFile("testconfig", "[some] var = one\nvar = two");

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.Equal("two", cfg.GetString("some.var"));
    }

    [Fact]
    public void CrlfStyleLineEndings()
    {
        string path = this.MakeFile("testconfig", "[some]\r\n var = value\r\n");

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.Equal("value", cfg.GetString("some.var"));
    }

    [Fact]
    public void TrailingCrlf()
    {
        string path = this.MakeFile("testconfig", "[some]\r\n var = value\r\n\r\n");

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.Equal("value", cfg.GetString("some.var"));
    }

    [Fact]
    public void Bom()
    {
        string path = this.MakeFile("testconfig", "\uFEFF[some]\n var = value\n");

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.Equal("value", cfg.GetString("some.var"));
    }

    [Fact]
    public void BomAsRawBytes()
    {
        string path = this.MakeFile("testconfig", [0xEF, 0xBB, 0xBF, .. "[some]\n var = value\n"u8]);

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.Equal("value", cfg.GetString("some.var"));
    }

    [Fact]
    public void ArbitraryWhitespaceBeforeSubsection()
    {
        string path = this.MakeFile("testconfig", "[some \t \"subsection\"]\n var = value\n");

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.Equal("value", cfg.GetString("some.subsection.var"));
    }

    [Fact]
    public void NoWhitespaceAfterSubsection()
    {
        AssertOpenFails(this.MakeFile("testconfig", "[some \"subsection\" ]\n var = value\n"));
    }

    [Fact]
    public void InvalidSpaceSection()
    {
        AssertOpenFails(this.MakeFile("testconfig", "\uFEFF[some section]\n var = value\n"));
    }

    [Fact]
    public void InvalidQuotedFirstSection()
    {
        AssertOpenFails(this.MakeFile("testconfig", "\uFEFF[\"some\"]\n var = value\n"));
    }

    [Fact]
    public void InvalidUnquotedSubsection()
    {
        AssertOpenFails(this.MakeFile("testconfig", "\uFEFF[some sub section]\n var = value\n"));
    }

    [Fact]
    public void InvalidQuotedThirdSection()
    {
        AssertOpenFails(this.MakeFile("testconfig", "\uFEFF[some sub \"section\"]\n var = value\n"));
    }

    /// <summary>
    /// git silently ignores configuration files that are not readable. Opening such a file directly fails,
    /// so loading the repository's config skips it.
    /// </summary>
    [FactOnUnix]
    public void UnreadableFileIgnored()
    {
        string path = this.MakeFile("testconfig", "[some] var = value\n[some \"OtheR\"] var = value");
        File.SetUnixFileMode(path, UnixFileMode.None);

        try
        {
            Assert.Throws<GitConfigNotFoundException>(() => GitConfig.OpenOnDisk(path));

            using var cfg = new GitConfig();
            Assert.Throws<GitConfigNotFoundException>(() => cfg.AddFileOnDisk(path, GitConfigLevel.Local, null, false));
            Assert.False(cfg.TryOpenLevel(GitConfigLevel.Local, out _));
        }
        finally
        {
            File.SetUnixFileMode(path, GitConfig.FileMode);
        }
    }

    [Fact]
    public void DirectoryIsNotAConfigFile()
    {
        string path = this.P("a-directory");
        Directory.CreateDirectory(path);

        // A directory is read as not found, like an unreadable file
        Assert.Throws<GitConfigNotFoundException>(() => GitConfig.OpenOnDisk(path));
    }

    [Fact]
    public void MissingFileIsIgnored()
    {
        using var cfg = GitConfig.OpenOnDisk(this.P("does-not-exist"));

        Assert.Empty(cfg);
    }

    [Fact]
    public void SingleLine()
    {
        string path = this.MakeFile("testconfig", "[some] var = value\n[some \"OtheR\"] var = value");

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.Equal("value", cfg.GetString("some.var"));
            Assert.Equal("value", cfg.GetString("some.OtheR.var"));
        }

        this.MakeFile("testconfig", "[some] var = value\n[some \"OtheR\"]var = value");

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.Equal("value", cfg.GetString("some.var"));
            Assert.Equal("value", cfg.GetString("some.OtheR.var"));
        }
    }

    /// <summary>
    /// Reading a key that has no section fails, yet such a key still shows up when the config store is enumerated.
    /// Git behaves the same way, as git-config(1) describes.
    /// </summary>
    [Fact]
    public void NoSection()
    {
        using var cfg = GitConfig.OpenOnDisk(Fixture("config/config-nosection"));

        Assert.ThrowsAny<ArgumentException>(() => cfg.GetString("key"));

        Assert.Single(cfg.Where(x => x.Name == "key"));
    }

    [Fact]
    public void MultipleSectionsAndComments()
    {
        string path = this.MakeFile(
            "testconfig",
            "# leading comment\n[a]\n  one = 1 # trailing\n; whole line\n[b \"x\"]\n  two = \"2 # not a comment\" ; comment\n");

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.Equal("1", cfg.GetString("a.one"));
        Assert.Equal("2 # not a comment", cfg.GetString("b.x.two"));
    }

    [Fact]
    public void KeysAreCaseInsensitiveExceptForSubsection()
    {
        string path = this.MakeFile("testconfig", "[SoMe \"Sub\"]\n VaR = value\n");

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.Equal("value", cfg.GetString("some.Sub.var"));
        Assert.Equal("value", cfg.GetString("SOME.Sub.VAR"));
        Assert.Null(cfg.GetString("some.sub.var"));
    }

    [Fact]
    public void EntryNamesAreNormalized()
    {
        string path = this.MakeFile("testconfig", "[SoMe \"Sub\"]\n VaR = value\n");

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.Equal("some.Sub.var", Assert.Single(cfg).Name);
    }

    [Fact]
    public void Utf8ValuesAreDecoded()
    {
        string path = this.MakeFile("testconfig", "[user]\n name = Jörg Müller \U0001F600\n");

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.Equal("Jörg Müller \U0001F600", cfg.GetString("user.name"));
    }

    [Fact]
    public void LastEntryWinsForDuplicateKeysAcrossSections()
    {
        string path = this.MakeFile("testconfig", "[a]\nk = 1\n[b]\nk = x\n[a]\nk = 2\n");

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.Equal("2", cfg.GetString("a.k"));
        Assert.Equal("x", cfg.GetString("b.k"));
    }

    [Fact]
    public void ReadFileWithoutTrailingNewline()
    {
        string path = this.MakeFile("testconfig", "[a]\nk = 1");

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.Equal(1, cfg.GetInt32("a.k"));
    }

    [Fact]
    public void DisposedConfigThrows()
    {
        var cfg = GitConfig.OpenOnDisk(Fixture("config/config0"));
        cfg.Dispose();
        cfg.Dispose(); // Dispose may be called more than once

        Assert.Throws<ObjectDisposedException>(() => cfg.AddFileOnDisk(Fixture("config/config1"), GitConfigLevel.App, null, false));
    }

    [Fact]
    public void ReadEmptyNameArgumentsThrow()
    {
        using var cfg = GitConfig.OpenOnDisk(Fixture("config/config0"));

        Assert.Throws<ArgumentException>(() => cfg.GetString(""));
        Assert.Throws<ArgumentNullException>(() => cfg.GetString(null!));
        Assert.Throws<ArgumentException>(() => cfg.GetBoolean(" "));
        Assert.Throws<ArgumentException>(() => cfg.GetInt32(""));
        Assert.Throws<ArgumentException>(() => cfg.GetInt64(""));
        Assert.Throws<ArgumentException>(() => cfg.GetPath(""));
        Assert.Throws<ArgumentException>(() => cfg.GetEntry(""));
        Assert.False(cfg.TryGetEntry("", out _));
    }

    [Fact]
    public void GetBooleanThrowsOnInvalidValue()
    {
        string path = this.MakeFile("testconfig", "[a]\nk = maybe\n");

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.Throws<GitConfigException>(() => cfg.GetBoolean("a.k"));
    }

    [Fact]
    public void GetInt32ThrowsOnOverflowAndInvalidValue()
    {
        string path = this.MakeFile("testconfig", "[a]\nbig = 4294967296\nbad = twelve\nneg = -5\n");

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.Throws<GitConfigException>(() => cfg.GetInt32("a.big"));
        Assert.Throws<GitConfigException>(() => cfg.GetInt32("a.bad"));
        Assert.Equal(-5, cfg.GetInt32("a.neg"));
        Assert.Equal(4294967296L, cfg.GetInt64("a.big"));
        Assert.ThrowsAny<GitException>(() => cfg.GetInt64("a.bad"));
    }

    [Fact]
    public void GetBooleanAcceptsNumbers()
    {
        string path = this.MakeFile("testconfig", "[a]\nzero = 0\none = 1\nbig = 42\nneg = -1\n");

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.False(cfg.GetBoolean("a.zero"));
        Assert.True(cfg.GetBoolean("a.one"));
        Assert.True(cfg.GetBoolean("a.big"));
        Assert.True(cfg.GetBoolean("a.neg"));
    }

    [Fact]
    public void BooleanKeywordsAreCaseInsensitive()
    {
        string path = this.MakeFile("testconfig", "[a]\nt = TRUE\ny = Yes\no = oN\nf = FaLsE\nn = NO\nx = OFF\n");

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.True(cfg.GetBoolean("a.t"));
        Assert.True(cfg.GetBoolean("a.y"));
        Assert.True(cfg.GetBoolean("a.o"));
        Assert.False(cfg.GetBoolean("a.f"));
        Assert.False(cfg.GetBoolean("a.n"));
        Assert.False(cfg.GetBoolean("a.x"));
    }

    [Fact]
    public void NonAsciiPathInConfigFileName()
    {
        string path = this.MakeFile("cönfig-ü", "[a]\nk = v\n");

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.Equal("v", cfg.GetString("a.k"));
        Assert.Equal(path, cfg.GetEntry("a.k").OriginPath);
    }

    [Fact]
    public void LargeFileWithManyEntries()
    {
        var builder = new StringBuilder();

        for (int section = 0; section < 50; ++section)
        {
            builder.Append("[s").Append(section).Append("]\n");

            for (int i = 0; i < 100; ++i)
            {
                builder.Append("\tk").Append(i).Append(" = ").Append(section * 100 + i).Append('\n');
            }
        }

        string path = this.MakeFile("testconfig", builder.ToString());

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.Equal(5000, cfg.Count());
        Assert.Equal(4999, cfg.GetInt32("s49.k99"));
        Assert.Equal(0, cfg.GetInt32("s0.k0"));
    }
}
