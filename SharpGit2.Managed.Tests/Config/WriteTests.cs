using SharpGit2.Managed.Config;
using SharpGit2.Managed.Transaction;

namespace SharpGit2.Managed.Tests.Config;

/// <summary>
/// Tests for writing config files: adding, replacing and deleting entries, and creating files.
/// </summary>
public class WriteTests : ConfigTestBase
{
    private const string Section = "[section]\n\tname = value\n";

    #region add.c / new.c

    [Fact]
    public void AddToExistingSection()
    {
        string path = this.CopyConfigFixture("config10");

        using var cfg = GitConfig.OpenOnDisk(path);

        cfg.Set("empty.tmp", 5);
        Assert.Equal(5, cfg.GetInt32("empty.tmp"));

        Assert.True(cfg.DeleteEntry("empty.tmp"));
    }

    [Fact]
    public void AddToNewSection()
    {
        string path = this.CopyConfigFixture("config10");

        using var cfg = GitConfig.OpenOnDisk(path);

        cfg.Set("section.tmp", 5);
        Assert.Equal(5, cfg.GetInt32("section.tmp"));

        Assert.True(cfg.DeleteEntry("section.tmp"));
    }

    [Fact]
    public void WriteNewConfig()
    {
        string path = this.MakeFile("git-new-config", "");

        using (var config = GitConfig.OpenOnDisk(path))
        {
            config.Set("color.ui", "auto");
            config.Set("core.editor", "ed");
        }

        using (var config = GitConfig.OpenOnDisk(path))
        {
            Assert.Equal("auto", config.GetString("color.ui"));
            Assert.Equal("ed", config.GetString("core.editor"));
        }
    }

    #endregion

