using SharpGit2.Managed.Config;

namespace SharpGit2.Managed.Tests.Config;

/// <summary>
/// Tests valid configuration key names, and <see cref="GitConfig.NormalizeName"/>.
/// </summary>
public class KeyNameTests : ConfigTestBase
{
    private readonly GitConfig _cfg;

    public KeyNameTests()
    {
        this._cfg = GitConfig.OpenOnDisk(this.CopyConfigFixture("config10"));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            this._cfg.Dispose();
        }

        base.Dispose(disposing);
    }

    public static TheoryData<string> InvalidNames =>
    [
        "",
        ".",
        "..",
        "core.",
        "d#ff.dirstat.lines",
        "diff.dirstat.lines#",
        "dif\nf.dirstat.lines",
        "dif.dir\nstat.lines",
        "dif.dirstat.li\nes"
    ];

    [Theory]
    [MemberData(nameof(InvalidNames))]
    public void AccessingRequiresAValidName(string name)
    {
        Assert.ThrowsAny<ArgumentException>(() => this._cfg.GetString(name));
        Assert.ThrowsAny<ArgumentException>(() => this._cfg.Set(name, "42"));
        Assert.ThrowsAny<ArgumentException>(() => this._cfg.DeleteEntry(name));
        Assert.ThrowsAny<ArgumentException>(() => this._cfg.EnumerateMultiVar(name, ".*").ToList());
        Assert.ThrowsAny<ArgumentException>(() => this._cfg.SetMultiVar(name, ".*", "42"));
    }

    [Theory]
    [MemberData(nameof(InvalidNames))]
    public void NormalizeNameRejectsInvalidNames(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return; // handled by the argument checks in the public API
        }

        Assert.Throws<ArgumentException>(() => GitConfig.NormalizeName(name));
    }

    [Theory]
    [InlineData("core.bare", "core.bare")]
    [InlineData("CORE.BARE", "core.bare")]
    [InlineData("Core.Bare", "core.bare")]
    [InlineData("remote.Origin.URL", "remote.Origin.url")]
    [InlineData("remote.some.thing with spaces.url", "remote.some.thing with spaces.url")]
    [InlineData("remote.dotted.sub.section.URL", "remote.dotted.sub.section.url")]
    [InlineData("a-b.c-d", "a-b.c-d")]
    [InlineData("branch.feature/Foo.merge", "branch.feature/Foo.merge")]
    [InlineData("a1.b2", "a1.b2")]
    public void NormalizeNameLowercasesSectionAndVariableOnly(string name, string expected)
    {
        Assert.Equal(expected, GitConfig.NormalizeName(name));
    }

    [Theory]
    [InlineData("-core.bare")]
    [InlineData("core.-bare")]
    [InlineData("co_re.bare")]
    [InlineData("core.ba_re")]
    [InlineData("core.ba re")]
    [InlineData("core")]
    [InlineData(".bare")]
    [InlineData("core.bare.")]
    [InlineData("cör.bare")]
    [InlineData("core.bäre")]
    public void NormalizeNameRejectsMalformedNames(string name)
    {
        Assert.Throws<ArgumentException>(() => GitConfig.NormalizeName(name));
    }

    [Fact]
    public void SubsectionMayContainAnyCharacterExceptNewline()
    {
        Assert.Equal("a.b#c ä.k", GitConfig.NormalizeName("a.b#c ä.k"));
        Assert.Throws<ArgumentException>(() => GitConfig.NormalizeName("a.b\nc.k"));
    }

    [Fact]
    public void LookupIsCaseInsensitiveForSectionAndVariable()
    {
        this._cfg.Set("Section.Sub.Var", "x");

        Assert.Equal("x", this._cfg.GetString("section.Sub.var"));
        Assert.Equal("x", this._cfg.GetString("SECTION.Sub.VAR"));
        Assert.Null(this._cfg.GetString("section.sub.var"));
    }
}
