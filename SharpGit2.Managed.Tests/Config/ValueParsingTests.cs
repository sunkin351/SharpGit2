using SharpGit2.Managed.Config;

namespace SharpGit2.Managed.Tests.Config;

/// <summary>
/// Tests of the static value parsers (booleans and integers), including the overflow checks for number
/// suffixes.
/// </summary>
public class ValueParsingTests
{
    #region Boolean

    [Theory]
    [InlineData("true")]
    [InlineData("TRUE")]
    [InlineData("True")]
    [InlineData("yes")]
    [InlineData("YES")]
    [InlineData("on")]
    [InlineData("ON")]
    [InlineData("1")]
    [InlineData("2")] // any non-zero integer
    [InlineData("-1")]
    [InlineData("0x10")]
    [InlineData("1k")]
    [InlineData(" 1")] // like any config integer, leading whitespace is skipped
    public void TryParseBooleanTrue(string value)
    {
        Assert.True(GitConfig.TryParseBoolean(value, out bool result));
        Assert.True(result);
    }

    [Theory]
    [InlineData("false")]
    [InlineData("FALSE")]
    [InlineData("no")]
    [InlineData("No")]
    [InlineData("off")]
    [InlineData("OFF")]
    [InlineData("0")]
    [InlineData("00")]
    [InlineData("0k")]
    public void TryParseBooleanFalse(string value)
    {
        Assert.True(GitConfig.TryParseBoolean(value, out bool result));
        Assert.False(result);
    }

    [Theory]
    [InlineData("maybe")]
    [InlineData("truee")]
    [InlineData("tru")]
    [InlineData("y")]
    [InlineData("1 ")]
    [InlineData("1x")]
    [InlineData("4294967296")] // integers must fit in 32 bits
    [InlineData(" true")]
    [InlineData("true ")]
    [InlineData("offf")]
    [InlineData("ónn")]
    public void TryParseBooleanInvalid(string value)
    {
        Assert.False(GitConfig.TryParseBoolean(value, out _));
    }

    /// <summary>
    /// An empty value is false (<c>key =</c>).
    /// </summary>
    [Fact]
    public void TryParseBooleanEmptyIsFalse()
    {
        Assert.True(GitConfig.TryParseBoolean("", out bool result));
        Assert.False(result);
    }

    /// <summary>
    /// A missing value is true (<c>key</c> without an equals sign).
    /// </summary>
    [Fact]
    public void TryParseBooleanNullIsTrue()
    {
        Assert.True(GitConfig.TryParseBoolean(null, out bool result));
        Assert.True(result);
    }

    #endregion

    #region Integers

    [Theory]
    [InlineData("0", 0L)]
    [InlineData("1", 1L)]
    [InlineData("-1", -1L)]
    [InlineData("+1", 1L)]
    [InlineData("42", 42L)]
    [InlineData("  42", 42L)]
    [InlineData("0x10", 16L)]
    [InlineData("0X1f", 31L)]
    [InlineData("010", 8L)]
    [InlineData("-0x10", -16L)]
    [InlineData("1k", 1024L)]
    [InlineData("1K", 1024L)]
    [InlineData("-1k", -1024L)]
    [InlineData("1m", 1024L * 1024)]
    [InlineData("1M", 1024L * 1024)]
    [InlineData("1g", 1024L * 1024 * 1024)]
    [InlineData("1G", 1024L * 1024 * 1024)]
    [InlineData("2g", 2L * 1024 * 1024 * 1024)]
    [InlineData("9223372036854775807", long.MaxValue)]
    [InlineData("-9223372036854775808", long.MinValue)]
    [InlineData("9223372036854775803", 9223372036854775803L)]
    [InlineData("8589934591G", 8589934591L * 1024 * 1024 * 1024)]
    public void TryParseInt64(string value, long expected)
    {
        Assert.True(GitConfig.TryParseInt64(value, out long result));
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("k")]
    [InlineData("-")]
    [InlineData("+")]
    [InlineData("0x")]
    [InlineData("abc")]
    [InlineData("1x")]
    [InlineData("1kk")]
    [InlineData("1k ")]
    [InlineData("12 ")]
    [InlineData("1.5")]
    [InlineData("1kb")]
    [InlineData("9223372036854775808")]
    [InlineData("-9223372036854775809")]
    [InlineData("99999999999999999999")]
    [InlineData("08")]
    public void TryParseInt64Invalid(string? value)
    {
        Assert.False(GitConfig.TryParseInt64(value, out long result));
        Assert.Equal(0, result);
    }

    [Theory]
    [InlineData("51539607552G")]
    [InlineData("51539607552g")]
    [InlineData("9007199254740992k")]
    [InlineData("9000000000000000m")]
    [InlineData("9223372036854775807k")]
    [InlineData("-9223372036854775808g")]
    [InlineData("8589934592G")]
    public void NumberSuffixOverflow(string value)
    {
        Assert.False(GitConfig.TryParseInt64(value, out _));
        Assert.False(GitConfig.TryParseInt32(value, out _));
    }