    [Fact]
    public void ReplaceValueWithMixedCaseName()
    {
        // Replacing a variable whose name has upper-case letters. Names in the file match case-insensitively,
        // and this used to add a second entry
        string path = this.CopyConfigFixture("config9");

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            cfg.Set("core.mixedCase", false);
            cfg.Set("core.mixedCase", true);
            cfg.Set("core.MIXEDcase", "last");
        }

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.Equal("last", cfg.GetString("core.mixedcase"));
            Assert.Single(cfg.EnumerateRegex("^core\\.mixedcase$"));
        }
    }

    [Fact]
    public void ReplaceValue()
    {
        const long expected = +9223372036854775803;
        string path = this.CopyConfigFixture("config9");

        // Disposing the config flushes the values to the file
        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            cfg.Set("core.dummy", 5);
        }

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.Equal(5, cfg.GetInt32("core.dummy"));
        }

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            cfg.Set("core.dummy", 1);
        }

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            cfg.Set("core.verylong", expected);
        }

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.Equal(expected, cfg.GetInt64("core.verylong"));
        }

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.Throws<GitConfigException>(() => cfg.GetInt32("core.verylong"));
        }

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            cfg.Set("core.verylong", 1L);
        }
    }

    [Fact]
    public void DeleteValue()
    {
        string path = this.CopyConfigFixture("config9");

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            cfg.Set("core.dummy", 5);
        }

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.True(cfg.DeleteEntry("core.dummy"));
        }

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.Null(cfg.GetInt32("core.dummy"));

            cfg.Set("core.dummy", 1);
        }
    }

    /// <summary>
    /// <list type="bullet">
    /// <item>config9 has: core.dummy2=42</item>
    /// <item>config15 has: core.dummy2=7</item>
    /// </list>
    /// </summary>
    [Fact]
    public void DeleteValueAtSpecificLevel()
    {
        string config9 = this.CopyConfigFixture("config9");
        string config15 = this.CopyConfigFixture("config15");

        using (var cfg = GitConfig.OpenOnDisk(config15))
        {
            Assert.Equal(7, cfg.GetInt32("core.dummy2"));
        }

        using (var cfg = WithFiles((config9, GitConfigLevel.Local), (config15, GitConfigLevel.Global)))
        using (var specific = cfg.OpenLevel(GitConfigLevel.Global))
        {
            Assert.True(specific.DeleteEntry("core.dummy2"));
        }

        using (var cfg = GitConfig.OpenOnDisk(config15))
        {
            Assert.Null(cfg.GetInt32("core.dummy2"));

            cfg.Set("core.dummy2", 7);
        }
    }

    /// <summary>
    /// Duplicate empty section headers must not prevent deleting config entries.
    /// </summary>
    [Fact]
    public void DeleteValueWithDuplicateHeader()
    {
        // This config is what remains after removing and re-adding the origin remote
        string path = this.MakeFile(
            "config-duplicate-header",
            "[remote \"origin\"]\n"
            + "[branch \"master\"]\n"
            + "\tremote = \"origin\"\n"
            + "[remote \"origin\"]\n"
            + "\turl = \"foo\"\n");

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.True(cfg.TryGetEntry("remote.origin.url", out _));

            Assert.True(cfg.DeleteEntry("remote.origin.url"));
        }

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.False(cfg.TryGetEntry("remote.origin.url", out _));
        }
    }

    /// <summary>
    /// Duplicate section headers must not make writing add a new entry when one already exists.
    /// </summary>
    [Fact]
    public void AddValueWithDuplicateHeader()
    {
        // c = old should be replaced by c = new.
        // Before the fix, c = new was inserted under the first 'foo' header.
        string path = this.MakeFile(
            "config-duplicate-insert",
            "[foo]\n  a = b\n[other]\n  a = b\n[foo]\n  c = old\n");

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            using (var snapshot = cfg.CreateSnapshot())
            {
                Assert.Equal("old", snapshot.GetString("foo.c"));
            }

            cfg.Set("foo.c", "new");
        }

        using (var cfg = GitConfig.OpenOnDisk(path))
        using (var snapshot = cfg.CreateSnapshot())
        {
            Assert.Equal("new", snapshot.GetString("foo.c"));

            // The stale "c = old" must be gone, and there must be exactly one foo.c
            Assert.Single(snapshot.EnumerateMultiVar("foo.c"));
        }
    }

    [Fact]
    public void OverwriteValueWithDuplicateHeader()
    {
        // This config is what remains after removing and re-adding the origin remote
        string path = this.MakeFile(
            "config-duplicate-header",
            "[remote \"origin\"]\n"
            + "[branch \"master\"]\n"
            + "\tremote = \"origin\"\n"
            + "[remote \"origin\"]\n"
            + "\turl = \"foo\"\n");

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.True(cfg.TryGetEntry("remote.origin.url", out _));

            cfg.Set("remote.origin.url", "newurl");
        }

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.Equal("newurl", cfg.GetEntry("remote.origin.url").Value);
        }
    }

    [Fact]
    public void OverwriteMultivarWithinDuplicateHeader()
    {
        // This config is what remains after removing and re-adding the origin remote
        string path = this.MakeFile(
            "config-duplicate-header",
            "[remote \"origin\"]\n"
            + "\turl = \"bar\"\n"
            + "[branch \"master\"]\n"
            + "\tremote = \"origin\"\n"
            + "[remote \"origin\"]\n"
            + "\turl = \"foo\"\n");

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.True(cfg.TryGetEntry("remote.origin.url", out _));

            cfg.SetMultiVar("remote.origin.url", ".*", "newurl");
        }

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            var entries = cfg.EnumerateMultiVar("remote.origin.url").ToList();

            Assert.Equal(2, entries.Count);
            Assert.All(entries, entry => Assert.Equal("newurl", entry.Value));
        }
    }

    [Fact]
    public void WriteSubsection()
    {
        string path = this.CopyConfigFixture("config9");

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            cfg.Set("my.own.var", "works");
        }

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.Equal("works", cfg.GetString("my.own.var"));
        }
    }

    [Fact]
    public void DeleteInexistent()
    {
        using var cfg = GitConfig.OpenOnDisk(this.CopyConfigFixture("config9"));

        Assert.False(cfg.DeleteEntry("core.imaginary"));
    }

    [Fact]
    public void ValueContainingQuotes()
    {
        string path = this.CopyConfigFixture("config9");

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            cfg.Set("core.somevar", "this \"has\" quotes");

            Assert.Equal("this \"has\" quotes", cfg.GetString("core.somevar"));
        }

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.Equal("this \"has\" quotes", cfg.GetString("core.somevar"));
        }

        // Values that already exist take a different code path; check that one too
        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            cfg.Set("core.somevar", "this also \"has\" quotes");

            Assert.Equal("this also \"has\" quotes", cfg.GetString("core.somevar"));
        }

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.Equal("this also \"has\" quotes", cfg.GetString("core.somevar"));
        }
    }

    [Fact]
    public void EscapeValue()
    {
        string path = this.CopyConfigFixture("config9");

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            cfg.Set("core.somevar", "this \"has\" quotes and \t");

            Assert.Equal("this \"has\" quotes and \t", cfg.GetString("core.somevar"));
        }

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.Equal("this \"has\" quotes and \t", cfg.GetString("core.somevar"));
        }
    }

    [Theory]
    [InlineData("back\\slash")]
    [InlineData("trailing\\")]
    [InlineData("C:\\iam\\some\\windows\\path\\")]
    [InlineData("line one\nline two")]
    [InlineData("bell\bchar")]
    [InlineData("tab\tseparated")]
    [InlineData("semi;colon # hash")]
    [InlineData("\"quoted\"")]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("  padded  ")]
    [InlineData("Jörg \U0001F600")]
    public void ValuesRoundTrip(string value)
    {
        string path = this.MakeFile("testconfig", "");

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            cfg.Set("round.trip", value);

            Assert.Equal(value, cfg.GetString("round.trip"));
        }

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.Equal(value, cfg.GetString("round.trip"));
        }
    }

    [Fact]
    public void AddValueAtSpecificLevel()
    {
        const long expected = +9223372036854775803;

        string config9 = this.CopyConfigFixture("config9");
        string config15 = this.CopyConfigFixture("config15");

        // open config15 as global level config file
        using (var cfg = WithFiles((config9, GitConfigLevel.Local), (config15, GitConfigLevel.Global)))
        using (var specific = cfg.OpenLevel(GitConfigLevel.Global))
        {
            specific.Set("core.int32global", 28);
            specific.Set("core.int64global", expected);
            specific.Set("core.boolglobal", true);
            specific.Set("core.stringglobal", "I'm a global config value!");
        }

        // open config15 as local level config file
        using (var cfg = GitConfig.OpenOnDisk(config15))
        {
            Assert.Equal(28, cfg.GetInt32("core.int32global"));
            Assert.Equal(expected, cfg.GetInt64("core.int64global"));
            Assert.True(cfg.GetBoolean("core.boolglobal"));
            Assert.Equal("I'm a global config value!", cfg.GetString("core.stringglobal"));
        }
    }

    [Fact]
    public void AddValueAtFileWithNoCrlfAtTheEnd()
    {
        string path = this.CopyConfigFixture("config17");

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            cfg.Set("core.newline", 7);
        }

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.Equal(7, cfg.GetInt32("core.newline"));
        }
    }

    [Fact]
    public void AddSectionAtFileWithNoCrlfAtTheEnd()
    {
        string path = this.CopyConfigFixture("config17");

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            cfg.Set("diff.context", 10);
        }

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.Equal(10, cfg.GetInt32("diff.context"));
        }
    }

    [Fact]
    public void AddValueWhichNeedsQuotes()
    {
        string path = this.CopyConfigFixture("config17");

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            cfg.Set("core.startwithspace", " Something");
            cfg.Set("core.endwithspace", "Something ");
            cfg.Set("core.containscommentchar1", "some#thing");
            cfg.Set("core.containscommentchar2", "some;thing");
            cfg.Set("core.startwhithsapceandcontainsdoublequote", " some\"thing");
        }

        using var baseConfig = GitConfig.OpenOnDisk(path);
        using var cfg2 = baseConfig.CreateSnapshot();

        Assert.Equal(" Something", cfg2.GetString("core.startwithspace"));
        Assert.Equal("Something ", cfg2.GetString("core.endwithspace"));
        Assert.Equal("some#thing", cfg2.GetString("core.containscommentchar1"));
        Assert.Equal("some;thing", cfg2.GetString("core.containscommentchar2"));
        Assert.Equal(" some\"thing", cfg2.GetString("core.startwhithsapceandcontainsdoublequote"));
    }

    [Fact]
    public void CannotSetAValueToNull()
    {
        this.InitRepo("testrepo.git");

        Assert.Throws<ArgumentNullException>(() => this.Repository!.Config.Set("a.b.c", (string)null!));
    }

    [Fact]
    public void CanSetAnEmptyValue()
    {
        this.InitRepo("testrepo.git");

        var config = this.Repository!.Config;

        config.Set("core.somevar", "");

        Assert.Equal("", config.GetString("core.somevar"));
    }

    [Fact]
    public void UpdatingALockedConfigFileFails()
    {
        string path = this.CopyConfigFixture("config9");

        using var cfg = GitConfig.OpenOnDisk(path);

        this.MakeFile("config9.lock", "[core]\n");

        Assert.Throws<GitOSException>(() => cfg.Set("core.dump", "boom"));
    }

    [Fact]
    public void OutsideChange()
    {
        string path = this.MakeFile("config-ext-change", "[old]\nvalue = 5\n");

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.Equal(5, cfg.GetInt32("old.value"));

        // Change the value in the file itself, as an external process would
        this.MakeFile("config-ext-change", "[old]\nvalue = 6\n");

        cfg.Set("new.value", 7);

        Assert.Equal(6, cfg.GetInt32("old.value"));
        Assert.Equal(7, cfg.GetInt32("new.value"));
    }

    private const string FooComment = ";  another comment!\n";

    private const string SectionFoo =
        "\n"
        + "    \n"
        + " [section \"foo\"]  \n"
        + " # here's a comment\n"
        + "\tname = \"value\"\n"
        + "  name2 = \"value2\"\n";

    private const string SectionBar =
        "[section \"bar\"]\t\n"
        + "\t  \n"
        + " barname=\"value\"\n";

    [Fact]
    public void PreservesWhitespaceAndComments()
    {
        string path = this.MakeFile("config-duplicate-header", SectionFoo + FooComment + SectionBar);

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            cfg.Set("section.foo.other", "otherval");
            cfg.Set("newsection.newname", "new_value");
        }

        // Check that the config file isn't needlessly rewritten
        Assert.Equal(
            SectionFoo + "\tother = otherval\n" + FooComment + SectionBar + "[newsection]\n\tnewname = new_value\n",
            this.ReadFile("config-duplicate-header"));
    }

    [Fact]
    public void PreservesEntryWithNameOnly()
    {
        string path = this.MakeFile("config-empty-value", "[section \"foo\"]\n\tname\n");

        using var cfg = GitConfig.OpenOnDisk(path);

        cfg.Set("newsection.newname", "new_value");
        cfg.Set("section.foo.other", "otherval");

        Assert.Equal(
            "[section \"foo\"]\n\tname\n\tother = otherval\n[newsection]\n\tnewname = new_value\n",
            this.ReadFile("config-empty-value"));
    }

    [Fact]
    public void ToEmptyFile()
    {
        string path = this.MakeFile("config-file", "");

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            cfg.Set("section.name", "value");
        }

        Assert.Equal(Section, this.ReadFile("config-file"));
    }

    [Fact]
    public void ToFileWithOnlyComment()
    {
        string path = this.MakeFile("config-file", "\n\n");

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            cfg.Set("section.name", "value");
        }

        Assert.Equal("\n\n" + Section, this.ReadFile("config-file"));
    }

    [Fact]
    public void Locking()
    {
        string path = this.MakeFile("locked-file", Section);

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.Equal("value", cfg.GetEntry("section.name").Value);

        using var tx = cfg.Lock();

        // Change entries in the locked backend
        cfg.Set("section.name", "other value");
        cfg.Set("section2.name3", "more value");

        // The file we read from hasn't changed
        using (var cfg2 = GitConfig.OpenOnDisk(path))
        {
            Assert.Equal("value", cfg2.GetEntry("section.name").Value);
            Assert.False(cfg2.TryGetEntry("section2.name3", out _));
        }

        // Reading from the locked config also gives the old view
        Assert.Equal("value", cfg.GetEntry("section.name").Value);
        Assert.False(cfg.TryGetEntry("section2.name3", out _));

        tx.Commit();

        // Once unlocked, both updates are visible
        Assert.Equal("other value", cfg.GetEntry("section.name").Value);
        Assert.Equal("more value", cfg.GetEntry("section2.name3").Value);

        // Reopening the config shows the changes too
        using var reopened = GitConfig.OpenOnDisk(path);

        Assert.Equal("other value", reopened.GetEntry("section.name").Value);
        Assert.Equal("more value", reopened.GetEntry("section2.name3").Value);
    }

    [Fact]
    public void AbortLock()
    {
        string path = this.MakeFile("locked-file", Section);

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.Equal("value", cfg.GetEntry("section.name").Value);

        var tx = cfg.Lock();

        // Change entries in the locked backend
        cfg.Set("section.name", "other value");
        cfg.Set("section2.name3", "more value");

        // Freeing the transaction without committing discards the changes
        tx.Dispose();

        Assert.Equal("value", cfg.GetEntry("section.name").Value);
        Assert.False(cfg.TryGetEntry("section2.name3", out _));
        Assert.Equal(Section, this.ReadFile("locked-file"));
    }

    [Fact]
    public void LockIsReleasedAfterCommit()
    {
        string path = this.MakeFile("locked-file", Section);

        using var cfg = GitConfig.OpenOnDisk(path);

        using (var tx = cfg.Lock())
        {
            Assert.True(File.Exists(path + ".lock"));

            tx.Commit();
        }

        Assert.False(File.Exists(path + ".lock"));

        cfg.Set("section.name", "after");
        Assert.Equal("after", cfg.GetString("section.name"));
    }

    [Fact]
    public void LockIsReleasedAfterAbort()
    {
        string path = this.MakeFile("locked-file", Section);

        using var cfg = GitConfig.OpenOnDisk(path);

        using (cfg.Lock())
        {
            Assert.True(File.Exists(path + ".lock"));
        }

        Assert.False(File.Exists(path + ".lock"));
    }

    [Fact]
    public void TransactionOutlivesItsConfig()
    {
        string path = this.MakeFile("locked-file", Section);

        GitTransaction tx;

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            tx = cfg.Lock();
            cfg.Set("section.name", "other value");
        }

        // The transaction holds its own reference to the backend
        using (tx)
        {
            tx.Commit();
        }

        Assert.False(File.Exists(path + ".lock"));

        using var reopened = GitConfig.OpenOnDisk(path);
        Assert.Equal("other value", reopened.GetString("section.name"));
    }

    [Fact]
    public void LevelViewCanWriteAfterParentIsDisposed()
    {
        string path = this.MakeFile("config", Section);

        GitConfig view;

        using (var cfg = new GitConfig())
        {
            cfg.AddFileOnDisk(path, GitConfigLevel.Local, null, false);
            view = cfg.OpenLevel(GitConfigLevel.Local);
        }

        using (view)
        {
            view.Set("section.name", "changed");
        }

        Assert.Contains("changed", this.ReadFile("config"));
    }

    [Fact]
    public void LockingTwiceFails()
    {
        string path = this.MakeFile("locked-file", Section);

        using var cfg = GitConfig.OpenOnDisk(path);
        using var tx = cfg.Lock();

        Assert.ThrowsAny<Exception>(() => cfg.Lock());
    }

    [Fact]
    public void Repeated()
    {
        const string expected = "[sample \"prefix\"]\n"
            + "\tsetting1 = someValue1\n"
            + "\tsetting2 = someValue2\n"
            + "\tsetting3 = someValue3\n"
            + "\tsetting4 = someValue4\n";

        // The file does not exist yet
        string path = this.P("config-repeated");

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            cfg.Set("sample.prefix.setting1", "someValue1");
            cfg.Set("sample.prefix.setting2", "someValue2");
            cfg.Set("sample.prefix.setting3", "someValue3");
            cfg.Set("sample.prefix.setting4", "someValue4");
        }

        using (GitConfig.OpenOnDisk(path))
        {
            Assert.Equal(expected, this.ReadFile("config-repeated"));
        }
    }

    [Fact]
    public void PreserveCase()
    {
        const string expected = "[sOMe]\n"
            + "\tThInG = foo\n"
            + "\tOtheR = thing\n";

        string path = this.P("config-preserve-case");

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            cfg.Set("sOMe.ThInG", "foo");
            cfg.Set("SomE.OtheR", "thing");
        }

        using (GitConfig.OpenOnDisk(path))
        {
            Assert.Equal(expected, this.ReadFile("config-preserve-case"));
        }
    }

    [Fact]
    public void WriteConfigFileWithMultiLineValue()
    {
        string path = this.CopyConfigFixture("config22");

        using var cfg = GitConfig.OpenOnDisk(path);

        Assert.Equal("cmd ;; ;; bar", cfg.GetString("alias.m"));

        cfg.Set("sOMe.ThInG", "foo");

        Assert.Equal("cmd ;; ;; bar", cfg.GetString("alias.m"));
    }

    #region Additional coverage

    private const string MultiLineAlias = "[alias]\n\tm = cmd \\\n\";;\" \\\n\";;\" \\\nbar\n\tm2 = x\n";

    [Fact]
    public void MultiLineValueIsKeptVerbatimWhenAnotherKeyIsWritten()
    {
        string path = this.MakeFile("testconfig", MultiLineAlias);

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            cfg.Set("some.thing", "foo");
        }

        Assert.Equal(MultiLineAlias + "[some]\n\tthing = foo\n", this.ReadFile("testconfig"));
    }

    [Fact]
    public void ReplacingAMultiLineValueRemovesAllOfItsLines()
    {
        string path = this.MakeFile("testconfig", MultiLineAlias);

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            cfg.Set("alias.m", "new");
        }

        Assert.Equal("[alias]\n\tm = new\n\tm2 = x\n", this.ReadFile("testconfig"));
    }

    [Fact]
    public void MultiLineValueSpanningTheParserBufferIsKeptVerbatim()
    {
        // Pushes the continuation lines past the parser's first 1024 character read
        string content = "# " + new string('x', 1010) + "\n" + MultiLineAlias;
        string path = this.MakeFile("testconfig", content);

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.Equal("cmd ;; ;; bar", cfg.GetString("alias.m"));

            cfg.Set("alias.m2", "y");

            Assert.Equal("cmd ;; ;; bar", cfg.GetString("alias.m"));
        }

        Assert.Equal(content.Replace("m2 = x", "m2 = y"), this.ReadFile("testconfig"));
    }

    [Fact]
    public void SetBooleanWritesKeyword()
    {
        string path = this.MakeFile("testconfig", "");

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            cfg.Set("a.yes", true);
            cfg.Set("a.no", false);
        }

        Assert.Equal("[a]\n\tyes = true\n\tno = false\n", this.ReadFile("testconfig"));
    }

    [Fact]
    public void SetInt32WritesPlainNumbers()
    {
        string path = this.MakeFile("testconfig", "");

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            cfg.Set("a.neg", -12);
            cfg.Set("a.zero", 0);
            cfg.Set("a.max", int.MaxValue);
        }

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.Equal(-12, cfg.GetInt32("a.neg"));
            Assert.Equal(0, cfg.GetInt32("a.zero"));
            Assert.Equal(int.MaxValue, cfg.GetInt32("a.max"));
        }
    }

    [Fact]
    public void SettingTheSameValueDoesNotRewriteTheFile()
    {
        string path = this.MakeFile("testconfig", "[a]\n   k   =   v\n");

        using var cfg = GitConfig.OpenOnDisk(path);

        cfg.Set("a.k", "v");

        Assert.Equal("[a]\n   k   =   v\n", this.ReadFile("testconfig"));
    }

    [Fact]
    public void SetOverwritesExistingValueInPlace()
    {
        string path = this.MakeFile("testconfig", "# head\n[a]\n\tk = v\n\tz = 1\n[b]\n\tk = v\n");

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            cfg.Set("a.k", "changed");
        }

        Assert.Equal("# head\n[a]\n\tk = changed\n\tz = 1\n[b]\n\tk = v\n", this.ReadFile("testconfig"));
    }

    [Fact]
    public void DeleteRemovesOnlyTheTargetLine()
    {
        string path = this.MakeFile("testconfig", "[a]\n\tk = v\n\tz = 1\n");

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.True(cfg.DeleteEntry("a.k"));
        }

        Assert.Equal("[a]\n\tz = 1\n", this.ReadFile("testconfig"));
    }

    [Fact]
    public void SubsectionNamesAreEscaped()
    {
        string path = this.MakeFile("testconfig", "");

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            cfg.Set("remote.my \"quoted\" \\ name.url", "x");
        }

        using (var cfg = GitConfig.OpenOnDisk(path))
        {
            Assert.Equal("x", cfg.GetString("remote.my \"quoted\" \\ name.url"));
        }
    }

    [Fact]
    public void ConcurrentWritersDoNotCorruptTheFile()
    {
        string path = this.MakeFile("testconfig", "");

        // Each writer uses its own GitConfig instance; the lock file makes sure writers don't trample each other.
        Parallel.For(
            0,
            8,
            new ParallelOptions { MaxDegreeOfParallelism = 4 },
            i =>
            {
                for (int attempt = 0; attempt < 50; ++attempt)
                {
                    try
                    {
                        using var cfg = GitConfig.OpenOnDisk(path);

                        cfg.Set($"writer.k{i}", i);

                        return;
                    }
                    catch (GitOSException)
                    {
                        Thread.Sleep(5); // lock contention, try again
                    }
                }
            });

        using var result = GitConfig.OpenOnDisk(path);

        for (int i = 0; i < 8; ++i)
        {
            Assert.Equal(i, result.GetInt32($"writer.k{i}"));
        }
    }

    #endregion
}
