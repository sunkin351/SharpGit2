namespace SharpGit2.Managed.Tests.Submodule;

/// <summary>
/// Values that look like command-line options are ignored, on the "submodule_simple" fixture.
/// </summary>
public class SubmoduleInjectOptionTests : SubmoduleTestBase
{
    public SubmoduleInjectOptionTests()
    {
        this.SetupFixtureSubmoduleSimple();
    }

    // Finds the submodules with option-like values
    private bool FindNaughty() => this.Repo.Submodules.Any(static sm => sm.Name == "naughty");

    [Fact]
    public void UrlOption()
    {
        File.WriteAllText(
            Path.Combine(this.Repo.WorkingDirectory!, ".gitmodules"),
            "[submodule \"naughty\"]\n" +
            "    path = testrepo\n" +
            "    url = -u./payload\n");

        // The submodule is found, but the field holding the option-like value is empty
        Assert.True(this.FindNaughty());

        var sm = this.Repo.Submodules.Lookup("naughty");
        Assert.Equal("testrepo", sm.Path);
        Assert.Null(sm.Url);
    }

    [Fact]
    public void PathOption()
    {
        File.WriteAllText(
            Path.Combine(this.Repo.WorkingDirectory!, ".gitmodules"),
            "[submodule \"naughty\"]\n" +
            "    path = --something\n" +
            "    url = blah.git\n");

        // The submodule is found, but the field holding the option-like value is empty
        Assert.True(this.FindNaughty());

        var sm = this.Repo.Submodules.Lookup("naughty");
        Assert.Equal("naughty", sm.Path);
        Assert.Equal("blah.git", sm.Url);
    }
}