    [Fact]
    public void NumberSuffixNoOverflow()
    {
        Assert.True(GitConfig.TryParseInt64("8589934591G", out long result));
        Assert.Equal(8589934591L * 1024 * 1024 * 1024, result);

        Assert.True(GitConfig.TryParseInt64("1g", out result));
        Assert.Equal(1024 * 1024 * 1024, result);
    }

    [Theory]
    [InlineData("0", 0)]
    [InlineData("2147483647", int.MaxValue)]
    [InlineData("-2147483648", int.MinValue)]
    [InlineData("1g", 1024 * 1024 * 1024)]
    [InlineData("2047m", 2047 * 1024 * 1024)]
    [InlineData("-2g", int.MinValue)]
    public void TryParseInt32(string value, int expected)
    {
        Assert.True(GitConfig.TryParseInt32(value, out int result));
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2147483648")]
    [InlineData("-2147483649")]
    [InlineData("2g")]
    [InlineData("4294967296")]
    [InlineData("4294967295")]
    [InlineData("abc")]
    public void TryParseInt32Invalid(string? value)
    {
        Assert.False(GitConfig.TryParseInt32(value, out int result));
        Assert.Equal(0, result);
    }

    #endregion
}

/// <summary>
/// Tests of <see cref="GitConfig.TryParsePath"/> and <see cref="GitConfig.GetPath"/>.
/// </summary>
[Collection(SearchPathCollection.Name)]
public class PathValueTests : ConfigTestBase
{
    private static string Normalize(string path) => path.Length > 1 ? path.TrimEnd('/') : path;

    [Fact]
    public void TildeIsExpandedToTheHomeDirectory()
    {
        using var paths = new FakeSearchPaths(this.Dir);
        string home = this.Dir;

        string file = this.MakeFile("testconfig", "[some]\n path = ~/somefile");

        using (var cfg = GitConfig.OpenOnDisk(file))
        {
            Assert.Equal(Path.Combine(home, "somefile"), cfg.GetPath("some.path"));
        }

        this.MakeFile("testconfig", "[some]\n path = ~/");

        using (var cfg = GitConfig.OpenOnDisk(file))
        {
            Assert.Equal(Normalize(home), Normalize(cfg.GetPath("some.path")!));
        }

        this.MakeFile("testconfig", "[some]\n path = ~");

        using (var cfg = GitConfig.OpenOnDisk(file))
        {
            Assert.Equal(home, cfg.GetPath("some.path"));
        }

        // Looking up another user's home directory is not supported
        this.MakeFile("testconfig", "[some]\n path = ~user/foo");

        using (var cfg = GitConfig.OpenOnDisk(file))
        {
            Assert.Null(cfg.GetPath("some.path"));
        }
    }

    [Fact]
    public void PlainPathsAreReturnedAsIs()
    {
        Assert.True(GitConfig.TryParsePath("/usr/share/git", out string? result));
        Assert.Equal("/usr/share/git", result);

        Assert.True(GitConfig.TryParsePath("relative/dir", out result));
        Assert.Equal("relative/dir", result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("~user/foo")]
    [InlineData("~user")]
    public void InvalidPaths(string? value)
    {
        Assert.False(GitConfig.TryParsePath(value, out _));
    }

    [Theory]
    [InlineData("~user/foo")]
    [InlineData("~user")]
    public void OtherUsersHomeDirectoriesAreNotExpanded(string value)
    {
        Assert.False(GitConfig.TryParsePath(value, out string? result));
        Assert.Null(result);
    }

    [Fact]
    public void MissingPathEntryIsNull()
    {
        string file = this.MakeFile("testconfig", "[some]\n other = 1\n");

        using var cfg = GitConfig.OpenOnDisk(file);

        Assert.Null(cfg.GetPath("some.path"));
    }

    [Fact]
    public void TildeWithoutAHomeDirectoryFails()
    {
        using var paths = new FakeSearchPaths(this.Dir);

        SystemDirectory.SetDirectories(SystemDirectory.Type.Home, []);

        Assert.False(GitConfig.TryParsePath("~/foo", out _));
    }
}

/// <summary>
/// Tests of the mapping of <c>core.*</c> options.
/// </summary>
public class ConfigMapTests
{
    private static GitConfig Make(string? line)
    {
        var cfg = new GitConfig();

        cfg.AddBackend(
            GitConfig.GetBackendFromString(line == null ? "" : $"[core]\n\t{line}\n", "test", null),
            GitConfigLevel.App,
            null,
            false);

        return cfg;
    }

    private static int Lookup(string? line, GitConfigMapItem item)
    {
        using var cfg = Make(line);

        return cfg.ConfigMapLookup(item);
    }

