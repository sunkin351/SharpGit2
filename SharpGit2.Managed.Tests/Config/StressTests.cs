using SharpGit2.Managed.Config;

namespace SharpGit2.Managed.Tests.Config;

/// <summary>
/// Stress tests for reading and writing config files.
/// </summary>
public class StressTests : ConfigTestBase
{
    private string TestConfig => this.P("git-test-config");

    public StressTests()
    {
        this.MakeFile("git-test-config", "[color]\n\tui = auto\n[core]\n\teditor = \n");
    }

    private static void AssertConfigValue(GitConfig config, string key, string value)
    {
        Assert.Equal(value, config.GetString(key));
    }

    [Fact]
    public void DontBreakOnInvalidInput()
    {
        Assert.True(File.Exists(this.TestConfig));

        using var config = GitConfig.OpenOnDisk(this.TestConfig);

        Assert.Equal("auto", config.GetString("color.ui"));
        Assert.Equal("", config.GetString("core.editor"));
    }

    [Fact]
    public void Comments()
    {
        using var config = GitConfig.OpenOnDisk(Fixture("config/config12"));

        AssertConfigValue(config, "some.section.test2", "hello");
        AssertConfigValue(config, "some.section.test3", "welcome");
        AssertConfigValue(config, "some.section.other", "hello! \" ; ; ; ");
        AssertConfigValue(config, "some.section.other2", "cool! \" # # # ");
        AssertConfigValue(
            config,
            "some.section.multi",
            "hi, this is a ; multiline comment # with ;\n special chars and other stuff !@#");
        AssertConfigValue(
            config,
            "some.section.multi2",
            "good, this is a ; multiline comment # with ;\n special chars and other stuff !@#");
        AssertConfigValue(config, "some.section.back", "this is \ba phrase");
        AssertConfigValue(config, "some.section.dollar", "some $sign");
        AssertConfigValue(
            config,
            "some.section.multiquotes",
            "!ls  x                     ls  # comment2                     $HOME");
        AssertConfigValue(
            config,
            "some.section.multiquotes2",
            "!ls  x                      ls  \"# comment2                      $HOME\"");
        AssertConfigValue(config, "some.section.multiquotes3", "hi # ho there are # more quotes");
        AssertConfigValue(config, "some.section.quotecomment", "hi # ho there are # more");
    }

    [Fact]
    public void EscapeSubsectionNames()
    {
        Assert.True(File.Exists(this.TestConfig));

        using (var config = GitConfig.OpenOnDisk(this.TestConfig))
        {
            config.Set("some.sec\\tion.other", "foo");
        }

        using (var config = GitConfig.OpenOnDisk(this.TestConfig))
        {
            AssertConfigValue(config, "some.sec\\tion.other", "foo");
        }
    }

    [Fact]
    public void TrailingBackslash()
    {
        const string path = "C:\\iam\\some\\windows\\path\\";

        Assert.True(File.Exists(this.TestConfig));

        using (var config = GitConfig.OpenOnDisk(this.TestConfig))
        {
            config.Set("windows.path", path);
        }

        using (var config = GitConfig.OpenOnDisk(this.TestConfig))
        {
            AssertConfigValue(config, "windows.path", path);
        }
    }

    [Fact]
    public void Complex()
    {
        string path = this.MakeFile("config-immediate-multiline", "[imm]\n multi = \"\\\nfoo\"");

        using var config = GitConfig.OpenOnDisk(path);

        AssertConfigValue(config, "imm.multi", "foo");
    }

    [Fact]
    public void QuickWrite()
    {
        string path = this.P("config-quick-write");
        const string key = "quick.write";

        // Set up an external writer alongside the other instance
        using var configW = GitConfig.OpenOnDisk(path);
        using var configR = GitConfig.OpenOnDisk(path);

        // Write and read in the same second (repeat to make that more likely)
        for (int i = 0; i < 10; i++)
        {
            configW.Set(key, i);

            Thread.Sleep(1);

            Assert.Equal(i, configR.GetInt32(key));
        }
    }

    [Fact]
    public void ForeachRefreshes()
    {
        string path = this.P("cfg");

        using var configW = GitConfig.OpenOnDisk(path);
        using var configR = GitConfig.OpenOnDisk(path);

        configW.Set("key.value", "1");

        Assert.Equal("1", Assert.Single(configR.EnumerateRegex("key.value")).Value);
    }

    [Fact]
    public void ForeachRefreshesSnapshot()
    {
        string path = this.P("cfg");

        using var config = GitConfig.OpenOnDisk(path);

        config.Set("key.value", "1");

        using var snapshot = config.CreateSnapshot();

        Assert.Equal("1", Assert.Single(snapshot.EnumerateRegex("key.value")).Value);
    }

    [Fact]
    public void HugeSectionWithManyValues()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("GITTEST_INVASIVE_SPEED") != null,
            "Set GITTEST_INVASIVE_SPEED to run this test");

        // The file has a section header of about 500 KB followed by 40,000 entries. The whole file is about 650 KB,
        // which is small, but parsing it once used more than 20 GB of memory (20,000 x 500 KB). That made it an
        // easy way to run out of memory and so cause a denial of service, e.g. via .gitmodules.
        using var config = GitConfig.OpenOnDisk(Fixture("config/config-oom"));
    }

    #region Additional coverage

    [Fact]
    public void VeryLongValuesRoundTrip()
    {
        string value = new('x', 200_000);

        using (var config = GitConfig.OpenOnDisk(this.TestConfig))
        {
            config.Set("long.value", value);
        }

        using (var config = GitConfig.OpenOnDisk(this.TestConfig))
        {
            Assert.Equal(value, config.GetString("long.value"));
        }
    }

    [Fact]
    public void ManySubsectionsRoundTrip()
    {
        using (var config = GitConfig.OpenOnDisk(this.TestConfig))
        {
            for (int i = 0; i < 200; ++i)
            {
                config.Set($"remote.r{i}.url", $"https://example.com/{i}");
            }
        }

        using (var config = GitConfig.OpenOnDisk(this.TestConfig))
        {
            for (int i = 0; i < 200; ++i)
            {
                AssertConfigValue(config, $"remote.r{i}.url", $"https://example.com/{i}");
            }
        }
    }

    [Fact]
    public void ReadsWhileAnotherThreadWrites()
    {
        using var writer = GitConfig.OpenOnDisk(this.TestConfig);
        using var reader = GitConfig.OpenOnDisk(this.TestConfig);

        using var done = new CancellationTokenSource();

        var readTask = Task.Run(
            () =>
            {
                while (!done.IsCancellationRequested)
                {
                    // Must never observe a half written file
                    Assert.Equal("auto", reader.GetString("color.ui"));
                }
            });

        for (int i = 0; i < 100; ++i)
        {
            writer.Set("stress.value", i);
        }

        done.Cancel();
        readTask.GetAwaiter().GetResult();

        Assert.Equal(99, reader.GetInt32("stress.value"));
    }

    #endregion
}