    private static void AssertInvalid(string line, GitConfigMapItem item)
    {
        using var cfg = Make(line);

        Assert.Throws<GitConfigException>(() => cfg.ConfigMapLookup(item));
    }

    [Theory]
    [InlineData(null, GitConfigMapValues.AutoCrlfDefault)]
    [InlineData("autocrlf = true", GitConfigMapValues.AutoCrlfTrue)]
    [InlineData("autocrlf = yes", GitConfigMapValues.AutoCrlfTrue)]
    [InlineData("autocrlf = false", GitConfigMapValues.AutoCrlfFalse)]
    [InlineData("autocrlf = off", GitConfigMapValues.AutoCrlfFalse)]
    [InlineData("autocrlf = input", GitConfigMapValues.AutoCrlfInput)]
    [InlineData("autocrlf = INPUT", GitConfigMapValues.AutoCrlfInput)]
    [InlineData("autocrlf = 1", GitConfigMapValues.AutoCrlfTrue)]
    [InlineData("autocrlf", GitConfigMapValues.AutoCrlfTrue)] // no value means true
    [InlineData("autocrlf =", GitConfigMapValues.AutoCrlfFalse)] // an empty value means false
    public void AutoCrlf(string? line, int expected)
    {
        Assert.Equal(expected, Lookup(line, GitConfigMapItem.AutoCRLF));
    }

    [Fact]
    public void AutoCrlfInvalid()
    {
        AssertInvalid("autocrlf = sometimes", GitConfigMapItem.AutoCRLF);
    }

    [Theory]
    [InlineData(null, GitConfigMapValues.Eol_Unset)]
    [InlineData("eol = crlf", GitConfigMapValues.Eol_CRLF)]
    [InlineData("eol = lf", GitConfigMapValues.Eol_LF)]
    [InlineData("eol = LF", GitConfigMapValues.Eol_LF)]
    [InlineData("eol = false", GitConfigMapValues.Eol_Unset)]
    [InlineData("eol =", GitConfigMapValues.Eol_Unset)]
    public void Eol(string? line, int expected)
    {
        Assert.Equal(expected, Lookup(line, GitConfigMapItem.EOL));
    }

    [Fact]
    public void EolNativeFollowsThePlatform()
    {
        Assert.Equal(
            OperatingSystem.IsWindows() ? GitConfigMapValues.Eol_CRLF : GitConfigMapValues.Eol_LF,
            Lookup("eol = native", GitConfigMapItem.EOL));
    }

    [Theory]
    [InlineData("eol = cr")]
    [InlineData("eol = true")]
    [InlineData("eol")] // no value means true, which core.eol doesn't accept
    public void EolInvalid(string line)
    {
        AssertInvalid(line, GitConfigMapItem.EOL);
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData("symlinks = false", 0)]
    [InlineData("symlinks = true", 1)]
    public void Symlinks(string? line, int expected)
    {
        Assert.Equal(expected, Lookup(line, GitConfigMapItem.Symlinks));
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("ignorecase = true", 1)]
    [InlineData("ignorecase", 1)]
    [InlineData("ignorecase = false", 0)]
    public void IgnoreCase(string? line, int expected)
    {
        Assert.Equal(expected, Lookup(line, GitConfigMapItem.IgnoreCase));
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("ignorestat = true", 1)]
    [InlineData("ignorestat = 0", 0)]
    public void IgnoreStat(string? line, int expected)
    {
        Assert.Equal(expected, Lookup(line, GitConfigMapItem.IgnoreStat));
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData("trustctime = false", 0)]
    [InlineData("trustctime = yes", 1)]
    public void TrustCTime(string? line, int expected)
    {
        Assert.Equal(expected, Lookup(line, GitConfigMapItem.TrustCTime));
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("precomposeunicode = true", 1)]
    [InlineData("precomposeunicode = off", 0)]
    public void Precompose(string? line, int expected)
    {
        Assert.Equal(expected, Lookup(line, GitConfigMapItem.Precompose));
    }

    [Theory]
    [InlineData(null, GitConfigMapValues.SafeCrlfFalse)]
    [InlineData("safecrlf = false", GitConfigMapValues.SafeCrlfFalse)]
    [InlineData("safecrlf = true", GitConfigMapValues.SafeCrlfFail)]
    [InlineData("safecrlf = warn", GitConfigMapValues.SafeCrlfWarn)]
    [InlineData("safecrlf", GitConfigMapValues.SafeCrlfFail)]
    public void SafeCrlf(string? line, int expected)
    {
        Assert.Equal(expected, Lookup(line, GitConfigMapItem.SafeCRLF));
    }

    [Fact]
    public void SafeCrlfInvalid()
    {
        AssertInvalid("safecrlf = maybe", GitConfigMapItem.SafeCRLF);
    }

    [Theory]
    [InlineData(null, GitConfigMapValues.LogalLRefUpdatesUnset)]
    [InlineData("logallrefupdates = true", GitConfigMapValues.LogalLRefUpdatesTrue)]
    [InlineData("logallrefupdates = false", GitConfigMapValues.LogalLRefUpdatesFalse)]
    [InlineData("logallrefupdates = always", GitConfigMapValues.LogalLRefUpdatesAlways)]
    [InlineData("logallrefupdates", GitConfigMapValues.LogalLRefUpdatesTrue)]
    public void LogAllRefUpdates(string? line, int expected)
    {
        Assert.Equal(expected, Lookup(line, GitConfigMapItem.LogalLRefUpdates));
    }

    [Fact]
    public void LogAllRefUpdatesInvalid()
    {
        AssertInvalid("logallrefupdates = sometimes", GitConfigMapItem.LogalLRefUpdates);
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("protecthfs = true", 1)]
    public void ProtectHfs(string? line, int expected)
    {
        Assert.Equal(expected, Lookup(line, GitConfigMapItem.ProtectHFS));
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData("protectntfs = false", 0)]
    public void ProtectNtfs(string? line, int expected)
    {
        Assert.Equal(expected, Lookup(line, GitConfigMapItem.ProtectNTFS));
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("fsyncobjectfiles = true", 1)]
    public void FSyncObjectFiles(string? line, int expected)
    {
        Assert.Equal(expected, Lookup(line, GitConfigMapItem.FSyncObjectFiles));
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("longpaths = true", 1)]
    public void LongPaths(string? line, int expected)
    {
        Assert.Equal(expected, Lookup(line, GitConfigMapItem.LongPaths));
    }

    [Theory]
    [InlineData(null, GitConfigMapValues.AbbrevDefault)]
    [InlineData("abbrev = auto", GitConfigMapValues.AbbrevDefault)]
    [InlineData("abbrev = 12", 12)]
    [InlineData("abbrev = false", 64)]
    public void Abbrev(string? line, int expected)
    {
        int result = Lookup(line, GitConfigMapItem.Abbrev);

        if (expected == 64)
        {
            Assert.Equal(GitConfigMapValues.AbbrevFalse, result);
        }
        else
        {
            Assert.Equal(expected, result);
        }
    }

    [Theory]
    [InlineData("abbrev = lots")]
    [InlineData("abbrev")] // no value means true, which core.abbrev doesn't accept
    public void AbbrevInvalid(string line)
    {
        AssertInvalid(line, GitConfigMapItem.Abbrev);
    }

    [Fact]
    public void AbbrevAutoIsCaseInsensitive()
    {
        Assert.Equal(GitConfigMapValues.AbbrevDefault, Lookup("abbrev = AUTO", GitConfigMapItem.Abbrev));
    }

    /// <summary>
    /// core.filemode is a boolean (whether to trust the executable bit) that defaults to true, like core.symlinks.
    /// </summary>
    [Theory]
    [InlineData(null, 1)]
    [InlineData("filemode = true", 1)]
    [InlineData("filemode", 1)]
    [InlineData("filemode = false", 0)]
    [InlineData("filemode = 0", 0)]
    [InlineData("filemode = 755", 1)]
    public void FileMode(string? line, int expected)
    {
        Assert.Equal(expected, Lookup(line, GitConfigMapItem.FileMode));
    }

    [Fact]
    public void FileModeInvalid()
    {
        AssertInvalid("filemode = sometimes", GitConfigMapItem.FileMode);
    }

    [Fact]
    public void InvalidItemFails()
    {
        using var cfg = Make(null);

        Assert.Throws<ArgumentOutOfRangeException>(() => cfg.ConfigMapLookup((GitConfigMapItem)999));
    }

    [Fact]
    public void ForceGettersFallBackToTheDefault()
    {
        using var cfg = Make("flag = yes\nnum = 12\nbad = maybe\nstr = hello");

        Assert.True(cfg.GetBoolForce("core.flag", false));
        Assert.True(cfg.GetBoolForce("core.missing", true));
        Assert.False(cfg.GetBoolForce("core.missing", false));
        Assert.True(cfg.GetBoolForce("core.num", false));
        Assert.True(cfg.GetBoolForce("core.bad", true));

        Assert.Equal(12, cfg.GetInt32Force("core.num", -1));
        Assert.Equal(-1, cfg.GetInt32Force("core.bad", -1));
        Assert.Equal(-1, cfg.GetInt32Force("core.missing", -1));

        Assert.Equal("hello", cfg.GetStringForce("core.str", "fallback"));
        Assert.Equal("fallback", cfg.GetStringForce("core.missing", "fallback"));
        Assert.Null(cfg.GetStringForce("core.missing", null));
    }
}
